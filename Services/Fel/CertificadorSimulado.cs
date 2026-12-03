using System.Security.Cryptography;
using System.Text;
using CIVS.Services.Interfaces;

namespace CIVS.Services.Fel
{
    /// <summary>
    /// Certificador de mentira, para demostraciones y pruebas.
    ///
    /// Arma el XML real y le asigna un número de autorización con el formato que
    /// usa la SAT, pero no llama a nadie: sirve para enseñar el circuito completo
    /// de facturación a una clínica que todavía no contrató certificador, y para
    /// que las pruebas automatizadas no dependan de la red.
    ///
    /// Los DTE que emite quedan marcados con DteEsSimulado = true y la impresión
    /// los rotula como sin validez fiscal, para que nadie los entregue a un
    /// paciente creyendo que son facturas.
    /// </summary>
    public class CertificadorSimulado : ICertificadorDte
    {
        private const string NitFicticio = "99999999";

        private readonly IRelojClinica _reloj;
        private readonly ILogger<CertificadorSimulado> _logger;

        public CertificadorSimulado(IRelojClinica reloj, ILogger<CertificadorSimulado> logger)
        {
            _reloj = reloj;
            _logger = logger;
        }

        public string Nombre => "Certificador simulado (sin validez fiscal)";

        public bool EsSimulado => true;

        public Task<ResultadoCertificacion> CertificarAsync(
            string xmlDte,
            string referencia,
            CancellationToken cancellationToken = default)
        {
            _logger.LogWarning(
                "DTE {Referencia} certificado en modo SIMULADO: no tiene validez fiscal.",
                referencia);

            var uuid = UuidDeterminista(referencia);

            return Task.FromResult(new ResultadoCertificacion(
                Exito: true,
                Uuid: uuid,
                Serie: uuid[..8],
                Numero: NumeroDeterminista(referencia).ToString(),
                FechaCertificacion: _reloj.Ahora,
                NitCertificador: NitFicticio,
                NombreCertificador: Nombre,
                XmlCertificado: xmlDte));
        }

        public Task<ResultadoAnulacion> AnularAsync(
            string xmlAnulacion,
            string referencia,
            CancellationToken cancellationToken = default)
        {
            _logger.LogWarning(
                "Anulación {Referencia} procesada en modo SIMULADO.", referencia);

            return Task.FromResult(new ResultadoAnulacion(
                Exito: true,
                Uuid: UuidDeterminista("anulacion-" + referencia),
                FechaAnulacion: _reloj.Ahora));
        }

        /// <summary>
        /// UUID derivado de la referencia y no aleatorio: así reintentar la misma
        /// factura no inventa un segundo número de autorización, igual que no lo
        /// haría la SAT.
        /// </summary>
        private static string UuidDeterminista(string referencia)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(referencia));

            return new Guid(hash[..16]).ToString().ToUpperInvariant();
        }

        private static int NumeroDeterminista(string referencia)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(referencia));

            // Positivo y de pocos dígitos, como los correlativos que devuelve
            // un certificador real.
            return Math.Abs(BitConverter.ToInt32(hash, 0) % 1_000_000) + 1;
        }
    }
}
