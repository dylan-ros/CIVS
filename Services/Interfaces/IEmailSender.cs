namespace CIVS.Services.Interfaces
{
    /// <summary>
    /// Envío de correo. Hoy el enlace de recuperación de contraseña se muestra
    /// en pantalla porque no había forma de enviarlo; con esta abstracción el
    /// controlador ya no depende de eso y sólo falta configurar un SMTP real.
    /// </summary>
    public interface IEmailSender
    {
        /// <summary>
        /// Envía un correo. Devuelve true si se entregó a un servidor de correo.
        /// Si no hay SMTP configurado devuelve false, y el llamador decide qué
        /// hacer (por ejemplo, mostrar el enlace en pantalla).
        /// </summary>
        Task<bool> EnviarAsync(
            string destinatario,
            string asunto,
            string cuerpoHtml,
            CancellationToken cancellationToken = default);

        /// <summary>Indica si hay un servidor de correo configurado.</summary>
        bool EstaConfigurado { get; }
    }

    /// <summary>Configuración del servidor de correo, leída de appsettings.</summary>
    public class OpcionesCorreo
    {
        public const string Seccion = "Correo";

        public string? Servidor { get; set; }
        public int Puerto { get; set; } = 587;
        public bool UsarSsl { get; set; } = true;
        public string? Usuario { get; set; }
        public string? Password { get; set; }
        public string? RemitenteCorreo { get; set; }
        public string RemitenteNombre { get; set; } = "CIVS — Clínica Integral Vida Sana";

        public bool EsValida =>
            !string.IsNullOrWhiteSpace(Servidor) &&
            !string.IsNullOrWhiteSpace(RemitenteCorreo);
    }
}
