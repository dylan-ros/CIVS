using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace CIVS.Models.ViewModels
{
    public class CrearUsuarioViewModel
    {
        [Required(ErrorMessage = "El nombre de usuario es obligatorio.")]
        [StringLength(50, MinimumLength = 3,
            ErrorMessage = "El usuario debe tener entre {2} y {1} caracteres.")]
        [RegularExpression(@"^[a-zA-Z0-9._-]+$",
            ErrorMessage = "El usuario solo admite letras, números, punto, guion y guion bajo.")]
        [Display(Name = "Nombre de usuario")]
        public string UsuarioUsername { get; set; } = string.Empty;

        [Required(ErrorMessage = "El correo es obligatorio.")]
        [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
        [StringLength(120)]
        [Display(Name = "Correo electrónico")]
        public string UsuarioEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "La contraseña es obligatoria.")]
        [StringLength(100, MinimumLength = 6,
            ErrorMessage = "La contraseña debe tener al menos {2} caracteres.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña")]
        public string UsuarioPassword { get; set; } = string.Empty;

        [StringLength(80)]
        [Display(Name = "Nombres")]
        public string? UsuarioNombres { get; set; }

        [StringLength(80)]
        [Display(Name = "Apellidos")]
        public string? UsuarioApellidos { get; set; }

        [Required(ErrorMessage = "Debe seleccionar un rol.")]
        [Range(1, int.MaxValue, ErrorMessage = "Debe seleccionar un rol.")]
        [Display(Name = "Rol")]
        public int RolId { get; set; }

        // ── Datos adicionales, solo cuando el rol es Médico ───────────────────
        // La obligatoriedad se valida en el controlador, porque depende de qué
        // rol es "Medico" en base de datos.

        [Display(Name = "Especialidad")]
        public int? EspecialidadId { get; set; }

        [StringLength(30)]
        [Display(Name = "Número de colegiado")]
        public string? MedicoColegiado { get; set; }

        [StringLength(30)]
        [Display(Name = "Teléfono")]
        public string? MedicoTelefono { get; set; }

        // ── Listas para los selects (no se envían en el POST) ────────────────
        public IEnumerable<SelectListItem> Roles { get; set; } = new List<SelectListItem>();
        public IEnumerable<SelectListItem> Especialidades { get; set; } = new List<SelectListItem>();
    }
}
