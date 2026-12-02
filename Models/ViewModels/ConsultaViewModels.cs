using System.ComponentModel.DataAnnotations;

namespace CIVS.Models.ViewModels
{
    public class IniciarConsultaViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "La cita no es válida.")]
        public int CitaId { get; set; }

        // Estos tres campos son NOT NULL en la base. Antes llegaban como string?
        // y, si el médico enviaba el formulario vacío, el INSERT reventaba con un
        // error de SQL en vez de mostrar un mensaje de validación.
        [Required(ErrorMessage = "Los signos vitales son obligatorios.")]
        [StringLength(200, ErrorMessage = "Los signos vitales no pueden superar {1} caracteres.")]
        [Display(Name = "Signos vitales")]
        public string ConsultaSignosVitales { get; set; } = string.Empty;

        [Required(ErrorMessage = "Las notas clínicas son obligatorias.")]
        [StringLength(1000, ErrorMessage = "Las notas clínicas no pueden superar {1} caracteres.")]
        [Display(Name = "Notas clínicas")]
        public string ConsultaNotasClinicas { get; set; } = string.Empty;

        [Required(ErrorMessage = "El plan de tratamiento es obligatorio.")]
        [StringLength(1000, ErrorMessage = "El plan de tratamiento no puede superar {1} caracteres.")]
        [Display(Name = "Plan de tratamiento")]
        public string ConsultaPlanTratamiento { get; set; } = string.Empty;
    }

    public class AgregarDiagnosticoViewModel
    {
        [Range(1, int.MaxValue)]
        public int ConsultaId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un diagnóstico.")]
        [Display(Name = "Diagnóstico")]
        public int DiagnosticoId { get; set; }

        [Display(Name = "Es principal")]
        public bool EsPrincipal { get; set; }
    }

    /// <summary>
    /// Una línea de la receta. Antes viajaban como cinco listas paralelas y el
    /// controlador filtraba los medicamentos vacíos ANTES de indexar las dosis,
    /// así que una fila sin medicamento corría la dosis, la frecuencia y la
    /// duración de todas las líneas siguientes: el paciente podía recibir la
    /// posología de otro medicamento.
    /// </summary>
    public class LineaRecetaViewModel
    {
        [Display(Name = "Medicamento")]
        public int MedicamentoId { get; set; }

        [StringLength(100, ErrorMessage = "La dosis no puede superar {1} caracteres.")]
        [Display(Name = "Dosis")]
        public string? Dosis { get; set; }

        [StringLength(100, ErrorMessage = "La frecuencia no puede superar {1} caracteres.")]
        [Display(Name = "Frecuencia")]
        public string? Frecuencia { get; set; }

        [StringLength(100, ErrorMessage = "La duración no puede superar {1} caracteres.")]
        [Display(Name = "Duración")]
        public string? Duracion { get; set; }

        [StringLength(300, ErrorMessage = "Las indicaciones no pueden superar {1} caracteres.")]
        [Display(Name = "Indicaciones")]
        public string? Indicaciones { get; set; }

        /// <summary>Fila agregada y dejada sin medicamento: se descarta.</summary>
        public bool EstaVacia => MedicamentoId <= 0;
    }

    public class GenerarRecetaViewModel
    {
        [Range(1, int.MaxValue)]
        public int ConsultaId { get; set; }

        [StringLength(500, ErrorMessage = "Las observaciones no pueden superar {1} caracteres.")]
        [Display(Name = "Observaciones")]
        public string? RecetaObservaciones { get; set; }

        public List<LineaRecetaViewModel> Medicamentos { get; set; } = new();

        public IEnumerable<LineaRecetaViewModel> MedicamentosConDatos =>
            Medicamentos.Where(m => !m.EstaVacia);
    }

    public class GenerarOrdenViewModel
    {
        [Range(1, int.MaxValue)]
        public int ConsultaId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un examen válido.")]
        [Display(Name = "Examen")]
        public int ExamenId { get; set; }

        [StringLength(1000, ErrorMessage = "Las observaciones no pueden superar {1} caracteres.")]
        [Display(Name = "Observaciones")]
        public string? Observaciones { get; set; }
    }

    public class AgendarSeguimientoViewModel
    {
        [Range(1, int.MaxValue)]
        public int ConsultaId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "El paciente no es válido.")]
        public int PacienteId { get; set; }

        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un médico.")]
        [Display(Name = "Médico")]
        public int MedicoId { get; set; }

        [Required(ErrorMessage = "Debe indicar la fecha y hora de inicio.")]
        [DataType(DataType.DateTime)]
        [Display(Name = "Inicio")]
        public DateTime FechaInicio { get; set; }

        [Required(ErrorMessage = "Debe indicar la fecha y hora de fin.")]
        [DataType(DataType.DateTime)]
        [Display(Name = "Fin")]
        public DateTime FechaFin { get; set; }

        [Required(ErrorMessage = "El motivo es obligatorio.")]
        [StringLength(500, ErrorMessage = "El motivo no puede superar {1} caracteres.")]
        [Display(Name = "Motivo")]
        public string Motivo { get; set; } = string.Empty;
    }

    public class RegistrarPagoViewModel
    {
        [Range(1, int.MaxValue)]
        public int FacturaId { get; set; }

        [Display(Name = "Método de pago")]
        public int? MetodoPagoId { get; set; }

        [StringLength(100, ErrorMessage = "La referencia no puede superar {1} caracteres.")]
        [Display(Name = "Referencia")]
        public string? PagoReferencia { get; set; }
    }
}
