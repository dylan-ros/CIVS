using CIVS.Models;
using CIVS.Services.Implementations;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Tests;

/// <summary>
/// Cubre el registro de cobros. La prueba central es que cobrar una factura
/// SIEMPRE cree la fila en Pagos: el corte de caja calcula el total del día
/// sumando esa tabla, así que un cobro sin Pago es dinero invisible.
/// </summary>
public class CobroServiceTests : BaseDePruebas
{
    /// <summary>Fecha fija de cobro, para poder afirmar sobre ella.</summary>
    private static readonly DateTime FechaDeCobro = new(2026, 9, 22, 14, 30, 0);

    private CobroService CrearServicio() =>
        new(Contexto,
            new RelojFijo(FechaDeCobro),
            new AuditoriaDePrueba(Contexto, FechaDeCobro),
            SinLogs<CobroService>());

    private async Task<Factura> SembrarFacturaAsync(
        decimal total = 250m,
        EstadoFactura estado = EstadoFactura.Emitida)
    {
        var (_, citaId) = await SembrarConsultaAsync(conExamen: false);

        var paciente = await Contexto.Pacientes.FirstAsync();

        var factura = new Factura
        {
            FacturaNumero = "F-2026-00001",
            PacienteId = paciente.PacienteId,
            CitaId = citaId,
            FacturaFecha = new DateTime(2026, 9, 20),
            FacturaSubtotal = total,
            FacturaTotal = total,
            FacturaEstado = estado
        };

        Contexto.Facturas.Add(factura);
        await Contexto.SaveChangesAsync();

        return factura;
    }

    [Fact]
    public async Task Cobrar_CreaLaFilaEnPagos()
    {
        // Este es exactamente el bug que tenía Consulta/RegistrarPago: marcaba la
        // factura como pagada pero nunca insertaba en Pagos.
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync(total: 250m);

        var resultado = await CrearServicio().RegistrarCobroAsync(
            factura.FacturaId, metodo.MetodoPagoId, "Boleta 123");

        Assert.Equal(ResultadoCobroEstado.Registrado, resultado.Estado);

        var pago = await Contexto.Pagos.SingleAsync();

        Assert.Equal(250m, pago.PagoMonto);
        Assert.Equal(metodo.MetodoPagoId, pago.MetodoPagoId);
        Assert.Equal("Boleta 123", pago.PagoReferencia);
        Assert.True(pago.PagoEstado);
    }

    [Fact]
    public async Task Cobrar_DejaLaFacturaComoPagada()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        var actualizada = await Contexto.Facturas.FirstAsync();

        Assert.Equal(EstadoFactura.Pagada, actualizada.FacturaEstado);
    }

    [Fact]
    public async Task Cobrar_DosVeces_NoDuplicaElPago()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();
        var servicio = CrearServicio();

        await servicio.RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);
        var segunda = await servicio.RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(ResultadoCobroEstado.YaEstabaPagada, segunda.Estado);
        Assert.Equal(1, await Contexto.Pagos.CountAsync());
    }

    [Fact]
    public async Task Cobrar_FacturaPagadaSinPago_ReparaElDatoDañado()
    {
        // Simula una factura cobrada por la ruta que tenía el bug: quedó marcada
        // como Pagada pero sin fila en Pagos, así que no aparecía en el corte.
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync(total: 300m, estado: EstadoFactura.Pagada);

        var resultado = await CrearServicio().RegistrarCobroAsync(
            factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(ResultadoCobroEstado.PagoFaltanteReparado, resultado.Estado);

        var pago = await Contexto.Pagos.SingleAsync();
        Assert.Equal(300m, pago.PagoMonto);
    }

    [Fact]
    public async Task Cobrar_FacturaAnulada_SeRechaza()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync(estado: EstadoFactura.Anulada);

        var resultado = await CrearServicio().RegistrarCobroAsync(
            factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(ResultadoCobroEstado.FacturaAnulada, resultado.Estado);
        Assert.True(resultado.EsError);
        Assert.Equal(0, await Contexto.Pagos.CountAsync());
    }

    [Fact]
    public async Task Cobrar_FacturaInexistente_NoLanza()
    {
        await SembrarMetodoPagoAsync();

        var resultado = await CrearServicio().RegistrarCobroAsync(99999);

        Assert.Equal(ResultadoCobroEstado.FacturaNoEncontrada, resultado.Estado);
        Assert.True(resultado.EsError);
    }

    [Fact]
    public async Task Cobrar_SinMetodosDePagoActivos_SeRechaza()
    {
        await SembrarMetodoPagoAsync(activo: false);
        var factura = await SembrarFacturaAsync();

        var resultado = await CrearServicio().RegistrarCobroAsync(factura.FacturaId);

        Assert.Equal(ResultadoCobroEstado.SinMetodoDePago, resultado.Estado);
        Assert.Equal(EstadoFactura.Emitida, (await Contexto.Facturas.FirstAsync()).FacturaEstado);
    }

    [Fact]
    public async Task Cobrar_ConMetodoInactivo_CaeAlPrimeroActivo()
    {
        var inactivo = await SembrarMetodoPagoAsync("Cheque", activo: false);
        var activo = await SembrarMetodoPagoAsync("Efectivo");
        var factura = await SembrarFacturaAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, inactivo.MetodoPagoId);

        var pago = await Contexto.Pagos.SingleAsync();

        Assert.Equal(activo.MetodoPagoId, pago.MetodoPagoId);
    }

    [Fact]
    public async Task Cobrar_ActualizaLaFechaDeLaFacturaAlDiaDelCobro()
    {
        // El corte de caja muestra la factura en el día en que entró el dinero.
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();
        var fechaOriginal = factura.FacturaFecha;

        var resultado = await CrearServicio().RegistrarCobroAsync(
            factura.FacturaId, metodo.MetodoPagoId);

        var actualizada = await Contexto.Facturas.FirstAsync();

        Assert.NotEqual(fechaOriginal, actualizada.FacturaFecha);
        Assert.Equal(resultado.FechaPago.Date, actualizada.FacturaFecha.Date);
    }

    [Fact]
    public async Task Cobrar_MarcaLaCitaComoAtendida()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();

        var cita = await Contexto.Citas.FirstAsync();
        cita.EstadoCita = EstadoCita.programada;
        await Contexto.SaveChangesAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(EstadoCita.atendida, (await Contexto.Citas.FirstAsync()).EstadoCita);
    }

    [Fact]
    public async Task Cobrar_NoReactivaUnaCitaCancelada()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();

        var cita = await Contexto.Citas.FirstAsync();
        cita.EstadoCita = EstadoCita.cancelada;
        await Contexto.SaveChangesAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(EstadoCita.cancelada, (await Contexto.Citas.FirstAsync()).EstadoCita);
    }

    [Fact]
    public async Task LaFechaDelPago_SaleDelRelojDeLaClinica_NoDelServidor()
    {
        // Si esto usara DateTime.Now o UtcNow, el cobro caería en el día
        // equivocado cuando el servidor no está en hora de Guatemala.
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(FechaDeCobro, (await Contexto.Pagos.SingleAsync()).PagoFecha);
        Assert.Equal(FechaDeCobro, (await Contexto.Facturas.FirstAsync()).FacturaFecha);
    }

    [Fact]
    public async Task ElMontoDelPago_EsElTotalDeLaFactura_NoLoQueMandeElCliente()
    {
        var metodo = await SembrarMetodoPagoAsync();
        var factura = await SembrarFacturaAsync(total: 1234.56m);

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId, metodo.MetodoPagoId);

        Assert.Equal(1234.56m, (await Contexto.Pagos.SingleAsync()).PagoMonto);
    }

    /// <summary>
    /// Cobrar tiene que quedar en la bitácora. Para una clínica el movimiento
    /// de dinero es lo primero que se audita: sin esto nadie puede decir quién
    /// cobró qué.
    /// </summary>
    [Fact]
    public async Task Cobrar_dejaRegistroEnLaBitacora()
    {
        var factura = await SembrarFacturaAsync();
        await SembrarMetodoPagoAsync();

        await CrearServicio().RegistrarCobroAsync(factura.FacturaId);

        var registro = await Contexto.Auditorias
            .SingleOrDefaultAsync(a => a.AuditoriaAccion == AccionAuditoria.Cobro);

        Assert.NotNull(registro);
        Assert.Equal("Factura", registro!.AuditoriaEntidad);
        Assert.Equal(factura.FacturaId.ToString(), registro.AuditoriaEntidadId);
        Assert.Contains(factura.FacturaNumero!, registro.AuditoriaDescripcion);
        Assert.Equal(FechaDeCobro, registro.AuditoriaFecha);
    }

    /// <summary>
    /// Una factura ya cobrada no se vuelve a cobrar, así que tampoco debe
    /// ensuciar la bitácora con un segundo registro.
    /// </summary>
    [Fact]
    public async Task CobrarDosVeces_noDuplicaElRegistro()
    {
        var factura = await SembrarFacturaAsync();
        await SembrarMetodoPagoAsync();

        var servicio = CrearServicio();
        await servicio.RegistrarCobroAsync(factura.FacturaId);
        await servicio.RegistrarCobroAsync(factura.FacturaId);

        var cuantos = await Contexto.Auditorias
            .CountAsync(a => a.AuditoriaAccion == AccionAuditoria.Cobro);

        Assert.Equal(1, cuantos);
    }
}
