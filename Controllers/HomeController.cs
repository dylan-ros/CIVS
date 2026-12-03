using CIVS.Data;
using CIVS.Models;
using CIVS.Models.ViewModels;
using CIVS.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;

namespace CIVS.Controllers
{
    [Authorize]
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly AppDbContext _context;

        private readonly IRelojClinica _reloj;

        public HomeController(ILogger<HomeController> logger, AppDbContext context,
            IRelojClinica reloj)
        {
            _logger = logger;
            _context = context;
            _reloj = reloj;
        }

        public async Task<IActionResult> Index()
        {
            var ahora = _reloj.Ahora;
            var hoy = ahora.Date;
            var manana = hoy.AddDays(1);

            var esMedico = User.IsInRole(RolesSistema.Medico);
            var esAdmin = User.IsInRole(RolesSistema.Administrador);
            var esContabilidad = User.IsInRole(RolesSistema.Contabilidad);
            var esLaboratorista = User.IsInRole(RolesSistema.Laboratorista);
            var esRecepcionista = User.IsInRole(RolesSistema.Recepcionista);

            var modelo = new InicioViewModel
            {
                NombreUsuario = User.FindFirst("NombreCompleto")?.Value
                                ?? User.Identity?.Name
                                ?? "Usuario",
                Rol = esAdmin ? "Administrador"
                    : esContabilidad ? "Contabilidad"
                    : esMedico ? "Médico"
                    : esLaboratorista ? "Laboratorio"
                    : esRecepcionista ? "Recepción"
                    : "Usuario",
                Ahora = ahora,
                VeAgenda = esAdmin || esMedico || esRecepcionista,
                VeFinanzas = esAdmin || esContabilidad,
                VeLaboratorio = esAdmin || esLaboratorista || esMedico
            };

            // ── Indicadores de la agenda ─────────────────────────────────────
            var citasHoy = _context.Citas
                .AsNoTracking()
                .Where(c => c.CitaFechaInicio >= hoy && c.CitaFechaInicio < manana);

            modelo.CitasHoy = await citasHoy.CountAsync();
            modelo.CitasProgramadas = await citasHoy.CountAsync(c => c.EstadoCita == EstadoCita.programada);
            modelo.CitasAtendidas = await citasHoy.CountAsync(c => c.EstadoCita == EstadoCita.atendida);
            modelo.PacientesActivos = await _context.Pacientes.CountAsync(p => p.PacienteEstado);

            // ── Indicadores financieros ──────────────────────────────────────
            if (modelo.VeFinanzas)
            {
                modelo.CobradoHoy = await _context.Pagos
                    .AsNoTracking()
                    .Where(p => p.PagoEstado
                             && p.PagoFecha >= hoy && p.PagoFecha < manana
                             && p.Factura.FacturaEstado != EstadoFactura.Anulada)
                    .SumAsync(p => (decimal?)p.PagoMonto) ?? 0m;

                var pendientes = _context.Facturas
                    .AsNoTracking()
                    .Where(f => f.FacturaEstado == EstadoFactura.Emitida);

                modelo.FacturasPendientes = await pendientes.CountAsync();
                modelo.MontoPendiente = await pendientes.SumAsync(f => (decimal?)f.FacturaTotal) ?? 0m;
            }

            // ── Laboratorio ──────────────────────────────────────────────────
            if (modelo.VeLaboratorio)
            {
                modelo.OrdenesPendientes = await _context.OrdenExamenes
                    .AsNoTracking()
                    .CountAsync(o => o.OrdenEstado == EstadoOrdenExamen.Solicitado);
            }

            // ── Agenda del día ───────────────────────────────────────────────
            if (modelo.VeAgenda)
            {
                var agenda = _context.Citas
                    .AsNoTracking()
                    .Include(c => c.Paciente)
                    .Include(c => c.Medico)
                        .ThenInclude(m => m.Especialidad)
                    .Where(c => c.CitaFechaInicio >= hoy
                             && c.CitaFechaInicio < manana
                             && c.EstadoCita != EstadoCita.cancelada);

                // Un médico ve sólo su agenda; el resto, la de toda la clínica.
                if (esMedico && !esAdmin)
                {
                    var username = User.Identity?.Name;

                    // Medico no tiene navegación a Usuario, sólo UsuarioId.
                    var usuarioId = await _context.Usuarios
                        .AsNoTracking()
                        .Where(u => u.UsuarioUsername == username)
                        .Select(u => (int?)u.UsuarioId)
                        .FirstOrDefaultAsync();

                    var medicoId = usuarioId == null ? null : await _context.Medicos
                        .AsNoTracking()
                        .Where(m => m.UsuarioId == usuarioId)
                        .Select(m => (int?)m.MedicoId)
                        .FirstOrDefaultAsync();

                    if (medicoId.HasValue)
                    {
                        agenda = agenda.Where(c => c.MedicoId == medicoId.Value);
                        modelo.AgendaEsPersonal = true;
                    }
                }

                modelo.AgendaDelDia = await agenda
                    .OrderBy(c => c.CitaFechaInicio)
                    .Take(8)
                    .ToListAsync();
            }

            ViewBag.AhoraGuatemala = ahora;
            ViewBag.EsMedico = esMedico;

            return View(modelo);
        }

        private DateTime HoraGuatemala() => _reloj.Ahora;

        public IActionResult Privacy() => View();

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel
            {
                RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
            });
        }
    }
}