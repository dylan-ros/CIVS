namespace CIVS.Middleware
{
    /// <summary>
    /// Cabeceras de seguridad para todas las respuestas. Son defensas del
    /// navegador que el sistema no tenía configuradas.
    /// </summary>
    public class SecurityHeadersMiddleware
    {
        private readonly RequestDelegate _next;

        public SecurityHeadersMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            var cabeceras = context.Response.Headers;

            // Impide que el navegador "adivine" el tipo de un archivo y lo
            // ejecute como script cuando no lo es.
            cabeceras["X-Content-Type-Options"] = "nosniff";

            // Impide que el sistema se cargue dentro de un iframe ajeno
            // (clickjacking: superponer un formulario invisible sobre otra página).
            cabeceras["X-Frame-Options"] = "DENY";

            // No filtrar la URL interna al navegar a sitios externos: las rutas
            // del sistema llevan ids de paciente y de factura.
            cabeceras["Referrer-Policy"] = "strict-origin-when-cross-origin";

            // El sistema no usa cámara, micrófono ni ubicación.
            cabeceras["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";

            // Content Security Policy: limita de dónde puede cargar recursos.
            //
            // 'unsafe-inline' sigue siendo necesario porque las vistas tienen
            // scripts y estilos en línea. Quitarlo requiere moverlos a archivos
            // o firmarlos con nonce; hasta entonces la CSP protege contra la
            // carga de recursos externos, que ya es la mitad del problema.
            cabeceras["Content-Security-Policy"] = string.Join("; ",
                "default-src 'self'",
                "script-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://cdnjs.cloudflare.com",
                "style-src 'self' 'unsafe-inline' https://cdn.jsdelivr.net https://fonts.googleapis.com https://cdnjs.cloudflare.com",
                "font-src 'self' https://fonts.gstatic.com https://cdn.jsdelivr.net https://cdnjs.cloudflare.com data:",
                "img-src 'self' data:",
                "connect-src 'self'",
                "form-action 'self'",
                "frame-ancestors 'none'",
                "base-uri 'self'");

            await _next(context);
        }
    }

    public static class SecurityHeadersMiddlewareExtensions
    {
        public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app)
        {
            return app.UseMiddleware<SecurityHeadersMiddleware>();
        }
    }
}
