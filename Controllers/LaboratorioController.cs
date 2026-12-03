using CIVS.Data;
using CIVS.Models;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using CIVS.Services.Interfaces;
using System.Text.Json;

namespace CIVS.Controllers
{
    [Authorize(Roles = RolesSistema.EquipoLaboratorio)]
    public class LaboratorioController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IFolioService _folioService;

        private readonly IFacturacionService _facturacion;

        private readonly IRelojClinica _reloj;

        public LaboratorioController(AppDbContext context, IFolioService folioService,
            IFacturacionService facturacion,
            IRelojClinica reloj)
        {
            _context = context;
            _folioService = folioService;
            _facturacion = facturacion;
            _reloj = reloj;
        }

        // ── GET: /Laboratorio ────────────────────────────────────────────────
        public async Task<IActionResult> Index(string? q)
        {
            var query = _context.OrdenExamenes
                .Include(o => o.Examen)
                .Include(o => o.Consulta)
                    .ThenInclude(c => c.Cita)
                        .ThenInclude(ci => ci.Paciente)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(q))
            {
                var texto = q.Trim();

                var palabras = texto.Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                );

                foreach (var palabra in palabras)
                {
                    var termino = palabra;

                    query = query.Where(o =>
                        EF.Functions.Like(o.Examen.ExamenNombre ?? "", $"%{termino}%") ||
                        EF.Functions.Like(o.Consulta.Cita.Paciente.PacienteNombres ?? "", $"%{termino}%") ||
                        EF.Functions.Like(o.Consulta.Cita.Paciente.PacienteApellido ?? "", $"%{termino}%") ||
                        EF.Functions.Like(
                            ((o.Consulta.Cita.Paciente.PacienteNombres ?? "") + " " +
                             (o.Consulta.Cita.Paciente.PacienteApellido ?? "")),
                            $"%{termino}%") ||
                        EF.Functions.Like(o.Consulta.Cita.Paciente.PacienteDPI ?? "", $"%{termino}%")
                    );
                }
            }

            var ordenes = await query
                .OrderByDescending(o => o.OrdenFecha)
                .ToListAsync();

            ViewBag.Q = q;
            return View(ordenes);
        }

        // ── GET: /Laboratorio/CrearOrden ─────────────────────────────────────
        public async Task<IActionResult> CrearOrden()
        {
            await CargarCombos();
            return View();
        }

        // ── POST: /Laboratorio/CrearOrden ────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearOrden(CrearOrdenExamenViewModel orden)
        {
            try
            {
                // Antes se enlazaba la entidad OrdenExamen completa, con sus
                // propiedades de navegación, y había que anularlas a mano.
                if (orden.ConsultaId > 0)
                {
                    var consultaExiste = await _context.Consultas
                        .AnyAsync(c => c.ConsultaId == orden.ConsultaId && c.ConsultaEstado);

                    if (!consultaExiste)
                        ModelState.AddModelError("ConsultaId", "La consulta seleccionada no existe o está inactiva.");
                }

                if (orden.ExamenId > 0)
                {
                    var examenExiste = await _context.Examenes
                        .AnyAsync(e => e.ExamenId == orden.ExamenId && e.ExamenEstado);

                    if (!examenExiste)
                        ModelState.AddModelError("ExamenId", "El examen seleccionado no existe o está inactivo.");
                }

                if (!ModelState.IsValid)
                {
                    await CargarCombos(orden.ConsultaId, orden.ExamenId);
                    TempData["Error"] = "Por favor corrige los errores en el formulario.";
                    return View(orden);
                }

                var ordenNueva = new OrdenExamen
                {
                    ConsultaId = orden.ConsultaId,
                    ExamenId = orden.ExamenId,
                    ResultadoTexto = orden.ResultadoTexto?.Trim()
                };

                ordenNueva.OrdenEstado = EstadoOrdenExamen.Solicitado;
                ordenNueva.OrdenFecha = _reloj.Ahora;
                ordenNueva.ResultadoFecha = null;

                _context.OrdenExamenes.Add(ordenNueva);
                await _context.SaveChangesAsync();

                TempData["Success"] = $"Orden de examen #{ordenNueva.OrdenExamenId} creada exitosamente.";
                return RedirectToAction(nameof(Index));
            }
            catch (DbUpdateException ex)
            {
                var mensajeError = ex.InnerException?.Message ?? ex.Message;
                TempData["Error"] = $"Error de base de datos: {mensajeError}";
                await CargarCombos(orden.ConsultaId, orden.ExamenId);
                return View(orden);
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Error inesperado: {ex.Message}";
                await CargarCombos(orden.ConsultaId, orden.ExamenId);
                return View(orden);
            }
        }

        // ── GET: /Laboratorio/Detalle/5 ──────────────────────────────────────
        public async Task<IActionResult> Detalle(int id)
        {
            var orden = await _context.OrdenExamenes
                .Include(o => o.Examen)
                .Include(o => o.OrdenDetalles)
                .Include(o => o.Consulta)
                    .ThenInclude(c => c.Cita)
                        .ThenInclude(ci => ci.Paciente)
                .Include(o => o.Consulta)
                    .ThenInclude(c => c.Cita)
                        .ThenInclude(ci => ci.Medico)
                .FirstOrDefaultAsync(o => o.OrdenExamenId == id);

            if (orden == null)
                return NotFound();

            return View(orden);
        }

        // ── POST: /Laboratorio/CambiarEstado ────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CambiarEstado(int id, EstadoOrdenExamen estado)
        {
            var orden = await _context.OrdenExamenes.FindAsync(id);

            if (orden == null)
                return NotFound();

            orden.OrdenEstado = estado;

            if (estado == EstadoOrdenExamen.Entregado)
                orden.ResultadoFecha = _reloj.Ahora;

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Estado actualizado a: {estado}.";
            return RedirectToAction(nameof(Detalle), new { id });
        }

        // ── GET: /Laboratorio/CrearExamen ────────────────────────────────────
        public IActionResult CrearExamen()
        {
            return View();
        }

        // ── POST: /Laboratorio/CrearExamen ───────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearExamen(CrearExamenViewModel examen)
        {
            var nombre = examen.ExamenNombre?.Trim() ?? string.Empty;

            bool nombreExiste = await _context.Examenes
                .AnyAsync(e => e.ExamenNombre == nombre);

            if (nombreExiste)
            {
                ModelState.AddModelError(
                    nameof(examen.ExamenNombre),
                    "Ya existe un examen registrado con ese nombre.");
            }

            if (!ModelState.IsValid)
                return View(examen);

            _context.Examenes.Add(new Examen
            {
                ExamenNombre = nombre,
                ExamenDescripcion = examen.ExamenDescripcion?.Trim(),
                ExamenPrecio = examen.ExamenPrecio,
                ExamenEstado = true,
                ExamenFechaRegistro = _reloj.Ahora
            });

            await _context.SaveChangesAsync();

            TempData["Success"] = $"Examen '{nombre}' registrado exitosamente.";
            return RedirectToAction(nameof(CrearExamen));
        }

        // ── GET: /Laboratorio/CrearReceta ────────────────────────────────────
        public async Task<IActionResult> CrearReceta()
        {
            await CargarConsultas();
            await CargarMedicamentosJson();
            return View();
        }

        // ── POST: /Laboratorio/CrearReceta ───────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearReceta(CrearRecetaLaboratorioViewModel modelo)
        {
            // Las filas sin medicamento se descartan junto con sus errores.
            for (int i = 0; i < modelo.Medicamentos.Count; i++)
            {
                if (!modelo.Medicamentos[i].EstaVacia)
                    continue;

                foreach (var clave in ModelState.Keys
                             .Where(k => k.StartsWith($"Medicamentos[{i}]", StringComparison.Ordinal))
                             .ToList())
                {
                    ModelState.Remove(clave);
                }
            }

            var lineas = modelo.MedicamentosConDatos.ToList();

            if (!lineas.Any())
            {
                ModelState.AddModelError("", "Debe agregar al menos un medicamento válido a la receta.");
                TempData["Error"] = "Debe agregar al menos un medicamento válido a la receta.";
                await CargarConsultas(modelo.ConsultaId);
                await CargarMedicamentosJson();
                return View(modelo);
            }

            if (modelo.ConsultaId > 0)
            {
                var consultaExiste = await _context.Consultas
                    .AnyAsync(c => c.ConsultaId == modelo.ConsultaId && c.ConsultaEstado);

                if (!consultaExiste)
                {
                    ModelState.AddModelError("", "La consulta seleccionada no existe o está inactiva.");
                }
            }

            var idsRecetados = lineas.Select(l => l.MedicamentoId).Distinct().ToList();

            var idsValidos = await _context.Medicamentos
                .Where(m => idsRecetados.Contains(m.MedicamentoId) && m.MedicamentoEstado)
                .Select(m => m.MedicamentoId)
                .ToListAsync();

            if (idsValidos.Count != idsRecetados.Count)
            {
                ModelState.AddModelError("", "Uno o más medicamentos seleccionados no existen o están inactivos.");
            }

            if (!ModelState.IsValid)
            {
                TempData["Error"] = string.Join(" ", ModelState.Values
                    .SelectMany(v => v.Errors)
                    .Select(e => e.ErrorMessage)
                    .Where(m => !string.IsNullOrWhiteSpace(m)));

                await CargarConsultas(modelo.ConsultaId);
                await CargarMedicamentosJson();
                return View(modelo);
            }

            // EnableRetryOnFailure impide abrir transacciones a mano: se delega la
            // ejecución en la estrategia de reintentos. Sin esto, CrearReceta fallaba
            // siempre con "SqlServerRetryingExecutionStrategy does not support
            // user-initiated transactions".
            var estrategia = _context.Database.CreateExecutionStrategy();

            try
            {
                return await estrategia.ExecuteAsync<IActionResult>(async () =>
                {
                _context.ChangeTracker.Clear();

                await using var transaction = await _context.Database.BeginTransactionAsync();

                var receta = new Receta
                {
                    ConsultaId = modelo.ConsultaId,
                    RecetaObservaciones = modelo.RecetaObservaciones?.Trim(),
                    RecetaFechaEmision = _reloj.Ahora,
                    RecetaEstado = true
                };

                // Cada línea conserva SU posología: al viajar como objeto, la dosis
                // no puede desplazarse de un medicamento a otro.
                foreach (var linea in lineas)
                {
                    receta.RecetaDetalles.Add(new RecetaDetalle
                    {
                        MedicamentoId = linea.MedicamentoId,
                        Dosis = linea.Dosis?.Trim(),
                        Frecuencia = linea.Frecuencia?.Trim(),
                        Duracion = linea.Duracion?.Trim(),
                        Indicaciones = linea.Indicaciones?.Trim()
                    });
                }

                _context.Recetas.Add(receta);
                await _context.SaveChangesAsync();

                await _facturacion.AgregarRecetaAFacturaPendienteAsync(receta.RecetaId);

                await transaction.CommitAsync();

                TempData["Success"] = "Receta médica creada exitosamente. También se generó una factura pendiente en Corte de Caja.";
                return RedirectToAction(nameof(CrearReceta));
                });
            }
            catch (DbUpdateException ex)
            {
                var mensajeError = ex.InnerException?.Message ?? ex.Message;
                TempData["Error"] = $"Error de base de datos al crear la receta: {mensajeError}";

                await CargarConsultas(modelo.ConsultaId);
                await CargarMedicamentosJson();
                return View(modelo);
            }
            catch (Exception ex)
            {
                TempData["Error"] = $"Error inesperado al crear la receta: {ex.Message}";

                await CargarConsultas(modelo.ConsultaId);
                await CargarMedicamentosJson();
                return View(modelo);
            }
        }

        // ── Helpers de combos ────────────────────────────────────────────────
        private async Task CargarCombos(int? consultaId = null, int? examenId = null)
        {
            var consultas = await _context.Consultas
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Paciente)
                .Where(c => c.ConsultaEstado)
                .OrderByDescending(c => c.ConsultaFechaRegistro)
                .ToListAsync();

            var examenes = await _context.Examenes
                .Where(e => e.ExamenEstado)
                .OrderBy(e => e.ExamenNombre)
                .ToListAsync();

            var consultasLista = consultas.Select(c => new
            {
                c.ConsultaId,
                Descripcion = $"{c.Cita.Paciente.PacienteNombres} {c.Cita.Paciente.PacienteApellido} — {c.ConsultaFechaRegistro:dd/MM/yyyy}"
            }).ToList();

            ViewBag.Consultas = new SelectList(consultasLista, "ConsultaId", "Descripcion", consultaId);
            ViewBag.Examenes = new SelectList(examenes, nameof(Examen.ExamenId), nameof(Examen.ExamenNombre), examenId);

            ViewBag.ConsultasJson = System.Text.Json.JsonSerializer.Serialize(
                consultasLista.Select(c => new
                {
                    consultaId = c.ConsultaId,
                    texto = c.Descripcion
                })
            );

            ViewBag.ExamenesJson = System.Text.Json.JsonSerializer.Serialize(
                examenes.Select(e => new
                {
                    examenId = e.ExamenId,
                    texto = e.ExamenNombre
                })
            );
        }

        private async Task CargarConsultas(int? seleccionado = null)
        {
            var consultas = await _context.Consultas
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Paciente)
                .Where(c => c.ConsultaEstado)
                .OrderByDescending(c => c.ConsultaFechaRegistro)
                .ToListAsync();

            var consultasLista = consultas.Select(c => new
            {
                c.ConsultaId,
                Descripcion = $"{c.Cita.Paciente.PacienteNombres} {c.Cita.Paciente.PacienteApellido} — {c.ConsultaFechaRegistro:dd/MM/yyyy}"
            }).ToList();

            ViewBag.Consultas = new SelectList(consultasLista, "ConsultaId", "Descripcion", seleccionado);

            ViewBag.ConsultasJson = System.Text.Json.JsonSerializer.Serialize(
                consultasLista.Select(c => new
                {
                    consultaId = c.ConsultaId,
                    texto = c.Descripcion
                })
            );
        }

        private async Task CargarMedicamentosJson()
        {
            var medicamentos = await _context.Medicamentos
                .Where(m => m.MedicamentoEstado)
                .OrderBy(m => m.MedicamentoNombre)
                .Select(m => new
                {
                    medicamentoId = m.MedicamentoId,
                    medicamentoNombre = m.MedicamentoNombre,
                    medicamentoPresentacion = m.MedicamentoPresentacion,
                    medicamentoConcentracion = m.MedicamentoConcentracion,
                    medicamentoPrecio = m.MedicamentoPrecio ?? 0,
                    texto = m.MedicamentoNombre +
                            (m.MedicamentoPresentacion != null && m.MedicamentoPresentacion != "" ? " — " + m.MedicamentoPresentacion : "") +
                            (m.MedicamentoConcentracion != null && m.MedicamentoConcentracion != "" ? " " + m.MedicamentoConcentracion : "")
                })
                .ToListAsync();

            ViewBag.MedicamentosJson = System.Text.Json.JsonSerializer.Serialize(medicamentos);
        }


    }
}