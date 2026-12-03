using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CIVS.Models;
using CIVS.Services.Interfaces;
using Microsoft.Extensions.Options;

namespace CIVS.Services.Fel
{
    public interface IGeneradorXmlDte
    {
        /// <summary>
        /// Arma el XML del DTE de una factura, sin firmar. La firma del emisor y
        /// la del certificador las agrega el certificador.
        /// </summary>
        string GenerarDte(Factura factura, string tipoDte);

        /// <summary>Arma el XML de anulación de un DTE ya certificado.</summary>
        string GenerarAnulacion(Factura factura, FacturaDte dte, string motivo);

        /// <summary>Tipo de DTE que corresponde a la afiliación del emisor.</summary>
        string TipoDtePorDefecto();
    }

    /// <summary>
    /// Genera el XML del régimen FEL conforme al esquema GT_Documento-0.2.1.xsd
    /// (namespace http://www.sat.gob.gt/dte/fel/0.2.0) y las anulaciones conforme
    /// a GT_AnulacionDocumento-0.1.0.xsd.
    ///
    /// El orden de los elementos NO es negociable: el XSD los declara en
    /// xs:sequence, así que un Descuento antes de Precio invalida el documento
    /// aunque los datos estén bien. Por eso cada nodo se arma en un solo lugar y
    /// en orden explícito.
    /// </summary>
    public class GeneradorXmlDte : IGeneradorXmlDte
    {
        private static readonly XNamespace Dte = "http://www.sat.gob.gt/dte/fel/0.2.0";
        private static readonly XNamespace Anulacion = "http://www.sat.gob.gt/dte/fel/0.1.0";

        /// <summary>
        /// Guatemala es UTC-6 todo el año (no aplica horario de verano), y el
        /// reloj de la clínica ya entrega hora local, así que el desfase que va
        /// en el XML es constante.
        /// </summary>
        private const string DesfaseGuatemala = "-06:00";

        /// <summary>
        /// Unidad de medida por omisión. El XSD la limita a 3 caracteres y la SAT
        /// no la valida contra un catálogo cerrado para servicios.
        /// </summary>
        private const string UnidadMedida = "UNI";

        private readonly OpcionesFel _opciones;
        private readonly IRelojClinica _reloj;

        public GeneradorXmlDte(IOptions<OpcionesFel> opciones, IRelojClinica reloj)
        {
            _opciones = opciones.Value;
            _reloj = reloj;
        }

        public string TipoDtePorDefecto() =>
            EsPequenoContribuyente()
                ? TiposDte.FacturaPequenoContribuyente
                : TiposDte.Factura;

        public string GenerarDte(Factura factura, string tipoDte)
        {
            if (factura.Paciente == null)
            {
                throw new InvalidOperationException(
                    $"La factura {factura.FacturaId} se intentó certificar sin cargar el paciente. " +
                    "El nodo Receptor del DTE no se puede armar sin él.");
            }

            if (factura.Detalles.Count == 0)
            {
                throw new InvalidOperationException(
                    $"La factura {factura.FacturaNumero} no tiene líneas. " +
                    "El esquema FEL exige al menos un Item.");
            }

            var items = new XElement(Dte + "Items");
            decimal granTotal = 0;
            decimal totalIva = 0;
            var numeroLinea = 1;

            foreach (var detalle in factura.Detalles)
            {
                var precioBruto = Redondear(detalle.DetalleCantidad * detalle.DetallePrecioUnitario);
                var descuento = Redondear(detalle.DetalleDescuento);

                // Una sola definicion, compartida con la validacion de cuadre y
                // con las vistas: si cada quien la calcula por su lado, el DTE
                // puede declarar un monto distinto del que cobra la factura.
                var totalLinea = TotalesFel.TotalLinea(detalle);

                var gravable = TotalesFel.MontoGravable(totalLinea);
                var iva = TotalesFel.MontoImpuesto(totalLinea);

                granTotal += totalLinea;
                totalIva += iva;

                // Un medicamento es un bien ("B"); la consulta y los exámenes son
                // servicios ("S"). La SAT usa esa marca en sus cruces de inventario.
                var bienOServicio = detalle.MedicamentoId.HasValue ? "B" : "S";

                items.Add(new XElement(Dte + "Item",
                    new XAttribute("NumeroLinea", numeroLinea++),
                    new XAttribute("BienOServicio", bienOServicio),
                    new XElement(Dte + "Cantidad", Numero(detalle.DetalleCantidad)),
                    new XElement(Dte + "UnidadMedida", UnidadMedida),
                    new XElement(Dte + "Descripcion", Recortar(detalle.DetalleDescripcion, 10000)),
                    new XElement(Dte + "PrecioUnitario", Numero(detalle.DetallePrecioUnitario)),
                    new XElement(Dte + "Precio", Numero(precioBruto)),
                    new XElement(Dte + "Descuento", Numero(descuento)),
                    new XElement(Dte + "Impuestos",
                        new XElement(Dte + "Impuesto",
                            new XElement(Dte + "NombreCorto", "IVA"),
                            // 1 = IVA tasa general. Es el único gravamen que aplica
                            // a servicios de salud privados y a la venta de farmacia.
                            new XElement(Dte + "CodigoUnidadGravable", 1),
                            new XElement(Dte + "MontoGravable", Numero(gravable)),
                            new XElement(Dte + "MontoImpuesto", Numero(iva)))),
                    new XElement(Dte + "Total", Numero(totalLinea))));
            }

            var documento = new XElement(Dte + "GTDocumento",
                new XAttribute(XNamespace.Xmlns + "dte", Dte.NamespaceName),
                new XAttribute("Version", "0.1"),
                new XElement(Dte + "SAT",
                    new XAttribute("ClaseDocumento", "dte"),
                    new XElement(Dte + "DTE",
                        new XAttribute("ID", "DatosCertificados"),
                        new XElement(Dte + "DatosEmision",
                            new XAttribute("ID", "DatosEmision"),
                            DatosGenerales(factura, tipoDte),
                            Emisor(),
                            Receptor(factura.Paciente),
                            Frases(),
                            items,
                            Totales(granTotal, totalIva)))));

            return Serializar(documento);
        }

        public string GenerarAnulacion(Factura factura, FacturaDte dte, string motivo)
        {
            if (string.IsNullOrWhiteSpace(dte.DteUuid))
            {
                throw new InvalidOperationException(
                    $"La factura {factura.FacturaNumero} no tiene número de autorización: " +
                    "no hay DTE certificado que anular.");
            }

            if (dte.DteFechaCertificacion == null)
            {
                throw new InvalidOperationException(
                    $"El DTE {dte.DteUuid} no tiene fecha de certificación, que la " +
                    "anulación necesita como FechaEmisionDocumentoAnular.");
            }

            var documento = new XElement(Anulacion + "GTAnulacionDocumento",
                new XAttribute(XNamespace.Xmlns + "dte", Anulacion.NamespaceName),
                new XAttribute("Version", "0.1"),
                new XElement(Anulacion + "SAT",
                    new XElement(Anulacion + "AnulacionDTE",
                        new XAttribute("ID", "DatosCertificados"),
                        new XElement(Anulacion + "DatosGenerales",
                            new XAttribute("ID", "DatosAnulacion"),
                            new XAttribute("NumeroDocumentoAAnular", dte.DteUuid.ToUpperInvariant()),
                            new XAttribute("NITEmisor", NormalizarNit(_opciones.Emisor.Nit)),
                            new XAttribute("IDReceptor", IdReceptor(factura.Paciente)),
                            new XAttribute("FechaEmisionDocumentoAnular",
                                FechaHora(dte.DteFechaCertificacion.Value)),
                            new XAttribute("FechaHoraAnulacion", FechaHora(_reloj.Ahora)),
                            new XAttribute("MotivoAnulacion", Recortar(motivo, 255))))));

            return Serializar(documento);
        }

        // ── Nodos del DTE ────────────────────────────────────────────────────

        private static XElement DatosGenerales(Factura factura, string tipoDte) =>
            new(Dte + "DatosGenerales",
                new XAttribute("Tipo", tipoDte),
                new XAttribute("FechaHoraEmision", FechaHora(factura.FacturaFecha)),
                new XAttribute("CodigoMoneda", "GTQ"));

        private XElement Emisor()
        {
            var emisor = _opciones.Emisor;

            var nodo = new XElement(Dte + "Emisor",
                new XAttribute("NITEmisor", NormalizarNit(emisor.Nit)),
                new XAttribute("NombreEmisor", Recortar(emisor.Nombre, 400)),
                new XAttribute("CodigoEstablecimiento", emisor.CodigoEstablecimiento),
                new XAttribute("NombreComercial", Recortar(emisor.NombreComercial, 255)),
                new XAttribute("AfiliacionIVA", emisor.AfiliacionIva));

            if (!string.IsNullOrWhiteSpace(emisor.Correo))
                nodo.Add(new XAttribute("CorreoEmisor", emisor.Correo.Trim()));

            nodo.Add(new XElement(Dte + "DireccionEmisor",
                new XElement(Dte + "Direccion", Recortar(emisor.Direccion, 200)),
                new XElement(Dte + "CodigoPostal", emisor.CodigoPostal),
                new XElement(Dte + "Municipio", Recortar(emisor.Municipio, 100)),
                new XElement(Dte + "Departamento", Recortar(emisor.Departamento, 100)),
                new XElement(Dte + "Pais", emisor.Pais)));

            return nodo;
        }

        private XElement Receptor(Paciente paciente)
        {
            var nombre = $"{paciente.PacienteNombres} {paciente.PacienteApellido}".Trim();

            var nodo = new XElement(Dte + "Receptor",
                new XAttribute("IDReceptor", IdReceptor(paciente)),
                new XAttribute("NombreReceptor", Recortar(nombre, 400)));

            if (!string.IsNullOrWhiteSpace(paciente.PacienteCorreo))
                nodo.Add(new XAttribute("CorreoReceptor", paciente.PacienteCorreo.Trim()));

            // La dirección del receptor es opcional en el esquema, pero los
            // certificadores la exigen cuando el receptor factura con NIT propio.
            if (!string.IsNullOrWhiteSpace(paciente.PacienteDireccion))
            {
                nodo.Add(new XElement(Dte + "DireccionReceptor",
                    new XElement(Dte + "Direccion", Recortar(paciente.PacienteDireccion, 200)),
                    new XElement(Dte + "CodigoPostal", _opciones.Emisor.CodigoPostal),
                    new XElement(Dte + "Municipio", Recortar(_opciones.Emisor.Municipio, 100)),
                    new XElement(Dte + "Departamento", Recortar(_opciones.Emisor.Departamento, 100)),
                    new XElement(Dte + "Pais", _opciones.Emisor.Pais)));
            }

            return nodo;
        }

        /// <summary>
        /// Frases del DTE. Si la clínica no configuró ninguna se usa la que
        /// corresponde a su afiliación: el pequeño contribuyente debe declarar
        /// que no genera derecho a crédito fiscal (tipo 4, escenario 9) y el
        /// régimen general que está sujeto a pagos trimestrales del ISR
        /// (tipo 1, escenario 1). El contador de la clínica confirma cuáles
        /// le toca llevar.
        /// </summary>
        private XElement Frases()
        {
            var frases = _opciones.Emisor.Frases;

            if (frases.Count == 0)
            {
                frases = EsPequenoContribuyente()
                    ? new List<FraseFel> { new() { TipoFrase = 4, CodigoEscenario = 9 } }
                    : new List<FraseFel> { new() { TipoFrase = 1, CodigoEscenario = 1 } };
            }

            var nodo = new XElement(Dte + "Frases");

            foreach (var frase in frases)
            {
                nodo.Add(new XElement(Dte + "Frase",
                    new XAttribute("TipoFrase", frase.TipoFrase),
                    new XAttribute("CodigoEscenario", frase.CodigoEscenario)));
            }

            return nodo;
        }

        private static XElement Totales(decimal granTotal, decimal totalIva) =>
            new(Dte + "Totales",
                new XElement(Dte + "TotalImpuestos",
                    new XElement(Dte + "TotalImpuesto",
                        new XAttribute("NombreCorto", "IVA"),
                        new XAttribute("TotalMontoImpuesto", Numero(totalIva)))),
                new XElement(Dte + "GranTotal", Numero(granTotal)));

        // ── Utilidades ───────────────────────────────────────────────────────

        private bool EsPequenoContribuyente() =>
            string.Equals(_opciones.Emisor.AfiliacionIva, "PEQ", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Identificador del receptor: su NIT, o "CF" si no dio uno. Mandar un NIT
        /// con guiones es el rechazo más común del certificador.
        /// </summary>
        private static string IdReceptor(Paciente? paciente)
        {
            var nit = NormalizarNit(paciente?.PacienteNIT);

            return string.IsNullOrEmpty(nit) ? "CF" : nit;
        }

        /// <summary>
        /// Deja el NIT como lo quiere el esquema: sin guiones, espacios ni puntos,
        /// y con la K de verificación en mayúscula.
        /// </summary>
        public static string NormalizarNit(string? nit)
        {
            if (string.IsNullOrWhiteSpace(nit))
                return string.Empty;

            return Regex.Replace(nit, "[^0-9kK]", string.Empty).ToUpperInvariant();
        }

        /// <summary>
        /// xs:dateTime con el desfase de Guatemala. Sin el desfase, el
        /// certificador interpreta la hora como UTC y rechaza los DTE emitidos
        /// después de las 18:00 por venir "del futuro".
        /// </summary>
        private static string FechaHora(DateTime fecha) =>
            fecha.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture) + DesfaseGuatemala;

        private static decimal Redondear(decimal valor) =>
            Math.Round(valor, 2, MidpointRounding.AwayFromZero);

        private static string Numero(decimal valor) =>
            valor.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Recortar(string? texto, int maximo)
        {
            texto = (texto ?? string.Empty).Trim();

            return texto.Length <= maximo ? texto : texto[..maximo];
        }

        private static string Serializar(XElement raiz)
        {
            // Sin declaración XML con encoding: el XML viaja en base64 dentro de
            // un JSON, y una declaración que diga UTF-16 rompe la firma.
            return new XDocument(raiz).ToString(SaveOptions.DisableFormatting);
        }
    }
}
