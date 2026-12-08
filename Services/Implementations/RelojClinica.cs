using CIVS.Services.Interfaces;

namespace CIVS.Services.Implementations
{
    /// <summary>
    /// Implementación de <see cref="IRelojClinica"/>.
    ///
    /// Reemplaza al helper HoraGuatemala() que estaba copiado en tres
    /// controladores (Cita, Consulta y Home). La búsqueda de la zona horaria se
    /// resuelve una sola vez al arrancar, en vez de en cada llamada.
    /// </summary>
    public class RelojClinica : IRelojClinica
    {
        private static readonly TimeSpan DesfaseGuatemala = TimeSpan.FromHours(-6);

        private readonly TimeZoneInfo? _zona;
        private readonly ILogger<RelojClinica> _logger;

        public RelojClinica(ILogger<RelojClinica> logger)
        {
            _logger = logger;
            _zona = ResolverZona();

            if (_zona == null)
            {
                _logger.LogWarning(
                    "No se encontró la zona horaria de Guatemala en este sistema. " +
                    "Se usará el desfase fijo UTC{Desfase}.", DesfaseGuatemala);
            }
        }

        public DateTime Ahora => AHoraLocal(DateTime.UtcNow);

        public DateTime Hoy => Ahora.Date;

        public DateTime AHoraLocal(DateTime utc)
        {
            if (utc.Kind == DateTimeKind.Unspecified)
                utc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

            if (_zona != null)
                return TimeZoneInfo.ConvertTimeFromUtc(utc.ToUniversalTime(), _zona);

            // Guatemala no aplica horario de verano, así que el desfase fijo es
            // un respaldo correcto si el sistema no tiene la base de zonas.
            return utc.ToUniversalTime().Add(DesfaseGuatemala);
        }

        /// <summary>
        /// El identificador cambia según el sistema: Windows usa
        /// "Central America Standard Time" y Linux "America/Guatemala".
        /// </summary>
        private static TimeZoneInfo? ResolverZona()
        {
            foreach (var id in new[] { "Central America Standard Time", "America/Guatemala" })
            {
                try
                {
                    return TimeZoneInfo.FindSystemTimeZoneById(id);
                }
                catch (TimeZoneNotFoundException) { }
                catch (InvalidTimeZoneException) { }
            }

            return null;
        }
    }
}
