using System.ComponentModel.DataAnnotations;

namespace CIVS.Models.ViewModels
{
    // ── Citas ────────────────────────────────────────────────────────────────

    public class CrearCitaViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un paciente.")]
        [Display(Name = "Paciente")]
        public int PacienteId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un médico.")]
        [Display(Name = "Médico")]
        public int MedicoId { get; set; }

        [Required(ErrorMessage = "Debe indicar la fecha y hora de inicio.")]
        [Display(Name = "Inicio")]
        public DateTime CitaFechaInicio { get; set; }

        [Required(ErrorMessage = "Debe indicar la fecha y hora de fin.")]
        [Display(Name = "Fin")]
        public DateTime CitaFechafin { get; set; }

        [Required(ErrorMessage = "El motivo de la cita es obligatorio.")]
        [StringLength(500, ErrorMessage = "El motivo no puede superar {1} caracteres.")]
        [Display(Name = "Motivo")]
        public string CitaMotivo { get; set; } = string.Empty;
    }

    public class CancelarCitaViewModel
    {
        [Range(1, int.MaxValue)]
        public int Id { get; set; }

        [Required(ErrorMessage = "Debe indicar el motivo de la cancelación.")]
        [StringLength(300, ErrorMessage = "El motivo no puede superar {1} caracteres.")]
        [Display(Name = "Motivo de cancelación")]
        public string MotivoCancelacion { get; set; } = string.Empty;
    }

    // ── Laboratorio ──────────────────────────────────────────────────────────

    public class CrearOrdenExamenViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar una consulta.")]
        [Display(Name = "Consulta")]
        public int ConsultaId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un tipo de examen.")]
        [Display(Name = "Examen")]
        public int ExamenId { get; set; }

        [StringLength(1000, ErrorMessage = "Las observaciones no pueden superar {1} caracteres.")]
        [Display(Name = "Observaciones")]
        public string? ResultadoTexto { get; set; }
    }

    public class CrearExamenViewModel
    {
        [Required(ErrorMessage = "El nombre del examen es obligatorio.")]
        [StringLength(100, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
        [Display(Name = "Nombre")]
        public string ExamenNombre { get; set; } = string.Empty;

        [StringLength(500, ErrorMessage = "La descripción no puede superar {1} caracteres.")]
        [Display(Name = "Descripción")]
        public string? ExamenDescripcion { get; set; }

        [Range(0, 999999.99, ErrorMessage = "El precio no puede ser negativo.")]
        [Display(Name = "Precio")]
        public decimal? ExamenPrecio { get; set; }
    }

    /// <summary>
    /// Receta emitida desde Laboratorio. Usa las mismas líneas tipadas que la
    /// receta de Consulta (<see cref="LineaRecetaViewModel"/>).
    /// </summary>
    public class CrearRecetaLaboratorioViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar una consulta.")]
        [Display(Name = "Consulta")]
        public int ConsultaId { get; set; }

        [StringLength(500, ErrorMessage = "Las observaciones no pueden superar {1} caracteres.")]
        [Display(Name = "Observaciones")]
        public string? RecetaObservaciones { get; set; }

        public List<LineaRecetaViewModel> Medicamentos { get; set; } = new();

        public IEnumerable<LineaRecetaViewModel> MedicamentosConDatos =>
            Medicamentos.Where(m => !m.EstaVacia);
    }
}
