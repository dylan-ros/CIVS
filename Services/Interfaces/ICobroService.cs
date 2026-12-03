namespace CIVS.Services.Interfaces
{
    public enum ResultadoCobroEstado
    {
        /// <summary>El cobro se registró (factura pagada + fila en Pagos).</summary>
        Registrado,

        /// <summary>La factura ya estaba pagada y ya tenía su pago registrado. No se hizo nada.</summary>
        YaEstabaPagada,

        /// <summary>
        /// La factura figuraba como pagada pero no tenía fila en Pagos (dato dañado por el
        /// bug histórico de Consulta/RegistrarPago). Se creó el pago que faltaba.
        /// </summary>
        PagoFaltanteReparado,

        /// <summary>No existe una factura con ese id.</summary>
        FacturaNoEncontrada,

        /// <summary>La factura está anulada: no se puede cobrar.</summary>
        FacturaAnulada,

        /// <summary>No hay ningún método de pago activo configurado en el sistema.</summary>
        SinMetodoDePago
    }

    public record ResultadoCobro(ResultadoCobroEstado Estado, string Mensaje, DateTime FechaPago)
    {
        public bool EsError =>
            Estado is ResultadoCobroEstado.FacturaNoEncontrada
                   or ResultadoCobroEstado.FacturaAnulada
                   or ResultadoCobroEstado.SinMetodoDePago;
    }

    /// <summary>
    /// Punto único de cobro de facturas. Toda ruta que marque una factura como pagada
    /// debe pasar por acá: si no se crea la fila en Pagos, el cobro no aparece en el
    /// corte de caja, que calcula el total del día sumando la tabla Pagos.
    /// </summary>
    public interface ICobroService
    {
        /// <param name="metodoPagoId">
        /// Método elegido por el cajero. Si es null o no está activo, se usa el primer
        /// método de pago activo del sistema.
        /// </param>
        Task<ResultadoCobro> RegistrarCobroAsync(
            int facturaId,
            int? metodoPagoId = null,
            string? referencia = null,
            CancellationToken cancellationToken = default);
    }
}
