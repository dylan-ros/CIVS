namespace CIVS.Models
{
    /// <summary>
    /// Roles del sistema, tal como están dados de alta en la tabla Roles.
    ///
    /// Son constantes para poder usarlas en [Authorize(Roles = ...)] y para que
    /// un error de tipeo lo marque el compilador y no se descubra en producción
    /// con un usuario que no puede entrar a su módulo.
    ///
    /// OJO: el código anterior también mencionaba los roles "Admin" y "Cajero",
    /// que NO existen en la tabla Roles. Nunca coincidían con nadie, así que esas
    /// reglas eran letra muerta. Si en algún momento se crea el rol Cajero, hay
    /// que agregarlo acá y revisar qué módulos debería ver.
    /// </summary>
    public static class RolesSistema
    {
        public const string Administrador = "Administrador";
        public const string Recepcionista = "Recepcionista";
        public const string Medico = "Medico";
        public const string Laboratorista = "Laboratorista";
        public const string Contabilidad = "Contabilidad";

        // ── Combinaciones usadas en los controladores ────────────────────────

        public const string AdministradorOMedico = Administrador + "," + Medico;

        public const string AdministradorOContabilidad = Administrador + "," + Contabilidad;

        public const string AdministradorRecepcion = Administrador + "," + Recepcionista;

        public const string EquipoClinico =
            Administrador + "," + Medico + "," + Laboratorista;

        public const string EquipoLaboratorio =
            Administrador + "," + Recepcionista + "," + Medico + "," + Laboratorista;

        public const string EquipoFarmacia =
            Administrador + "," + Recepcionista + "," + Laboratorista;
    }
}
