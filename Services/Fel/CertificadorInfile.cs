using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CIVS.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace CIVS.Services.Fel
{
    /// <summary>
    /// Certificador INFILE, S.A. (NIT 12521337), autorizado por la SAT.
    ///
    /// El circuito tiene dos pasos: primero se firma el XML con el certificado
    /// del emisor en el servicio de firma, y después se manda el XML firmado a
    /// certificar. Si no se configura URL de firma, se asume que el endpoint de
    /// certificación hace las dos cosas, que es como trabajan otros proveedores.
    ///
    /// IMPORTANTE antes de producción: las rutas, los nombres de los encabezados
    /// y la forma exacta de la respuesta hay que confirmarlos con el certificador
    /// contratado y probarlos contra su ambiente de pruebas. Lo que está acá
    /// sigue la forma que usan los SDK públicos de la comunidad, no una
    /// especificación oficial, y cada certificador la resuelve a su manera.
    /// Todo es configurable justamente por eso.
    /// </summary>
    public class CertificadorInfile : ICertificadorDte
    {
        private readonly HttpClient _http;
        private readonly OpcionesFel _opciones;
        private readonly IRelojClinica _reloj;
        private readonly ILogger<CertificadorInfile> _logger;

        public CertificadorInfile(
            HttpClient http,
            IOptions<OpcionesFel> opciones,
            IRelojClinica reloj,
            ILogger<CertificadorInfile> logger)
        {
            _http = http;
            _opciones = opciones.Value;
            _reloj = reloj;
            _logger = logger;

            _http.Timeout = TimeSpan.FromSeconds(
                Math.Clamp(_opciones.Certificador.TiempoEsperaSegundos, 5, 120));
        }

        public string Nombre => "INFILE, S.A.";

        public bool EsSimulado => false;

        public async Task<ResultadoCertificacion> CertificarAsync(
            string xmlDte,
            string referencia,
            CancellationToken cancellationToken = default)
        {
            var certificador = _opciones.Certificador;

            if (string.IsNullOrWhiteSpace(certificador.UrlCertificacion))
                return ResultadoCertificacion.Fallo("No está configurada la URL de certificación del DTE.");

            try
            {
                var xmlFirmado = await FirmarAsync(xmlDte, esAnulacion: false, cancellationToken);

                if (xmlFirmado.Error != null)
                    return ResultadoCertificacion.Fallo(xmlFirmado.Error);

                using var solicitud = new HttpRequestMessage(
                    HttpMethod.Post, certificador.UrlCertificacion)
                {
                    Content = JsonContent.Create(new
                    {
                        nit_emisor = GeneradorXmlDte.NormalizarNit(_opciones.Emisor.Nit),
                        correo_copia = certificador.CorreoCopia ?? string.Empty,
                        xml_dte = xmlFirmado.Base64
                    })
                };

                AgregarCredenciales(solicitud, certificador.Usuario, certificador.Llave);

                using var respuesta = await _http.SendAsync(solicitud, cancellationToken);
                var cuerpo = await respuesta.Content.ReadAsStringAsync(cancellationToken);

                if (!respuesta.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "El certificador respondió {Codigo} al certificar {Referencia}: {Cuerpo}",
                        (int)respuesta.StatusCode, referencia, Recortar(cuerpo));

                    // Un 5xx es del lado del certificador y puede pasar; un 4xx
                    // es la solicitud y reintentarla da lo mismo.
                    return ResultadoCertificacion.Fallo(
                        $"El certificador respondió {(int)respuesta.StatusCode}. {DescribirError(cuerpo)}",
                        esReintentable: (int)respuesta.StatusCode >= 500);
                }

                return LeerCertificacion(cuerpo, referencia);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Se agotó el tiempo de espera. No se sabe si el certificador
                // alcanzó a emitir el DTE, así que no se reintenta a ciegas:
                // queda pendiente para que alguien lo resuelva viendo el estado.
                _logger.LogError("Se agotó el tiempo de espera al certificar {Referencia}.", referencia);

                return ResultadoCertificacion.Fallo(
                    "El certificador no respondió en el tiempo esperado. " +
                    "Verifique en el portal del certificador si el DTE quedó emitido antes de reintentar.");
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "No se pudo contactar al certificador para {Referencia}.", referencia);

                return ResultadoCertificacion.Fallo(
                    "No se pudo contactar al certificador. La factura quedó pendiente de certificar.",
                    esReintentable: true);
            }
        }

        public async Task<ResultadoAnulacion> AnularAsync(
            string xmlAnulacion,
            string referencia,
            CancellationToken cancellationToken = default)
        {
            var certificador = _opciones.Certificador;

            if (string.IsNullOrWhiteSpace(certificador.UrlAnulacion))
                return ResultadoAnulacion.Fallo("No está configurada la URL de anulación de DTE.");

            try
            {
                var xmlFirmado = await FirmarAsync(xmlAnulacion, esAnulacion: true, cancellationToken);

                if (xmlFirmado.Error != null)
                    return ResultadoAnulacion.Fallo(xmlFirmado.Error);

                using var solicitud = new HttpRequestMessage(
                    HttpMethod.Post, certificador.UrlAnulacion)
                {
                    Content = JsonContent.Create(new
                    {
                        nit_emisor = GeneradorXmlDte.NormalizarNit(_opciones.Emisor.Nit),
                        correo_copia = certificador.CorreoCopia ?? string.Empty,
                        xml_dte = xmlFirmado.Base64
                    })
                };

                AgregarCredenciales(solicitud, certificador.Usuario, certificador.Llave);

                using var respuesta = await _http.SendAsync(solicitud, cancellationToken);
                var cuerpo = await respuesta.Content.ReadAsStringAsync(cancellationToken);

                if (!respuesta.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "El certificador respondió {Codigo} al anular {Referencia}: {Cuerpo}",
                        (int)respuesta.StatusCode, referencia, Recortar(cuerpo));

                    return ResultadoAnulacion.Fallo(
                        $"El certificador respondió {(int)respuesta.StatusCode}. {DescribirError(cuerpo)}",
                        esReintentable: (int)respuesta.StatusCode >= 500);
                }

                using var documento = JsonDocument.Parse(cuerpo);
                var raiz = documento.RootElement;

                if (!EsExitoso(raiz))
                    return ResultadoAnulacion.Fallo(DescribirError(cuerpo));

                return new ResultadoAnulacion(
                    Exito: true,
                    Uuid: Texto(raiz, "uuid"),
                    FechaAnulacion: _reloj.Ahora);
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ResultadoAnulacion.Fallo(
                    "El certificador no respondió en el tiempo esperado al anular el DTE.",
                    esReintentable: true);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "No se pudo contactar al certificador para anular {Referencia}.", referencia);

                return ResultadoAnulacion.Fallo(
                    "No se pudo contactar al certificador para anular el DTE.",
                    esReintentable: true);
            }
            catch (JsonException)
            {
                return ResultadoAnulacion.Fallo("El certificador devolvió una respuesta que no se pudo interpretar.");
            }
        }

        // ── Firma ────────────────────────────────────────────────────────────

        private record XmlFirmado(string? Base64, string? Error);

        /// <summary>
        /// Firma el XML con el certificado del emisor. Si no hay servicio de
        /// firma configurado, se manda el XML sin firmar y se deja que el
        /// endpoint de certificación la ponga.
        /// </summary>
        private async Task<XmlFirmado> FirmarAsync(
            string xml,
            bool esAnulacion,
            CancellationToken cancellationToken)
        {
            var certificador = _opciones.Certificador;
            var xmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(xml));

            if (string.IsNullOrWhiteSpace(certificador.UrlFirma))
                return new XmlFirmado(xmlBase64, null);

            using var solicitud = new HttpRequestMessage(HttpMethod.Post, certificador.UrlFirma)
            {
                Content = JsonContent.Create(new
                {
                    llave = certificador.LlaveFirma ?? certificador.Llave,
                    archivo = xmlBase64,
                    alias = certificador.AliasFirma ?? certificador.UsuarioFirma ?? certificador.Usuario,
                    es_anulacion = esAnulacion ? "S" : "N"
                })
            };

            AgregarCredenciales(
                solicitud,
                certificador.UsuarioFirma ?? certificador.Usuario,
                certificador.LlaveFirma ?? certificador.Llave);

            using var respuesta = await _http.SendAsync(solicitud, cancellationToken);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(cancellationToken);

            if (!respuesta.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "El servicio de firma respondió {Codigo}: {Cuerpo}",
                    (int)respuesta.StatusCode, Recortar(cuerpo));

                return new XmlFirmado(null, $"No se pudo firmar el documento. {DescribirError(cuerpo)}");
            }

            try
            {
                using var documento = JsonDocument.Parse(cuerpo);
                var firmado = Texto(documento.RootElement, "archivo");

                return string.IsNullOrWhiteSpace(firmado)
                    ? new XmlFirmado(null, "El servicio de firma no devolvió el documento firmado.")
                    : new XmlFirmado(firmado, null);
            }
            catch (JsonException)
            {
                return new XmlFirmado(null, "El servicio de firma devolvió una respuesta que no se pudo interpretar.");
            }
        }

        // ── Lectura de respuestas ────────────────────────────────────────────

        private ResultadoCertificacion LeerCertificacion(string cuerpo, string referencia)
        {
            try
            {
                using var documento = JsonDocument.Parse(cuerpo);
                var raiz = documento.RootElement;

                if (!EsExitoso(raiz))
                {
                    var error = DescribirError(cuerpo);

                    _logger.LogError("El certificador rechazó {Referencia}: {Error}", referencia, error);

                    return ResultadoCertificacion.Fallo(error);
                }

                var uuid = Texto(raiz, "uuid");

                if (string.IsNullOrWhiteSpace(uuid))
                {
                    return ResultadoCertificacion.Fallo(
                        "El certificador respondió correctamente pero sin número de autorización.");
                }

                var xmlCertificado = Texto(raiz, "xml_certificado");

                return new ResultadoCertificacion(
                    Exito: true,
                    Uuid: uuid.ToUpperInvariant(),
                    Serie: Texto(raiz, "serie"),
                    Numero: Texto(raiz, "numero"),
                    FechaCertificacion: Fecha(raiz, "fecha") ?? _reloj.Ahora,
                    NitCertificador: Texto(raiz, "nit_certificador"),
                    NombreCertificador: Nombre,
                    XmlCertificado: DecodificarSiEsBase64(xmlCertificado));
            }
            catch (JsonException)
            {
                _logger.LogError(
                    "El certificador devolvió una respuesta ilegible para {Referencia}: {Cuerpo}",
                    referencia, Recortar(cuerpo));

                return ResultadoCertificacion.Fallo(
                    "El certificador devolvió una respuesta que no se pudo interpretar.");
            }
        }

        private static bool EsExitoso(JsonElement raiz)
        {
            if (raiz.TryGetProperty("resultado", out var resultado))
            {
                return resultado.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => bool.TryParse(resultado.GetString(), out var valor) && valor,
                    _ => false
                };
            }

            // Sin campo "resultado", se toma por bueno el haber recibido un UUID.
            return raiz.TryGetProperty("uuid", out var uuid)
                && !string.IsNullOrWhiteSpace(uuid.GetString());
        }

        /// <summary>
        /// Convierte el error del certificador en una frase que pueda leer quien
        /// está en caja. Los certificadores devuelven los motivos en campos con
        /// nombres distintos, así que se buscan los más comunes antes de caer en
        /// el cuerpo crudo.
        /// </summary>
        private static string DescribirError(string cuerpo)
        {
            if (string.IsNullOrWhiteSpace(cuerpo))
                return "El certificador no explicó el motivo.";

            try
            {
                using var documento = JsonDocument.Parse(cuerpo);
                var raiz = documento.RootElement;

                foreach (var campo in new[] { "descripcion_errores", "descripcion", "mensaje", "error" })
                {
                    if (!raiz.TryGetProperty(campo, out var valor))
                        continue;

                    var texto = valor.ValueKind == JsonValueKind.Array
                        ? string.Join(" | ", valor.EnumerateArray().Select(DescribirElemento))
                        : DescribirElemento(valor);

                    if (!string.IsNullOrWhiteSpace(texto))
                        return Recortar(texto);
                }
            }
            catch (JsonException)
            {
                // No era JSON: se devuelve el cuerpo recortado.
            }

            return Recortar(cuerpo);
        }

        private static string DescribirElemento(JsonElement elemento) =>
            elemento.ValueKind switch
            {
                JsonValueKind.String => elemento.GetString() ?? string.Empty,
                JsonValueKind.Object =>
                    elemento.TryGetProperty("mensaje_error", out var mensaje)
                        ? mensaje.GetString() ?? elemento.ToString()
                        : elemento.ToString(),
                _ => elemento.ToString()
            };

        private static void AgregarCredenciales(HttpRequestMessage solicitud, string usuario, string llave)
        {
            // Nombres de encabezado según los SDK públicos del certificador.
            // Si el proveedor usa otros, hay que ajustarlos acá.
            solicitud.Headers.TryAddWithoutValidation("UsuarioApi", usuario);
            solicitud.Headers.TryAddWithoutValidation("LlaveApi", llave);
            solicitud.Headers.TryAddWithoutValidation("Usuario", usuario);
            solicitud.Headers.TryAddWithoutValidation("Llave", llave);
        }

        private static string? Texto(JsonElement raiz, string campo) =>
            raiz.TryGetProperty(campo, out var valor) && valor.ValueKind != JsonValueKind.Null
                ? valor.ValueKind == JsonValueKind.String ? valor.GetString() : valor.ToString()
                : null;

        private static DateTime? Fecha(JsonElement raiz, string campo) =>
            DateTime.TryParse(Texto(raiz, campo), out var fecha) ? fecha : null;

        /// <summary>
        /// Algunos certificadores devuelven el XML certificado en base64 y otros
        /// en texto plano. Se normaliza para guardar siempre el XML legible.
        /// </summary>
        private static string? DecodificarSiEsBase64(string? valor)
        {
            if (string.IsNullOrWhiteSpace(valor))
                return valor;

            if (valor.TrimStart().StartsWith('<'))
                return valor;

            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(valor));
            }
            catch (FormatException)
            {
                return valor;
            }
        }

        private static string Recortar(string texto) =>
            texto.Length <= 1900 ? texto : texto[..1900];
    }
}
