using Microsoft.EntityFrameworkCore;

namespace CIVS.Models.ViewModels
{
    /// <summary>
    /// Una página de resultados. Los listados traían la tabla completa con
    /// ToListAsync(): con pocos cientos de filas se nota poco, pero el historial
    /// de pacientes y la auditoría sólo crecen, y esa consulta nunca deja de
    /// crecer con ellos.
    /// </summary>
    public class PaginaDe<T>
    {
        public const int TamañoPorDefecto = 25;
        public const int TamañoMaximo = 200;

        public IReadOnlyList<T> Elementos { get; init; } = new List<T>();

        public int PaginaActual { get; init; } = 1;

        public int TamañoPagina { get; init; } = TamañoPorDefecto;

        public int TotalElementos { get; init; }

        public int TotalPaginas =>
            TamañoPagina <= 0 ? 1 : (int)Math.Ceiling(TotalElementos / (double)TamañoPagina);

        public bool HayAnterior => PaginaActual > 1;

        public bool HaySiguiente => PaginaActual < TotalPaginas;

        /// <summary>Número de la primera fila de esta página, para el "mostrando X–Y de Z".</summary>
        public int Desde => TotalElementos == 0 ? 0 : ((PaginaActual - 1) * TamañoPagina) + 1;

        public int Hasta => Math.Min(PaginaActual * TamañoPagina, TotalElementos);

        public bool EstaVacia => TotalElementos == 0;

        /// <summary>
        /// Ejecuta la consulta pidiendo sólo la página solicitada. El conteo y la
        /// página se resuelven en la base, no en memoria.
        /// </summary>
        public static async Task<PaginaDe<T>> CrearAsync(
            IQueryable<T> consulta,
            int pagina,
            int tamañoPagina = TamañoPorDefecto,
            CancellationToken cancellationToken = default)
        {
            if (pagina < 1)
                pagina = 1;

            tamañoPagina = Math.Clamp(tamañoPagina, 1, TamañoMaximo);

            var total = await consulta.CountAsync(cancellationToken);

            // Si el usuario pide una página que ya no existe (porque se borraron
            // filas), se lo lleva a la última en vez de mostrarle una lista vacía.
            var totalPaginas = (int)Math.Ceiling(total / (double)tamañoPagina);

            if (totalPaginas > 0 && pagina > totalPaginas)
                pagina = totalPaginas;

            var elementos = await consulta
                .Skip((pagina - 1) * tamañoPagina)
                .Take(tamañoPagina)
                .ToListAsync(cancellationToken);

            return new PaginaDe<T>
            {
                Elementos = elementos,
                PaginaActual = pagina,
                TamañoPagina = tamañoPagina,
                TotalElementos = total
            };
        }
    }
}
