namespace CIVS.Models.ViewModels
{
    /// <summary>
    /// Panel de inicio. Antes la pantalla sólo mostraba un texto de bienvenida
    /// para quien no fuera médico; ahora resume el día según lo que cada rol
    /// puede ver.
    /// </summary>
    public class InicioViewModel
    {
        public string NombreUsuario { get; set; } = "";
        public string Rol { get; set; } = "";
        public DateTime Ahora { get; set; }

        /// <summary>Saludo según la hora: buenos días / buenas tardes / buenas noches.</summary>
        public string Saludo => Ahora.Hour switch
        {
            >= 5 and < 12 => "Buenos días",
            >= 12 and < 19 => "Buenas tardes",
            _ => "Buenas noches"
        };

        // ── Qué secciones ve este usuario ────────────────────────────────────
        public bool VeAgenda { get; set; }
        public bool VeFinanzas { get; set; }
        public bool VeLaboratorio { get; set; }

        // ── Indicadores ──────────────────────────────────────────────────────
        public int CitasHoy { get; set; }
        public int CitasProgramadas { get; set; }
        public int CitasAtendidas { get; set; }
        public int PacientesActivos { get; set; }

        public decimal CobradoHoy { get; set; }
        public int FacturasPendientes { get; set; }
        public decimal MontoPendiente { get; set; }

        public int OrdenesPendientes { get; set; }

        /// <summary>Agenda del día: para un médico, la suya; si no, la de la clínica.</summary>
        public List<Cita> AgendaDelDia { get; set; } = new();

        /// <summary>Es la agenda personal del médico y no la de toda la clínica.</summary>
        public bool AgendaEsPersonal { get; set; }

        public int PorcentajeAtendidas =>
            CitasHoy == 0 ? 0 : (int)Math.Round(CitasAtendidas * 100.0 / CitasHoy);
    }
}
