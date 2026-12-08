using System.Net;
using System.Net.Mail;
using CIVS.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace CIVS.Services.Implementations
{
    /// <summary>
    /// Envío por SMTP. Si no hay servidor configurado en appsettings no falla:
    /// deja el correo en el log y avisa que no se envió, para que el sistema
    /// siga funcionando en desarrollo.
    /// </summary>
    public class SmtpEmailSender : IEmailSender
    {
        private readonly OpcionesCorreo _opciones;
        private readonly ILogger<SmtpEmailSender> _logger;

        public SmtpEmailSender(IOptions<OpcionesCorreo> opciones, ILogger<SmtpEmailSender> logger)
        {
            _opciones = opciones.Value;
            _logger = logger;
        }

        public bool EstaConfigurado => _opciones.EsValida;

        public async Task<bool> EnviarAsync(
            string destinatario,
            string asunto,
            string cuerpoHtml,
            CancellationToken cancellationToken = default)
        {
            if (!EstaConfigurado)
            {
                _logger.LogWarning(
                    "No hay servidor de correo configurado (sección '{Seccion}' de appsettings). " +
                    "No se envió el correo '{Asunto}' a {Destinatario}.",
                    OpcionesCorreo.Seccion, asunto, destinatario);

                return false;
            }

            try
            {
                using var mensaje = new MailMessage
                {
                    From = new MailAddress(_opciones.RemitenteCorreo!, _opciones.RemitenteNombre),
                    Subject = asunto,
                    Body = cuerpoHtml,
                    IsBodyHtml = true
                };

                mensaje.To.Add(destinatario);

                using var cliente = new SmtpClient(_opciones.Servidor, _opciones.Puerto)
                {
                    EnableSsl = _opciones.UsarSsl
                };

                if (!string.IsNullOrWhiteSpace(_opciones.Usuario))
                {
                    cliente.Credentials = new NetworkCredential(
                        _opciones.Usuario, _opciones.Password);
                }

                await cliente.SendMailAsync(mensaje, cancellationToken);

                _logger.LogInformation(
                    "Correo '{Asunto}' enviado a {Destinatario}.", asunto, destinatario);

                return true;
            }
            catch (Exception ex)
            {
                // Un fallo de correo no debe tumbar la operación del usuario.
                _logger.LogError(ex,
                    "Falló el envío del correo '{Asunto}' a {Destinatario}.",
                    asunto, destinatario);

                return false;
            }
        }
    }
}
