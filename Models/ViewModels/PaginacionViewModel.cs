using Microsoft.AspNetCore.Mvc;

namespace CIVS.Models.ViewModels
{
    /// <summary>
    /// Datos que necesita la parcial _Paginacion para dibujar los controles y
    /// armar los enlaces conservando los filtros de la pantalla.
    /// </summary>
    public class PaginacionViewModel
    {
        public int PaginaActual { get; init; } = 1;
        public int TotalPaginas { get; init; } = 1;
        public int Desde { get; init; }
        public int Hasta { get; init; }
        public int Total { get; init; }

        /// <summary>Acción del controlador a la que apuntan los enlaces.</summary>
        public string Accion { get; init; } = "Index";

        public string? Controlador { get; init; }

        /// <summary>
        /// Filtros vigentes (búsqueda, rango de fechas, rol...). Se reinyectan en
        /// cada enlace para que al cambiar de página no se pierda el filtro.
        /// </summary>
        public IDictionary<string, string?> Parametros { get; init; }
            = new Dictionary<string, string?>();

        public string UrlDePagina(IUrlHelper url, int pagina)
        {
            if (pagina < 1) pagina = 1;
            if (pagina > TotalPaginas) pagina = TotalPaginas;

            var valores = new RouteValueDictionary { ["pagina"] = pagina };

            foreach (var (clave, valor) in Parametros)
            {
                if (!string.IsNullOrWhiteSpace(valor))
                    valores[clave] = valor;
            }

            return url.Action(Accion, Controlador, valores) ?? "#";
        }

        /// <summary>
        /// Ventana de números alrededor de la página actual, para no dibujar
        /// cientos de botones cuando hay muchas páginas.
        /// </summary>
        public IEnumerable<int> PaginasVisibles(int ventana = 2)
        {
            var inicio = Math.Max(1, PaginaActual - ventana);
            var fin = Math.Min(TotalPaginas, PaginaActual + ventana);

            for (var i = inicio; i <= fin; i++)
                yield return i;
        }
    }
}
