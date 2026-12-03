namespace CIVS.Services.Fel
{
    /// <summary>
    /// Respuesta del certificador a una solicitud de certificación.
    /// </summary>
    /// <param name="Exito">Si el DTE quedó certificado.</param>
    /// <param name="Uuid">Número de autorización (UUID) que asigna la SAT.</param>
    /// <param name="Serie">Serie del documento autorizado.</param>
    /// <param name="Numero">Número del documento dentro de la serie.</param>
    /// <param name="XmlCertificado">XML con la firma del certificador.</param>
    /// <param name="Error">
    /// Motivo del rechazo, ya legible. Es lo que ve el cajero, así que no debe
    /// traer volcados de excepción.
    /// </param>
    /// <param name="EsReintentable">
    /// Si vale la pena volver a intentar con el mismo XML. Un corte de red o un
    /// certificador caído sí; un DTE que la SAT rechazó por los datos, no:
    /// reintentarlo da el mismo rechazo. De esta distinción depende que la
    /// factura quede pendiente de certificar o rechazada.
    /// </param>
    public record ResultadoCertificacion(
        bool Exito,
        string? Uuid = null,
        string? Serie = null,
        string? Numero = null,
        DateTime? FechaCertificacion = null,
        string? NitCertificador = null,
        string? NombreCertificador = null,
        string? XmlCertificado = null,
        string? Error = null,
        bool EsReintentable = false)
    {
        public static ResultadoCertificacion Fallo(string error, bool esReintentable = false) =>
            new(false, Error: error, EsReintentable: esReintentable);
    }

    public record ResultadoAnulacion(
        bool Exito,
        string? Uuid = null,
        DateTime? FechaAnulacion = null,
        string? Error = null,
        bool EsReintentable = false)
    {
        public static ResultadoAnulacion Fallo(string error, bool esReintentable = false) =>
            new(false, Error: error, EsReintentable: esReintentable);
    }

    /// <summary>
    /// Certificador de DTE. La SAT no recibe los documentos directamente: los
    /// firma y certifica un tercero autorizado, y cada uno expone su propia API.
    /// Esta interfaz es la costura que permite cambiar de certificador sin tocar
    /// el armado del XML ni el flujo de caja.
    /// </summary>
    public interface ICertificadorDte
    {
        /// <summary>Nombre del certificador, para dejarlo en los registros.</summary>
        string Nombre { get; }

        /// <summary>
        /// Si los documentos que emite tienen validez fiscal. El certificador
        /// simulado responde false, y de ahí sale la marca que distingue las
        /// facturas de demostración de las reales.
        /// </summary>
        bool EsSimulado { get; }

        /// <summary>
        /// Firma y certifica el DTE. La implementación se encarga de los pasos
        /// que su proveedor exija: hay certificadores que firman y certifican en
        /// una sola llamada y otros que piden firmar antes, en un servicio aparte.
        /// </summary>
        Task<ResultadoCertificacion> CertificarAsync(
            string xmlDte,
            string referencia,
            CancellationToken cancellationToken = default);

        /// <summary>Anula un DTE ya certificado.</summary>
        Task<ResultadoAnulacion> AnularAsync(
            string xmlAnulacion,
            string referencia,
            CancellationToken cancellationToken = default);
    }
}
