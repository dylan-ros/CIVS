using CIVS.Models;
using CIVS.Services.Implementations;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Tests;

/// <summary>
/// Cubre el armado de la factura de una consulta: honorarios, exámenes y
/// medicamentos. Es el cálculo que determina cuánto se le cobra al paciente.
/// </summary>
public class FacturacionServiceTests : BaseDePruebas
{
    private FacturacionService CrearServicio() => new(
        Contexto,
        new FolioDePrueba(),
        new RelojFijo(new DateTime(2026, 9, 22, 10, 30, 0)),
        SinLogs<FacturacionService>());

    [Fact]
    public async Task Consulta_SinExamenesNiRecetas_SoloCobraElHonorario()
    {
        var (consultaId, _) = await SembrarConsultaAsync(conExamen: false);

        var resultado = await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        Assert.Equal(ResultadoFacturaEstado.Creada, resultado.Estado);

        var factura = await Contexto.Facturas
            .Include(f => f.Detalles)
            .FirstAsync();

        Assert.Equal(FacturacionService.PrecioConsultaMedica, factura.FacturaTotal);
        Assert.Single(factura.Detalles);
    }

    [Fact]
    public async Task Consulta_ConExamen_SumaElPrecioDelExamen()
    {
        var (consultaId, _) = await SembrarConsultaAsync(precioExamen: 85m);

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.Include(f => f.Detalles).FirstAsync();

        Assert.Equal(150m + 85m, factura.FacturaTotal);
        Assert.Equal(2, factura.Detalles.Count);
    }

    [Fact]
    public async Task Consulta_ConExamenYMedicamentos_SumaTodo()
    {
        var (consultaId, _) = await SembrarConsultaAsync(precioExamen: 85m);

        var acetaminofen = await SembrarMedicamentoAsync("Acetaminofén", 15m);
        var ibuprofeno = await SembrarMedicamentoAsync("Ibuprofeno", 30m);

        Contexto.Recetas.Add(new Receta
        {
            ConsultaId = consultaId,
            RecetaEstado = true,
            RecetaDetalles =
            {
                new RecetaDetalle { MedicamentoId = acetaminofen.MedicamentoId, Dosis = "500 mg" },
                new RecetaDetalle { MedicamentoId = ibuprofeno.MedicamentoId, Dosis = "400 mg" }
            }
        });
        await Contexto.SaveChangesAsync();

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.Include(f => f.Detalles).FirstAsync();

        // 150 (consulta) + 85 (examen) + 15 + 30 = 280
        Assert.Equal(280m, factura.FacturaTotal);
        Assert.Equal(4, factura.Detalles.Count);
    }

    [Fact]
    public async Task Consulta_ConExamenSinPrecio_LoCobraEnCero()
    {
        var (consultaId, _) = await SembrarConsultaAsync(conExamen: false);

        var examen = new Examen { ExamenNombre = "Sin tarifa", ExamenPrecio = null, ExamenEstado = true };
        Contexto.OrdenExamenes.Add(new OrdenExamen
        {
            ConsultaId = consultaId,
            Examen = examen,
            OrdenEstado = EstadoOrdenExamen.Solicitado
        });
        await Contexto.SaveChangesAsync();

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.Include(f => f.Detalles).FirstAsync();

        Assert.Equal(150m, factura.FacturaTotal);
        Assert.Contains(factura.Detalles, d => d.DetalleTotalLinea == 0m);
    }

    [Fact]
    public async Task GenerarDosVeces_NoDuplicaLaFactura()
    {
        var (consultaId, _) = await SembrarConsultaAsync();
        var servicio = CrearServicio();

        await servicio.GenerarFacturaDeConsultaAsync(consultaId);
        var segunda = await servicio.GenerarFacturaDeConsultaAsync(consultaId);

        Assert.Equal(ResultadoFacturaEstado.YaExistePendiente, segunda.Estado);
        Assert.Equal(1, await Contexto.Facturas.CountAsync());
    }

    [Fact]
    public async Task Generar_SobreFacturaYaPagada_LoInforma()
    {
        var (consultaId, _) = await SembrarConsultaAsync();
        var servicio = CrearServicio();

        await servicio.GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.FirstAsync();
        factura.FacturaEstado = EstadoFactura.Pagada;
        await Contexto.SaveChangesAsync();

        var resultado = await servicio.GenerarFacturaDeConsultaAsync(consultaId);

        Assert.Equal(ResultadoFacturaEstado.YaExistePagada, resultado.Estado);
    }

    [Fact]
    public async Task Generar_ConConsultaInexistente_NoLanza()
    {
        var resultado = await CrearServicio().GenerarFacturaDeConsultaAsync(99999);

        Assert.Equal(ResultadoFacturaEstado.ConsultaNoEncontrada, resultado.Estado);
        Assert.Equal(0, await Contexto.Facturas.CountAsync());
    }

    [Fact]
    public async Task FacturaNueva_QuedaEmitidaYConNumero()
    {
        var (consultaId, citaId) = await SembrarConsultaAsync();

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.FirstAsync();

        Assert.Equal(EstadoFactura.Emitida, factura.FacturaEstado);
        Assert.Equal("F-2026-00001", factura.FacturaNumero);
        Assert.Equal(citaId, factura.CitaId);
        Assert.Equal(new DateTime(2026, 9, 22, 10, 30, 0), factura.FacturaFecha);
    }

    [Fact]
    public async Task Subtotal_YTotal_Coinciden_SinDescuentoNiImpuesto()
    {
        var (consultaId, _) = await SembrarConsultaAsync(precioExamen: 40m);

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var factura = await Contexto.Facturas.FirstAsync();

        Assert.Equal(factura.FacturaSubtotal, factura.FacturaTotal);
        Assert.Equal(0m, factura.FacturaDescuento);
        Assert.Equal(0m, factura.FacturaImpuesto);
    }

    // ── Recetas emitidas después de facturar (flujo de Laboratorio) ──────────

    [Fact]
    public async Task AgregarReceta_ConFacturaPendiente_SumaALaExistente()
    {
        var (consultaId, _) = await SembrarConsultaAsync(conExamen: false);
        var servicio = CrearServicio();

        await servicio.GenerarFacturaDeConsultaAsync(consultaId);

        var medicamento = await SembrarMedicamentoAsync("Amoxicilina", 75m);

        var receta = new Receta
        {
            ConsultaId = consultaId,
            RecetaEstado = true,
            RecetaDetalles = { new RecetaDetalle { MedicamentoId = medicamento.MedicamentoId } }
        };
        Contexto.Recetas.Add(receta);
        await Contexto.SaveChangesAsync();

        await servicio.AgregarRecetaAFacturaPendienteAsync(receta.RecetaId);

        Assert.Equal(1, await Contexto.Facturas.CountAsync());

        var factura = await Contexto.Facturas.Include(f => f.Detalles).FirstAsync();

        Assert.Equal(150m + 75m, factura.FacturaTotal);
    }

    [Fact]
    public async Task AgregarReceta_SinFacturaPrevia_CreaUnaPendiente()
    {
        var (consultaId, _) = await SembrarConsultaAsync(conExamen: false);
        var medicamento = await SembrarMedicamentoAsync("Amoxicilina", 75m);

        var receta = new Receta
        {
            ConsultaId = consultaId,
            RecetaEstado = true,
            RecetaDetalles = { new RecetaDetalle { MedicamentoId = medicamento.MedicamentoId } }
        };
        Contexto.Recetas.Add(receta);
        await Contexto.SaveChangesAsync();

        await CrearServicio().AgregarRecetaAFacturaPendienteAsync(receta.RecetaId);

        var factura = await Contexto.Facturas.Include(f => f.Detalles).FirstAsync();

        Assert.Equal(EstadoFactura.Emitida, factura.FacturaEstado);
        Assert.Equal(75m, factura.FacturaTotal);
        Assert.Single(factura.Detalles);
    }

    [Fact]
    public async Task AgregarReceta_Inexistente_NoHaceNada()
    {
        await CrearServicio().AgregarRecetaAFacturaPendienteAsync(99999);

        Assert.Equal(0, await Contexto.Facturas.CountAsync());
    }

    [Fact]
    public async Task DescripcionDeMedicamento_NoRepiteLaConcentracionCuandoEsIgualALaDosis()
    {
        var (consultaId, _) = await SembrarConsultaAsync(conExamen: false);

        var medicamento = await SembrarMedicamentoAsync(
            "Acetaminofén", 15m, presentacion: "Tabletas", concentracion: "500 mg");

        Contexto.Recetas.Add(new Receta
        {
            ConsultaId = consultaId,
            RecetaEstado = true,
            RecetaDetalles = { new RecetaDetalle { MedicamentoId = medicamento.MedicamentoId, Dosis = "500 mg" } }
        });
        await Contexto.SaveChangesAsync();

        await CrearServicio().GenerarFacturaDeConsultaAsync(consultaId);

        var linea = await Contexto.FacturaDetalle
            .FirstAsync(d => d.MedicamentoId == medicamento.MedicamentoId);

        Assert.Equal("Acetaminofén — Tabletas 500 mg", linea.DetalleDescripcion);
    }
}
