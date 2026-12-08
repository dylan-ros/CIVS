using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.InMemory.Infrastructure.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CIVS.Tests;

/// <summary>
/// Andamiaje común: una base en memoria distinta por prueba y datos mínimos
/// (paciente, médico, cita, consulta, examen, medicamentos, método de pago).
/// </summary>
public abstract class BaseDePruebas : IDisposable
{
    protected AppDbContext Contexto { get; }

    protected BaseDePruebas()
    {
        var opciones = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"civs-pruebas-{Guid.NewGuid()}")
            // El proveedor en memoria no tiene transacciones reales; los servicios
            // sí las abren. Se silencia el aviso para poder probar su lógica.
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        Contexto = new AppDbContext(opciones);
    }

    /// <summary>Reloj fijo, para que las pruebas no dependan de la hora real.</summary>
    protected sealed class RelojFijo : IRelojClinica
    {
        public RelojFijo(DateTime ahora) => Ahora = ahora;

        public DateTime Ahora { get; }
        public DateTime Hoy => Ahora.Date;
        public DateTime AHoraLocal(DateTime utc) => utc;
    }

    /// <summary>Folio predecible, para poder afirmar sobre el número de factura.</summary>
    protected sealed class FolioDePrueba : IFolioService
    {
        private int _siguiente = 1;

        public Task<string> SiguienteNumeroFacturaAsync(CancellationToken cancellationToken = default)
            => Task.FromResult($"F-2026-{_siguiente++:D5}");
    }

    /// <summary>
    /// Escribe la bitácora igual que la de producción, pero sin HttpContext:
    /// no hay usuario autenticado en una prueba. Agrega al contexto y no
    /// guarda, como la de verdad, para que entre en la misma transacción.
    /// </summary>
    protected sealed class AuditoriaDePrueba : IAuditoriaService
    {
        private readonly AppDbContext _contexto;
        private readonly DateTime _ahora;

        public AuditoriaDePrueba(AppDbContext contexto, DateTime ahora)
        {
            _contexto = contexto;
            _ahora = ahora;
        }

        public void Registrar(string accion, string entidad, string? entidadId, string descripcion)
            => RegistrarPara(null, accion, entidad, entidadId, descripcion);

        public void RegistrarPara(
            int? usuarioId, string accion, string entidad, string? entidadId, string descripcion)
            => _contexto.Auditorias.Add(new Auditoria
            {
                UsuarioId = usuarioId,
                AuditoriaAccion = accion,
                AuditoriaEntidad = entidad,
                AuditoriaEntidadId = entidadId,
                AuditoriaDescripcion = descripcion,
                AuditoriaFecha = _ahora,
                AuditoriaEstado = true
            });
    }

    protected static ILogger<T> SinLogs<T>() => NullLogger<T>.Instance;

    // ── Datos de apoyo ───────────────────────────────────────────────────────

    protected async Task<(int consultaId, int citaId)> SembrarConsultaAsync(
        decimal precioExamen = 85m,
        bool conExamen = true)
    {
        var especialidad = new Especialidad
        {
            EspecialidadNombre = "General",
            EspecialidadEstado = true
        };

        var paciente = new Paciente
        {
            PacienteDPI = "1234567890123",
            PacienteNombres = "Ana",
            PacienteApellido = "López",
            PacienteTelefono = "55551234",
            PacienteCorreo = "ana@test.com",
            PacienteDireccion = "Zona 1",
            PacienteNacimiento = new DateTime(1990, 1, 1),
            PacienteEstado = true
        };

        var medico = new Medico
        {
            Especialidad = especialidad,
            MedicoNombres = "Carlos",
            MedicoApellidos = "Ruiz",
            MedicoColegiado = "12345",
            MedicoTelefono = "55559999",
            MedicoEstado = true
        };

        var cita = new Cita
        {
            Paciente = paciente,
            Medico = medico,
            CitaFechaInicio = new DateTime(2026, 9, 22, 9, 0, 0),
            CitaFechafin = new DateTime(2026, 9, 22, 9, 30, 0),
            CitaMotivo = "Control",
            EstadoCita = EstadoCita.atendida
        };

        var consulta = new Consulta
        {
            Cita = cita,
            ConsultaSignosVitales = "TA 120/80",
            ConsultaNotasClinicas = "Sin hallazgos",
            ConsultaPlanTratamiento = "Reposo",
            ConsultaEstado = true
        };

        Contexto.Consultas.Add(consulta);

        if (conExamen)
        {
            var examen = new Examen
            {
                ExamenNombre = "Hematología completa",
                ExamenPrecio = precioExamen,
                ExamenEstado = true
            };

            Contexto.OrdenExamenes.Add(new OrdenExamen
            {
                Consulta = consulta,
                Examen = examen,
                OrdenEstado = EstadoOrdenExamen.Solicitado
            });
        }

        await Contexto.SaveChangesAsync();

        return (consulta.ConsultaId, cita.CitaId);
    }

    protected async Task<Medicamento> SembrarMedicamentoAsync(
        string nombre,
        decimal precio,
        string? presentacion = null,
        string? concentracion = null)
    {
        var medicamento = new Medicamento
        {
            MedicamentoNombre = nombre,
            MedicamentoPrecio = precio,
            MedicamentoPresentacion = presentacion,
            MedicamentoConcentracion = concentracion,
            MedicamentoEstado = true
        };

        Contexto.Medicamentos.Add(medicamento);
        await Contexto.SaveChangesAsync();

        return medicamento;
    }

    protected async Task<MetodoPago> SembrarMetodoPagoAsync(
        string nombre = "Efectivo",
        bool activo = true)
    {
        var metodo = new MetodoPago
        {
            MetodoPagoNombre = nombre,
            MetodoPagoEstado = activo
        };

        Contexto.MetodoPagos.Add(metodo);
        await Contexto.SaveChangesAsync();

        return metodo;
    }

    public void Dispose()
    {
        Contexto.Dispose();
        GC.SuppressFinalize(this);
    }
}
