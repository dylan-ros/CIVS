using System.ComponentModel.DataAnnotations;
using CIVS.Models.ViewModels;
using CIVS.Services.Implementations;
using Microsoft.Extensions.Logging.Abstractions;

namespace CIVS.Tests;

/// <summary>
/// Cubre las reglas de validación de los ViewModels y el cálculo de totales por
/// línea, que es lo que decide cuánto se cobra en cada renglón de la factura.
/// </summary>
public class ValidacionViewModelsTests
{
    private static List<ValidationResult> Validar(object modelo)
    {
        var resultados = new List<ValidationResult>();

        Validator.TryValidateObject(
            modelo,
            new ValidationContext(modelo),
            resultados,
            validateAllProperties: true);

        // Validator.TryValidateObject no ejecuta IValidatableObject por sí solo.
        if (modelo is IValidatableObject validable)
            resultados.AddRange(validable.Validate(new ValidationContext(modelo)));

        return resultados;
    }

    private static bool TieneErrorEn(object modelo, string propiedad) =>
        Validar(modelo).Any(r => r.MemberNames.Contains(propiedad));

    // ── Líneas de factura ────────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 100, 0, 100)]
    [InlineData(2, 50, 0, 100)]
    [InlineData(3, 10, 5, 25)]
    [InlineData(1, 10, 50, 0)]   // el descuento nunca deja la línea en negativo
    [InlineData(0, 100, 0, 0)]
    public void TotalLinea_SeCalculaBien(int cantidad, decimal precio, decimal descuento, decimal esperado)
    {
        var linea = new LineaFacturaViewModel
        {
            Descripcion = "Servicio",
            Cantidad = cantidad,
            PrecioUnitario = precio,
            Descuento = descuento
        };

        Assert.Equal(esperado, linea.TotalLinea);
    }

    [Fact]
    public void LineaSinDescripcion_SeConsideraVacia()
    {
        Assert.True(new LineaFacturaViewModel { Descripcion = null }.EstaVacia);
        Assert.True(new LineaFacturaViewModel { Descripcion = "   " }.EstaVacia);
        Assert.False(new LineaFacturaViewModel { Descripcion = "Servicio" }.EstaVacia);
    }

    [Fact]
    public void Subtotal_IgnoraLasLineasVacias()
    {
        var modelo = new CrearFacturaViewModel
        {
            Lineas =
            {
                new LineaFacturaViewModel { Descripcion = "A", Cantidad = 2, PrecioUnitario = 50 },
                new LineaFacturaViewModel { Descripcion = null, Cantidad = 9, PrecioUnitario = 999 },
                new LineaFacturaViewModel { Descripcion = "B", Cantidad = 3, PrecioUnitario = 10, Descuento = 5 }
            }
        };

        // (2x50) + (3x10 - 5) = 125. La fila vacía no suma sus 8991.
        Assert.Equal(125m, modelo.Subtotal);
        Assert.Equal(2, modelo.LineasConDatos.Count());
    }

    [Fact]
    public void Factura_SinPaciente_EsInvalida()
    {
        Assert.True(TieneErrorEn(new CrearFacturaViewModel { MetodoPagoId = 1 }, "PacienteId"));
    }

    [Fact]
    public void Factura_SinMetodoDePago_EsInvalida()
    {
        Assert.True(TieneErrorEn(new CrearFacturaViewModel { PacienteId = 1 }, "MetodoPagoId"));
    }

    // ── Pacientes ────────────────────────────────────────────────────────────

    private static PacienteViewModel PacienteValido() => new()
    {
        PacienteDPI = "1234567890123",
        PacienteNombres = "Ana",
        PacienteApellido = "López",
        PacienteTelefono = "55551234",
        PacienteCorreo = "ana@test.com",
        PacienteDireccion = "Zona 1",
        PacienteNacimiento = new DateTime(1990, 1, 1)
    };

    [Fact]
    public void PacienteValido_NoTieneErrores()
    {
        Assert.Empty(Validar(PacienteValido()));
    }

    [Theory]
    [InlineData("12345678")]        // corto
    [InlineData("12345678901234")]  // largo
    [InlineData("12345678abcde")]   // con letras
    [InlineData("")]
    public void DPI_ConFormatoInvalido_EsRechazado(string dpi)
    {
        var paciente = PacienteValido();
        paciente.PacienteDPI = dpi;

        Assert.True(TieneErrorEn(paciente, "PacienteDPI"));
    }

    [Fact]
    public void FechaDeNacimientoFutura_EsRechazada()
    {
        var paciente = PacienteValido();
        paciente.PacienteNacimiento = DateTime.Today.AddYears(1);

        Assert.True(TieneErrorEn(paciente, "PacienteNacimiento"));
    }

    [Fact]
    public void FechaDeNacimientoDemasiadoAntigua_EsRechazada()
    {
        var paciente = PacienteValido();
        paciente.PacienteNacimiento = DateTime.Today.AddYears(-130);

        Assert.True(TieneErrorEn(paciente, "PacienteNacimiento"));
    }

    [Fact]
    public void FechaDeNacimientoDeHoy_EsValida()
    {
        // Un recién nacido registrado el mismo día.
        var paciente = PacienteValido();
        paciente.PacienteNacimiento = DateTime.Today;

        Assert.False(TieneErrorEn(paciente, "PacienteNacimiento"));
    }

    [Fact]
    public void CorreoInvalido_EsRechazado()
    {
        var paciente = PacienteValido();
        paciente.PacienteCorreo = "no-es-correo";

        Assert.True(TieneErrorEn(paciente, "PacienteCorreo"));
    }

    // ── Usuarios ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("ab")]          // muy corto
    [InlineData("con espacio")]
    [InlineData("con!simbolo")]
    public void NombreDeUsuarioInvalido_EsRechazado(string username)
    {
        var modelo = new CrearUsuarioViewModel
        {
            UsuarioUsername = username,
            UsuarioEmail = "a@b.com",
            UsuarioPassword = "Secreta123",
            RolId = 1
        };

        Assert.True(TieneErrorEn(modelo, "UsuarioUsername"));
    }

    [Fact]
    public void ContraseñaCorta_EsRechazada()
    {
        var modelo = new CrearUsuarioViewModel
        {
            UsuarioUsername = "valido",
            UsuarioEmail = "a@b.com",
            UsuarioPassword = "12345",
            RolId = 1
        };

        Assert.True(TieneErrorEn(modelo, "UsuarioPassword"));
    }

    [Fact]
    public void ResetPassword_ConfirmacionDistinta_EsRechazada()
    {
        var modelo = new ResetPasswordViewModel
        {
            Token = "abc",
            NewPassword = "Secreta123",
            ConfirmPassword = "Otra123456"
        };

        Assert.True(TieneErrorEn(modelo, "ConfirmPassword"));
    }

    // ── Recetas ──────────────────────────────────────────────────────────────

    [Fact]
    public void LineaDeRecetaSinMedicamento_SeConsideraVacia()
    {
        Assert.True(new LineaRecetaViewModel { MedicamentoId = 0 }.EstaVacia);
        Assert.False(new LineaRecetaViewModel { MedicamentoId = 5 }.EstaVacia);
    }

    [Fact]
    public void Receta_DescartaLineasVacias_SinCorrerLaPosologia()
    {
        // Éste era el bug: una fila vacía en el medio desplazaba las dosis.
        var modelo = new GenerarRecetaViewModel
        {
            ConsultaId = 1,
            Medicamentos =
            {
                new LineaRecetaViewModel { MedicamentoId = 1, Dosis = "500 mg" },
                new LineaRecetaViewModel { MedicamentoId = 0, Dosis = null },
                new LineaRecetaViewModel { MedicamentoId = 3, Dosis = "875 mg" }
            }
        };

        var lineas = modelo.MedicamentosConDatos.ToList();

        Assert.Equal(2, lineas.Count);
        Assert.Equal("500 mg", lineas[0].Dosis);
        Assert.Equal("875 mg", lineas[1].Dosis);
    }

    // ── Reloj ────────────────────────────────────────────────────────────────

    [Fact]
    public void Reloj_ConvierteUtcAHoraDeGuatemala()
    {
        var reloj = new RelojClinica(NullLogger<RelojClinica>.Instance);

        var utc = new DateTime(2026, 9, 22, 18, 0, 0, DateTimeKind.Utc);

        // Guatemala es UTC-6 todo el año (no aplica horario de verano).
        Assert.Equal(new DateTime(2026, 9, 22, 12, 0, 0), reloj.AHoraLocal(utc));
    }

    [Fact]
    public void Reloj_Hoy_NoTieneHora()
    {
        var reloj = new RelojClinica(NullLogger<RelojClinica>.Instance);

        Assert.Equal(TimeSpan.Zero, reloj.Hoy.TimeOfDay);
    }
}
