using CIVS.Models;

namespace CIVS.Services.Fel
{
    /// <summary>
    /// Aritmética de la factura y del DTE.
    ///
    /// En Guatemala el precio que se cobra al público YA incluye el IVA del 12%,
    /// así que el impuesto no se suma al total: se extrae de él. Esta es la razón
    /// por la que el DTE lleva MontoGravable (la base) y MontoImpuesto (el IVA)
    /// pero el GranTotal sigue siendo lo que el paciente pagó en caja.
    ///
    /// Acá vive una sola definición de cuánto suma una línea y cuánto suma la
    /// factura. Antes el generador del XML la calculaba por su cuenta y las
    /// vistas por la suya, y cuando las dos no coincidían el DTE declaraba a la
    /// SAT un monto distinto del que decía la factura impresa.
    /// </summary>
    public static class TotalesFel
    {
        public const decimal TasaIva = 0.12m;

        /// <summary>
        /// Margen de redondeo admitido al comparar totales. Un centavo cubre el
        /// redondeo de cada línea sin dejar pasar un descuadre real.
        /// </summary>
        public const decimal Tolerancia = 0.01m;

        /// <summary>Base imponible contenida en un monto con IVA incluido.</summary>
        public static decimal MontoGravable(decimal totalConIva) =>
            Math.Round(totalConIva / (1 + TasaIva), 2, MidpointRounding.AwayFromZero);

        /// <summary>
        /// IVA contenido en un monto. Se calcula por resta y no con una segunda
        /// multiplicación para que base + impuesto dé exactamente el total: la
        /// SAT valida esa igualdad y un centavo de diferencia rechaza el DTE.
        /// </summary>
        public static decimal MontoImpuesto(decimal totalConIva) =>
            totalConIva - MontoGravable(totalConIva);

        /// <summary>
        /// Lo que cuesta una línea: cantidad por precio, menos su descuento.
        /// Es el valor que va en el Total del Item del DTE.
        /// </summary>
        public static decimal TotalLinea(FacturaDetalle detalle)
        {
            var bruto = Redondear(detalle.DetalleCantidad * detalle.DetallePrecioUnitario);
            var descuento = Redondear(detalle.DetalleDescuento);

            return Redondear(bruto - descuento);
        }

        /// <summary>
        /// Suma de las líneas: lo que el DTE declara como GranTotal ante la SAT.
        /// </summary>
        public static decimal TotalDeLineas(Factura factura) =>
            factura.Detalles.Sum(TotalLinea);

        /// <summary>
        /// Si la factura cuadra con sus propias líneas.
        ///
        /// Cuando no cuadra, el documento es contradictorio: el papel cobra un
        /// monto y el DTE declararía otro. Pasó con los registros viejos, que
        /// sumaban el IVA encima del precio en vez de considerarlo incluido.
        /// </summary>
        public static bool CuadraConSusLineas(Factura factura) =>
            Math.Abs(TotalDeLineas(factura) - factura.FacturaTotal) <= Tolerancia;

        private static decimal Redondear(decimal valor) =>
            Math.Round(valor, 2, MidpointRounding.AwayFromZero);
    }
}
