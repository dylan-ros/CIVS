using System.Security.Cryptography;
using System.Text;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.AspNetCore.Identity;

namespace CIVS.Services.Implementations
{
    /// <summary>
    /// Hashing de contraseñas con PBKDF2 (HMAC-SHA512, 100k iteraciones, salt de 128 bits),
    /// implementado por <see cref="PasswordHasher{TUser}"/> del framework.
    ///
    /// Migración: el sistema guardaba SHA-256 sin salt. Esos hashes se siguen aceptando
    /// al iniciar sesión, pero se regeneran al formato actual en ese mismo momento,
    /// de forma transparente para el usuario.
    /// </summary>
    public class PasswordService : IPasswordService
    {
        private readonly PasswordHasher<Usuario> _hasher = new();

        public string Hash(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("La contraseña no puede estar vacía.", nameof(password));

            return _hasher.HashPassword(null!, password);
        }

        public PasswordVerificationOutcome Verificar(Usuario usuario, string password)
        {
            var hashAlmacenado = usuario.UsuarioPasswordHash;

            if (string.IsNullOrWhiteSpace(hashAlmacenado) || string.IsNullOrEmpty(password))
                return PasswordVerificationOutcome.Fallido;

            if (EsHashLegado(hashAlmacenado))
            {
                return VerificarLegado(password, hashAlmacenado)
                    ? PasswordVerificationOutcome.CorrectoNecesitaRehash
                    : PasswordVerificationOutcome.Fallido;
            }

            var resultado = _hasher.VerifyHashedPassword(null!, hashAlmacenado, password);

            return resultado switch
            {
                PasswordVerificationResult.Success => PasswordVerificationOutcome.Correcto,
                PasswordVerificationResult.SuccessRehashNeeded => PasswordVerificationOutcome.CorrectoNecesitaRehash,
                _ => PasswordVerificationOutcome.Fallido
            };
        }

        /// <summary>
        /// Los hashes antiguos son SHA-256 en hexadecimal: exactamente 64 caracteres [0-9a-f].
        /// Los nuevos son Base64 y empiezan con 'A' (marcador de formato de PasswordHasher).
        /// </summary>
        private static bool EsHashLegado(string hash)
        {
            if (hash.Length != 64)
                return false;

            foreach (var c in hash)
            {
                var esHex = (c >= '0' && c <= '9')
                         || (c >= 'a' && c <= 'f')
                         || (c >= 'A' && c <= 'F');

                if (!esHex)
                    return false;
            }

            return true;
        }

        private static bool VerificarLegado(string password, string hashAlmacenado)
        {
            var calculado = SHA256.HashData(Encoding.UTF8.GetBytes(password));

            byte[] esperado;
            try
            {
                esperado = Convert.FromHexString(hashAlmacenado);
            }
            catch (FormatException)
            {
                return false;
            }

            // Comparación en tiempo constante para no filtrar información por timing.
            return CryptographicOperations.FixedTimeEquals(calculado, esperado);
        }
    }
}
