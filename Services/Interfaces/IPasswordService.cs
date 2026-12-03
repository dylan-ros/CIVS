using CIVS.Models;

namespace CIVS.Services.Interfaces
{
    /// <summary>
    /// Resultado de verificar una contraseña contra el hash almacenado.
    /// </summary>
    public enum PasswordVerificationOutcome
    {
        /// <summary>La contraseña no coincide.</summary>
        Fallido,

        /// <summary>La contraseña coincide y el hash está en el formato actual.</summary>
        Correcto,

        /// <summary>
        /// La contraseña coincide pero el hash usa un formato antiguo (SHA-256 sin salt).
        /// El llamador debe regenerar el hash y guardarlo.
        /// </summary>
        CorrectoNecesitaRehash
    }

    public interface IPasswordService
    {
        /// <summary>Genera un hash en el formato actual (PBKDF2 con salt aleatorio).</summary>
        string Hash(string password);

        /// <summary>
        /// Verifica la contraseña contra el hash almacenado. Acepta hashes antiguos
        /// (SHA-256 hexadecimal) para no invalidar las credenciales existentes.
        /// </summary>
        PasswordVerificationOutcome Verificar(Usuario usuario, string password);
    }
}
