namespace CIVS.Services.Interfaces
{
    /// <summary>
    /// Acciones estándar de auditoría. Usar estas constantes en vez de literales
    /// evita que el filtro de /Admin/Auditoria quede desincronizado con lo que
    /// realmente se escribe.
    /// </summary>
    public static class AccionAuditoria
    {
        public const string Login = "LOGIN";
        public const string Logout = "LOGOUT";
        public const string LoginFallido = "LOGIN_FALLIDO";
        public const string LoginBloqueado = "LOGIN_BLOQUEADO";
        public const string Crear = "CREATE";
        public const string Actualizar = "UPDATE";
        public const string Eliminar = "DELETE";
        public const string Activar = "ACTIVATE";
        public const string Desactivar = "DEACTIVATE";

        /// <summary>Se registró el pago de una factura.</summary>
        public const string Cobro = "COBRO";

        /// <summary>Se anuló una factura ante la SAT.</summary>
        public const string Anular = "ANULAR";

        /// <summary>Las que se ofrecen como filtro en el panel de auditoría.</summary>
        public static readonly string[] Todas =
        {
            Login, Logout, LoginFallido, LoginBloqueado,
            Crear, Actualizar, Eliminar, Activar, Desactivar,
            Cobro, Anular
        };
    }

    /// <summary>
    /// Registro de auditoría. Reemplaza los cuatro helpers privados que estaban
    /// copiados en Admin, Auth, Pacientes y Medicamento, cada uno con su propia
    /// firma y su propia forma de averiguar quién era el usuario.
    ///
    /// Las entradas se agregan al contexto pero NO se guardan: el llamador las
    /// persiste con su propio SaveChanges, para que la auditoría entre en la
    /// misma transacción que el cambio que describe.
    /// </summary>
    public interface IAuditoriaService
    {
        /// <summary>Registra una acción atribuida al usuario autenticado.</summary>
        void Registrar(string accion, string entidad, string? entidadId, string descripcion);

        /// <summary>
        /// Registra una acción atribuida a un usuario concreto, para los casos en
        /// que todavía no hay sesión (login, intentos fallidos) o en que la acción
        /// es sobre otro usuario.
        /// </summary>
        void RegistrarPara(int? usuarioId, string accion, string entidad, string? entidadId, string descripcion);
    }
}
