using CIVS.Data;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace CIVS.Services.Implementations
{
    public class FolioService : IFolioService
    {
        private const string SerieFactura = "F";

        private readonly AppDbContext _context;
        private readonly IRelojClinica _reloj;

        public FolioService(AppDbContext context, IRelojClinica reloj)
        {
            _context = context;
            _reloj = reloj;
        }

        public async Task<string> SiguienteNumeroFacturaAsync(CancellationToken cancellationToken = default)
        {
            // El año del correlativo es el de Guatemala: si no, entre las 18:00 y
            // medianoche del 31 de diciembre ya se estaría facturando del año siguiente.
            var anio = _reloj.Ahora.Year;
            var numero = await ReservarNumeroAsync(SerieFactura, anio, cancellationToken);

            return $"{SerieFactura}-{anio}-{numero:D5}";
        }

        /// <summary>
        /// Incrementa el contador y devuelve el valor nuevo en una sola sentencia.
        /// El UPDATE ... OUTPUT es atómico: SQL Server toma el bloqueo de la fila,
        /// así que dos peticiones concurrentes reciben números distintos sin que
        /// haga falta bloquear a mano ni reintentar.
        /// </summary>
        private async Task<int> ReservarNumeroAsync(
            string serie,
            int anio,
            CancellationToken cancellationToken)
        {
            const string sqlIncrementar = @"
                UPDATE Correlativos
                SET CorrelativoUltimoNumero = CorrelativoUltimoNumero + 1
                OUTPUT inserted.CorrelativoUltimoNumero AS Value
                WHERE CorrelativoSerie = {0} AND CorrelativoAnio = {1};";

            var resultado = await _context.Database
                .SqlQueryRaw<int>(sqlIncrementar, serie, anio)
                .ToListAsync(cancellationToken);

            if (resultado.Count > 0)
                return resultado[0];

            // Primera factura de esta serie/año: hay que crear el contador.
            // El índice único sobre (Serie, Año) evita que dos peticiones creen
            // dos filas; la que pierda la carrera reintenta el UPDATE.
            try
            {
                _context.Correlativos.Add(new Correlativo
                {
                    CorrelativoSerie = serie,
                    CorrelativoAnio = anio,
                    CorrelativoUltimoNumero = 1
                });

                await _context.SaveChangesAsync(cancellationToken);
                return 1;
            }
            catch (DbUpdateException)
            {
                // Otra petición creó la fila primero: descartamos nuestra entidad
                // pendiente y volvemos a pedir el número por la vía normal.
                foreach (var entry in _context.ChangeTracker
                             .Entries<Correlativo>()
                             .Where(e => e.State == EntityState.Added)
                             .ToList())
                {
                    entry.State = EntityState.Detached;
                }

                resultado = await _context.Database
                    .SqlQueryRaw<int>(sqlIncrementar, serie, anio)
                    .ToListAsync(cancellationToken);

                if (resultado.Count > 0)
                    return resultado[0];

                throw new InvalidOperationException(
                    $"No se pudo reservar un correlativo para la serie {serie} del año {anio}.");
            }
        }
    }
}
