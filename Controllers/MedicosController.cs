using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Controllers
{
    [Authorize(Roles = RolesSistema.AdministradorRecepcion)]
    public class MedicoController : Controller
    {
        private readonly AppDbContext _context;

        private readonly IRelojClinica _reloj;

        public MedicoController(AppDbContext context,
            IRelojClinica reloj)
        {
            _context = context;
            _reloj = reloj;
        }

        // ── GET: /Medico ─────────────────────────────────────────────────────
        public async Task<IActionResult> Index(string? q)
        {
            var query = _context.Medicos
                .Include(m => m.Especialidad)
                .AsQueryable();

            if (string.IsNullOrWhiteSpace(q))
            {
                ViewBag.Q = q;
                return View(new List<Medico>());
            }

            q = q.Trim();

            query = query.Where(m =>
                m.MedicoNombres.Contains(q) ||
                m.MedicoApellidos.Contains(q) ||
                (m.MedicoNombres + " " + m.MedicoApellidos).Contains(q) ||
                m.MedicoColegiado.Contains(q) ||
                m.MedicoTelefono.Contains(q) ||
                (m.MedicoEmail != null && m.MedicoEmail.Contains(q)) ||
                (m.Especialidad != null && m.Especialidad.EspecialidadNombre.Contains(q))
            );

            var medicos = await query
                .OrderByDescending(m => m.MedicoFechaRegistro)
                .ToListAsync();

            ViewBag.Q = q;
            return View(medicos);
        }

        // ── GET: /Medico/CrearMedico ─────────────────────────────────────────
        public async Task<IActionResult> CrearMedico()
        {
            await CargarEspecialidades();
            return View();
        }

        // ── POST: /Medico/CrearMedico ────────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearMedico(CrearMedicoViewModel medico)
        {
            var colegiado = medico.MedicoColegiado?.Trim() ?? string.Empty;

            if (await _context.Medicos.AnyAsync(m => m.MedicoColegiado == colegiado))
            {
                ModelState.AddModelError(nameof(medico.MedicoColegiado),
                    "Ya existe un médico registrado con ese número de colegiado.");
            }

            if (medico.EspecialidadId > 0 &&
                !await _context.Especialidades.AnyAsync(e =>
                    e.EspecialidadId == medico.EspecialidadId && e.EspecialidadEstado))
            {
                ModelState.AddModelError(nameof(medico.EspecialidadId),
                    "La especialidad seleccionada no existe o está inactiva.");
            }

            if (!ModelState.IsValid)
            {
                await CargarEspecialidades(medico.EspecialidadId);
                return View(medico);
            }

            try
            {
                _context.Medicos.Add(new Medico
                {
                    EspecialidadId = medico.EspecialidadId,
                    MedicoNombres = medico.MedicoNombres.Trim(),
                    MedicoApellidos = medico.MedicoApellidos.Trim(),
                    MedicoColegiado = colegiado,
                    MedicoTelefono = medico.MedicoTelefono.Trim(),
                    MedicoEmail = medico.MedicoEmail?.Trim(),
                    MedicoEstado = true,
                    MedicoFechaRegistro = _reloj.Ahora
                });

                await _context.SaveChangesAsync();

                TempData["Success"] = $"Médico {medico.MedicoNombres} {medico.MedicoApellidos} registrado exitosamente.";
                return RedirectToAction(nameof(CrearMedico));
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", ex.InnerException?.Message ?? ex.Message);
                await CargarEspecialidades(medico.EspecialidadId);
                return View(medico);
            }
        }

        // ── Helper ───────────────────────────────────────────────────────────
        private async Task CargarEspecialidades(int? seleccionado = null)
        {
            var especialidades = await _context.Especialidades
                .Where(e => e.EspecialidadEstado)
                .OrderBy(e => e.EspecialidadNombre)
                .ToListAsync();

            ViewBag.Especialidades = new SelectList(
                especialidades,
                nameof(Especialidad.EspecialidadId),
                nameof(Especialidad.EspecialidadNombre),
                seleccionado);
        }
    }
}