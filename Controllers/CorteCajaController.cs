using CIVS.Data;
using CIVS.Models;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using CIVS.Services.Fel;
using CIVS.Services.Interfaces;
using System.Text.Json;

namespace CIVS.Controllers
{
    [Authorize(Roles = RolesSistema.AdministradorOContabilidad)]
    public class CorteCajaController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICobroService _cobroService;
        private readonly IFolioService _folioService;
        private readonly IFelService _felService;
        private readonly IAuditoriaService _auditoria;
        private readonly ILogger<CorteCajaController> _logger;

        private readonly IRelojClinica _reloj;

        public CorteCajaController(
            AppDbContext context,
            ICobroService cobroService,
            IFolioService folioService,
            IFelService felService,
            IRelojClinica reloj,
            IAuditoriaService auditoria,
            ILogger<CorteCajaController> logger)
        {
            _context = context;
            _cobroService = cobroService;
            _folioService = folioService;
            _felService = felService;
            _reloj = reloj;
            _auditoria = auditoria;
            _logger = logger;
        }

        // ── GET: /CorteCaja (Reporte financiero / corte del día) ─────────────
        public async Task<IActionResult> Index(DateTime? fecha)
        {
            // El corte del día tiene que cortar a medianoche de Guatemala, no del servidor.
            var fechaFiltro = fecha?.Date ?? _reloj.Hoy;

            // Pagos realizados en la fecha seleccionada
            var pagosDelDia = await _context.Pagos
                .Include(p => p.MetodoPago)
                .Include(p => p.Factura)
                    .ThenInclude(f => f.Paciente)
                .Include(p => p.Factura)
                    .ThenInclude(f => f.Detalles)
                .Where(p => p.PagoEstado
                         && p.PagoFecha.Date == fechaFiltro
                         && p.Factura.FacturaEstado != EstadoFactura.Anulada)
                .OrderByDescending(p => p.PagoFecha)
                .ToListAsync();

            // Facturas pagadas ese día, sin duplicar
            var facturasPagadasDelDia = pagosDelDia
                .Select(p => p.Factura)
                .GroupBy(f => f.FacturaId)
                .Select(g => g.First())
                .OrderByDescending(f => f.FacturaFecha)
                .ToList();

            // Todas las facturas pendientes actuales
            var facturasPendientes = await _context.Facturas
                .Include(f => f.Paciente)
                .Where(f => f.FacturaEstado == EstadoFactura.Emitida)
                .ToListAsync();

            ViewBag.Fecha = fechaFiltro.ToString("yyyy-MM-dd");
            ViewBag.FechaDisplay = fechaFiltro.ToString("dd/MM/yyyy");

            // Total real cobrado en caja
            ViewBag.TotalDia = pagosDelDia.Sum(p => p.PagoMonto);

            // Pendiente actual de cobro
            ViewBag.TotalPendiente = facturasPendientes.Sum(f => f.FacturaTotal);

            ViewBag.TotalFacturas = facturasPagadasDelDia.Count;
            ViewBag.TotalPagadas = facturasPagadasDelDia.Count;
            ViewBag.TotalEmitidas = facturasPendientes.Count;

            // Totales por método de pago
            ViewBag.PorMetodoPago = pagosDelDia
                .GroupBy(p => p.MetodoPago.MetodoPagoNombre)
                .Select(g => new
                {
                    Metodo = g.Key,
                    Total = g.Sum(p => p.PagoMonto)
                })
                .ToList();

            var hoy = _reloj.Hoy;

            var inicioSemana = hoy.AddDays(-6);
            var inicioMes = new DateTime(hoy.Year, hoy.Month, 1);
            var inicioAnio = new DateTime(hoy.Year, 1, 1);
            var finManana = hoy.AddDays(1);

            // Pagos últimos 7 días
            var pagosSemana = await _context.Pagos
                .Where(p => p.PagoEstado
                         && p.PagoFecha >= inicioSemana
                         && p.PagoFecha < finManana
                         && p.Factura.FacturaEstado != EstadoFactura.Anulada)
                .ToListAsync();

            var labelsSemana = Enumerable.Range(0, 7)
                .Select(i => inicioSemana.AddDays(i))
                .ToList();

            ViewBag.LabelsSemana = JsonSerializer.Serialize(
                labelsSemana.Select(d => d.ToString("dd/MM")).ToList());

            ViewBag.DataSemana = JsonSerializer.Serialize(
                labelsSemana.Select(d =>
                    pagosSemana
                        .Where(p => p.PagoFecha.Date == d.Date)
                        .Sum(p => p.PagoMonto)
                ).ToList());

            // Pagos del mes actual
            var pagosMes = await _context.Pagos
                .Where(p => p.PagoEstado
                         && p.PagoFecha >= inicioMes
                         && p.PagoFecha < finManana
                         && p.Factura.FacturaEstado != EstadoFactura.Anulada)
                .ToListAsync();

            var diasMes = Enumerable.Range(1, hoy.Day)
                .Select(d => new DateTime(hoy.Year, hoy.Month, d))
                .ToList();

            ViewBag.LabelsMes = JsonSerializer.Serialize(
                diasMes.Select(d => d.Day.ToString()).ToList());

            ViewBag.DataMes = JsonSerializer.Serialize(
                diasMes.Select(d =>
                    pagosMes
                        .Where(p => p.PagoFecha.Date == d.Date)
                        .Sum(p => p.PagoMonto)
                ).ToList());

            // Pagos del año actual
            var pagosAnio = await _context.Pagos
                .Where(p => p.PagoEstado
                         && p.PagoFecha >= inicioAnio
                         && p.PagoFecha < finManana
                         && p.Factura.FacturaEstado != EstadoFactura.Anulada)
                .ToListAsync();

            var meses = Enumerable.Range(1, 12).ToList();
            var nombresMeses = new[]
            {
                "Ene", "Feb", "Mar", "Abr", "May", "Jun",
                "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"
            };

            ViewBag.LabelsAnio = JsonSerializer.Serialize(nombresMeses);

            ViewBag.DataAnio = JsonSerializer.Serialize(
                meses.Select(m =>
                    pagosAnio
                        .Where(p => p.PagoFecha.Month == m)
                        .Sum(p => p.PagoMonto)
                ).ToList());

            ViewBag.TotalSemana = pagosSemana.Sum(p => p.PagoMonto);
            ViewBag.TotalMes = pagosMes.Sum(p => p.PagoMonto);
            ViewBag.TotalAnio = pagosAnio.Sum(p => p.PagoMonto);

            return View(facturasPagadasDelDia);
        }

        // ── GET: /CorteCaja/CrearFactura ─────────────────────────────────────
        public async Task<IActionResult> CrearFactura()
        {
            var modelo = new CrearFacturaViewModel();
            await CargarCombos(modelo);
            return View(modelo);
        }

        // ── POST: /CorteCaja/CrearFactura ────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearFactura(CrearFacturaViewModel modelo)
        {
            // Las filas que el usuario agregó y dejó en blanco no son un error:
            // simplemente se descartan, junto con sus errores de validación.
            for (int i = 0; i < modelo.Lineas.Count; i++)
            {
                if (!modelo.Lineas[i].EstaVacia)
                    continue;

                foreach (var clave in ModelState.Keys
                             .Where(k => k.StartsWith($"Lineas[{i}]", StringComparison.Ordinal))
                             .ToList())
                {
                    ModelState.Remove(clave);
                }
            }

            if (!modelo.LineasConDatos.Any())
            {
                ModelState.AddModelError(string.Empty,
                    "Debe agregar al menos un servicio a la factura.");
            }

            // El método de pago se valida contra la base: si no existe o está
            // inactivo, el INSERT del pago fallaría por clave foránea.
            if (modelo.MetodoPagoId > 0 &&
                !await _context.MetodoPagos.AnyAsync(m =>
                    m.MetodoPagoId == modelo.MetodoPagoId && m.MetodoPagoEstado))
            {
                ModelState.AddModelError(nameof(modelo.MetodoPagoId),
                    "El método de pago seleccionado no está disponible.");
            }

            if (modelo.PacienteId > 0 &&
                !await _context.Pacientes.AnyAsync(p =>
                    p.PacienteId == modelo.PacienteId && p.PacienteEstado))
            {
                ModelState.AddModelError(nameof(modelo.PacienteId),
                    "El paciente seleccionado no existe o está inactivo.");
            }

            if (!ModelState.IsValid)
            {
                await CargarCombos(modelo);
                return View(modelo);
            }

            var detalles = new List<FacturaDetalle>();
            decimal subtotal = 0;

            foreach (var linea in modelo.LineasConDatos)
            {
                var descripcion = linea.Descripcion!.Trim();
                var precio = linea.PrecioUnitario;

                // Si la línea corresponde a un medicamento del catálogo, el precio
                // y la descripción se toman de la base y no de lo que llegó del
                // formulario, que el usuario puede manipular.
                if (linea.MedicamentoId is > 0)
                {
                    var medicamento = await _context.Medicamentos
                        .AsNoTracking()
                        .FirstOrDefaultAsync(m => m.MedicamentoId == linea.MedicamentoId.Value);

                    if (medicamento != null)
                    {
                        precio = medicamento.MedicamentoPrecio ?? 0;

                        descripcion =
                            $"{medicamento.MedicamentoNombre}" +
                            $"{(!string.IsNullOrWhiteSpace(medicamento.MedicamentoPresentacion) ? " — " + medicamento.MedicamentoPresentacion : "")}" +
                            $"{(!string.IsNullOrWhiteSpace(medicamento.MedicamentoConcentracion) ? " " + medicamento.MedicamentoConcentracion : "")}";
                    }
                }

                var totalLinea = Math.Max(0, (linea.Cantidad * precio) - linea.Descuento);
                subtotal += totalLinea;

                detalles.Add(new FacturaDetalle
                {
                    MedicamentoId = linea.MedicamentoId is > 0 ? linea.MedicamentoId : null,
                    DetalleDescripcion = descripcion,
                    DetalleCantidad = linea.Cantidad,
                    DetallePrecioUnitario = precio,
                    DetalleDescuento = linea.Descuento,
                    DetalleTotalLinea = totalLinea
                });
            }

            var facturaNumero = await _folioService.SiguienteNumeroFacturaAsync();

            var factura = new Factura
            {
                FacturaNumero = facturaNumero,
                PacienteId = modelo.PacienteId,
                CitaId = modelo.CitaId is > 0 ? modelo.CitaId : null,
                FacturaFecha = _reloj.Ahora,
                FacturaSubtotal = subtotal,
                FacturaDescuento = 0,
                FacturaImpuesto = 0,
                FacturaTotal = subtotal,
                FacturaEstado = EstadoFactura.Pagada,
                FacturaFechaRegistro = _reloj.Ahora
            };

            // Detalles y pago se cuelgan de la factura para que todo entre en un
            // unico SaveChanges, es decir en una unica transaccion.
            foreach (var d in detalles)
                factura.Detalles.Add(d);

            factura.Pagos.Add(new Pago
            {
                MetodoPagoId = modelo.MetodoPagoId,
                PagoMonto = subtotal,
                PagoReferencia = modelo.PagoReferencia?.Trim(),
                PagoFecha = _reloj.Ahora,
                PagoEstado = true
            });

            _context.Facturas.Add(factura);
            await _context.SaveChangesAsync();

            // El DTE se emite despues de que la venta ya esta guardada: si el
            // certificador falla, el cobro no se pierde y la factura queda
            // pendiente de autorizar.
            var fel = await EmitirDteAsync(factura.FacturaId);

            TempData[fel.RequiereAtencion ? "Error" : "Success"] =
                $"Factura {factura.FacturaNumero} creada. Total: Q {subtotal:0.00}. {fel.Mensaje}".Trim();

            return RedirectToAction(nameof(CrearFactura));
        }

        // ── GET: /CorteCaja/DetalleFactura/5 ─────────────────────────────────
        public async Task<IActionResult> DetalleFactura(int id)
        {
            var factura = await _context.Facturas
                .Include(f => f.Dte)
                .Include(f => f.Paciente)
                .Include(f => f.Cita)
                    .ThenInclude(c => c != null ? c.Medico : null)
                .Include(f => f.Detalles)
                .Include(f => f.Pagos)
                    .ThenInclude(p => p.MetodoPago)
                .FirstOrDefaultAsync(f => f.FacturaId == id);

            if (factura == null)
                return NotFound();

            return View(factura);
        }

        // ── Helper ────────────────────────────────────────────────────────────
        private async Task CargarCombos(CrearFacturaViewModel modelo)
        {
            var pacientes = await _context.Pacientes
                .AsNoTracking()
                .Where(p => p.PacienteEstado)
                .OrderBy(p => p.PacienteNombres)
                .Select(p => new
                {
                    p.PacienteId,
                    Nombre = p.PacienteNombres + " " + p.PacienteApellido,
                    Dpi = p.PacienteDPI ?? ""
                })
                .ToListAsync();

            var citas = await _context.Citas
                .AsNoTracking()
                .Include(c => c.Paciente)
                .Where(c => c.EstadoCita == EstadoCita.atendida)
                .OrderByDescending(c => c.CitaFechaInicio)
                .Select(c => new
                {
                    c.CitaId,
                    c.PacienteId,
                    PacienteNombre = c.Paciente.PacienteNombres + " " + c.Paciente.PacienteApellido,
                    c.CitaFechaInicio
                })
                .ToListAsync();

            modelo.MetodosPago = new SelectList(
                await _context.MetodoPagos
                    .AsNoTracking()
                    .Where(m => m.MetodoPagoEstado)
                    .OrderBy(m => m.MetodoPagoNombre)
                    .ToListAsync(),
                nameof(MetodoPago.MetodoPagoId),
                nameof(MetodoPago.MetodoPagoNombre),
                modelo.MetodoPagoId);

            modelo.PacientesJson = JsonSerializer.Serialize(
                pacientes.Select(p => new
                {
                    pacienteId = p.PacienteId,
                    texto = string.IsNullOrWhiteSpace(p.Dpi)
                        ? p.Nombre
                        : $"{p.Nombre} — DPI: {p.Dpi}"
                }));

            modelo.CitasJson = JsonSerializer.Serialize(
                citas.Select(c => new
                {
                    citaId = c.CitaId,
                    pacienteId = c.PacienteId,
                    pacienteNombre = c.PacienteNombre,
                    texto = $"{c.PacienteNombre} — {c.CitaFechaInicio:dd/MM/yyyy HH:mm}"
                }));

            modelo.MedicamentosJson = JsonSerializer.Serialize(
                await _context.Medicamentos
                    .AsNoTracking()
                    .Where(m => m.MedicamentoEstado)
                    .OrderBy(m => m.MedicamentoNombre)
                    .Select(m => new
                    {
                        medicamentoId = m.MedicamentoId,
                        medicamentoPrecio = m.MedicamentoPrecio ?? 0,
                        texto = m.MedicamentoNombre
                    })
                    .ToListAsync());
        }


        // GET: /CorteCaja/FacturasPendientes
        public async Task<IActionResult> FacturasPendientes()
        {
            var facturas = await _context.Facturas
                .Include(f => f.Paciente)
                .Include(f => f.Cita)
                    .ThenInclude(c => c!.Medico)
                .Include(f => f.Detalles)
                .Where(f => f.FacturaEstado == EstadoFactura.Emitida)
                .OrderBy(f => f.FacturaFecha)
                .ToListAsync();

            return View(facturas);
        }

        // POST: /CorteCaja/MarcarFacturaPagada
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> MarcarFacturaPagada(int facturaId, int? metodoPagoId)
        {
            var resultado = await _cobroService.RegistrarCobroAsync(
                facturaId,
                metodoPagoId,
                "Pago registrado desde facturas pendientes");

            if (resultado.Estado == ResultadoCobroEstado.FacturaNoEncontrada)
                return NotFound();

            if (resultado.EsError || resultado.Estado == ResultadoCobroEstado.YaEstabaPagada)
            {
                TempData["Error"] = resultado.Mensaje;
                return RedirectToAction(nameof(FacturasPendientes));
            }

            var fel = await EmitirDteAsync(facturaId);

            TempData[fel.RequiereAtencion ? "Error" : "Success"] =
                $"{resultado.Mensaje} {fel.Mensaje}".Trim();

            return RedirectToAction(nameof(Index), new
            {
                fecha = resultado.FechaPago.ToString("yyyy-MM-dd")
            });
        }

        // ── GET: /CorteCaja/Facturas ─────────────────────────────────────
        public async Task<IActionResult> Facturas(string? numero)
        {
            var query = _context.Facturas
                .Include(f => f.Dte)
                .Include(f => f.Paciente)
                .Include(f => f.Pagos)
                    .ThenInclude(p => p.MetodoPago)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(numero))
            {
                numero = numero.Trim();

                query = query.Where(f =>
                    f.FacturaNumero != null &&
                    f.FacturaNumero.Contains(numero));
            }

            var facturas = await query
                .OrderByDescending(f => f.FacturaFecha)
                .Take(100)
                .ToListAsync();

            ViewBag.Numero = numero;
            ViewBag.TotalFacturas = facturas.Count;

            return View(facturas);
        }


        // ── POST: /CorteCaja/ReintentarDte ──────────────────────
        // Para las facturas que quedaron sin autorizar porque el certificador no
        // respondio. Reintentar con el mismo XML es seguro: si ya quedo
        // certificada, FelService no emite un segundo documento.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ReintentarDte(int facturaId)
        {
            var resultado = await _felService.CertificarFacturaAsync(facturaId);

            if (resultado.Estado == ResultadoFelEstado.FacturaNoEncontrada)
                return NotFound();

            TempData[resultado.RequiereAtencion ? "Error" : "Success"] = resultado.Mensaje;

            return RedirectToAction(nameof(DetalleFactura), new { id = facturaId });
        }

        // ── POST: /CorteCaja/AnularFactura ──────────────────────
        // Anular una factura con DTE autorizado no es borrarla: hay que pedirle a
        // la SAT que la anule, con motivo. Hasta que la SAT lo acepte, la factura
        // sigue vigente.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AnularFactura(int facturaId, string motivo)
        {
            var resultado = await _felService.AnularFacturaAsync(facturaId, motivo);

            if (resultado.Estado == ResultadoFelEstado.FacturaNoEncontrada)
                return NotFound();

            // Solo se registra la anulación consumada. Un intento rechazado por
            // la SAT deja la factura vigente, y anotarlo como anulada mentiría.
            if (resultado.Estado == ResultadoFelEstado.Anulado)
            {
                var numero = await _context.Facturas
                    .Where(f => f.FacturaId == facturaId)
                    .Select(f => f.FacturaNumero)
                    .FirstOrDefaultAsync();

                _auditoria.Registrar(
                    AccionAuditoria.Anular,
                    "Factura",
                    facturaId.ToString(),
                    $"Anuló ante la SAT la factura {numero}. Motivo: {motivo}");

                await _context.SaveChangesAsync();
            }

            TempData[resultado.Estado == ResultadoFelEstado.Anulado ? "Success" : "Error"] =
                resultado.Mensaje;

            return RedirectToAction(nameof(DetalleFactura), new { id = facturaId });
        }

        /// <summary>
        /// Emite el DTE y traduce cualquier falla inesperada en un aviso, en vez de
        /// tumbar la pagina: en ese punto la venta ya esta cobrada y guardada.
        /// </summary>
        private async Task<ResultadoFel> EmitirDteAsync(int facturaId)
        {
            if (!_felService.Habilitado)
                return new ResultadoFel(ResultadoFelEstado.Deshabilitado, string.Empty);

            try
            {
                return await _felService.CertificarFacturaAsync(facturaId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Fallo inesperado al emitir el DTE de la factura {FacturaId}.", facturaId);

                return new ResultadoFel(
                    ResultadoFelEstado.Pendiente,
                    "La factura quedo pendiente de autorizar ante la SAT. " +
                    "Reintente desde el detalle de la factura.");
            }
        }

        // ── GET: /CorteCaja/FacturaImprimir/5 ─────────────────────────────
        public async Task<IActionResult> FacturaImprimir(int id)
        {
            var factura = await _context.Facturas
                .Include(f => f.Dte)
                .Include(f => f.Paciente)
                .Include(f => f.Cita)
                    .ThenInclude(c => c!.Medico)
                .Include(f => f.Detalles)
                .Include(f => f.Pagos)
                    .ThenInclude(p => p.MetodoPago)
                .FirstOrDefaultAsync(f => f.FacturaId == id);

            if (factura == null)
                return NotFound();

            return View(factura);
        }




    }
}