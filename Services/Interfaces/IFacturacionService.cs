namespace CIVS.Services.Interfaces
{
    public enum ResultadoFacturaEstado
    {
        /// <summary>Se creó la factura pendiente y quedó en Corte de Caja.</summary>
        Creada,

        /// <summary>La consulta ya tenía factura pendiente de cobro.</summary>
        YaExistePendiente,

        /// <summary>La consulta ya tenía factura y está pagada.</summary>
        YaExistePagada,

        /// <summary>No existe la consulta indicada.</summary>
        ConsultaNoEncontrada
    }

    public record ResultadoFactura(ResultadoFacturaEstado Estado, string Mensaje, int? FacturaId = null);

    /// <summary>
    /// Armado de facturas a partir de la atención clínica. Antes esta lógica
    /// vivía dentro de los controladores: unas 90 líneas en ConsultaController
    /// y otro tanto en LaboratorioController, con reglas de precios repetidas.
    /// </summary>
    public interface IFacturacionService
    {
        /// <summary>
        /// Genera la factura pendiente de una consulta: honorarios, exámenes
        /// solicitados y medicamentos recetados.
        /// </summary>
        Task<ResultadoFactura> GenerarFacturaDeConsultaAsync(
            int consultaId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Suma los medicamentos de una receta a la factura pendiente de su cita,
        /// creándola si todavía no existe. Se usa cuando la receta se emite desde
        /// Laboratorio, después de facturar la consulta.
        /// </summary>
        Task AgregarRecetaAFacturaPendienteAsync(
            int recetaId,
            CancellationToken cancellationToken = default);
    }
}
