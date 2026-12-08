using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CIVS.Models.ViewModels
{
    /// <summary>
    /// Una línea de la factura. Antes esto viajaba como cinco listas paralelas
    /// (MedicamentoId, DetalleDescripcion, DetalleCantidad, ...) que el controlador
    /// recorría por índice asumiendo que venían alineadas. Si el navegador omitía
    /// un campo o un valor no se podía convertir, las listas se desfasaban y la
    /// cantidad de una línea terminaba aplicándose al precio de otra.
    /// </summary>
    public class LineaFacturaViewModel
    {
        public int? MedicamentoId { get; set; }

        [StringLength(200, ErrorMessage = "La descripción no puede superar {1} caracteres.")]
        [Display(Name = "Servicio / producto")]
        public string? Descripcion { get; set; }

        [Range(1, 10000, ErrorMessage = "La cantidad debe estar entre {1} y {2}.")]
        [Display(Name = "Cantidad")]
        public int Cantidad { get; set; } = 1;

        [Range(0, 9999999, ErrorMessage = "El precio no puede ser negativo.")]
        [Display(Name = "Precio unitario")]
        public decimal PrecioUnitario { get; set; }

        [Range(0, 9999999, ErrorMessage = "El descuento no puede ser negativo.")]
        [Display(Name = "Descuento")]
        public decimal Descuento { get; set; }

        /// <summary>Una fila que el usuario agregó y dejó en blanco: se ignora.</summary>
        public bool EstaVacia => string.IsNullOrWhiteSpace(Descripcion);

        /// <summary>Total de la línea, nunca negativo.</summary>
        public decimal TotalLinea => Math.Max(0, (Cantidad * PrecioUnitario) - Descuento);
    }

    public class CrearFacturaViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un paciente.")]
        [Display(Name = "Paciente")]
        public int PacienteId { get; set; }

        [Display(Name = "Cita")]
        public int? CitaId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un método de pago.")]
        [Display(Name = "Método de pago")]
        public int MetodoPagoId { get; set; }

        [StringLength(100, ErrorMessage = "La referencia no puede superar {1} caracteres.")]
        [Display(Name = "Referencia")]
        public string? PagoReferencia { get; set; }

        public List<LineaFacturaViewModel> Lineas { get; set; } = new();

        /// <summary>Líneas realmente facturables, ya descartadas las filas en blanco.</summary>
        public IEnumerable<LineaFacturaViewModel> LineasConDatos =>
            Lineas.Where(l => !l.EstaVacia);

        public decimal Subtotal => LineasConDatos.Sum(l => l.TotalLinea);

        // ── Datos para la vista, no se envían en el POST ─────────────────────
        public IEnumerable<SelectListItem> MetodosPago { get; set; } = new List<SelectListItem>();
        public string PacientesJson { get; set; } = "[]";
        public string CitasJson { get; set; } = "[]";
        public string MedicamentosJson { get; set; } = "[]";
    }
}
