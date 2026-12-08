using System.Security.Claims;
using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;

namespace CIVS.Services.Implementations
{
    public class AuditoriaService : IAuditoriaService
    {
        /// <summary>Tope de la columna AuditoriaDescripcion.</summary>
        private const int LargoMaximoDescripcion = 1000;

        private readonly AppDbContext _context;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly IRelojClinica _reloj;

        public AuditoriaService(
            AppDbContext context,
            IHttpContextAccessor httpContextAccessor,
            IRelojClinica reloj)
        {
            _context = context;
            _httpContextAccessor = httpContextAccessor;
            _reloj = reloj;
        }

        public void Registrar(string accion, string entidad, string? entidadId, string descripcion)
        {
            RegistrarPara(UsuarioActualId(), accion, entidad, entidadId, descripcion);
        }

        public void RegistrarPara(
            int? usuarioId,
            string accion,
            string entidad,
            string? entidadId,
            string descripcion)
        {
            _context.Auditorias.Add(new Auditoria
            {
                UsuarioId = usuarioId,
                AuditoriaAccion = accion,
                AuditoriaEntidad = entidad,
                AuditoriaEntidadId = entidadId,
                AuditoriaDescripcion = Recortar(descripcion),
                AuditoriaFecha = _reloj.Ahora,
                AuditoriaEstado = true
            });
        }

        /// <summary>
        /// Id del usuario autenticado, tomado del claim NameIdentifier. Antes cada
        /// controlador lo resolvía a su manera: algunos buscaban al usuario en base
        /// de datos por nombre, lo que costaba una consulta extra por cada registro.
        /// </summary>
        private int? UsuarioActualId()
        {
            var claim = _httpContextAccessor.HttpContext?.User
                ?.FindFirstValue(ClaimTypes.NameIdentifier);

            return int.TryParse(claim, out var id) ? id : null;
        }

        private static string Recortar(string descripcion)
        {
            if (string.IsNullOrEmpty(descripcion))
                return string.Empty;

            return descripcion.Length > LargoMaximoDescripcion
                ? descripcion[..LargoMaximoDescripcion]
                : descripcion;
        }
    }
}
