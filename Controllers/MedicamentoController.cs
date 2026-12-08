
using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Controllers
{
    [Authorize(Roles = RolesSistema.EquipoFarmacia)]
    // Se crea el controllador que hereda de la clase Controller de ASP.NET
    public class MedicamentoController : Controller
    {
        // Se crea un campo privado que solo en esta clase se puede acceder y cuando se le asigna un valor ya no se puede cambiar (readonly
        private readonly AppDbContext _context;

        //Crea el constructor de la clase y toma como parametro AppDbContext significa que ASP.NET Core le está enviando el contexto de base de datos
        private readonly IAuditoriaService _auditoria;

        private readonly IRelojClinica _reloj;

        public MedicamentoController(AppDbContext context,
            IAuditoriaService auditoria,
            IRelojClinica reloj)
        {
            _context = context;
            _auditoria = auditoria;
            _reloj = reloj;
        }

        //GET: /Medicamento --> Trae los medicamentos de la dB
        // Clase que trabaja de forma asincronica (async) y que devolverá una respuesta MVC (TASK<IActionResult>)
        public async Task<IActionResult> Index(string? q, int pagina = 1)
        {
            var query = _context.Medicamentos.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(q))
            {
                q = q.Trim();

                query = query.Where(m =>
                    m.MedicamentoNombre.Contains(q) ||
                    (m.MedicamentoPresentacion != null && m.MedicamentoPresentacion.Contains(q)) ||
                    (m.MedicamentoConcentracion != null && m.MedicamentoConcentracion.Contains(q)) ||
                    (m.MedicamentoUnidad != null && m.MedicamentoUnidad.Contains(q)));
            }

            var medicamentos = await PaginaDe<Medicamento>.CrearAsync(
                query.OrderByDescending(m => m.MedicamentoFechaRegistro),
                pagina);

            ViewBag.Q = q;
            return View(medicamentos);
        }

        //GET: /Medicamento/CrearMedicamentoInsumo
        public IActionResult CrearMedicamentoInsumo()
        {
            return View();
        }

        //POST: /Medicamento/CrearMedicamentoInsumo
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearMedicamentoInsumo(MedicamentoViewModel medicamento)
        {
            var nombre = medicamento.MedicamentoNombre?.Trim() ?? string.Empty;

            bool nombreExiste = await _context.Medicamentos
                .AnyAsync(m => m.MedicamentoNombre == nombre);

            if (nombreExiste)
                ModelState.AddModelError(nameof(medicamento.MedicamentoNombre),
                    "Ya existe un medicamento o insumo registrado con ese nombre");

            if (!ModelState.IsValid)
                return View(medicamento);

            _context.Medicamentos.Add(new Medicamento
            {
                MedicamentoNombre = nombre,
                MedicamentoPresentacion = medicamento.MedicamentoPresentacion?.Trim(),
                MedicamentoConcentracion = medicamento.MedicamentoConcentracion?.Trim(),
                MedicamentoUnidad = medicamento.MedicamentoUnidad?.Trim(),
                MedicamentoPrecio = medicamento.MedicamentoPrecio,
                MedicamentoEstado = true,
                MedicamentoFechaRegistro = _reloj.Ahora
            });

            _auditoria.Registrar(
                "CREATE",
                "Medicamento",
                null,
                $"Registró el medicamento/insumo: {nombre}.");

            await _context.SaveChangesAsync();

            TempData["Success"] = $"{nombre} registrado exitosamente.";
            return RedirectToAction(nameof(CrearMedicamentoInsumo));
        }


        // GET: EditarMedicamentoInsumo/5
        public async Task<IActionResult> EditarMedicamentoInsumo(int id)
        {
            var medicamento = await _context.Medicamentos.FindAsync(id);

            if (medicamento == null)
                return NotFound();

            return View(new MedicamentoViewModel
            {
                MedicamentoId = medicamento.MedicamentoId,
                MedicamentoNombre = medicamento.MedicamentoNombre,
                MedicamentoPresentacion = medicamento.MedicamentoPresentacion,
                MedicamentoConcentracion = medicamento.MedicamentoConcentracion,
                MedicamentoUnidad = medicamento.MedicamentoUnidad,
                MedicamentoPrecio = medicamento.MedicamentoPrecio,
                MedicamentoEstado = medicamento.MedicamentoEstado,
                MedicamentoFechaRegistro = medicamento.MedicamentoFechaRegistro
            });
        }

        // POST: EditarMedicamentoInsumo/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> EditarMedicamentoInsumo(int id, MedicamentoViewModel datos)
        {
            var medicamento = await _context.Medicamentos.FindAsync(id);

            if (medicamento == null)
                return NotFound();

            var nombre = datos.MedicamentoNombre?.Trim() ?? string.Empty;

            if (await _context.Medicamentos.AnyAsync(m =>
                    m.MedicamentoNombre == nombre && m.MedicamentoId != id))
            {
                ModelState.AddModelError(nameof(datos.MedicamentoNombre),
                    "Ya existe otro medicamento o insumo con ese nombre.");
            }

            if (!ModelState.IsValid)
            {
                datos.MedicamentoId = id;
                return View(datos);
            }

            medicamento.MedicamentoNombre = nombre;
            medicamento.MedicamentoPresentacion = datos.MedicamentoPresentacion?.Trim();
            medicamento.MedicamentoConcentracion = datos.MedicamentoConcentracion?.Trim();
            medicamento.MedicamentoUnidad = datos.MedicamentoUnidad?.Trim();
            medicamento.MedicamentoPrecio = datos.MedicamentoPrecio;

            _auditoria.Registrar(
                "UPDATE",
                "Medicamento",
                medicamento.MedicamentoId.ToString(),
                $"Editó el medicamento/insumo: {medicamento.MedicamentoNombre}."
            );

            await _context.SaveChangesAsync();

            TempData["Success"] = "Medicamento actualizado exitosamente.";
            return RedirectToAction(nameof(Index), new { q = medicamento.MedicamentoNombre });
        }

        // POST: ActivarDesactivarMedicamento/5
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActivarDesactivarMedicamento(int id)
        {
            var medicamento = await _context.Medicamentos.FindAsync(id);

            if (medicamento == null)
                return NotFound();

            medicamento.MedicamentoEstado = !medicamento.MedicamentoEstado;

            string accion = medicamento.MedicamentoEstado ? "ACTIVATE" : "DEACTIVATE";
            string estadoTexto = medicamento.MedicamentoEstado ? "activó" : "desactivó";

            _auditoria.Registrar(
                accion,
                "Medicamento",
                medicamento.MedicamentoId.ToString(),
                $"El usuario {estadoTexto} el medicamento/insumo: {medicamento.MedicamentoNombre}."
            );

            await _context.SaveChangesAsync();

            TempData["Success"] = medicamento.MedicamentoEstado
                ? "Medicamento activado exitosamente."
                : "Medicamento desactivado exitosamente.";

            return RedirectToAction(nameof(Index), new { q = medicamento.MedicamentoNombre });
        }

    }
}
