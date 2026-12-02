using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using CIVS.Models.ViewModels;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Controllers
{
    [Authorize]
    public class PacienteController : Controller
    {
        private readonly AppDbContext _context;

        private readonly IAuditoriaService _auditoria;

        private readonly IRelojClinica _reloj;

        public PacienteController(AppDbContext context,
            IAuditoriaService auditoria,
            IRelojClinica reloj)
        {
            _context = context;
            _auditoria = auditoria;
            _reloj = reloj;
        }

        // GET: Paciente (Consulta de pacientes + buscador)
        public async Task<IActionResult> Index(string? q, int pagina = 1)
        {
            // AsNoTracking: es un listado de solo lectura, no hace falta que EF
            // mantenga copias para detectar cambios.
            var query = _context.Pacientes.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(q))
            {
                q = q.Trim();

                query = query.Where(p =>
                    p.PacienteDPI.Contains(q) ||
                    p.PacienteNombres.Contains(q) ||
                    p.PacienteApellido.Contains(q) ||
                    (p.PacienteNombres + " " + p.PacienteApellido).Contains(q) || 
                    p.PacienteTelefono.Contains(q) ||
                    (p.PacienteCorreo != null && p.PacienteCorreo.Contains(q)) ||
                    (p.PacienteDireccion != null && p.PacienteDireccion.Contains(q)));
            }

            var pacientes = await PaginaDe<Paciente>.CrearAsync(
                query.OrderByDescending(p => p.PacienteFechaRegistro),
                pagina);

            ViewBag.Q = q;
            return View(pacientes); // Views/Paciente/Index.cshtml
        }

        // GET: Paciente/CrearPaciente
        public IActionResult CrearPaciente()
        {
            return View(); // Views/Paciente/CrearPaciente.cshtml
        }

        // POST: Paciente/CrearPaciente (crear)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearPaciente(PacienteViewModel paciente)
        {
            var dpi = paciente.PacienteDPI?.Trim() ?? string.Empty;

            // El DPI identifica al paciente: no puede repetirse. Antes no se
            // validaba y se podían crear dos fichas para la misma persona.
            if (await _context.Pacientes.AnyAsync(x => x.PacienteDPI == dpi))
            {
                ModelState.AddModelError(nameof(paciente.PacienteDPI),
                    "Ya existe un paciente registrado con ese DPI.");
            }

            if (!ModelState.IsValid)
                return View(paciente);

            _context.Pacientes.Add(new Paciente
            {
                PacienteDPI = dpi,
                PacienteNIT = NormalizarNit(paciente.PacienteNIT),
                PacienteNombres = paciente.PacienteNombres.Trim(),
                PacienteApellido = paciente.PacienteApellido.Trim(),
                PacienteTelefono = paciente.PacienteTelefono.Trim(),
                PacienteCorreo = paciente.PacienteCorreo.Trim(),
                PacienteDireccion = paciente.PacienteDireccion.Trim(),
                PacienteNacimiento = paciente.PacienteNacimiento,
                PacienteEstadoCivil = paciente.PacienteEstadoCivil?.Trim(),
                PacienteEstado = true,
                PacienteFechaRegistro = _reloj.Ahora
            });

            _auditoria.Registrar(
                "CREATE",
                "Paciente",
                null,
                $"Registró al paciente: {paciente.PacienteNombres} {paciente.PacienteApellido} (DPI {dpi}).");

            await _context.SaveChangesAsync();

            TempData["Success"] = "Paciente creado exitosamente.";
            return RedirectToAction(nameof(CrearPaciente));
        }

        // GET: Paciente/EditarPaciente/5
        public async Task<IActionResult> EditarPaciente(int id)
        {
            var paciente = await _context.Pacientes.FindAsync(id);

            if (paciente == null)
                return NotFound();

            return View(new PacienteViewModel
            {
                PacienteId = paciente.PacienteId,
                PacienteDPI = paciente.PacienteDPI,
                PacienteNIT = paciente.PacienteNIT,
                PacienteNombres = paciente.PacienteNombres,
                PacienteApellido = paciente.PacienteApellido,
                PacienteTelefono = paciente.PacienteTelefono,
                PacienteCorreo = paciente.PacienteCorreo,
                PacienteDireccion = paciente.PacienteDireccion,
                PacienteNacimiento = paciente.PacienteNacimiento,
                PacienteEstadoCivil = paciente.PacienteEstadoCivil
            }); // Views/Paciente/EditarPaciente.cshtml
        }

        // POST: Paciente/EditarPaciente/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditarPaciente(int id, PacienteViewModel datos)
        {
            var paciente = await _context.Pacientes.FindAsync(id);

            if (paciente == null)
                return NotFound();

            var dpi = datos.PacienteDPI?.Trim() ?? string.Empty;

            // El DPI puede quedarse igual, pero no puede pisar el de otro paciente.
            if (await _context.Pacientes.AnyAsync(x => x.PacienteDPI == dpi && x.PacienteId != id))
            {
                ModelState.AddModelError(nameof(datos.PacienteDPI),
                    "Ya existe otro paciente registrado con ese DPI.");
            }

            if (!ModelState.IsValid)
            {
                datos.PacienteId = id;
                return View(datos);
            }

            paciente.PacienteDPI = dpi;
            paciente.PacienteNIT = NormalizarNit(datos.PacienteNIT);
            paciente.PacienteNombres = datos.PacienteNombres.Trim();
            paciente.PacienteApellido = datos.PacienteApellido.Trim();
            paciente.PacienteTelefono = datos.PacienteTelefono.Trim();
            paciente.PacienteCorreo = datos.PacienteCorreo.Trim();
            paciente.PacienteDireccion = datos.PacienteDireccion.Trim();
            paciente.PacienteNacimiento = datos.PacienteNacimiento;
            paciente.PacienteEstadoCivil = datos.PacienteEstadoCivil?.Trim();

            _auditoria.Registrar(
                "UPDATE",
                "Paciente",
                paciente.PacienteId.ToString(),
                $"Editó los datos del paciente: {paciente.PacienteNombres} {paciente.PacienteApellido}."
            );

            await _context.SaveChangesAsync();

            TempData["Success"] = "Paciente actualizado exitosamente.";
            return RedirectToAction(nameof(Index), new { q = paciente.PacienteDPI });
        }

        // POST: Paciente/ActivarDesactivar/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActivarDesactivar(int id)
        {
            var paciente = await _context.Pacientes.FindAsync(id);

            if (paciente == null)
                return NotFound();

            paciente.PacienteEstado = !paciente.PacienteEstado;

            string accion = paciente.PacienteEstado ? "ACTIVATE" : "DEACTIVATE";
            string estadoTexto = paciente.PacienteEstado ? "activó" : "desactivó";

            _auditoria.Registrar(
                accion,
                "Paciente",
                paciente.PacienteId.ToString(),
                $"El usuario {estadoTexto} al paciente: {paciente.PacienteNombres} {paciente.PacienteApellido}."
            );

            await _context.SaveChangesAsync();

            TempData["Success"] = paciente.PacienteEstado
                ? "Paciente activado exitosamente."
                : "Paciente desactivado exitosamente.";

            return RedirectToAction(nameof(Index), new { q = paciente.PacienteDPI });
        }

        /// <summary>
        /// Deja el NIT como lo exige el regimen FEL: sin guiones ni espacios y
        /// con la K de verificacion en mayuscula. Un NIT con guion es el rechazo
        /// mas comun del certificador, asi que se limpia al guardar y no al
        /// facturar.
        /// </summary>
        private static string? NormalizarNit(string? nit)
        {
            if (string.IsNullOrWhiteSpace(nit))
                return null;

            var limpio = new string(nit
                .Where(c => char.IsDigit(c) || c is 'k' or 'K')
                .ToArray())
                .ToUpperInvariant();

            return limpio.Length == 0 ? null : limpio;
        }

    }
}
