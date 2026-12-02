namespace CIVS.Services.Fel
{
    /// <summary>
    /// Configuración del régimen FEL (Factura Electrónica en Línea) de la SAT.
    ///
    /// Los datos del emisor son los que la clínica tiene inscritos en la SAT: si
    /// no coinciden exactamente, el certificador rechaza el DTE. Las credenciales
    /// del certificador NO van en appsettings.json: se configuran con User Secrets
    /// o variables de entorno (Fel__Certificador__Usuario, Fel__Certificador__Llave),
    /// igual que la cadena de conexión y el correo.
    /// </summary>
    public class OpcionesFel
    {
        public const string Seccion = "Fel";

        /// <summary>
        /// Si está en false, las facturas se emiten sin DTE y quedan como
        /// documento interno. Sirve para instalar el sistema en una clínica que
        /// todavía no tiene su habilitación FEL lista.
        /// </summary>
        public bool Habilitado { get; set; } = true;

        /// <summary>
        /// Certificador a usar. "Simulado" genera DTE con datos ficticios para
        /// demostraciones y pruebas; "Infile" llama al certificador real.
        /// </summary>
        public ModoFel Modo { get; set; } = ModoFel.Simulado;

        public DatosEmisorFel Emisor { get; set; } = new();

        public OpcionesCertificador Certificador { get; set; } = new();
    }

    public enum ModoFel
    {
        /// <summary>
        /// No llama a ningún certificador: arma el XML real y le pone una
        /// autorización ficticia. El DTE resultante NO tiene validez fiscal.
        /// </summary>
        Simulado = 0,

        /// <summary>Certificador INFILE, S.A. (NIT 12521337).</summary>
        Infile = 1
    }

    /// <summary>
    /// Datos del emisor tal como están inscritos en la SAT. Van en el nodo
    /// Emisor de cada DTE.
    /// </summary>
    public class DatosEmisorFel
    {
        /// <summary>NIT sin guiones ni espacios. Ej: "12345678".</summary>
        public string Nit { get; set; } = string.Empty;

        /// <summary>Razón social o nombre completo del contribuyente.</summary>
        public string Nombre { get; set; } = string.Empty;

        public string NombreComercial { get; set; } = string.Empty;

        /// <summary>
        /// Código del establecimiento según la SAT. La casa matriz suele ser 1.
        /// Cada sucursal tiene el suyo y factura con su propio código.
        /// </summary>
        public int CodigoEstablecimiento { get; set; } = 1;

        /// <summary>
        /// Afiliación al IVA: GEN (régimen general), PEQ (pequeño contribuyente),
        /// EXE (exento), entre otras. Debe coincidir con la inscripción en la SAT,
        /// porque determina qué frases y qué IVA acepta el certificador.
        /// </summary>
        public string AfiliacionIva { get; set; } = "GEN";

        public string? Correo { get; set; }

        public string Direccion { get; set; } = "Ciudad";

        public int CodigoPostal { get; set; } = 1001;

        public string Municipio { get; set; } = "Guatemala";

        public string Departamento { get; set; } = "Guatemala";

        /// <summary>Código ISO 3166-1 alfa-2. Guatemala es "GT".</summary>
        public string Pais { get; set; } = "GT";

        /// <summary>
        /// Frases que la SAT exige en el DTE segun el regimen del emisor. Si
        /// queda vacia, el generador usa el valor por omision que corresponde a
        /// la afiliacion al IVA configurada.
        /// </summary>
        public List<FraseFel> Frases { get; set; } = new();
    }

    public class OpcionesCertificador
    {
        /// <summary>
        /// Endpoint de certificación. Las rutas de INFILE que circulan en los SDK
        /// de la comunidad apuntan a certificador.feel.com.gt; hay que confirmar
        /// la vigente con el certificador antes de salir a producción.
        /// </summary>
        public string UrlCertificacion { get; set; } = string.Empty;

        /// <summary>Endpoint de anulación de DTE.</summary>
        public string UrlAnulacion { get; set; } = string.Empty;

        /// <summary>
        /// Endpoint del servicio de firma. Algunos certificadores firman y
        /// certifican en una sola llamada; otros exigen firmar antes, en un
        /// servicio aparte. Si queda vacío, se asume que certificar también firma.
        /// </summary>
        public string? UrlFirma { get; set; }

        /// <summary>Usuario o identificador de la llave de API.</summary>
        public string Usuario { get; set; } = string.Empty;

        /// <summary>Llave de API. Credencial: nunca en appsettings.json.</summary>
        public string Llave { get; set; } = string.Empty;

        /// <summary>Usuario del servicio de firma, cuando es distinto.</summary>
        public string? UsuarioFirma { get; set; }

        /// <summary>Llave del servicio de firma, cuando es distinta.</summary>
        public string? LlaveFirma { get; set; }

        /// <summary>Alias del certificado de firma del emisor.</summary>
        public string? AliasFirma { get; set; }

        /// <summary>Correo al que el certificador envía copia del DTE.</summary>
        public string? CorreoCopia { get; set; }

        public int TiempoEsperaSegundos { get; set; } = 30;
    }
}

namespace CIVS.Services.Fel
{
    /// <summary>
    /// Frase obligatoria del DTE. Qué frases van en la factura depende del
    /// régimen del contribuyente, así que las define el contador de la clínica;
    /// el sistema solo las transcribe. Los códigos están en el catálogo de
    /// frases que publica la SAT.
    /// </summary>
    public class FraseFel
    {
        /// <summary>Tipo de frase, del 1 al 12 según el catálogo de la SAT.</summary>
        public int TipoFrase { get; set; }

        /// <summary>Escenario dentro de ese tipo de frase.</summary>
        public int CodigoEscenario { get; set; }
    }
}
