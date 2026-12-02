using CIVS.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using CIVS.Models;
using CIVS.Models.ViewModels;
using CIVS.Services.Interfaces;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;

namespace CIVS.Controllers
{
    public class AuthController : Controller
    {
        /// <summary>Intentos fallidos consecutivos antes de bloquear la cuenta.</summary>
        private const int MaxIntentosFallidos = 5;

        /// <summary>Cuánto dura el bloqueo temporal.</summary>
        private static readonly TimeSpan DuracionBloqueo = TimeSpan.FromMinutes(15);

        private readonly AppDbContext _context;
        private readonly IPasswordService _passwordService;

        private readonly IAuditoriaService _auditoria;

        private readonly IEmailSender _emailSender;

        public AuthController(AppDbContext context, IPasswordService passwordService,
            IAuditoriaService auditoria,
            IEmailSender emailSender)
        {
            _context = context;
            _passwordService = passwordService;
            _auditoria = auditoria;
            _emailSender = emailSender;
        }

        // GET: /Auth/Login
        [HttpGet]
        [AllowAnonymous]
        [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
        public IActionResult Login(
            string? returnUrl = null,
            bool demasiadosIntentos = false,
            string? motivo = null)
        {
            TempData.Clear();

            if (demasiadosIntentos)
            {
                ViewBag.Error =
                    "Demasiados intentos de inicio de sesión desde esta red. " +
                    "Esperá unos minutos antes de volver a intentar.";
            }
            else if (!string.IsNullOrWhiteSpace(motivo))
            {
                ViewBag.Error = motivo switch
                {
                    "CuentaInactiva" => "Tu cuenta fue desactivada. Consultá con el administrador.",
                    "OtroDispositivo" => "Tu sesión se cerró porque iniciaste sesión en otro dispositivo.",
                    "SesionRevocada" => "Tu sesión fue cerrada. Iniciá sesión nuevamente.",
                    "Expirada" => "La sesión expiró por inactividad. Iniciá sesión nuevamente.",
                    _ => "Tu sesión terminó. Iniciá sesión nuevamente."
                };
            }

            Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
            Response.Headers["Pragma"] = "no-cache";
            Response.Headers["Expires"] = "0";

            // Si ya está autenticado, NO cerrar sesión.
            // Solo redirigirlo a su módulo principal.
            if (User.Identity?.IsAuthenticated == true)
            {
                if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                    return LocalRedirect(returnUrl);

                if (User.IsInRole(RolesSistema.Contabilidad))
                    return RedirectToAction("Index", "CorteCaja");

                return RedirectToAction("Index", "Home");
            }

            return View(new LoginViewModel { ReturnUrl = returnUrl });
        }

        // POST: /Auth/Login
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        [EnableRateLimiting("login")]
        public async Task<IActionResult> Login(LoginViewModel modelo)
        {
            TempData.Clear();

            if (!ModelState.IsValid)
                return View(modelo);

            var usernameOrEmail = modelo.UsernameOrEmail.Trim();
            var password = modelo.Password;
            var rememberMe = modelo.RememberMe;
            var returnUrl = modelo.ReturnUrl;

            var usuario = await _context.Usuarios
                .Include(u => u.UsuarioRoles)
                    .ThenInclude(ur => ur.Rol)
                .FirstOrDefaultAsync(u =>
                    (u.UsuarioUsername == usernameOrEmail ||
                     u.UsuarioEmail == usernameOrEmail) &&
                    u.UsuarioEstado == true);

            // Cuenta bloqueada: se rechaza sin llegar a verificar la contraseña,
            // así los intentos durante el bloqueo no sirven para adivinarla.
            if (usuario != null &&
                usuario.UsuarioBloqueadoHasta.HasValue &&
                usuario.UsuarioBloqueadoHasta.Value > DateTime.UtcNow)
            {
                var minutosRestantes = Math.Max(
                    1,
                    (int)Math.Ceiling((usuario.UsuarioBloqueadoHasta.Value - DateTime.UtcNow).TotalMinutes));

                _auditoria.RegistrarPara(
                    usuario.UsuarioId,
                    "LOGIN_BLOQUEADO",
                    "Usuario",
                    usuario.UsuarioId.ToString(),
                    $"Intento de acceso a la cuenta '{usuario.UsuarioUsername}' mientras está bloqueada. " +
                    $"Origen: {ObtenerIpCliente()}.");

                await _context.SaveChangesAsync();

                ModelState.AddModelError(string.Empty,
                    $"La cuenta está bloqueada temporalmente por intentos fallidos. " +
                    $"Volvé a intentar en {minutosRestantes} minuto(s).");

                return View(modelo);
            }

            var verificacion = usuario is null
                ? PasswordVerificationOutcome.Fallido
                : _passwordService.Verificar(usuario, password);

            if (usuario == null || verificacion == PasswordVerificationOutcome.Fallido)
            {
                if (usuario != null)
                {
                    usuario.UsuarioIntentosFallidos++;

                    if (usuario.UsuarioIntentosFallidos >= MaxIntentosFallidos)
                    {
                        usuario.UsuarioBloqueadoHasta = DateTime.UtcNow.Add(DuracionBloqueo);
                        usuario.UsuarioIntentosFallidos = 0;

                        _auditoria.RegistrarPara(
                            usuario.UsuarioId,
                            "LOGIN_BLOQUEADO",
                            "Usuario",
                            usuario.UsuarioId.ToString(),
                            $"La cuenta '{usuario.UsuarioUsername}' se bloqueó por " +
                            $"{MaxIntentosFallidos} intentos fallidos consecutivos. " +
                            $"Origen: {ObtenerIpCliente()}.");
                    }
                    else
                    {
                        _auditoria.RegistrarPara(
                            usuario.UsuarioId,
                            "LOGIN_FALLIDO",
                            "Usuario",
                            usuario.UsuarioId.ToString(),
                            $"Contraseña incorrecta para '{usuario.UsuarioUsername}' " +
                            $"(intento {usuario.UsuarioIntentosFallidos} de {MaxIntentosFallidos}). " +
                            $"Origen: {ObtenerIpCliente()}.");
                    }
                }
                else
                {
                    // Usuario inexistente: se deja rastro sin asociarlo a ninguna cuenta.
                    _auditoria.RegistrarPara(
                        null,
                        "LOGIN_FALLIDO",
                        "Usuario",
                        null,
                        $"Intento de acceso con un usuario que no existe. Origen: {ObtenerIpCliente()}.");
                }

                await _context.SaveChangesAsync();

                ModelState.AddModelError(string.Empty, "Usuario o contraseña incorrectos.");
                return View(modelo);
            }

            // Credenciales correctas: se limpia el contador de intentos.
            usuario.UsuarioIntentosFallidos = 0;
            usuario.UsuarioBloqueadoHasta = null;

            // El usuario todavía tenía el hash antiguo (SHA-256 sin salt): lo actualizamos
            // al formato actual ahora que conocemos la contraseña en claro.
            if (verificacion == PasswordVerificationOutcome.CorrectoNecesitaRehash)
            {
                usuario.UsuarioPasswordHash = _passwordService.Hash(password);
            }

            var sessionToken = GenerarTokenSesion();

            var tokenExpiry = rememberMe
                ? DateTime.UtcNow.AddDays(7)
                : DateTime.UtcNow.AddHours(8);

            usuario.SessionToken = sessionToken;
            usuario.SessionTokenExpiry = tokenExpiry;

            _auditoria.RegistrarPara(
                usuario.UsuarioId,
                AccionAuditoria.Login,
                "Usuario",
                usuario.UsuarioId.ToString(),
                $"El usuario '{usuario.UsuarioUsername}' inició sesión en el sistema.");

            await _context.SaveChangesAsync();

            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, usuario.UsuarioId.ToString()),
                new Claim(ClaimTypes.Name, usuario.UsuarioUsername),
                new Claim(ClaimTypes.Email, usuario.UsuarioEmail ?? string.Empty),
                new Claim("NombreCompleto", $"{usuario.UsuarioNombres} {usuario.UsuarioApellidos}".Trim()),
                new Claim("SessionToken", sessionToken)
            };

            foreach (var ur in usuario.UsuarioRoles.Where(r => r.UsuarioRolEstado))
            {
                claims.Add(new Claim(ClaimTypes.Role, ur.Rol.RolNombre));
            }

            var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
            var principal = new ClaimsPrincipal(identity);

            var properties = new AuthenticationProperties
            {
                IsPersistent = rememberMe,
                ExpiresUtc = tokenExpiry,
                AllowRefresh = true
            };

            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                principal,
                properties);

            if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            var rolesUsuario = usuario.UsuarioRoles
                .Where(ur => ur.UsuarioRolEstado)
                .Select(ur => ur.Rol.RolNombre)
                .ToList();

            if (rolesUsuario.Contains(RolesSistema.Contabilidad))
            {
                return RedirectToAction("Index", "CorteCaja");
            }

            return RedirectToAction("Index", "Home");
        }

        // POST: /Auth/Logout
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Logout()
        {
            TempData.Clear();

            var usuarioIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            var username = User.Identity?.Name ?? "Usuario desconocido";

            if (int.TryParse(usuarioIdClaim, out int usuarioId))
            {
                _auditoria.RegistrarPara(
                    usuarioId,
                    AccionAuditoria.Logout,
                    "Usuario",
                    usuarioId.ToString(),
                    $"El usuario '{username}' cerró sesión en el sistema.");

                await _context.SaveChangesAsync();
            }

            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            return RedirectToAction("Login", "Auth");
        }

        // GET: /Auth/AccesoDenegado
        [HttpGet]
        [AllowAnonymous]
        public IActionResult AccesoDenegado()
        {
            return View();
        }

        // GET: /Auth/OlvidePassword
        [HttpGet]
        [AllowAnonymous]
        public IActionResult OlvidePassword()
        {
            TempData.Clear();
            return View(new OlvidePasswordViewModel());
        }

        // POST: /Auth/OlvidePassword
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> OlvidePassword(OlvidePasswordViewModel modelo)
        {
            if (!ModelState.IsValid)
                return View(modelo);

            var email = modelo.Email.Trim();

            var usuario = await _context.Usuarios
                .FirstOrDefaultAsync(u => u.UsuarioEmail == email && u.UsuarioEstado == true);

            if (usuario != null)
            {
                var resetToken = GenerarTokenSesion();
                usuario.PasswordResetToken = resetToken;
                usuario.PasswordResetTokenExpiry = DateTime.UtcNow.AddHours(1);

                await _context.SaveChangesAsync();

                var enlace = Url.Action("ResetPassword", "Auth",
                    new { token = resetToken },
                    Request.Scheme);

                var enviado = await _emailSender.EnviarAsync(
                    usuario.UsuarioEmail,
                    "CIVS — Recuperación de contraseña",
                    $@"<p>Hola {usuario.UsuarioNombres},</p>
                       <p>Recibimos una solicitud para restablecer tu contraseña.
                          El enlace vence en una hora:</p>
                       <p><a href=""{enlace}"">Restablecer mi contraseña</a></p>
                       <p>Si no fuiste vos, ignorá este mensaje: tu contraseña no cambia.</p>");

                // Sin SMTP configurado el enlace se muestra en pantalla, que es
                // como funcionaba antes. Con SMTP configurado ya no se expone.
                if (!enviado)
                    modelo.EnlaceRecuperacion = enlace;
            }

            // El mensaje es el mismo exista o no el correo, para no revelar
            // qué direcciones están registradas.
            modelo.Mensaje = "Si el correo existe en nuestro sistema, recibirás las instrucciones de recuperación.";

            return View(modelo);
        }

        // GET: /Auth/ResetPassword?token=xxx
        [HttpGet]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPassword(string token)
        {
            var modelo = new ResetPasswordViewModel { Token = token ?? string.Empty };

            if (string.IsNullOrWhiteSpace(token))
            {
                ModelState.AddModelError(string.Empty, "Token inválido.");
                return View(modelo);
            }

            var usuario = await _context.Usuarios
                .FirstOrDefaultAsync(u =>
                    u.PasswordResetToken == token &&
                    u.PasswordResetTokenExpiry > DateTime.UtcNow &&
                    u.UsuarioEstado == true);

            if (usuario == null)
            {
                ModelState.AddModelError(string.Empty,
                    "El enlace de recuperación es inválido o ha expirado.");

                modelo.Token = string.Empty;
                return View(modelo);
            }

            modelo.Email = usuario.UsuarioEmail;
            return View(modelo);
        }

        // POST: /Auth/ResetPassword
        [HttpPost]
        [AllowAnonymous]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ResetPassword(ResetPasswordViewModel modelo)
        {
            if (!ModelState.IsValid)
                return View(modelo);

            var usuario = await _context.Usuarios
                .FirstOrDefaultAsync(u =>
                    u.PasswordResetToken == modelo.Token &&
                    u.PasswordResetTokenExpiry > DateTime.UtcNow &&
                    u.UsuarioEstado == true);

            if (usuario == null)
            {
                ModelState.AddModelError(string.Empty,
                    "El enlace de recuperación es inválido o ha expirado.");

                modelo.Token = string.Empty;
                return View(modelo);
            }

            usuario.UsuarioPasswordHash = _passwordService.Hash(modelo.NewPassword);
            usuario.PasswordResetToken = null;
            usuario.PasswordResetTokenExpiry = null;

            // Se cierra cualquier sesión abierta: si alguien más tenía la cuenta,
            // el cambio de contraseña lo saca de inmediato.
            usuario.SessionToken = null;
            usuario.SessionTokenExpiry = null;

            // También se levanta el bloqueo por intentos fallidos.
            usuario.UsuarioIntentosFallidos = 0;
            usuario.UsuarioBloqueadoHasta = null;

            _auditoria.RegistrarPara(
                usuario.UsuarioId,
                "UPDATE",
                "Usuario",
                usuario.UsuarioId.ToString(),
                $"El usuario '{usuario.UsuarioUsername}' restableció su contraseña. " +
                $"Origen: {ObtenerIpCliente()}.");

            await _context.SaveChangesAsync();

            return View("ResetPasswordSuccess");
        }

        // POST: /Auth/ResetPasswordAdmin
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.Administrador)]
        public async Task<IActionResult> ResetPasswordAdmin(ResetPasswordAdminViewModel modelo)
        {
            if (!ModelState.IsValid)
            {
                return Json(new
                {
                    success = false,
                    message = string.Join(" ", ModelState.Values
                        .SelectMany(v => v.Errors)
                        .Select(e => e.ErrorMessage))
                });
            }

            var usuario = await _context.Usuarios.FindAsync(modelo.UsuarioId);

            if (usuario == null)
            {
                return Json(new
                {
                    success = false,
                    message = "Usuario no encontrado."
                });
            }

            usuario.UsuarioPasswordHash = _passwordService.Hash(modelo.NewPassword);
            usuario.SessionToken = null;
            usuario.SessionTokenExpiry = null;
            usuario.UsuarioIntentosFallidos = 0;
            usuario.UsuarioBloqueadoHasta = null;

            _auditoria.RegistrarPara(
                usuario.UsuarioId,
                "UPDATE",
                "Usuario",
                usuario.UsuarioId.ToString(),
                $"Un administrador restableció la contraseña de '{usuario.UsuarioUsername}'. " +
                $"Origen: {ObtenerIpCliente()}.");

            await _context.SaveChangesAsync();

            // La contraseña no se devuelve en la respuesta: quedaría en los logs
            // del servidor y en el historial del navegador.
            return Json(new
            {
                success = true,
                message = $"Contraseña actualizada para {usuario.UsuarioUsername}."
            });
        }

        private string ObtenerIpCliente()
        {
            return HttpContext.Connection.RemoteIpAddress?.ToString() ?? "desconocida";
        }

        private static string GenerarTokenSesion()
        {
            var randomBytes = new byte[32];
            using var rng = RandomNumberGenerator.Create();
            rng.GetBytes(randomBytes);
            return Convert.ToBase64String(randomBytes);
        }
    }
}
