namespace CIVS.Services.Interfaces
{
    /// <summary>
    /// Fuente única de la hora del sistema. La clínica opera en horario de
    /// Guatemala (UTC-6, sin horario de verano), así que todo lo que el usuario
    /// ve o compara contra "ahora" tiene que usar esta hora y no la del servidor.
    ///
    /// ── POLÍTICA DE FECHAS DEL SISTEMA ───────────────────────────────────────
    ///
    /// 1. Todo dato de negocio que se guarda o se muestra usa HORA DE GUATEMALA,
    ///    a través de este servicio: fechas de factura, pago, consulta, receta,
    ///    cita, auditoría y fechas de registro de cualquier catálogo.
    ///
    /// 2. Los vencimientos de seguridad usan UTC y se comparan siempre contra
    ///    UTC: SessionTokenExpiry, PasswordResetTokenExpiry y
    ///    UsuarioBloqueadoHasta. Nunca se muestran al usuario, sólo se comparan
    ///    entre sí, y en UTC no hay ambigüedad ni saltos de zona horaria.
    ///
    /// No mezclar las dos. Antes convivían DateTime.Now y DateTime.UtcNow en las
    /// mismas consultas, y en un servidor que no estuviera en hora de Guatemala
    /// eso desplazaba los reportes diarios hasta seis horas.
    /// </summary>
    public interface IRelojClinica
    {
        /// <summary>Fecha y hora actual en Guatemala.</summary>
        DateTime Ahora { get; }

        /// <summary>Fecha de hoy en Guatemala, sin hora.</summary>
        DateTime Hoy { get; }

        /// <summary>Convierte un instante UTC a hora de Guatemala.</summary>
        DateTime AHoraLocal(DateTime utc);
    }
}
