using System.ComponentModel.DataAnnotations;

namespace CIVS.Models.ViewModels
{
    public class LoginViewModel
    {
        [Required(ErrorMessage = "Ingresá tu usuario o correo.")]
        [StringLength(120, ErrorMessage = "El usuario o correo es demasiado largo.")]
        [Display(Name = "Usuario o correo")]
        public string UsernameOrEmail { get; set; } = string.Empty;

        [Required(ErrorMessage = "Ingresá tu contraseña.")]
        [DataType(DataType.Password)]
        [Display(Name = "Contraseña")]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Mantener sesión (7 días)")]
        public bool RememberMe { get; set; }

        public string? ReturnUrl { get; set; }
    }

    public class OlvidePasswordViewModel
    {
        [Required(ErrorMessage = "Por favor ingresá tu correo electrónico.")]
        [EmailAddress(ErrorMessage = "El correo no tiene un formato válido.")]
        [StringLength(120)]
        [Display(Name = "Correo electrónico")]
        public string Email { get; set; } = string.Empty;

        /// <summary>Mensaje de confirmación. Es informativo, no un error de validación.</summary>
        public string? Mensaje { get; set; }

        /// <summary>
        /// Enlace de recuperación. Provisional: mientras no haya envío de correo,
        /// se muestra en pantalla para poder probar el flujo.
        /// </summary>
        public string? EnlaceRecuperacion { get; set; }
    }

    public class ResetPasswordViewModel
    {
        [Required]
        public string Token { get; set; } = string.Empty;

        /// <summary>Solo para mostrar de quién es la cuenta. No se envía de vuelta.</summary>
        public string? Email { get; set; }

        [Required(ErrorMessage = "Ingresá la nueva contraseña.")]
        [StringLength(100, MinimumLength = 6,
            ErrorMessage = "La contraseña debe tener al menos {2} caracteres.")]
        [DataType(DataType.Password)]
        [Display(Name = "Nueva contraseña")]
        public string NewPassword { get; set; } = string.Empty;

        [Required(ErrorMessage = "Confirmá la nueva contraseña.")]
        [Compare(nameof(NewPassword), ErrorMessage = "Las contraseñas no coinciden.")]
        [DataType(DataType.Password)]
        [Display(Name = "Confirmar contraseña")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class ResetPasswordAdminViewModel
    {
        [Required]
        public int UsuarioId { get; set; }

        [Required(ErrorMessage = "Ingresá la nueva contraseña.")]
        [StringLength(100, MinimumLength = 6,
            ErrorMessage = "La contraseña debe tener al menos {2} caracteres.")]
        [DataType(DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;
    }
}
