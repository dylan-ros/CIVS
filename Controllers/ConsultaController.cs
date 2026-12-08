using CIVS.Data;
using CIVS.Models;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using CIVS.Services.Fel;
using CIVS.Services.Interfaces;

namespace CIVS.Controllers
{
    [Authorize]
    public class ConsultaController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ICobroService _cobroService;
        private readonly IFolioService _folioService;

        private readonly IRelojClinica _reloj;

        private readonly IFacturacionService _facturacion;

        private readonly IFelService _felService;
        private readonly IAuditoriaService _auditoria;
        private readonly ILogger<ConsultaController> _logger;

        public ConsultaController(
            AppDbContext context,
            ICobroService cobroService,
            IFolioService folioService,
            IRelojClinica reloj,
            IFacturacionService facturacion,
            IFelService felService,
            IAuditoriaService auditoria,
            ILogger<ConsultaController> logger)
        {
            _context = context;
            _cobroService = cobroService;
            _folioService = folioService;
            _reloj = reloj;
            _facturacion = facturacion;
            _felService = felService;
            _auditoria = auditoria;
            _logger = logger;
        }

        /// <summary>
        /// Emite el DTE de una factura ya cobrada. Se llama fuera de la
        /// transaccion del cobro: una falla del certificador no puede dejar el
        /// dinero sin registrar, y una factura sin DTE se puede reintentar desde
        /// Corte de Caja.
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
                    "Reintente desde Corte de Caja.");
            }
        }

        /// <summary>
        /// Junta los errores de validación en un solo mensaje. Estas acciones no
        /// tienen vista propia: vuelven al detalle de la consulta, así que el
        /// error viaja por TempData.
        /// </summary>
        private string ErroresDeValidacion()
        {
            return string.Join(" ", ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => e.ErrorMessage)
                .Where(m => !string.IsNullOrWhiteSpace(m)));
        }

        // ── Hora local Guatemala ─────────────────────────────────────────────
        // Importante para Azure: evita comparar citas contra UTC.
        // La hora ahora la provee IRelojClinica: antes este helper estaba
        // duplicado en tres controladores.
        private DateTime HoraGuatemala() => _reloj.Ahora;

        /// <summary>
        /// Nombre del paciente de una cita, para que la bitácora diga a quién
        /// se atendió y no solo un número de consulta.
        /// </summary>
        private async Task<string> DescribirPacienteDeCitaAsync(int citaId)
        {
            var nombre = await _context.Citas
                .AsNoTracking()
                .Where(c => c.CitaId == citaId)
                .Select(c => c.Paciente!.PacienteNombres + " " + c.Paciente.PacienteApellido)
                .FirstOrDefaultAsync();

            return string.IsNullOrWhiteSpace(nombre) ? $"la cita {citaId}" : nombre;
        }

        // ── GET: /Consulta/IniciarConsulta?citaId=5 ──────────────────────────
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> IniciarConsulta(int citaId)
        {
            var cita = await _context.Citas
                .Include(c => c.Paciente)
                .Include(c => c.Medico)
                    .ThenInclude(m => m.Especialidad)
                .FirstOrDefaultAsync(c => c.CitaId == citaId);

            if (cita == null)
                return NotFound();

            if (cita.EstadoCita == EstadoCita.cancelada)
            {
                TempData["Error"] = "No se puede iniciar una consulta de una cita cancelada.";
                return RedirectToAction("Index", "Cita");
            }

            if (cita.EstadoCita == EstadoCita.noAsistio)
            {
                TempData["Error"] = "No se puede iniciar una consulta de una cita marcada como no asistió.";
                return RedirectToAction("Index", "Cita");
            }

            // Si ya tiene consulta → ir directo al detalle.
            var consultaExistente = await _context.Consultas
                .FirstOrDefaultAsync(c => c.CitaId == citaId);

            if (consultaExistente != null)
            {
                return RedirectToAction(nameof(Detalle), new { id = consultaExistente.ConsultaId });
            }

            // Validar horario: solo el médico debe respetar ventana de atención.
            // Administrador puede entrar para soporte/corrección.
            if (User.IsInRole(RolesSistema.Medico) && !User.IsInRole(RolesSistema.Administrador))
            {
                var ahora = HoraGuatemala();
                var margenAntes = cita.CitaFechaInicio.AddMinutes(-10);

                // Se deja margen de 30 minutos después de la hora fin para evitar que
                // una cita recién terminada bloquee el acceso por diferencia de segundos/minutos.
                var margenDespues = cita.CitaFechafin.AddMinutes(30);

                if (ahora < margenAntes)
                {
                    TempData["Error"] =
                        $"Esta cita empieza a las {cita.CitaFechaInicio:HH:mm}. " +
                        "Podrás acceder 10 minutos antes.";

                    return RedirectToAction("Index", "Cita");
                }

                if (ahora > margenDespues)
                {
                    TempData["Error"] =
                        $"El horario de esta cita ya finalizó. Hora actual del sistema: {ahora:HH:mm}.";

                    return RedirectToAction("Index", "Cita");
                }
            }

            // Cambiar estado a Atendida.
            cita.EstadoCita = EstadoCita.atendida;
            await _context.SaveChangesAsync();

            // Historial del paciente (últimas 5 consultas).
            var historial = await _context.Consultas
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Medico)
                .Where(c => c.Cita.PacienteId == cita.PacienteId)
                .OrderByDescending(c => c.ConsultaFechaRegistro)
                .Take(5)
                .ToListAsync();

            ViewBag.Cita = cita;
            ViewBag.Historial = historial;
            ViewBag.AhoraGuatemala = HoraGuatemala();

            return View();
        }

        // ── POST: /Consulta/IniciarConsulta ───────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> IniciarConsulta(IniciarConsultaViewModel modelo)
        {
            var CitaId = modelo.CitaId;

            var cita = await _context.Citas
                .FirstOrDefaultAsync(c => c.CitaId == CitaId);

            if (cita == null)
                return NotFound();

            if (cita.EstadoCita == EstadoCita.cancelada || cita.EstadoCita == EstadoCita.noAsistio)
            {
                TempData["Error"] = "No se puede registrar consulta para una cita cancelada o marcada como no asistió.";
                return RedirectToAction("Index", "Cita");
            }

            var consultaExistente = await _context.Consultas
                .FirstOrDefaultAsync(c => c.CitaId == CitaId);

            if (consultaExistente != null)
            {
                return RedirectToAction(nameof(Detalle), new { id = consultaExistente.ConsultaId });
            }

            // La validación va después de los chequeos de la cita para no perder
            // el contexto: si la cita ya no admite consulta, eso manda.
            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(IniciarConsulta), new { citaId = CitaId });
            }

            var ahora = HoraGuatemala();

            var consulta = new Consulta
            {
                CitaId = CitaId,
                ConsultaSignosVitales = modelo.ConsultaSignosVitales.Trim(),
                ConsultaNotasClinicas = modelo.ConsultaNotasClinicas.Trim(),
                ConsultaPlanTratamiento = modelo.ConsultaPlanTratamiento.Trim(),
                ConsultaEstado = true,
                ConsultaFechaRegistro = ahora
            };

            cita.EstadoCita = EstadoCita.atendida;

            _context.Consultas.Add(consulta);
            await _context.SaveChangesAsync();

            // Dos guardados: el id de la consulta no existe hasta el primero.
            _auditoria.Registrar(
                AccionAuditoria.Crear,
                "Consulta",
                consulta.ConsultaId.ToString(),
                $"Inició la consulta de {await DescribirPacienteDeCitaAsync(CitaId)}.");

            await _context.SaveChangesAsync();

            TempData["Success"] = "Consulta iniciada.";
            return RedirectToAction(nameof(Detalle), new { id = consulta.ConsultaId });
        }

        // ── GET: /Consulta/Detalle/5 ──────────────────────────────────────────
        [Authorize(Roles = RolesSistema.EquipoClinico)]
        public async Task<IActionResult> Detalle(int id)
        {
            var consulta = await _context.Consultas
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Paciente)
                .Include(c => c.Cita)
                    .ThenInclude(ci => ci.Medico)
                        .ThenInclude(m => m.Especialidad)
                .FirstOrDefaultAsync(c => c.ConsultaId == id);

            if (consulta == null)
                return NotFound();

            var factura = await _context.Facturas
                .FirstOrDefaultAsync(f => f.CitaId == consulta.CitaId);

            ViewBag.FacturaId = factura?.FacturaId;
            ViewBag.FacturaEstado = factura?.FacturaEstado;
            ViewBag.AhoraGuatemala = HoraGuatemala();

            var diagnosticos = await _context.ConsultaDiagnosticos
                .Include(cd => cd.Diagnostico)
                .Where(cd => cd.ConsultaId == id)
                .ToListAsync();

            var recetas = await _context.Recetas
                .Include(r => r.RecetaDetalles)
                    .ThenInclude(rd => rd.Medicamento)
                .Where(r => r.ConsultaId == id)
                .ToListAsync();

            var ordenes = await _context.OrdenExamenes
                .Include(o => o.Examen)
                .Where(o => o.ConsultaId == id)
                .ToListAsync();

            ViewBag.DiagnosticosJson = System.Text.Json.JsonSerializer.Serialize(
                await _context.Diagnosticos
                    .Where(d => d.DiagnosticoEstado)
                    .Select(d => new
                    {
                        id = d.DiagnosticoId,
                        codigo = d.DiagnosticoCodigo,
                        nombre = d.DiagnosticoNombre
                    })
                    .ToListAsync(),
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
                });

            ViewBag.MedicamentosJson = System.Text.Json.JsonSerializer.Serialize(
                await _context.Medicamentos
                    .Where(m => m.MedicamentoEstado)
                    .Select(m => new
                    {
                        id = m.MedicamentoId,
                        nombre = m.MedicamentoNombre,
                        presentacion = m.MedicamentoPresentacion,
                        concentracion = m.MedicamentoConcentracion
                    })
                    .ToListAsync(),
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
                });

            ViewBag.Examenes = new SelectList(
                await _context.Examenes
                    .Where(e => e.ExamenEstado)
                    .OrderBy(e => e.ExamenNombre)
                    .ToListAsync(),
                nameof(Examen.ExamenId),
                nameof(Examen.ExamenNombre));

            ViewBag.MedicosSeguimiento = new SelectList(
                await _context.Medicos
                    .Include(m => m.Especialidad)
                    .Where(m => m.MedicoEstado)
                    .OrderBy(m => m.MedicoNombres)
                    .Select(m => new
                    {
                        m.MedicoId,
                        Nombre = $"Dr. {m.MedicoNombres} {m.MedicoApellidos} — {m.Especialidad!.EspecialidadNombre}"
                    })
                    .ToListAsync(),
                "MedicoId",
                "Nombre");

            ViewBag.Diagnosticos = diagnosticos;
            ViewBag.Recetas = recetas;
            ViewBag.Ordenes = ordenes;

            return View(consulta);
        }

        // ── POST: /Consulta/AgregarDiagnostico ───────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> AgregarDiagnostico(AgregarDiagnosticoViewModel modelo)
        {
            var consultaExiste = await _context.Consultas
                .AnyAsync(c => c.ConsultaId == modelo.ConsultaId);

            if (!consultaExiste)
                return NotFound();

            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            // El diagnóstico se valida contra el catálogo: si no existe, el INSERT
            // fallaría por clave foránea con un error de SQL sin explicación.
            var diagnosticoExiste = await _context.Diagnosticos
                .AnyAsync(d => d.DiagnosticoId == modelo.DiagnosticoId);

            if (!diagnosticoExiste)
            {
                TempData["Error"] = "El diagnóstico seleccionado no existe.";
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            bool yaEstaba = await _context.ConsultaDiagnosticos
                .AnyAsync(cd => cd.ConsultaId == modelo.ConsultaId
                             && cd.DiagnosticoId == modelo.DiagnosticoId);

            if (yaEstaba)
            {
                TempData["Error"] = "Ese diagnóstico ya está registrado en la consulta.";
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            _context.ConsultaDiagnosticos.Add(new ConsultaDiagnostico
            {
                ConsultaId = modelo.ConsultaId,
                DiagnosticoId = modelo.DiagnosticoId,
                EsPrincipal = modelo.EsPrincipal
            });

            var diagnostico = await _context.Diagnosticos
                .AsNoTracking()
                .Where(d => d.DiagnosticoId == modelo.DiagnosticoId)
                .Select(d => d.DiagnosticoCodigo + " " + d.DiagnosticoNombre)
                .FirstOrDefaultAsync();

            _auditoria.Registrar(
                AccionAuditoria.Actualizar,
                "Consulta",
                modelo.ConsultaId.ToString(),
                $"Agregó el diagnóstico {diagnostico ?? modelo.DiagnosticoId.ToString()}" +
                (modelo.EsPrincipal ? " como principal." : "."));

            await _context.SaveChangesAsync();

            TempData["Success"] = "Diagnóstico agregado.";
            return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
        }

        // ── POST: /Consulta/EliminarDiagnostico ──────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> EliminarDiagnostico(
            int consultaDiagnosticoId,
            int consultaId)
        {
            var cd = await _context.ConsultaDiagnosticos.FindAsync(consultaDiagnosticoId);

            if (cd != null)
            {
                var quitado = await _context.Diagnosticos
                    .AsNoTracking()
                    .Where(d => d.DiagnosticoId == cd.DiagnosticoId)
                    .Select(d => d.DiagnosticoCodigo + " " + d.DiagnosticoNombre)
                    .FirstOrDefaultAsync();

                _context.ConsultaDiagnosticos.Remove(cd);

                _auditoria.Registrar(
                    AccionAuditoria.Actualizar,
                    "Consulta",
                    consultaId.ToString(),
                    $"Quitó el diagnóstico {quitado ?? cd.DiagnosticoId.ToString()}.");

                await _context.SaveChangesAsync();
            }

            return RedirectToAction(nameof(Detalle), new { id = consultaId });
        }

        // ── POST: /Consulta/GenerarReceta ─────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> GenerarReceta(GenerarRecetaViewModel modelo)
        {
            var consultaExiste = await _context.Consultas
                .AnyAsync(c => c.ConsultaId == modelo.ConsultaId);

            if (!consultaExiste)
                return NotFound();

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
                TempData["Error"] = "Debe agregar al menos un medicamento.";
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            // Todos los medicamentos recetados tienen que existir y estar activos.
            var idsRecetados = lineas.Select(l => l.MedicamentoId).Distinct().ToList();

            var idsValidos = await _context.Medicamentos
                .Where(m => idsRecetados.Contains(m.MedicamentoId) && m.MedicamentoEstado)
                .Select(m => m.MedicamentoId)
                .ToListAsync();

            if (idsValidos.Count != idsRecetados.Count)
            {
                TempData["Error"] = "Uno o más medicamentos seleccionados no existen o están inactivos.";
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            var receta = new Receta
            {
                ConsultaId = modelo.ConsultaId,
                RecetaObservaciones = modelo.RecetaObservaciones?.Trim(),
                RecetaFechaEmision = HoraGuatemala(),
                RecetaEstado = true
            };

            // Cada línea conserva SU dosis: al venir como objeto, la posología no
            // puede desplazarse de un medicamento a otro.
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

            // Un solo guardado: receta y detalles entran juntos o no entra nada.
            _context.Recetas.Add(receta);

            _auditoria.Registrar(
                AccionAuditoria.Crear,
                "Receta",
                null,
                $"Generó una receta de {receta.RecetaDetalles.Count} medicamento(s) " +
                $"en la consulta {modelo.ConsultaId}.");

            await _context.SaveChangesAsync();

            TempData["Success"] = "Receta generada exitosamente.";
            return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
        }

        // ── POST: /Consulta/GenerarOrden ──────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> GenerarOrden(GenerarOrdenViewModel modelo)
        {
            var consultaExiste = await _context.Consultas
                .AnyAsync(c => c.ConsultaId == modelo.ConsultaId);

            if (!consultaExiste)
                return NotFound();

            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            var examenExiste = await _context.Examenes
                .AnyAsync(e => e.ExamenId == modelo.ExamenId && e.ExamenEstado);

            if (!examenExiste)
            {
                TempData["Error"] = "Debe seleccionar un examen válido.";
                return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
            }

            _context.OrdenExamenes.Add(new OrdenExamen
            {
                ConsultaId = modelo.ConsultaId,
                ExamenId = modelo.ExamenId,
                OrdenFecha = HoraGuatemala(),
                OrdenEstado = EstadoOrdenExamen.Solicitado,
                ResultadoTexto = modelo.Observaciones?.Trim()
            });

            var examen = await _context.Examenes
                .AsNoTracking()
                .Where(e => e.ExamenId == modelo.ExamenId)
                .Select(e => e.ExamenNombre)
                .FirstOrDefaultAsync();

            _auditoria.Registrar(
                AccionAuditoria.Crear,
                "OrdenExamen",
                null,
                $"Pidió el examen {examen ?? modelo.ExamenId.ToString()} " +
                $"en la consulta {modelo.ConsultaId}.");

            await _context.SaveChangesAsync();

            TempData["Success"] = "Orden de examen generada.";
            return RedirectToAction(nameof(Detalle), new { id = modelo.ConsultaId });
        }

        // ── POST: /Consulta/AgendarSeguimiento ────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> AgendarSeguimiento(AgendarSeguimientoViewModel modelo)
        {
            var ConsultaId = modelo.ConsultaId;
            var PacienteId = modelo.PacienteId;
            var MedicoId = modelo.MedicoId;
            var FechaInicio = modelo.FechaInicio;
            var FechaFin = modelo.FechaFin;
            var Motivo = modelo.Motivo;

            var consultaExiste = await _context.Consultas.AnyAsync(c => c.ConsultaId == ConsultaId);
            if (!consultaExiste)
                return NotFound();

            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
            }

            var medicoActivo = await _context.Medicos
                .AnyAsync(m => m.MedicoId == MedicoId && m.MedicoEstado);

            if (!medicoActivo)
            {
                TempData["Error"] = "El médico seleccionado no existe o está inactivo.";
                return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
            }

            var ahora = HoraGuatemala();

            if (FechaInicio <= ahora)
            {
                TempData["Error"] = "La fecha de seguimiento debe ser futura.";
                return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
            }

            if (FechaFin <= FechaInicio)
            {
                TempData["Error"] = "La hora de fin debe ser mayor que la hora de inicio.";
                return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
            }

            bool choque = await _context.Citas.AnyAsync(c =>
                c.MedicoId == MedicoId &&
                c.EstadoCita != EstadoCita.cancelada &&
                c.CitaFechaInicio < FechaFin &&
                c.CitaFechafin > FechaInicio);

            if (choque)
            {
                TempData["Error"] = "El médico ya tiene una cita en ese horario.";
                return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
            }

            _context.Citas.Add(new Cita
            {
                PacienteId = PacienteId,
                MedicoId = MedicoId,
                CitaFechaInicio = FechaInicio,
                CitaFechafin = FechaFin,
                CitaMotivo = Motivo.Trim(),
                EstadoCita = EstadoCita.programada,
                CitaFechaCreada = ahora
            });

            _auditoria.Registrar(
                AccionAuditoria.Crear,
                "Cita",
                null,
                $"Agendó una cita de seguimiento para el " +
                $"{FechaInicio:dd/MM/yyyy HH:mm}, desde la consulta {ConsultaId}.");

            await _context.SaveChangesAsync();

            TempData["Success"] = "Cita de seguimiento agendada exitosamente.";
            return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
        }

        // ── POST: /Consulta/FinalizarYCobrar ─────────────────────────────────
        // Genera factura pendiente para Corte de Caja.
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOMedico)]
        public async Task<IActionResult> FinalizarYCobrar(int ConsultaId)
        {
            // El armado de la factura (honorarios, exámenes y medicamentos) vive
            // en IFacturacionService: son reglas de negocio, no de presentación.
            var resultado = await _facturacion.GenerarFacturaDeConsultaAsync(ConsultaId);

            if (resultado.Estado == ResultadoFacturaEstado.ConsultaNoEncontrada)
                return NotFound();

            // Solo cuando de verdad se creó la factura. Si la consulta ya tenía
            // una, no pasó nada que registrar.
            if (resultado.Estado == ResultadoFacturaEstado.Creada)
            {
                _auditoria.Registrar(
                    AccionAuditoria.Crear,
                    "Factura",
                    resultado.FacturaId?.ToString(),
                    $"Cerró la consulta {ConsultaId} y generó su factura pendiente de cobro.");

                await _context.SaveChangesAsync();
            }

            TempData["Success"] = resultado.Mensaje;

            return RedirectToAction(nameof(Detalle), new { id = ConsultaId });
        }

        // ── GET: /Consulta/Pago/5 ─────────────────────────────────────────────
        [Authorize(Roles = RolesSistema.AdministradorOContabilidad)]
        public async Task<IActionResult> Pago(int id)
        {
            var factura = await _context.Facturas
                .Include(f => f.Paciente)
                .Include(f => f.Detalles)
                .Include(f => f.Cita)
                .FirstOrDefaultAsync(f => f.FacturaId == id);

            if (factura == null)
                return NotFound();

            ViewBag.MetodosPago = await _context.MetodoPagos
                .AsNoTracking()
                .Where(m => m.MetodoPagoEstado)
                .OrderBy(m => m.MetodoPagoId)
                .ToListAsync();

            return View(factura);
        }

        // ── POST: /Consulta/RegistrarPago ─────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        [Authorize(Roles = RolesSistema.AdministradorOContabilidad)]
        public async Task<IActionResult> RegistrarPago(RegistrarPagoViewModel modelo)
        {
            if (!ModelState.IsValid)
            {
                TempData["Error"] = ErroresDeValidacion();
                return RedirectToAction(nameof(Pago), new { id = modelo.FacturaId });
            }

            var resultado = await _cobroService.RegistrarCobroAsync(
                modelo.FacturaId,
                modelo.MetodoPagoId,
                modelo.PagoReferencia?.Trim());

            if (resultado.Estado == ResultadoCobroEstado.FacturaNoEncontrada)
                return NotFound();

            if (resultado.EsError)
            {
                TempData["Error"] = resultado.Mensaje;
                return RedirectToAction(nameof(Pago), new { id = modelo.FacturaId });
            }

            var fel = await EmitirDteAsync(modelo.FacturaId);

            TempData[fel.RequiereAtencion ? "Error" : "Success"] =
                $"{resultado.Mensaje} {fel.Mensaje}".Trim();

            return RedirectToAction(nameof(PagoCompletado), new { id = modelo.FacturaId });
        }

        // ── GET: /Consulta/PagoCompletado/5 ──────────────────────────────────
        [Authorize(Roles = RolesSistema.AdministradorOContabilidad)]
        public async Task<IActionResult> PagoCompletado(int id)
        {
            var factura = await _context.Facturas
                .Include(f => f.Dte)
                .Include(f => f.Paciente)
                .Include(f => f.Detalles)
                .Include(f => f.Cita)
                    .ThenInclude(c => c!.Medico)
                .FirstOrDefaultAsync(f => f.FacturaId == id);

            if (factura == null)
                return NotFound();

            return View(factura);
        }
    }
}