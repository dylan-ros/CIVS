using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Services.Implementations
{
    public class CobroService : ICobroService
    {
        private readonly AppDbContext _context;
        private readonly IRelojClinica _reloj;
        private readonly IAuditoriaService _auditoria;
        private readonly ILogger<CobroService> _logger;

        public CobroService(
            AppDbContext context,
            IRelojClinica reloj,
            IAuditoriaService auditoria,
            ILogger<CobroService> logger)
        {
            _context = context;
            _reloj = reloj;
            _auditoria = auditoria;
            _logger = logger;
        }

        public async Task<ResultadoCobro> RegistrarCobroAsync(
            int facturaId,
            int? metodoPagoId = null,
            string? referencia = null,
            CancellationToken cancellationToken = default)
        {
            // La conexión usa EnableRetryOnFailure, y esa estrategia de reintentos
            // no admite transacciones abiertas a mano: hay que pedirle a la propia
            // estrategia que ejecute el bloque, para que pueda reintentarlo entero.
            var estrategia = _context.Database.CreateExecutionStrategy();

            return await estrategia.ExecuteAsync(async () =>
                await RegistrarCobroInternoAsync(
                    facturaId, metodoPagoId, referencia, cancellationToken));
        }

        private async Task<ResultadoCobro> RegistrarCobroInternoAsync(
            int facturaId,
            int? metodoPagoId,
            string? referencia,
            CancellationToken cancellationToken)
        {
            // Si la estrategia reintenta, se parte de cero: se descarta cualquier
            // cambio que haya quedado en el rastreador del intento anterior.
            _context.ChangeTracker.Clear();

            var fechaPago = _reloj.Ahora;

            var factura = await _context.Facturas
                .Include(f => f.Pagos)
                .FirstOrDefaultAsync(f => f.FacturaId == facturaId, cancellationToken);

            if (factura == null)
            {
                return new ResultadoCobro(
                    ResultadoCobroEstado.FacturaNoEncontrada,
                    "La factura no existe.",
                    fechaPago);
            }

            if (factura.FacturaEstado == EstadoFactura.Anulada)
            {
                return new ResultadoCobro(
                    ResultadoCobroEstado.FacturaAnulada,
                    $"La factura {factura.FacturaNumero} está anulada y no puede cobrarse.",
                    fechaPago);
            }

            var yaTienePago = factura.Pagos.Any(p => p.PagoEstado);

            // Caso normal: ya pagada y con su pago registrado. No se toca nada.
            if (factura.FacturaEstado == EstadoFactura.Pagada && yaTienePago)
            {
                var fechaOriginal = factura.Pagos
                    .Where(p => p.PagoEstado)
                    .Max(p => p.PagoFecha);

                return new ResultadoCobro(
                    ResultadoCobroEstado.YaEstabaPagada,
                    $"La factura {factura.FacturaNumero} ya estaba pagada.",
                    fechaOriginal);
            }

            // Factura marcada como pagada pero sin fila en Pagos: dato dañado por el bug
            // histórico. Se repara creando el pago que faltaba, así vuelve a aparecer en caja.
            var reparandoPagoFaltante =
                factura.FacturaEstado == EstadoFactura.Pagada && !yaTienePago;

            var metodoPago = await ResolverMetodoPagoAsync(metodoPagoId, cancellationToken);

            if (metodoPago == null)
            {
                return new ResultadoCobro(
                    ResultadoCobroEstado.SinMetodoDePago,
                    "No hay métodos de pago activos. Debe registrar al menos uno.",
                    fechaPago);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            factura.FacturaEstado = EstadoFactura.Pagada;

            // La fecha de la factura pasa a ser la del cobro, para que el detalle y los
            // reportes la muestren en el día en que efectivamente entró el dinero.
            factura.FacturaFecha = fechaPago;

            if (factura.CitaId.HasValue)
            {
                var cita = await _context.Citas
                    .FirstOrDefaultAsync(c => c.CitaId == factura.CitaId.Value, cancellationToken);

                if (cita != null && cita.EstadoCita != EstadoCita.cancelada)
                    cita.EstadoCita = EstadoCita.atendida;
            }

            _context.Pagos.Add(new Pago
            {
                FacturaId = factura.FacturaId,
                MetodoPagoId = metodoPago.MetodoPagoId,
                PagoMonto = factura.FacturaTotal,
                PagoReferencia = referencia,
                PagoFecha = fechaPago,
                PagoEstado = true
            });

            // El movimiento de dinero es lo que más le importa auditar a una
            // clínica. Entra en la misma transacción que el pago: si el cobro
            // se deshace, el registro no queda suelto.
            _auditoria.Registrar(
                AccionAuditoria.Cobro,
                "Factura",
                factura.FacturaId.ToString(),
                reparandoPagoFaltante
                    ? $"Registró el pago que le faltaba a la factura {factura.FacturaNumero}: " +
                      $"Q {factura.FacturaTotal:0.00} ({metodoPago.MetodoPagoNombre})."
                    : $"Cobró la factura {factura.FacturaNumero} por " +
                      $"Q {factura.FacturaTotal:0.00} ({metodoPago.MetodoPagoNombre}).");

            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            if (reparandoPagoFaltante)
            {
                _logger.LogWarning(
                    "Factura {FacturaNumero} (id {FacturaId}) estaba marcada como pagada sin fila en Pagos. Se registró el pago faltante.",
                    factura.FacturaNumero, factura.FacturaId);

                return new ResultadoCobro(
                    ResultadoCobroEstado.PagoFaltanteReparado,
                    $"La factura {factura.FacturaNumero} ya figuraba como pagada pero no estaba registrada en caja. Se registró el pago.",
                    fechaPago);
            }

            _logger.LogInformation(
                "Cobro registrado: factura {FacturaNumero} por Q{Monto} con método {Metodo}.",
                factura.FacturaNumero, factura.FacturaTotal, metodoPago.MetodoPagoNombre);

            return new ResultadoCobro(
                ResultadoCobroEstado.Registrado,
                $"Pago registrado. Factura {factura.FacturaNumero} completada por Q {factura.FacturaTotal:0.00} ({metodoPago.MetodoPagoNombre}).",
                fechaPago);
        }

        private async Task<MetodoPago?> ResolverMetodoPagoAsync(
            int? metodoPagoId,
            CancellationToken cancellationToken)
        {
            if (metodoPagoId is > 0)
            {
                var elegido = await _context.MetodoPagos
                    .FirstOrDefaultAsync(
                        m => m.MetodoPagoId == metodoPagoId.Value && m.MetodoPagoEstado,
                        cancellationToken);

                if (elegido != null)
                    return elegido;
            }

            return await _context.MetodoPagos
                .Where(m => m.MetodoPagoEstado)
                .OrderBy(m => m.MetodoPagoId)
                .FirstOrDefaultAsync(cancellationToken);
        }
    }
}
