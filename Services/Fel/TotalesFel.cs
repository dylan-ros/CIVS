namespace CIVS.Services.Fel
{
    /// <summary>
    /// Desglose del IVA para el DTE.
    ///
    /// En Guatemala el precio que se cobra al público YA incluye el IVA del 12%,
    /// así que el impuesto no se suma al total: se extrae de él. Esta es la razón
    /// por la que el DTE lleva MontoGravable (la base) y MontoImpuesto (el IVA)
    /// pero el GranTotal sigue siendo lo que el paciente pagó en caja.
    /// </summary>
    public static class TotalesFel
    {
        public const decimal TasaIva = 0.12m;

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
    }
}
