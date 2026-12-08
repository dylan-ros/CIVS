using System.ComponentModel.DataAnnotations;

namespace CIVS.Models
{
    /// <summary>
    /// Contador de correlativos por serie y año. Reemplaza el viejo cálculo
    /// "COUNT(*) + 1", que generaba números repetidos cuando dos usuarios
    /// facturaban a la vez o cuando se eliminaba una factura.
    /// </summary>
    public class Correlativo
    {
        [Key]
        public int CorrelativoId { get; set; }

        /// <summary>Prefijo del documento. Por ahora solo "F" (facturas).</summary>
        [Required, StringLength(10)]
        public string CorrelativoSerie { get; set; } = "F";

        public int CorrelativoAnio { get; set; }

        /// <summary>Último número entregado para esa serie y año.</summary>
        public int CorrelativoUltimoNumero { get; set; }
    }
}
