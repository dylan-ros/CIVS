using CIVS.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace CIVS.Middleware
{
    /// <summary>
    /// Valida en cada petición que la sesión de la cookie siga vigente en base de datos.
    /// Es lo que permite revocar accesos de verdad: desactivar un usuario, cambiarle la
    /// contraseña o cerrarle la sesión surte efecto de inmediato y no cuando expira la cookie.
    /// </summary>
    public class SessionTokenValidationMiddleware
    {
        /// <summary>
        /// Ventana deslizante de la sesión. Tiene que coincidir con ExpireTimeSpan
        /// de la cookie en Program.cs, si no una de las dos expira antes que la otra.
        /// </summary>
        private static readonly TimeSpan VentanaSesion = TimeSpan.FromHours(8);

        private readonly RequestDelegate _next;
        private readonly ILogger<SessionTokenValidationMiddleware> _logger;

        public SessionTokenValidationMiddleware(
            RequestDelegate next,
            ILogger<SessionTokenValidationMiddleware> logger)
        {
            _next = next;
            _logger = logger;
        }

        public async Task InvokeAsync(HttpContext context, AppDbContext db)
        {
            var path = context.Request.Path;

            // No validar rutas públicas ni archivos estáticos
            if (path.StartsWithSegments("/Auth") ||
                path.StartsWithSegments("/css") ||
                path.StartsWithSegments("/js") ||
                path.StartsWithSegments("/lib") ||
                path.StartsWithSegments("/images") ||
                path.StartsWithSegments("/favicon.ico"))
            {
                await _next(context);
                return;
            }

            // Si no hay usuario autenticado, dejar seguir normal
            if (context.User.Identity?.IsAuthenticated != true)
            {
                await _next(context);
                return;
            }

            var userIdClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var sessionTokenClaim = context.User.FindFirstValue("SessionToken");

            // Si la cookie está corrupta o incompleta, cerrar sesión y volver al login
            if (string.IsNullOrWhiteSpace(userIdClaim) ||
                string.IsNullOrWhiteSpace(sessionTokenClaim) ||
                !int.TryParse(userIdClaim, out int usuarioId))
            {
                await CerrarSesionYRedirigir(context, MotivoCierre.CookieInvalida);
                return;
            }

            var usuario = await db.Usuarios
                .AsNoTracking()
                .Select(u => new
                {
                    u.UsuarioId,
                    u.UsuarioUsername,
                    u.UsuarioEstado,
                    u.SessionToken,
                    u.SessionTokenExpiry
                })
                .FirstOrDefaultAsync(u => u.UsuarioId == usuarioId);

            // Si el usuario ya no existe o lo desactivaron
            if (usuario == null || !usuario.UsuarioEstado)
            {
                _logger.LogInformation(
                    "Sesión cerrada: el usuario {UsuarioId} ya no existe o está inactivo.", usuarioId);

                await CerrarSesionYRedirigir(context, MotivoCierre.CuentaInactiva);
                return;
            }

            // Si no hay sesión registrada en base de datos
            if (string.IsNullOrWhiteSpace(usuario.SessionToken) ||
                usuario.SessionTokenExpiry == null)
            {
                await CerrarSesionYRedirigir(context, MotivoCierre.SesionRevocada);
                return;
            }

            // El token de la cookie no es el vigente: alguien inició sesión con esta
            // cuenta en otro dispositivo (el sistema permite una sesión por usuario).
            if (usuario.SessionToken != sessionTokenClaim)
            {
                _logger.LogInformation(
                    "Sesión cerrada para '{Usuario}': se inició sesión desde otro dispositivo.",
                    usuario.UsuarioUsername);

                await CerrarSesionYRedirigir(context, MotivoCierre.OtroDispositivo);
                return;
            }

            var ahora = DateTime.UtcNow;

            if (usuario.SessionTokenExpiry <= ahora)
            {
                await CerrarSesionYRedirigir(context, MotivoCierre.Expirada);
                return;
            }

            // Renovación deslizante: la cookie se renueva sola con la actividad
            // (SlidingExpiration), así que el vencimiento en base de datos tiene que
            // acompañarla. Si no, la sesión moría a las 8 horas exactas aunque la
            // persona estuviera trabajando sin parar.
            //
            // Solo se escribe cuando queda menos de media ventana, para no hacer
            // un UPDATE en cada petición.
            var restante = usuario.SessionTokenExpiry.Value - ahora;

            if (restante < VentanaSesion / 2)
            {
                var nuevaExpiracion = ahora.Add(VentanaSesion);

                // Se respeta un vencimiento más lejano, como el de "recordarme" (7 días).
                if (nuevaExpiracion > usuario.SessionTokenExpiry.Value)
                {
                    await db.Usuarios
                        .Where(u => u.UsuarioId == usuarioId && u.SessionToken == sessionTokenClaim)
                        .ExecuteUpdateAsync(s => s.SetProperty(u => u.SessionTokenExpiry, nuevaExpiracion));
                }
            }

            await _next(context);
        }

        private enum MotivoCierre
        {
            CookieInvalida,
            CuentaInactiva,
            SesionRevocada,
            OtroDispositivo,
            Expirada
        }

        private static string MensajeDe(MotivoCierre motivo) => motivo switch
        {
            MotivoCierre.CuentaInactiva =>
                "Tu cuenta fue desactivada. Consultá con el administrador.",
            MotivoCierre.OtroDispositivo =>
                "Tu sesión se cerró porque iniciaste sesión en otro dispositivo.",
            MotivoCierre.SesionRevocada =>
                "Tu sesión fue cerrada. Iniciá sesión nuevamente.",
            _ =>
                "La sesión expiró. Iniciá sesión nuevamente."
        };

        private static async Task CerrarSesionYRedirigir(HttpContext context, MotivoCierre motivo)
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            var mensaje = MensajeDe(motivo);

            if (EsAjax(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new
                {
                    ok = false,
                    mensaje
                });

                return;
            }

            context.Response.Redirect($"/Auth/Login?motivo={motivo}");
        }

        private static bool EsAjax(HttpRequest request)
        {
            return request.Headers["X-Requested-With"] == "XMLHttpRequest";
        }
    }

    public static class SessionTokenValidationMiddlewareExtensions
    {
        public static IApplicationBuilder UseSessionTokenValidation(this IApplicationBuilder app)
        {
            return app.UseMiddleware<SessionTokenValidationMiddleware>();
        }
    }
}
