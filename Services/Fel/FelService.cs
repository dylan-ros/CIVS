using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CIVS.Services.Fel
{
    public enum ResultadoFelEstado
    {
        /// <summary>El DTE quedó certificado y la factura tiene validez fiscal.</summary>
        Certificado,

        /// <summary>Ya estaba certificado: no se volvió a emitir.</summary>
        YaCertificado,

        /// <summary>
        /// No se pudo certificar por una falla pasajera. La factura queda con DTE
        /// pendiente y se puede reintentar.
        /// </summary>
        Pendiente,

        /// <summary>El certificador rechazó el documento. Reintentar no sirve.</summary>
        Rechazado,

        /// <summary>El DTE quedó anulado ante la SAT.</summary>
        Anulado,

        /// <summary>FEL está apagado en la configuración.</summary>
        Deshabilitado,

        /// <summary>No existe la factura indicada.</summary>
        FacturaNoEncontrada,

        /// <summary>La operación no corresponde al estado del DTE.</summary>
        NoAplica
    }

    public record ResultadoFel(ResultadoFelEstado Estado, string Mensaje, string? Uuid = null)
    {
        /// <summary>
        /// Si la factura quedó sin DTE válido. El cajero tiene que enterarse:
        /// entregar un papel sin número de autorización es incumplimiento.
        /// </summary>
        public bool RequiereAtencion =>
            Estado is ResultadoFelEstado.Pendiente or ResultadoFelEstado.Rechazado;
    }

    public interface IFelService
    {
        /// <summary>Si el régimen FEL está activo en esta instalación.</summary>
        bool Habilitado { get; }

        /// <summary>
        /// Emite el DTE de una factura ante el certificador. Es idempotente: si
        /// la factura ya tiene DTE certificado, no emite otro.
        /// </summary>
        Task<ResultadoFel> CertificarFacturaAsync(
            int facturaId,
            CancellationToken cancellationToken = default);

        /// <summary>Anula ante la SAT el DTE de una factura ya certificada.</summary>
        Task<ResultadoFel> AnularFacturaAsync(
            int facturaId,
            string motivo,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Coordina la emisión de DTE: arma el XML, lo manda al certificador y
    /// guarda el resultado.
    ///
    /// Se llama DESPUÉS de que la factura y su pago ya están confirmados en la
    /// base, nunca dentro de esa transacción. Si el certificador no responde, el
    /// dinero cobrado no puede perderse por eso: la factura queda con DTE
    /// pendiente y se reintenta. Al revés —certificar y perder el cobro— sería
    /// mucho peor, porque el DTE ya existiría ante la SAT.
    /// </summary>
    public class FelService : IFelService
    {
        private readonly AppDbContext _context;
        private readonly IGeneradorXmlDte _generador;
        private readonly ICertificadorDte _certificador;
        private readonly IRelojClinica _reloj;
        private readonly OpcionesFel _opciones;
        private readonly ILogger<FelService> _logger;

        public FelService(
            AppDbContext context,
            IGeneradorXmlDte generador,
            ICertificadorDte certificador,
            IRelojClinica reloj,
            IOptions<OpcionesFel> opciones,
            ILogger<FelService> logger)
        {
            _context = context;
            _generador = generador;
            _certificador = certificador;
            _reloj = reloj;
            _opciones = opciones.Value;
            _logger = logger;
        }

        public bool Habilitado => _opciones.Habilitado;

        public async Task<ResultadoFel> CertificarFacturaAsync(
            int facturaId,
            CancellationToken cancellationToken = default)
        {
            if (!_opciones.Habilitado)
            {
                return new ResultadoFel(
                    ResultadoFelEstado.Deshabilitado,
                    "La facturación electrónica está desactivada en este sistema.");
            }

            var factura = await _context.Facturas
                .Include(f => f.Paciente)
                .Include(f => f.Detalles)
                .Include(f => f.Dte)
                .FirstOrDefaultAsync(f => f.FacturaId == facturaId, cancellationToken);

            if (factura == null)
            {
                return new ResultadoFel(
                    ResultadoFelEstado.FacturaNoEncontrada,
                    "La factura no existe.");
            }

            if (factura.Dte?.DteEstado == EstadoDte.Certificado)
            {
                return new ResultadoFel(
                    ResultadoFelEstado.YaCertificado,
                    $"La factura {factura.FacturaNumero} ya tiene DTE autorizado.",
                    factura.Dte.DteUuid);
            }

            if (factura.Dte?.DteEstado == EstadoDte.Anulado)
            {
                return new ResultadoFel(
                    ResultadoFelEstado.NoAplica,
                    $"El DTE de la factura {factura.FacturaNumero} está anulado: no se puede volver a certificar.");
            }

            var dte = factura.Dte;

            if (dte == null)
            {
                dte = new FacturaDte
                {
                    FacturaId = factura.FacturaId,
                    DteTipo = _generador.TipoDtePorDefecto(),
                    DteEstado = EstadoDte.Pendiente,
                    DteFechaRegistro = _reloj.Ahora
                };

                _context.Set<FacturaDte>().Add(dte);
            }

            // Antes de declarar nada: la factura tiene que cuadrar consigo misma.
            //
            // Si el total no es la suma de sus lineas, el DTE declararia a la SAT
            // un monto distinto del que se le cobro al paciente. Eso es declarar
            // de menos (o de mas) y no se arregla reintentando: hay que corregir
            // la factura. Paso con los registros viejos, que sumaban el IVA
            // encima del precio en lugar de tratarlo como incluido.
            if (!TotalesFel.CuadraConSusLineas(factura))
            {
                var sumaLineas = TotalesFel.TotalDeLineas(factura);

                var mensaje =
                    $"La factura {factura.FacturaNumero} no cuadra con su detalle: " +
                    $"las lineas suman Q {sumaLineas:0.00} y el total de la factura es " +
                    $"Q {factura.FacturaTotal:0.00}. No se emitio el DTE, porque declararia " +
                    "a la SAT un monto distinto del cobrado. Corrija el detalle de la factura.";

                dte.DteEstado = EstadoDte.Rechazado;
                dte.DteError = mensaje;
                dte.DteIntentos++;

                await _context.SaveChangesAsync(cancellationToken);

                _logger.LogError(
                    "Factura {Numero} descuadrada: lineas Q{Lineas} contra total Q{Total}. No se certifico.",
                    factura.FacturaNumero, sumaLineas, factura.FacturaTotal);

                return new ResultadoFel(ResultadoFelEstado.Rechazado, mensaje);
            }

            // El IVA del DTE se refleja en la factura, para que el documento
            // impreso muestre el mismo desglose que se declaró a la SAT.
            AplicarDesgloseIva(factura);

            string xml;

            try
            {
                xml = _generador.GenerarDte(factura, dte.DteTipo);
            }
            catch (InvalidOperationException ex)
            {
                // Faltan datos para armar el documento. No es un problema del
                // certificador y reintentar no lo arregla.
                dte.DteEstado = EstadoDte.Rechazado;
                dte.DteError = ex.Message;
                dte.DteIntentos++;

                await _context.SaveChangesAsync(cancellationToken);

                _logger.LogError(ex,
                    "No se pudo armar el DTE de la factura {Numero}.", factura.FacturaNumero);

                return new ResultadoFel(ResultadoFelEstado.Rechazado, ex.Message);
            }

            dte.DteXmlEnviado = xml;
            dte.DteIntentos++;
            dte.DteEsSimulado = _certificador.EsSimulado;

            // Se guarda antes de salir a la red: si el proceso muere a mitad de
            // la llamada, queda el rastro de qué se mandó.
            await _context.SaveChangesAsync(cancellationToken);

            var referencia = factura.FacturaNumero ?? $"factura-{factura.FacturaId}";
            var resultado = await _certificador.CertificarAsync(xml, referencia, cancellationToken);

            if (!resultado.Exito)
            {
                dte.DteEstado = resultado.EsReintentable
                    ? EstadoDte.Pendiente
                    : EstadoDte.Rechazado;

                dte.DteError = resultado.Error;

                await _context.SaveChangesAsync(cancellationToken);

                var mensaje =
                    $"La factura {factura.FacturaNumero} se registró pero NO se pudo autorizar ante la SAT. " +
                    resultado.Error;

                return new ResultadoFel(
                    resultado.EsReintentable
                        ? ResultadoFelEstado.Pendiente
                        : ResultadoFelEstado.Rechazado,
                    mensaje);
            }

            dte.DteEstado = EstadoDte.Certificado;
            dte.DteUuid = resultado.Uuid;
            dte.DteSerie = resultado.Serie;
            dte.DteNumero = resultado.Numero;
            dte.DteFechaCertificacion = resultado.FechaCertificacion ?? _reloj.Ahora;
            dte.DteNitCertificador = resultado.NitCertificador;
            dte.DteNombreCertificador = resultado.NombreCertificador ?? _certificador.Nombre;
            dte.DteXmlCertificado = resultado.XmlCertificado;
            dte.DteError = null;

            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "DTE {Uuid} autorizado para la factura {Numero} por {Certificador}.",
                dte.DteUuid, factura.FacturaNumero, dte.DteNombreCertificador);

            return new ResultadoFel(
                ResultadoFelEstado.Certificado,
                $"Factura {factura.FacturaNumero} autorizada por la SAT. Serie {dte.DteSerie}, número {dte.DteNumero}.",
                dte.DteUuid);
        }

        public async Task<ResultadoFel> AnularFacturaAsync(
            int facturaId,
            string motivo,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(motivo))
            {
                return new ResultadoFel(
                    ResultadoFelEstado.NoAplica,
                    "La SAT exige un motivo para anular un DTE.");
            }

            var factura = await _context.Facturas
                .Include(f => f.Paciente)
                .Include(f => f.Detalles)
                .Include(f => f.Dte)
                .FirstOrDefaultAsync(f => f.FacturaId == facturaId, cancellationToken);

            if (factura == null)
            {
                return new ResultadoFel(
                    ResultadoFelEstado.FacturaNoEncontrada,
                    "La factura no existe.");
            }

            var dte = factura.Dte;

            // Sin DTE certificado no hay nada que anular ante la SAT: basta con
            // marcar la factura como anulada en el sistema.
            if (dte == null || dte.DteEstado != EstadoDte.Certificado)
            {
                factura.FacturaEstado = EstadoFactura.Anulada;
                await _context.SaveChangesAsync(cancellationToken);

                return new ResultadoFel(
                    ResultadoFelEstado.Anulado,
                    $"La factura {factura.FacturaNumero} se anuló internamente. No tenía DTE autorizado ante la SAT.");
            }

            string xml;

            try
            {
                xml = _generador.GenerarAnulacion(factura, dte, motivo.Trim());
            }
            catch (InvalidOperationException ex)
            {
                return new ResultadoFel(ResultadoFelEstado.NoAplica, ex.Message);
            }

            var referencia = dte.DteUuid ?? $"factura-{factura.FacturaId}";
            var resultado = await _certificador.AnularAsync(xml, referencia, cancellationToken);

            if (!resultado.Exito)
            {
                dte.DteError = resultado.Error;
                await _context.SaveChangesAsync(cancellationToken);

                _logger.LogError(
                    "No se pudo anular el DTE {Uuid}: {Error}", dte.DteUuid, resultado.Error);

                // La factura NO se marca anulada: ante la SAT sigue vigente, y
                // dejarla anulada acá descuadraría el libro de ventas.
                return new ResultadoFel(
                    ResultadoFelEstado.Pendiente,
                    $"No se pudo anular el DTE ante la SAT. {resultado.Error} " +
                    "La factura sigue vigente.");
            }

            dte.DteEstado = EstadoDte.Anulado;
            dte.DteUuidAnulacion = resultado.Uuid;
            dte.DteFechaAnulacion = resultado.FechaAnulacion ?? _reloj.Ahora;
            dte.DteMotivoAnulacion = motivo.Trim();
            dte.DteError = null;

            factura.FacturaEstado = EstadoFactura.Anulada;

            // Los pagos de una factura anulada se desactivan: si no, el corte de
            // caja seguiría sumando dinero de una venta que ya no existe.
            var pagos = await _context.Pagos
                .Where(p => p.FacturaId == factura.FacturaId && p.PagoEstado)
                .ToListAsync(cancellationToken);

            foreach (var pago in pagos)
                pago.PagoEstado = false;

            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "DTE {Uuid} anulado ante la SAT. Motivo: {Motivo}", dte.DteUuid, motivo);

            return new ResultadoFel(
                ResultadoFelEstado.Anulado,
                $"La factura {factura.FacturaNumero} y su DTE quedaron anulados ante la SAT.",
                dte.DteUuid);
        }

        /// <summary>
        /// Reparte el total de la factura entre base imponible e IVA. Los precios
        /// de la clínica son con IVA incluido, así que el total no cambia: lo que
        /// se llena son las dos columnas que antes quedaban en cero y que la
        /// factura impresa tiene que mostrar.
        /// </summary>
        private static void AplicarDesgloseIva(Factura factura)
        {
            var total = factura.FacturaTotal;

            factura.FacturaImpuesto = TotalesFel.MontoImpuesto(total);
            factura.FacturaSubtotal = TotalesFel.MontoGravable(total);
        }
    }
}
