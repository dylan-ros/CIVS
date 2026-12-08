using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace CIVS.Models
{
    public enum EstadoDte
    {
        /// <summary>Armado pero todavía sin certificar (certificador caído, sin red, etc.).</summary>
        Pendiente = 1,

        /// <summary>Certificado por la SAT: tiene número de autorización y validez fiscal.</summary>
        Certificado = 2,

        /// <summary>El certificador lo rechazó. El motivo queda en DteError.</summary>
        Rechazado = 3,

        /// <summary>Anulado ante la SAT con un documento de anulación.</summary>
        Anulado = 4
    }

    /// <summary>
    /// Documento Tributario Electrónico de una factura: el rastro de su paso por
    /// el régimen FEL de la SAT.
    ///
    /// Vive en su propia tabla y no como columnas de Factura por dos razones: los
    /// XML enviado y certificado son campos grandes que no deben viajar en cada
    /// listado de facturas, y el ciclo de vida del DTE (pendiente, certificado,
    /// rechazado, anulado) es distinto del estado de cobro de la factura.
    /// </summary>
    public class FacturaDte
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int FacturaDteId { get; set; }

        [Required]
        public int FacturaId { get; set; }

        [ForeignKey(nameof(FacturaId))]
        public Factura Factura { get; set; } = null!;

        /// <summary>
        /// Tipo de DTE según el catálogo de la SAT: FACT (factura), FPEQ (factura
        /// de pequeño contribuyente), FCAM (factura cambiaria), NCRE (nota de
        /// crédito), entre otros.
        /// </summary>
        [Required, StringLength(10)]
        public string DteTipo { get; set; } = TiposDte.Factura;

        public EstadoDte DteEstado { get; set; } = EstadoDte.Pendiente;

        /// <summary>
        /// Número de autorización que devuelve el certificador: un UUID en
        /// mayúsculas. Es el dato que identifica la factura ante la SAT y el que
        /// debe aparecer impreso.
        /// </summary>
        [StringLength(36)]
        public string? DteUuid { get; set; }

        [StringLength(20)]
        public string? DteSerie { get; set; }

        [StringLength(20)]
        public string? DteNumero { get; set; }

        public DateTime? DteFechaCertificacion { get; set; }

        [StringLength(13)]
        public string? DteNitCertificador { get; set; }

        [StringLength(400)]
        public string? DteNombreCertificador { get; set; }

        /// <summary>XML que se envió a certificar. Se guarda para poder reclamar.</summary>
        public string? DteXmlEnviado { get; set; }

        /// <summary>
        /// XML ya certificado, con la firma del certificador. Es el documento que
        /// la clínica está obligada a conservar.
        /// </summary>
        public string? DteXmlCertificado { get; set; }

        /// <summary>Último error devuelto por el certificador, si hubo.</summary>
        [StringLength(2000)]
        public string? DteError { get; set; }

        /// <summary>Intentos de certificación, para no reintentar sin fin.</summary>
        public int DteIntentos { get; set; }

        public DateTime? DteFechaAnulacion { get; set; }

        [StringLength(255)]
        public string? DteMotivoAnulacion { get; set; }

        /// <summary>UUID del documento de anulación, que es un DTE aparte.</summary>
        [StringLength(36)]
        public string? DteUuidAnulacion { get; set; }

        /// <summary>
        /// Marca los DTE emitidos por el certificador simulado. Sin esto, una
        /// clínica que pasa de la demo a producción no puede distinguir las
        /// facturas de prueba de las reales.
        /// </summary>
        public bool DteEsSimulado { get; set; }

        public DateTime DteFechaRegistro { get; set; } = DateTime.UtcNow;
    }

    /// <summary>Códigos de tipo de documento del catálogo FEL que usa la clínica.</summary>
    public static class TiposDte
    {
        /// <summary>Factura del régimen general.</summary>
        public const string Factura = "FACT";

        /// <summary>Factura de pequeño contribuyente.</summary>
        public const string FacturaPequenoContribuyente = "FPEQ";

        /// <summary>Nota de crédito.</summary>
        public const string NotaCredito = "NCRE";
    }
}
