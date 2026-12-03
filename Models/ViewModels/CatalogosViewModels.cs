using System.ComponentModel.DataAnnotations;

namespace CIVS.Models.ViewModels
{
    // ── Pacientes ────────────────────────────────────────────────────────────

    public class PacienteViewModel : IValidatableObject
    {
        /// <summary>Solo se usa al editar. En el alta va en cero.</summary>
        public int PacienteId { get; set; }

        [Required(ErrorMessage = "El DPI es obligatorio.")]
        [RegularExpression(@"^\d{13}$", ErrorMessage = "El DPI debe tener exactamente 13 dígitos.")]
        [Display(Name = "DPI")]
        public string PacienteDPI { get; set; } = string.Empty;

        /// <summary>
        /// NIT para facturar. Es opcional: si el paciente no lo da, la factura
        /// electronica se emite a consumidor final. Se acepta con o sin guion y
        /// el sistema lo normaliza al armar el DTE.
        /// </summary>
        [RegularExpression(@"^[0-9]{1,12}[0-9kK]?$|^[0-9]{1,8}-?[0-9kK]$",
            ErrorMessage = "El NIT solo puede tener digitos y, al final, un guion y el digito verificador.")]
        [StringLength(13, ErrorMessage = "El NIT no puede superar {1} caracteres.")]
        [Display(Name = "NIT")]
        public string? PacienteNIT { get; set; }

        [Required(ErrorMessage = "Los nombres son obligatorios.")]
        [StringLength(50, ErrorMessage = "Los nombres no pueden superar {1} caracteres.")]
        [Display(Name = "Nombres")]
        public string PacienteNombres { get; set; } = string.Empty;

        [Required(ErrorMessage = "Los apellidos son obligatorios.")]
        [StringLength(50, ErrorMessage = "Los apellidos no pueden superar {1} caracteres.")]
        [Display(Name = "Apellidos")]
        public string PacienteApellido { get; set; } = string.Empty;

        [Required(ErrorMessage = "El teléfono es obligatorio.")]
        [StringLength(18, ErrorMessage = "El teléfono no puede superar {1} caracteres.")]
        [Phone(ErrorMessage = "El teléfono no tiene un formato válido.")]
        [Display(Name = "Teléfono")]
        public string PacienteTelefono { get; set; } = string.Empty;

        [Required(ErrorMessage = "El correo es obligatorio.")]
        [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
        [StringLength(120)]
        [Display(Name = "Correo")]
        public string PacienteCorreo { get; set; } = string.Empty;

        [Required(ErrorMessage = "La dirección es obligatoria.")]
        [StringLength(200, ErrorMessage = "La dirección no puede superar {1} caracteres.")]
        [Display(Name = "Dirección")]
        public string PacienteDireccion { get; set; } = string.Empty;

        [Required(ErrorMessage = "La fecha de nacimiento es obligatoria.")]
        [DataType(DataType.Date)]
        [Display(Name = "Fecha de nacimiento")]
        public DateTime PacienteNacimiento { get; set; }

        [StringLength(12)]
        [Display(Name = "Estado civil")]
        public string? PacienteEstadoCivil { get; set; }

        /// <summary>
        /// La fecha de nacimiento tiene que ser pasada y razonable. Antes se
        /// aceptaba cualquier valor, incluidas fechas futuras.
        /// </summary>
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            var hoy = DateTime.Today;

            if (PacienteNacimiento.Date > hoy)
            {
                yield return new ValidationResult(
                    "La fecha de nacimiento no puede ser futura.",
                    new[] { nameof(PacienteNacimiento) });
            }
            else if (PacienteNacimiento.Date < hoy.AddYears(-120))
            {
                yield return new ValidationResult(
                    "La fecha de nacimiento no parece válida.",
                    new[] { nameof(PacienteNacimiento) });
            }
        }
    }

    // ── Médicos ──────────────────────────────────────────────────────────────

    public class CrearMedicoViewModel
    {
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar una especialidad.")]
        [Display(Name = "Especialidad")]
        public int EspecialidadId { get; set; }

        [Required(ErrorMessage = "Los nombres son obligatorios.")]
        [StringLength(50, ErrorMessage = "Los nombres no pueden superar {1} caracteres.")]
        [Display(Name = "Nombres")]
        public string MedicoNombres { get; set; } = string.Empty;

        [Required(ErrorMessage = "Los apellidos son obligatorios.")]
        [StringLength(50, ErrorMessage = "Los apellidos no pueden superar {1} caracteres.")]
        [Display(Name = "Apellidos")]
        public string MedicoApellidos { get; set; } = string.Empty;

        [Required(ErrorMessage = "El número de colegiado es obligatorio.")]
        [StringLength(50, ErrorMessage = "El colegiado no puede superar {1} caracteres.")]
        [Display(Name = "Número de colegiado")]
        public string MedicoColegiado { get; set; } = string.Empty;

        [Required(ErrorMessage = "El teléfono es obligatorio.")]
        [StringLength(18, ErrorMessage = "El teléfono no puede superar {1} caracteres.")]
        [Phone(ErrorMessage = "El teléfono no tiene un formato válido.")]
        [Display(Name = "Teléfono")]
        public string MedicoTelefono { get; set; } = string.Empty;

        [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
        [StringLength(120)]
        [Display(Name = "Correo")]
        public string? MedicoEmail { get; set; }
    }

    // ── Medicamentos e insumos ───────────────────────────────────────────────

    public class MedicamentoViewModel
    {
        /// <summary>Solo se usa al editar. En el alta va en cero.</summary>
        public int MedicamentoId { get; set; }

        [Required(ErrorMessage = "El nombre es obligatorio.")]
        [StringLength(200, ErrorMessage = "El nombre no puede superar {1} caracteres.")]
        [Display(Name = "Nombre")]
        public string MedicamentoNombre { get; set; } = string.Empty;

        [StringLength(80, ErrorMessage = "La presentación no puede superar {1} caracteres.")]
        [Display(Name = "Presentación")]
        public string? MedicamentoPresentacion { get; set; }

        [StringLength(80, ErrorMessage = "La concentración no puede superar {1} caracteres.")]
        [Display(Name = "Concentración")]
        public string? MedicamentoConcentracion { get; set; }

        [StringLength(80, ErrorMessage = "La unidad no puede superar {1} caracteres.")]
        [Display(Name = "Unidad")]
        public string? MedicamentoUnidad { get; set; }

        [Range(0, 999999.99, ErrorMessage = "El precio no puede ser negativo.")]
        [Display(Name = "Precio")]
        public decimal? MedicamentoPrecio { get; set; }

        // Solo informativos: la vista de edición los muestra, pero el POST los
        // ignora. El estado se cambia con su propia acción.
        [Display(Name = "Estado")]
        public bool MedicamentoEstado { get; set; }

        [Display(Name = "Fecha de registro")]
        public DateTime MedicamentoFechaRegistro { get; set; }
    }
}
