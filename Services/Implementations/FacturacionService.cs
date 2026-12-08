using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Services.Implementations
{
    public class FacturacionService : IFacturacionService
    {
        /// <summary>
        /// Honorario de la consulta médica. Estaba escrito a mano dentro del
        /// controlador; acá queda en un solo lugar hasta que exista un tarifario.
        /// </summary>
        public const decimal PrecioConsultaMedica = 150m;

        private readonly AppDbContext _context;
        private readonly IFolioService _folioService;
        private readonly IRelojClinica _reloj;
        private readonly ILogger<FacturacionService> _logger;

        public FacturacionService(
            AppDbContext context,
            IFolioService folioService,
            IRelojClinica reloj,
            ILogger<FacturacionService> logger)
        {
            _context = context;
            _folioService = folioService;
            _reloj = reloj;
            _logger = logger;
        }

        public async Task<ResultadoFactura> GenerarFacturaDeConsultaAsync(
            int consultaId,
            CancellationToken cancellationToken = default)
        {
            var consulta = await _context.Consultas
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Paciente)
                .FirstOrDefaultAsync(c => c.ConsultaId == consultaId, cancellationToken);

            if (consulta?.Cita == null)
            {
                return new ResultadoFactura(
                    ResultadoFacturaEstado.ConsultaNoEncontrada,
                    "La consulta no existe.");
            }

            var facturaExistente = await _context.Facturas
                .FirstOrDefaultAsync(f => f.CitaId == consulta.CitaId, cancellationToken);

            if (facturaExistente != null)
            {
                return facturaExistente.FacturaEstado == EstadoFactura.Pagada
                    ? new ResultadoFactura(
                        ResultadoFacturaEstado.YaExistePagada,
                        "La consulta ya tiene una factura pagada.",
                        facturaExistente.FacturaId)
                    : new ResultadoFactura(
                        ResultadoFacturaEstado.YaExistePendiente,
                        "La factura ya fue enviada a Corte de Caja y está pendiente de cobro.",
                        facturaExistente.FacturaId);
            }

            var detalles = new List<FacturaDetalle>
            {
                new()
                {
                    DetalleDescripcion = "Consulta médica",
                    DetalleCantidad = 1,
                    DetallePrecioUnitario = PrecioConsultaMedica,
                    DetalleDescuento = 0,
                    DetalleTotalLinea = PrecioConsultaMedica
                }
            };

            detalles.AddRange(await LineasDeExamenesAsync(consultaId, cancellationToken));
            detalles.AddRange(await LineasDeMedicamentosAsync(consultaId, cancellationToken));

            var subtotal = detalles.Sum(d => d.DetalleTotalLinea);
            var ahora = _reloj.Ahora;

            var factura = new Factura
            {
                FacturaNumero = await _folioService.SiguienteNumeroFacturaAsync(cancellationToken),
                PacienteId = consulta.Cita.PacienteId,
                CitaId = consulta.CitaId,
                FacturaFecha = ahora,
                FacturaSubtotal = subtotal,
                FacturaDescuento = 0,
                FacturaImpuesto = 0,
                FacturaTotal = subtotal,
                FacturaEstado = EstadoFactura.Emitida,
                FacturaFechaRegistro = ahora
            };

            foreach (var d in detalles)
                factura.Detalles.Add(d);

            _context.Facturas.Add(factura);
            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Factura {Numero} generada para la consulta {ConsultaId} por Q{Total}.",
                factura.FacturaNumero, consultaId, subtotal);

            return new ResultadoFactura(
                ResultadoFacturaEstado.Creada,
                $"Consulta finalizada. La factura {factura.FacturaNumero} fue enviada a Corte de Caja como pendiente de cobro.",
                factura.FacturaId);
        }

        public async Task AgregarRecetaAFacturaPendienteAsync(
            int recetaId,
            CancellationToken cancellationToken = default)
        {
            var receta = await _context.Recetas
                .Include(r => r.Consulta)
                    .ThenInclude(c => c.Cita)
                .Include(r => r.RecetaDetalles)
                    .ThenInclude(rd => rd.Medicamento)
                .FirstOrDefaultAsync(r => r.RecetaId == recetaId, cancellationToken);

            if (receta?.Consulta?.Cita == null)
                return;

            var citaId = receta.Consulta.CitaId;

            var factura = await _context.Facturas
                .FirstOrDefaultAsync(
                    f => f.CitaId == citaId && f.FacturaEstado == EstadoFactura.Emitida,
                    cancellationToken);

            var esNueva = factura == null;

            if (factura == null)
            {
                var ahora = _reloj.Ahora;

                factura = new Factura
                {
                    FacturaNumero = await _folioService.SiguienteNumeroFacturaAsync(cancellationToken),
                    PacienteId = receta.Consulta.Cita.PacienteId,
                    CitaId = citaId,
                    FacturaFecha = ahora,
                    FacturaSubtotal = 0,
                    FacturaDescuento = 0,
                    FacturaImpuesto = 0,
                    FacturaTotal = 0,
                    FacturaEstado = EstadoFactura.Emitida,
                    FacturaFechaRegistro = ahora
                };

                _context.Facturas.Add(factura);
            }

            decimal agregado = 0;

            foreach (var detalle in receta.RecetaDetalles)
            {
                var medicamento = detalle.Medicamento;

                if (medicamento == null)
                    continue;

                var precio = medicamento.MedicamentoPrecio ?? 0;
                var total = Math.Max(0, precio);

                agregado += total;

                factura.Detalles.Add(new FacturaDetalle
                {
                    MedicamentoId = medicamento.MedicamentoId,
                    DetalleDescripcion = DescribirMedicamento(medicamento, detalle.Dosis),
                    DetalleCantidad = 1,
                    DetallePrecioUnitario = precio,
                    DetalleDescuento = 0,
                    DetalleTotalLinea = total
                });
            }

            factura.FacturaSubtotal += agregado;
            factura.FacturaTotal = Math.Max(
                0,
                (factura.FacturaSubtotal - factura.FacturaDescuento) + factura.FacturaImpuesto);

            await _context.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Receta {RecetaId} agregó Q{Monto} a la factura {Numero} ({Origen}).",
                recetaId, agregado, factura.FacturaNumero, esNueva ? "nueva" : "existente");
        }

        private async Task<List<FacturaDetalle>> LineasDeExamenesAsync(
            int consultaId,
            CancellationToken cancellationToken)
        {
            var ordenes = await _context.OrdenExamenes
                .Include(o => o.Examen)
                .Where(o => o.ConsultaId == consultaId)
                .ToListAsync(cancellationToken);

            return ordenes
                .Where(o => o.Examen != null)
                .Select(o =>
                {
                    var precio = o.Examen.ExamenPrecio ?? 0;

                    return new FacturaDetalle
                    {
                        ExamenId = o.ExamenId,
                        DetalleDescripcion = o.Examen.ExamenNombre,
                        DetalleCantidad = 1,
                        DetallePrecioUnitario = precio,
                        DetalleDescuento = 0,
                        DetalleTotalLinea = precio
                    };
                })
                .ToList();
        }

        private async Task<List<FacturaDetalle>> LineasDeMedicamentosAsync(
            int consultaId,
            CancellationToken cancellationToken)
        {
            var recetaDetalles = await _context.RecetaDetalles
                .Include(rd => rd.Medicamento)
                .Include(rd => rd.Receta)
                .Where(rd => rd.Receta.ConsultaId == consultaId)
                .ToListAsync(cancellationToken);

            return recetaDetalles
                .Where(rd => rd.Medicamento != null)
                .Select(rd =>
                {
                    var precio = rd.Medicamento.MedicamentoPrecio ?? 0;

                    return new FacturaDetalle
                    {
                        MedicamentoId = rd.MedicamentoId,
                        DetalleDescripcion = DescribirMedicamento(rd.Medicamento, rd.Dosis),
                        DetalleCantidad = 1,
                        DetallePrecioUnitario = precio,
                        DetalleDescuento = 0,
                        DetalleTotalLinea = precio
                    };
                })
                .ToList();
        }

        private static string DescribirMedicamento(Medicamento medicamento, string? dosis)
        {
            var texto = medicamento.MedicamentoNombre;

            if (!string.IsNullOrWhiteSpace(medicamento.MedicamentoPresentacion))
                texto += " — " + medicamento.MedicamentoPresentacion;

            if (!string.IsNullOrWhiteSpace(medicamento.MedicamentoConcentracion))
                texto += " " + medicamento.MedicamentoConcentracion;

            // Si la dosis recetada coincide con la concentración del producto,
            // repetirla solo ensucia la factura ("500 mg — 500 mg").
            var repiteConcentracion = !string.IsNullOrWhiteSpace(dosis)
                && string.Equals(
                    dosis.Trim(),
                    medicamento.MedicamentoConcentracion?.Trim(),
                    StringComparison.OrdinalIgnoreCase);

            if (!string.IsNullOrWhiteSpace(dosis) && !repiteConcentracion)
                texto += " — " + dosis;

            return texto;
        }
    }
}
