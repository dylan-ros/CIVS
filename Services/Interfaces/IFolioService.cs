namespace CIVS.Services.Interfaces
{
    /// <summary>
    /// Entrega números de factura únicos y consecutivos.
    /// </summary>
    public interface IFolioService
    {
        /// <summary>
        /// Reserva y devuelve el siguiente número de factura, con formato F-AAAA-NNNNN.
        /// La reserva es atómica: dos llamadas simultáneas nunca obtienen el mismo número.
        /// </summary>
        Task<string> SiguienteNumeroFacturaAsync(CancellationToken cancellationToken = default);
    }
}
