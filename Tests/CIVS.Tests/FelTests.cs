using System.Xml.Linq;
using CIVS.Models;
using CIVS.Services.Fel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CIVS.Tests;

/// <summary>
/// Cubre la facturación electrónica (régimen FEL de la SAT).
///
/// Lo que se protege acá es que el XML cumpla el esquema GT_Documento-0.2.1:
/// el orden de los elementos, el desglose del IVA incluido y el receptor a
/// consumidor final. Un DTE mal armado no es un error cosmético, es una venta
/// que la clínica no puede facturar.
/// </summary>
public class FelTests : BaseDePruebas
{
    private static readonly XNamespace Dte = "http://www.sat.gob.gt/dte/fel/0.2.0";
    private static readonly XNamespace Anul = "http://www.sat.gob.gt/dte/fel/0.1.0";

    private static readonly DateTime FechaFactura = new(2026, 9, 22, 14, 30, 0);

    // ── Andamiaje ────────────────────────────────────────────────────────────

    private static OpcionesFel OpcionesDePrueba(string afiliacion = "GEN") => new()
    {
        Habilitado = true,
        Modo = ModoFel.Simulado,
        Emisor = new DatosEmisorFel
        {
            Nit = "1234567-8",
            Nombre = "Clinica Integral Vida Sana, S.A.",
            NombreComercial = "CIVS",
            CodigoEstablecimiento = 1,
            AfiliacionIva = afiliacion,
            Direccion = "6a Avenida 1-23",
            CodigoPostal = 1010,
            Municipio = "Guatemala",
            Departamento = "Guatemala",
            Pais = "GT"
        }
    };

    private GeneradorXmlDte CrearGenerador(string afiliacion = "GEN") =>
        new(Options.Create(OpcionesDePrueba(afiliacion)), new RelojFijo(FechaFactura));

    /// <summary>Certificador de prueba: responde lo que la prueba le indique.</summary>
    private sealed class CertificadorDePrueba : ICertificadorDte
    {
        private readonly ResultadoCertificacion _certificacion;
        private readonly ResultadoAnulacion _anulacion;

        public CertificadorDePrueba(
            ResultadoCertificacion? certificacion = null,
            ResultadoAnulacion? anulacion = null)
        {
            _certificacion = certificacion ?? new ResultadoCertificacion(
                Exito: true,
                Uuid: "A1B2C3D4-1111-2222-3333-444455556666",
                Serie: "A1B2C3D4",
                Numero: "77",
                FechaCertificacion: FechaFactura,
                NitCertificador: "12521337",
                NombreCertificador: "Certificador de prueba");

            _anulacion = anulacion ?? new ResultadoAnulacion(
                Exito: true,
                Uuid: "FFFFFFFF-1111-2222-3333-444455556666",
                FechaAnulacion: FechaFactura);
        }

        public string Nombre => "Certificador de prueba";

        public bool EsSimulado => false;

        public string? UltimoXmlEnviado { get; private set; }

        public int Llamadas { get; private set; }

        public Task<ResultadoCertificacion> CertificarAsync(
            string xmlDte, string referencia, CancellationToken cancellationToken = default)
        {
            Llamadas++;
            UltimoXmlEnviado = xmlDte;

            return Task.FromResult(_certificacion);
        }

        public Task<ResultadoAnulacion> AnularAsync(
            string xmlAnulacion, string referencia, CancellationToken cancellationToken = default)
        {
            UltimoXmlEnviado = xmlAnulacion;

            return Task.FromResult(_anulacion);
        }
    }

    private FelService CrearServicio(
        ICertificadorDte certificador,
        OpcionesFel? opciones = null) =>
        new(Contexto,
            CrearGenerador(),
            certificador,
            new RelojFijo(FechaFactura),
            Options.Create(opciones ?? OpcionesDePrueba()),
            SinLogs<FelService>());

    /// <summary>
    /// Factura de Q 280.00: consulta de Q 150.00 y un medicamento de Q 130.00.
    /// Los precios son con IVA incluido, como los cobra la clínica.
    /// </summary>
    private async Task<Factura> SembrarFacturaAsync(
        string? nit = null,
        EstadoFactura estado = EstadoFactura.Pagada)
    {
        var (_, citaId) = await SembrarConsultaAsync(conExamen: false);
        var medicamento = await SembrarMedicamentoAsync("Amoxicilina", 130m, "Cápsulas", "500 mg");

        var paciente = await Contexto.Pacientes.FirstAsync();
        paciente.PacienteNIT = nit;

        var factura = new Factura
        {
            FacturaNumero = "F-2026-00001",
            PacienteId = paciente.PacienteId,
            CitaId = citaId,
            FacturaFecha = FechaFactura,
            FacturaSubtotal = 280m,
            FacturaTotal = 280m,
            FacturaEstado = estado,
            FacturaFechaRegistro = FechaFactura
        };

        factura.Detalles.Add(new FacturaDetalle
        {
            DetalleDescripcion = "Consulta médica",
            DetalleCantidad = 1,
            DetallePrecioUnitario = 150m,
            DetalleTotalLinea = 150m
        });

        factura.Detalles.Add(new FacturaDetalle
        {
            MedicamentoId = medicamento.MedicamentoId,
            DetalleDescripcion = "Amoxicilina — Cápsulas 500 mg",
            DetalleCantidad = 1,
            DetallePrecioUnitario = 130m,
            DetalleTotalLinea = 130m
        });

        Contexto.Facturas.Add(factura);
        await Contexto.SaveChangesAsync();

        return factura;
    }

    private async Task<Factura> CargarParaCertificarAsync(int facturaId) =>
        await Contexto.Facturas
            .Include(f => f.Paciente)
            .Include(f => f.Detalles)
            .FirstAsync(f => f.FacturaId == facturaId);

    // ── Estructura del XML ───────────────────────────────────────────────────

    [Fact]
    public async Task Dte_UsaLaEstructuraYElNamespaceDelEsquemaDeLaSat()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var raiz = xml.Root!;

        Assert.Equal(Dte + "GTDocumento", raiz.Name);
        Assert.Equal("0.1", raiz.Attribute("Version")!.Value);

        var sat = raiz.Element(Dte + "SAT")!;
        Assert.Equal("dte", sat.Attribute("ClaseDocumento")!.Value);

        var nodoDte = sat.Element(Dte + "DTE")!;
        Assert.Equal("DatosCertificados", nodoDte.Attribute("ID")!.Value);

        var emision = nodoDte.Element(Dte + "DatosEmision")!;
        Assert.Equal("DatosEmision", emision.Attribute("ID")!.Value);

        // El XSD declara los hijos en xs:sequence: el orden es parte del contrato.
        Assert.Equal(
            new[] { "DatosGenerales", "Emisor", "Receptor", "Frases", "Items", "Totales" },
            emision.Elements().Select(e => e.Name.LocalName).ToArray());
    }

    [Fact]
    public async Task Dte_LlevaLosDatosGeneralesQueExigeLaSat()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var generales = xml.Descendants(Dte + "DatosGenerales").Single();

        Assert.Equal("FACT", generales.Attribute("Tipo")!.Value);
        Assert.Equal("GTQ", generales.Attribute("CodigoMoneda")!.Value);

        // Sin el desfase -06:00 el certificador lee la hora como UTC.
        Assert.Equal("2026-09-22T14:30:00-06:00", generales.Attribute("FechaHoraEmision")!.Value);
    }

    [Fact]
    public async Task Dte_MandaElNitDelEmisorSinGuiones()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var emisor = xml.Descendants(Dte + "Emisor").Single();

        // En la configuración está como "1234567-8".
        Assert.Equal("12345678", emisor.Attribute("NITEmisor")!.Value);
        Assert.Equal("GEN", emisor.Attribute("AfiliacionIVA")!.Value);
        Assert.Equal("1", emisor.Attribute("CodigoEstablecimiento")!.Value);

        Assert.Equal(
            new[] { "Direccion", "CodigoPostal", "Municipio", "Departamento", "Pais" },
            emisor.Element(Dte + "DireccionEmisor")!
                .Elements().Select(e => e.Name.LocalName).ToArray());
    }

    [Fact]
    public async Task Dte_SinNitDelPaciente_FacturaAConsumidorFinal()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync(nit: null)).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var receptor = xml.Descendants(Dte + "Receptor").Single();

        Assert.Equal("CF", receptor.Attribute("IDReceptor")!.Value);
        Assert.Equal("Ana López", receptor.Attribute("NombreReceptor")!.Value);
    }

    [Fact]
    public async Task Dte_ConNitDelPaciente_LoLimpiaAntesDeEnviarlo()
    {
        var factura = await CargarParaCertificarAsync(
            (await SembrarFacturaAsync(nit: "9876543-K")).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var receptor = xml.Descendants(Dte + "Receptor").Single();

        Assert.Equal("9876543K", receptor.Attribute("IDReceptor")!.Value);
    }

    [Fact]
    public async Task Dte_DesglosaElIvaIncluidoEnElPrecio()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var items = xml.Descendants(Dte + "Item").ToList();

        Assert.Equal(2, items.Count);

        // Q 150.00 con IVA incluido: base 133.93 e IVA 16.07.
        var consulta = items[0];
        Assert.Equal("150.00", consulta.Element(Dte + "Total")!.Value);

        var impuesto = consulta.Element(Dte + "Impuestos")!.Element(Dte + "Impuesto")!;
        Assert.Equal("IVA", impuesto.Element(Dte + "NombreCorto")!.Value);
        Assert.Equal("1", impuesto.Element(Dte + "CodigoUnidadGravable")!.Value);
        Assert.Equal("133.93", impuesto.Element(Dte + "MontoGravable")!.Value);
        Assert.Equal("16.07", impuesto.Element(Dte + "MontoImpuesto")!.Value);

        // La base más el IVA tienen que dar el total exacto: la SAT valida esa
        // igualdad y un centavo de diferencia rechaza el documento.
        Assert.Equal(
            decimal.Parse(consulta.Element(Dte + "Total")!.Value),
            decimal.Parse(impuesto.Element(Dte + "MontoGravable")!.Value)
            + decimal.Parse(impuesto.Element(Dte + "MontoImpuesto")!.Value));
    }

    [Fact]
    public async Task Dte_ElGranTotalEsLaSumaDeLasLineasYElIvaLaDeSusImpuestos()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));

        var sumaLineas = xml.Descendants(Dte + "Item")
            .Sum(i => decimal.Parse(i.Element(Dte + "Total")!.Value));

        var sumaIva = xml.Descendants(Dte + "Impuesto")
            .Sum(i => decimal.Parse(i.Element(Dte + "MontoImpuesto")!.Value));

        Assert.Equal(280m, sumaLineas);
        Assert.Equal(sumaLineas, decimal.Parse(xml.Descendants(Dte + "GranTotal").Single().Value));

        var totalImpuesto = xml.Descendants(Dte + "TotalImpuesto").Single();
        Assert.Equal("IVA", totalImpuesto.Attribute("NombreCorto")!.Value);
        Assert.Equal(sumaIva, decimal.Parse(totalImpuesto.Attribute("TotalMontoImpuesto")!.Value));
    }

    [Fact]
    public async Task Dte_DistingueBienesDeServicios()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));
        var items = xml.Descendants(Dte + "Item").ToList();

        // La consulta es un servicio; el medicamento, un bien.
        Assert.Equal("S", items[0].Attribute("BienOServicio")!.Value);
        Assert.Equal("B", items[1].Attribute("BienOServicio")!.Value);

        Assert.Equal(new[] { "1", "2" },
            items.Select(i => i.Attribute("NumeroLinea")!.Value).ToArray());
    }

    [Fact]
    public async Task Dte_LosItemsLlevanSusElementosEnElOrdenDelEsquema()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var xml = XDocument.Parse(CrearGenerador().GenerarDte(factura, TiposDte.Factura));

        Assert.Equal(
            new[]
            {
                "Cantidad", "UnidadMedida", "Descripcion", "PrecioUnitario",
                "Precio", "Descuento", "Impuestos", "Total"
            },
            xml.Descendants(Dte + "Item").First()
                .Elements().Select(e => e.Name.LocalName).ToArray());
    }

    [Fact]
    public async Task Dte_DelPequenoContribuyente_UsaSuTipoYSuFrase()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);
        var generador = CrearGenerador(afiliacion: "PEQ");

        Assert.Equal(TiposDte.FacturaPequenoContribuyente, generador.TipoDtePorDefecto());

        var xml = XDocument.Parse(generador.GenerarDte(factura, generador.TipoDtePorDefecto()));

        Assert.Equal("FPEQ",
            xml.Descendants(Dte + "DatosGenerales").Single().Attribute("Tipo")!.Value);

        // Tipo 4 / escenario 9: no genera derecho a crédito fiscal.
        var frase = xml.Descendants(Dte + "Frase").Single();
        Assert.Equal("4", frase.Attribute("TipoFrase")!.Value);
        Assert.Equal("9", frase.Attribute("CodigoEscenario")!.Value);
    }

    [Fact]
    public async Task Dte_SinLineas_NoSeArma()
    {
        var factura = await SembrarFacturaAsync();

        Contexto.FacturaDetalle.RemoveRange(
            Contexto.FacturaDetalle.Where(d => d.FacturaId == factura.FacturaId));

        await Contexto.SaveChangesAsync();

        var sinLineas = await CargarParaCertificarAsync(factura.FacturaId);

        var error = Assert.Throws<InvalidOperationException>(
            () => CrearGenerador().GenerarDte(sinLineas, TiposDte.Factura));

        Assert.Contains("al menos un Item", error.Message);
    }

    // ── Anulación ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Anulacion_IdentificaElDocumentoConElUuidYLaFechaDeEmision()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync(nit: "9876543K")).FacturaId);

        var dte = new FacturaDte
        {
            FacturaId = factura.FacturaId,
            DteUuid = "a1b2c3d4-1111-2222-3333-444455556666",
            DteEstado = EstadoDte.Certificado,
            DteFechaCertificacion = new DateTime(2026, 9, 22, 14, 35, 0)
        };

        var xml = XDocument.Parse(
            CrearGenerador().GenerarAnulacion(factura, dte, "Cobro duplicado"));

        Assert.Equal(Anul + "GTAnulacionDocumento", xml.Root!.Name);

        var generales = xml.Descendants(Anul + "DatosGenerales").Single();

        Assert.Equal("DatosAnulacion", generales.Attribute("ID")!.Value);

        // El UUID va en mayúsculas: el esquema solo acepta hexadecimal en alta.
        Assert.Equal("A1B2C3D4-1111-2222-3333-444455556666",
            generales.Attribute("NumeroDocumentoAAnular")!.Value);

        Assert.Equal("12345678", generales.Attribute("NITEmisor")!.Value);
        Assert.Equal("9876543K", generales.Attribute("IDReceptor")!.Value);
        Assert.Equal("2026-09-22T14:35:00-06:00",
            generales.Attribute("FechaEmisionDocumentoAnular")!.Value);
        Assert.Equal("Cobro duplicado", generales.Attribute("MotivoAnulacion")!.Value);
    }

    [Fact]
    public async Task Anulacion_SinUuid_NoSeArma()
    {
        var factura = await CargarParaCertificarAsync((await SembrarFacturaAsync()).FacturaId);

        var dte = new FacturaDte { FacturaId = factura.FacturaId };

        Assert.Throws<InvalidOperationException>(
            () => CrearGenerador().GenerarAnulacion(factura, dte, "Error de digitación"));
    }

    // ── Servicio ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Certificar_GuardaLaAutorizacionDeLaSat()
    {
        var factura = await SembrarFacturaAsync();
        var certificador = new CertificadorDePrueba();

        var resultado = await CrearServicio(certificador).CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Certificado, resultado.Estado);
        Assert.False(resultado.RequiereAtencion);

        var dte = await Contexto.FacturaDtes.SingleAsync();

        Assert.Equal(EstadoDte.Certificado, dte.DteEstado);
        Assert.Equal("A1B2C3D4-1111-2222-3333-444455556666", dte.DteUuid);
        Assert.Equal("A1B2C3D4", dte.DteSerie);
        Assert.Equal("77", dte.DteNumero);
        Assert.Equal("12521337", dte.DteNitCertificador);
        Assert.False(dte.DteEsSimulado);
        Assert.Null(dte.DteError);

        // El XML enviado se conserva: es el respaldo ante un reclamo.
        Assert.NotNull(dte.DteXmlEnviado);
        Assert.Contains("GTDocumento", dte.DteXmlEnviado);
    }

    [Fact]
    public async Task Certificar_DejaElDesgloseDeIvaEnLaFactura()
    {
        var factura = await SembrarFacturaAsync();

        await CrearServicio(new CertificadorDePrueba()).CertificarFacturaAsync(factura.FacturaId);

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);

        // Q 280.00 con IVA incluido: base 250.00 e IVA 30.00. El total no cambia.
        Assert.Equal(280m, guardada.FacturaTotal);
        Assert.Equal(250m, guardada.FacturaSubtotal);
        Assert.Equal(30m, guardada.FacturaImpuesto);
    }

    [Fact]
    public async Task Certificar_DosVeces_NoEmiteUnSegundoDte()
    {
        // Emitir dos DTE para la misma venta le duplica las ventas a la clínica
        // ante la SAT, así que certificar tiene que ser idempotente.
        var factura = await SembrarFacturaAsync();
        var certificador = new CertificadorDePrueba();
        var servicio = CrearServicio(certificador);

        await servicio.CertificarFacturaAsync(factura.FacturaId);
        var segunda = await servicio.CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.YaCertificado, segunda.Estado);
        Assert.Equal(1, certificador.Llamadas);
        Assert.Equal(1, await Contexto.FacturaDtes.CountAsync());
    }

    [Fact]
    public async Task Certificar_SiElCertificadorNoResponde_QuedaPendienteYSePuedeReintentar()
    {
        var factura = await SembrarFacturaAsync();

        var caido = new CertificadorDePrueba(
            ResultadoCertificacion.Fallo("Sin conexión", esReintentable: true));

        var resultado = await CrearServicio(caido).CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Pendiente, resultado.Estado);
        Assert.True(resultado.RequiereAtencion);

        var dte = await Contexto.FacturaDtes.SingleAsync();
        Assert.Equal(EstadoDte.Pendiente, dte.DteEstado);
        Assert.Equal("Sin conexión", dte.DteError);
        Assert.Equal(1, dte.DteIntentos);

        // El cobro no se pierde por una falla del certificador.
        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        Assert.Equal(EstadoFactura.Pagada, guardada.FacturaEstado);

        // Y el reintento sí vuelve a llamar, sobre el mismo DTE.
        var resuelto = await CrearServicio(new CertificadorDePrueba())
            .CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Certificado, resuelto.Estado);
        Assert.Equal(1, await Contexto.FacturaDtes.CountAsync());
    }

    [Fact]
    public async Task Certificar_SiLaSatRechaza_NoQuedaComoReintentable()
    {
        var factura = await SembrarFacturaAsync();

        var rechaza = new CertificadorDePrueba(
            ResultadoCertificacion.Fallo("NIT del emisor no afiliado al IVA"));

        var resultado = await CrearServicio(rechaza).CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Rechazado, resultado.Estado);
        Assert.Contains("NIT del emisor", resultado.Mensaje);

        var dte = await Contexto.FacturaDtes.SingleAsync();
        Assert.Equal(EstadoDte.Rechazado, dte.DteEstado);
    }

    [Fact]
    public async Task Certificar_ConFelApagado_NoEmiteNada()
    {
        var factura = await SembrarFacturaAsync();

        var opciones = OpcionesDePrueba();
        opciones.Habilitado = false;

        var certificador = new CertificadorDePrueba();

        var resultado = await CrearServicio(certificador, opciones)
            .CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Deshabilitado, resultado.Estado);
        Assert.Equal(0, certificador.Llamadas);
        Assert.Equal(0, await Contexto.FacturaDtes.CountAsync());
    }

    [Fact]
    public async Task Anular_DejaLaFacturaFueraDeCajaYMarcaElDte()
    {
        var factura = await SembrarFacturaAsync();
        var metodo = await SembrarMetodoPagoAsync();

        Contexto.Pagos.Add(new Pago
        {
            FacturaId = factura.FacturaId,
            MetodoPagoId = metodo.MetodoPagoId,
            PagoMonto = 280m,
            PagoFecha = FechaFactura,
            PagoEstado = true
        });

        await Contexto.SaveChangesAsync();

        var servicio = CrearServicio(new CertificadorDePrueba());
        await servicio.CertificarFacturaAsync(factura.FacturaId);

        var resultado = await servicio.AnularFacturaAsync(factura.FacturaId, "Cobro duplicado");

        Assert.Equal(ResultadoFelEstado.Anulado, resultado.Estado);

        var dte = await Contexto.FacturaDtes.SingleAsync();
        Assert.Equal(EstadoDte.Anulado, dte.DteEstado);
        Assert.Equal("Cobro duplicado", dte.DteMotivoAnulacion);
        Assert.NotNull(dte.DteUuidAnulacion);

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        Assert.Equal(EstadoFactura.Anulada, guardada.FacturaEstado);

        // El corte de caja suma la tabla Pagos: si el pago siguiera activo, el
        // día cerraría con dinero de una venta que ya no existe.
        Assert.False(await Contexto.Pagos.AnyAsync(p => p.PagoEstado));
    }

    [Fact]
    public async Task Anular_SiLaSatNoAcepta_LaFacturaSigueVigente()
    {
        var factura = await SembrarFacturaAsync();

        await CrearServicio(new CertificadorDePrueba()).CertificarFacturaAsync(factura.FacturaId);

        var servicio = CrearServicio(new CertificadorDePrueba(
            anulacion: ResultadoAnulacion.Fallo("Fuera del plazo de anulación")));

        var resultado = await servicio.AnularFacturaAsync(factura.FacturaId, "Error de digitación");

        Assert.Equal(ResultadoFelEstado.Pendiente, resultado.Estado);

        // Ante la SAT el documento sigue vivo: anularlo solo acá descuadraría el
        // libro de ventas contra la declaración.
        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        Assert.Equal(EstadoFactura.Pagada, guardada.FacturaEstado);

        var dte = await Contexto.FacturaDtes.SingleAsync();
        Assert.Equal(EstadoDte.Certificado, dte.DteEstado);
    }

    [Fact]
    public async Task Anular_SinMotivo_NoSeIntenta()
    {
        var factura = await SembrarFacturaAsync();

        var resultado = await CrearServicio(new CertificadorDePrueba())
            .AnularFacturaAsync(factura.FacturaId, "   ");

        Assert.Equal(ResultadoFelEstado.NoAplica, resultado.Estado);
    }

    [Fact]
    public async Task Anular_FacturaSinDte_SoloLaAnulaInternamente()
    {
        var factura = await SembrarFacturaAsync(estado: EstadoFactura.Emitida);

        var resultado = await CrearServicio(new CertificadorDePrueba())
            .AnularFacturaAsync(factura.FacturaId, "Cargo armado por error");

        Assert.Equal(ResultadoFelEstado.Anulado, resultado.Estado);
        Assert.Contains("No tenía DTE", resultado.Mensaje);

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        Assert.Equal(EstadoFactura.Anulada, guardada.FacturaEstado);
    }

    // ── Certificador simulado ────────────────────────────────────────────────

    [Fact]
    public async Task CertificadorSimulado_MarcaElDteComoSinValidezFiscal()
    {
        var factura = await SembrarFacturaAsync();

        var simulado = new CertificadorSimulado(
            new RelojFijo(FechaFactura), SinLogs<CertificadorSimulado>());

        var servicio = new FelService(
            Contexto,
            CrearGenerador(),
            simulado,
            new RelojFijo(FechaFactura),
            Options.Create(OpcionesDePrueba()),
            SinLogs<FelService>());

        var resultado = await servicio.CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Certificado, resultado.Estado);

        var dte = await Contexto.FacturaDtes.SingleAsync();

        Assert.True(dte.DteEsSimulado);
        Assert.NotNull(dte.DteUuid);
    }

    [Fact]
    public async Task CertificadorSimulado_ParaLaMismaFactura_DevuelveSiempreElMismoUuid()
    {
        // Si el simulado inventara un UUID por llamada, un reintento duplicaría
        // la autorización y la demo mostraría algo que un certificador real no hace.
        var simulado = new CertificadorSimulado(
            new RelojFijo(FechaFactura), SinLogs<CertificadorSimulado>());

        var primera = await simulado.CertificarAsync("<xml/>", "F-2026-00001");
        var segunda = await simulado.CertificarAsync("<xml/>", "F-2026-00001");
        var otra = await simulado.CertificarAsync("<xml/>", "F-2026-00002");

        Assert.Equal(primera.Uuid, segunda.Uuid);
        Assert.NotEqual(primera.Uuid, otra.Uuid);
    }

    // ── Desglose del IVA ─────────────────────────────────────────────────────

    [Theory]
    [InlineData(150, 133.93, 16.07)]
    [InlineData(280, 250.00, 30.00)]
    [InlineData(0.01, 0.01, 0.00)]
    [InlineData(1120, 1000.00, 120.00)]
    public void TotalesFel_SeparaLaBaseYElIvaSinPerderCentavos(
        decimal total, decimal baseEsperada, decimal ivaEsperado)
    {
        var gravable = TotalesFel.MontoGravable(total);
        var iva = TotalesFel.MontoImpuesto(total);

        Assert.Equal(baseEsperada, gravable);
        Assert.Equal(ivaEsperado, iva);
        Assert.Equal(total, gravable + iva);
    }

    // ── Cuadre de la factura con su detalle ──────────────────────────────────

    [Fact]
    public async Task Certificar_FacturaQueNoCuadraConSuDetalle_NoEmiteDte()
    {
        // El caso real que aparecio en los datos viejos: el total sumaba el IVA
        // encima del precio, asi que no coincidia con la suma de las lineas.
        // Certificarla declararia a la SAT un monto distinto del cobrado.
        var factura = await SembrarFacturaAsync();

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        guardada.FacturaTotal = 313.60m;   // 280 + 12% encima
        await Contexto.SaveChangesAsync();

        var certificador = new CertificadorDePrueba();

        var resultado = await CrearServicio(certificador).CertificarFacturaAsync(factura.FacturaId);

        Assert.Equal(ResultadoFelEstado.Rechazado, resultado.Estado);

        // Nunca se llamo al certificador: el documento no llego a salir.
        Assert.Equal(0, certificador.Llamadas);

        // El mensaje tiene que nombrar los dos montos, o quien cobra no sabe
        // que corregir.
        Assert.Contains("280.00", resultado.Mensaje);
        Assert.Contains("313.60", resultado.Mensaje);

        var dte = await Contexto.FacturaDtes.SingleAsync();
        Assert.Equal(EstadoDte.Rechazado, dte.DteEstado);
        Assert.Null(dte.DteUuid);
    }

    [Fact]
    public async Task Certificar_FacturaDescuadrada_NoTocaLosTotalesDeLaFactura()
    {
        var factura = await SembrarFacturaAsync();

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);
        guardada.FacturaTotal = 313.60m;
        guardada.FacturaSubtotal = 280m;
        guardada.FacturaImpuesto = 0m;
        await Contexto.SaveChangesAsync();

        await CrearServicio(new CertificadorDePrueba()).CertificarFacturaAsync(factura.FacturaId);

        var despues = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);

        // Se rechazo antes de repartir el IVA: una factura que no se declaro no
        // debe quedar con un desglose que nadie reporto.
        Assert.Equal(313.60m, despues.FacturaTotal);
        Assert.Equal(280m, despues.FacturaSubtotal);
        Assert.Equal(0m, despues.FacturaImpuesto);
    }

    [Fact]
    public async Task Dte_DeclaraExactamenteElTotalQueCobraLaFactura()
    {
        // La invariante que importa: lo que dice el papel y lo que se declara a
        // la SAT son el mismo numero.
        var factura = await SembrarFacturaAsync();
        var certificador = new CertificadorDePrueba();

        await CrearServicio(certificador).CertificarFacturaAsync(factura.FacturaId);

        var xml = XDocument.Parse(certificador.UltimoXmlEnviado!);
        var granTotal = decimal.Parse(xml.Descendants(Dte + "GranTotal").Single().Value);

        var guardada = await Contexto.Facturas.FirstAsync(f => f.FacturaId == factura.FacturaId);

        Assert.Equal(guardada.FacturaTotal, granTotal);
    }

    [Fact]
    public async Task CuadraConSusLineas_ToleraElRedondeoDeUnCentavo()
    {
        var factura = await SembrarFacturaAsync();

        var guardada = await Contexto.Facturas
            .Include(f => f.Detalles)
            .FirstAsync(f => f.FacturaId == factura.FacturaId);

        guardada.FacturaTotal = 280.01m;
        Assert.True(TotalesFel.CuadraConSusLineas(guardada));

        guardada.FacturaTotal = 280.02m;
        Assert.False(TotalesFel.CuadraConSusLineas(guardada));
    }

    [Fact]
    public async Task TotalDeLineas_DescuentaElDescuentoDeCadaLinea()
    {
        var factura = await SembrarFacturaAsync();

        var guardada = await Contexto.Facturas
            .Include(f => f.Detalles)
            .FirstAsync(f => f.FacturaId == factura.FacturaId);

        guardada.Detalles.First().DetalleDescuento = 30m;

        Assert.Equal(250m, TotalesFel.TotalDeLineas(guardada));
    }
}
