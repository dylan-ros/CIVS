using System.Security.Cryptography;
using System.Text;
using CIVS.Models;
using CIVS.Services.Implementations;
using CIVS.Services.Interfaces;

namespace CIVS.Tests;

/// <summary>
/// Cubre el hashing de contraseñas y, sobre todo, la migración desde el formato
/// antiguo (SHA-256 sin salt). Si esto se rompe, nadie puede iniciar sesión.
/// </summary>
public class PasswordServiceTests
{
    private readonly PasswordService _servicio = new();

    private static string HashLegado(string password)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(password))).ToLower();
    }

    private static Usuario UsuarioCon(string hash) =>
        new() { UsuarioUsername = "prueba", UsuarioPasswordHash = hash };

    [Fact]
    public void Hash_NoDevuelveLaContraseñaEnClaro()
    {
        var hash = _servicio.Hash("Secreta123!");

        Assert.DoesNotContain("Secreta123!", hash);
        Assert.NotEmpty(hash);
    }

    [Fact]
    public void Hash_DosVecesLaMismaClave_DaHashesDistintos()
    {
        // Cada hash lleva su propio salt: dos usuarios con la misma contraseña
        // no pueden tener el mismo hash.
        var primero = _servicio.Hash("Secreta123!");
        var segundo = _servicio.Hash("Secreta123!");

        Assert.NotEqual(primero, segundo);
    }

    [Fact]
    public void Verificar_ConLaClaveCorrecta_DaCorrecto()
    {
        var usuario = UsuarioCon(_servicio.Hash("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.Correcto,
            _servicio.Verificar(usuario, "Secreta123!"));
    }

    [Fact]
    public void Verificar_ConLaClaveIncorrecta_Falla()
    {
        var usuario = UsuarioCon(_servicio.Hash("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(usuario, "Secreta123"));
    }

    [Fact]
    public void Verificar_DistingueMayusculas()
    {
        var usuario = UsuarioCon(_servicio.Hash("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(usuario, "secreta123!"));
    }

    [Fact]
    public void Verificar_ConHashAntiguoValido_PideRehash()
    {
        // Este es el caso de los usuarios que ya existían antes de la migración.
        var usuario = UsuarioCon(HashLegado("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.CorrectoNecesitaRehash,
            _servicio.Verificar(usuario, "Secreta123!"));
    }

    [Fact]
    public void Verificar_ConHashAntiguoYClaveIncorrecta_Falla()
    {
        var usuario = UsuarioCon(HashLegado("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(usuario, "otraClave"));
    }

    [Fact]
    public void Verificar_HashAntiguoEnMayusculas_TambienFunciona()
    {
        // Por si algún registro quedó guardado en hexadecimal mayúsculo.
        var usuario = UsuarioCon(HashLegado("Secreta123!").ToUpper());

        Assert.Equal(
            PasswordVerificationOutcome.CorrectoNecesitaRehash,
            _servicio.Verificar(usuario, "Secreta123!"));
    }

    [Fact]
    public void Verificar_TrasRehashearUnHashAntiguo_YaNoPideRehash()
    {
        // Simula el ciclo completo: el usuario entra con su hash viejo, el sistema
        // lo actualiza, y en el siguiente ingreso ya está en el formato actual.
        var usuario = UsuarioCon(HashLegado("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.CorrectoNecesitaRehash,
            _servicio.Verificar(usuario, "Secreta123!"));

        usuario.UsuarioPasswordHash = _servicio.Hash("Secreta123!");

        Assert.Equal(
            PasswordVerificationOutcome.Correcto,
            _servicio.Verificar(usuario, "Secreta123!"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Verificar_SinHashGuardado_Falla(string hash)
    {
        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(UsuarioCon(hash), "loQueSea"));
    }

    [Fact]
    public void Verificar_ConContraseñaVacia_Falla()
    {
        var usuario = UsuarioCon(_servicio.Hash("Secreta123!"));

        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(usuario, ""));
    }

    [Fact]
    public void Verificar_ConHashCorrupto_FallaSinReventar()
    {
        // 64 caracteres pero no hexadecimales: parece un hash antiguo y no lo es.
        var usuario = UsuarioCon(new string('z', 64));

        Assert.Equal(
            PasswordVerificationOutcome.Fallido,
            _servicio.Verificar(usuario, "Secreta123!"));
    }

    [Fact]
    public void Hash_ConContraseñaVacia_Lanza()
    {
        Assert.Throws<ArgumentException>(() => _servicio.Hash(""));
    }
}
