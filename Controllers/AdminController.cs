using CIVS.Data;
using CIVS.Models;
using CIVS.Models.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;
using CIVS.Services.Interfaces;
using System.Security.Claims;

namespace CIVS.Controllers
{
    [Authorize(Roles = RolesSistema.Administrador)]
    public class AdminController : Controller
    {
        private readonly AppDbContext _context;
        private readonly IPasswordService _passwordService;

        private readonly IAuditoriaService _auditoria;

        private readonly IRelojClinica _reloj;

        public AdminController(AppDbContext context, IPasswordService passwordService,
            IAuditoriaService auditoria,
            IRelojClinica reloj)
        {
            _context = context;
            _passwordService = passwordService;
            _auditoria = auditoria;
            _reloj = reloj;
        }

        // ── GET: /Admin (Panel principal) ────────────────────────────────────
        public async Task<IActionResult> Index()
        {
            ViewBag.TotalUsuarios = await _context.Usuarios.CountAsync();
            ViewBag.TotalActivos = await _context.Usuarios.CountAsync(u => u.UsuarioEstado);
            ViewBag.TotalRoles = await _context.Roles.CountAsync();
            ViewBag.TotalAuditorias = await _context.Auditorias.CountAsync();
            return View();
        }

        // ── GET: /Admin/Usuarios ─────────────────────────────────────────────
        // ── GET: /Admin/Usuarios ─────────────────────────────────────────────
        public async Task<IActionResult> Usuarios(int? rolId)
        {
            var query = _context.Usuarios
                .Include(u => u.UsuarioRoles)
                    .ThenInclude(ur => ur.Rol)
                .AsQueryable();

            // Filtro por rol
            if (rolId.HasValue && rolId.Value > 0)
            {
                query = query.Where(u =>
                    u.UsuarioRoles.Any(ur =>
                        ur.RolId == rolId.Value &&
                        ur.UsuarioRolEstado));
            }

            var usuarios = await query
                .OrderByDescending(u => u.UsuarioFechaRegistro)
                .ToListAsync();

            await CargarRolesFiltro(rolId);

            ViewBag.RolId = rolId;

            return View(usuarios);
        }

        // ── GET: /Admin/CrearUsuario ─────────────────────────────────────────
        public async Task<IActionResult> CrearUsuario()
        {
            var modelo = new CrearUsuarioViewModel();
            await CargarListasAsync(modelo);
            return View(modelo);
        }

        // ── POST: /Admin/CrearUsuario ────────────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CrearUsuario(CrearUsuarioViewModel modelo)
        {
            var username = modelo.UsuarioUsername?.Trim() ?? string.Empty;
            var email = modelo.UsuarioEmail?.Trim() ?? string.Empty;

            if (await _context.Usuarios.AnyAsync(u => u.UsuarioUsername == username))
                ModelState.AddModelError(nameof(modelo.UsuarioUsername),
                    "Ya existe un usuario con ese nombre de usuario.");

            if (await _context.Usuarios.AnyAsync(u => u.UsuarioEmail == email))
                ModelState.AddModelError(nameof(modelo.UsuarioEmail),
                    "Ya existe un usuario registrado con ese correo.");

            // Los datos de médico solo son obligatorios si el rol elegido es Médico,
            // y cuál es ese rol depende de la base, así que se valida acá y no
            // con anotaciones en el modelo.
            var rolMedico = await _context.Roles
                .FirstOrDefaultAsync(r => r.RolNombre == "Medico");

            bool esMedico = rolMedico != null && modelo.RolId == rolMedico.RolId;

            if (esMedico)
            {
                if (!modelo.EspecialidadId.HasValue || modelo.EspecialidadId == 0)
                    ModelState.AddModelError(nameof(modelo.EspecialidadId),
                        "Debe seleccionar una especialidad para el médico.");

                if (string.IsNullOrWhiteSpace(modelo.MedicoColegiado))
                    ModelState.AddModelError(nameof(modelo.MedicoColegiado),
                        "El número de colegiado es obligatorio.");

                if (string.IsNullOrWhiteSpace(modelo.MedicoTelefono))
                    ModelState.AddModelError(nameof(modelo.MedicoTelefono),
                        "El teléfono del médico es obligatorio.");
            }

            if (!ModelState.IsValid)
            {
                await CargarListasAsync(modelo);
                return View(modelo);
            }

            var usuario = new Usuario
            {
                UsuarioUsername = username,
                UsuarioEmail = email,
                UsuarioPasswordHash = _passwordService.Hash(modelo.UsuarioPassword),
                UsuarioNombres = modelo.UsuarioNombres?.Trim(),
                UsuarioApellidos = modelo.UsuarioApellidos?.Trim(),
                UsuarioEstado = true,
                UsuarioFechaRegistro = _reloj.Ahora
            };

            // El rol se cuelga del usuario para que entre en el mismo guardado.
            usuario.UsuarioRoles.Add(new UsuarioRol
            {
                RolId = modelo.RolId,
                UsuarioRolFechaRegistro = _reloj.Ahora,
                UsuarioRolEstado = true
            });

            _context.Usuarios.Add(usuario);

            if (esMedico)
            {
                _context.Medicos.Add(new Medico
                {
                    EspecialidadId = modelo.EspecialidadId!.Value,
                    MedicoNombres = modelo.UsuarioNombres?.Trim() ?? "",
                    MedicoApellidos = modelo.UsuarioApellidos?.Trim() ?? "",
                    MedicoColegiado = modelo.MedicoColegiado!.Trim(),
                    MedicoTelefono = modelo.MedicoTelefono!.Trim(),
                    MedicoEmail = email,
                    MedicoEstado = true,
                    MedicoFechaRegistro = _reloj.Ahora
                });
            }

            _auditoria.Registrar(
                AccionAuditoria.Crear,
                "Usuario",
                null,
                esMedico
                    ? $"Se creó el usuario '{username}' con rol Médico y su ficha médica."
                    : $"Se creó el usuario '{username}'.");

            // Un solo guardado: usuario, rol y ficha médica entran juntos o no entra
            // nada. Antes eran tres SaveChanges y un fallo intermedio dejaba, por
            // ejemplo, un usuario sin rol asignado.
            await _context.SaveChangesAsync();

            TempData["Success"] = esMedico
                ? $"Médico '{usuario.UsuarioUsername}' creado con usuario y ficha médica."
                : $"Usuario '{usuario.UsuarioUsername}' creado exitosamente.";

            return RedirectToAction(nameof(CrearUsuario));
        }

        // ── POST: /Admin/ActivarDesactivar ───────────────────────────────────
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ActivarDesactivar(int id)
        {
            var usuario = await _context.Usuarios.FindAsync(id);
            if (usuario == null) return NotFound();

            usuario.UsuarioEstado = !usuario.UsuarioEstado;

            if (!usuario.UsuarioEstado)
            {
                // Al desactivar se corta la sesión abierta en el acto.
                usuario.SessionToken = null;
                usuario.SessionTokenExpiry = null;
            }

            _auditoria.Registrar(
                usuario.UsuarioEstado ? AccionAuditoria.Activar : AccionAuditoria.Desactivar,
                "Usuario",
                usuario.UsuarioId.ToString(),
                usuario.UsuarioEstado
                    ? $"Se activó el usuario '{usuario.UsuarioUsername}'."
                    : $"Se desactivó el usuario '{usuario.UsuarioUsername}' y se cerró su sesión.");

            await _context.SaveChangesAsync();

            TempData["Success"] = usuario.UsuarioEstado
                ? $"Usuario '{usuario.UsuarioUsername}' activado."
                : $"Usuario '{usuario.UsuarioUsername}' desactivado.";

            return RedirectToAction(nameof(Usuarios));
        }

        // ── GET: /Admin/Auditoria ────────────────────────────────────────────
        public async Task<IActionResult> Auditoria(
            string? q,
            string? accion,
            DateTime? desde,
            DateTime? hasta,
            int pagina = 1)
        {
            var query = _context.Auditorias
                .AsNoTracking()
                .Include(a => a.Usuario)
                .AsQueryable();

            if (!string.IsNullOrWhiteSpace(q))
            {
                q = q.Trim();
                query = query.Where(a =>
                    a.AuditoriaEntidad.Contains(q) ||
                    (a.AuditoriaDescripcion != null && a.AuditoriaDescripcion.Contains(q)) ||
                    (a.AuditoriaEntidadId != null && a.AuditoriaEntidadId.Contains(q)) ||
                    (a.Usuario != null && a.Usuario.UsuarioUsername.Contains(q)));
            }

            if (!string.IsNullOrWhiteSpace(accion))
                query = query.Where(a => a.AuditoriaAccion == accion);

            if (desde.HasValue)
                query = query.Where(a => a.AuditoriaFecha >= desde.Value);

            if (hasta.HasValue)
                query = query.Where(a => a.AuditoriaFecha <= hasta.Value.AddDays(1));

            // Antes traía las últimas 500 filas de golpe y no había forma de ver
            // más atrás: la auditoría es justamente el listado que más crece.
            var auditorias = await PaginaDe<Auditoria>.CrearAsync(
                query.OrderByDescending(a => a.AuditoriaFecha),
                pagina,
                tamañoPagina: 50);

            ViewBag.Q = q;
            ViewBag.Accion = accion;
            ViewBag.Desde = desde?.ToString("yyyy-MM-dd");
            ViewBag.Hasta = hasta?.ToString("yyyy-MM-dd");
            ViewBag.Acciones = new SelectList(AccionAuditoria.Todas);

            return View(auditorias);
        }

        // ── Helper: llenar los selects del formulario ────────────────────────
        private async Task CargarListasAsync(CrearUsuarioViewModel modelo)
        {
            modelo.Roles = new SelectList(
                await _context.Roles
                    .Where(r => r.RolEstado)
                    .OrderBy(r => r.RolNombre)
                    .ToListAsync(),
                nameof(Rol.RolId), nameof(Rol.RolNombre), modelo.RolId);

            modelo.Especialidades = new SelectList(
                await _context.Especialidades
                    .Where(e => e.EspecialidadEstado)
                    .OrderBy(e => e.EspecialidadNombre)
                    .ToListAsync(),
                "EspecialidadId", "EspecialidadNombre", modelo.EspecialidadId);
        }

        // ── Helper: cargar roles para el select ──────────────────────────────
        private async Task CargarRolesFiltro(int? seleccionado = null)
        {
            var roles = await _context.Roles
                .Where(r => r.RolEstado)
                .OrderBy(r => r.RolNombre)
                .ToListAsync();

            ViewBag.RolesFiltro = new SelectList(
                roles,
                nameof(Rol.RolId),
                nameof(Rol.RolNombre),
                seleccionado);
        }

    }
}