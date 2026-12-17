using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.FirmaDigital;

public enum TipoSesionFirma { Firma, Ingreso, Confirmacion, Remota }
public enum EstadoSesionFirma { Pendiente, Preparada, Completada, Fallida, Cancelada, Consumida }

/// <summary>
/// Sesión de un solo uso entre el navegador, la API y el agente de escritorio. El agente se identifica con un token aleatorio
/// (solo se guarda su huella) y la persona confirma en el agente el código corto que ve en el navegador (anti-relevo).
/// Nunca contiene PIN ni llaves privadas: solo el certificado público y el valor de firma.
/// </summary>
public sealed class SesionFirmaDigital : Entidad, IConCreacion
{
    public TipoSesionFirma Tipo { get; set; }
    public EstadoSesionFirma Estado { get; set; } = EstadoSesionFirma.Pendiente;
    /// <summary>SHA-256 del token que lleva el enlace al agente.</summary>
    public required string HuellaToken { get; set; }
    /// <summary>Código corto que se muestra en el navegador y la persona digita en el agente.</summary>
    public required string Codigo { get; set; }
    public int IntentosCodigo { get; set; }
    /// <summary>Origen del sitio que pidió la sesión (el agente lo muestra y solo habla con orígenes de su lista).</summary>
    public required string Origen { get; set; }
    public Guid? UsuarioId { get; set; }
    public Guid? DocumentoId { get; set; }
    public int? VersionNumero { get; set; }
    public string? Calidad { get; set; }
    /// <summary>Ingreso: reto aleatorio (Base64) y huella de la cookie del navegador que lo pidió.</summary>
    public string? Desafio { get; set; }
    public string? HuellaNavegador { get; set; }
    public string? CertificadoDer { get; set; }
    public string? Cadena { get; set; }
    public long? FechaFirmaMs { get; set; }
    public int? VersionResultado { get; set; }
    /// <summary>Firma por lote: documentos y versiones (JSON). Una sola autorización de la tarjeta para todos.</summary>
    public string? Lote { get; set; }
    /// <summary>Resultado por documento del lote (JSON).</summary>
    public string? Resultado { get; set; }
    /// <summary>Confirmación reforzada: acción, huella del cambio exacto y descripción que ve la persona en el agente.</summary>
    public string? Accion { get; set; }
    public string? HuellaCambio { get; set; }
    public string? Descripcion { get; set; }
    public Guid? UsuarioResultanteId { get; set; }
    public string? Error { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset VenceEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Firma digital certificada (PAdES) incrustada en una versión del documento.</summary>
public sealed class FirmaCertificada : Entidad, IAuditable, IConCreacion
{
    public Guid DocumentoId { get; set; }
    /// <summary>Versión que se firmó y versión resultante (el PDF con la firma incrustada).</summary>
    public int VersionFirmada { get; set; }
    public int VersionResultado { get; set; }
    public Guid FirmanteId { get; set; }
    public required string Calidad { get; set; }
    public required string NombreCertificado { get; set; }
    /// <summary>Identificación normalizada tomada del certificado (no del nombre).</summary>
    public required string Identificacion { get; set; }
    public required string SerieCertificado { get; set; }
    public required string EmisorCertificado { get; set; }
    public DateTimeOffset CertificadoVence { get; set; }
    public required string Nivel { get; set; }
    /// <summary>Hora probada por el sello de tiempo (la que vale), no la del servidor.</summary>
    public DateTimeOffset FirmadoEn { get; set; }
    public required string Indicacion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Inventario de preservación: por documento con firmas certificadas, la versión vigente y cuándo vence su último sello de
/// tiempo. Una tarea vuelve a sellar con margen (B-LTA) mientras el documento deba conservarse.
/// </summary>
public sealed class SelloArchivo
{
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public DateTimeOffset SelloVence { get; set; }
    public DateTimeOffset? UltimoResellado { get; set; }
    public string? UltimoError { get; set; }
    public int Intentos { get; set; }
}

/// <summary>
/// Identificación de personas tomada del certificado. Una sola función para guardar, leer y comparar.
/// CPF-01-0234-0567 → 102340567 (se quita el prefijo, los guiones y el cero de relleno de la provincia).
/// El formato exacto para personas extranjeras (DIMEX) y jurídicas se debe confirmar con certificados reales.
/// </summary>
/// <summary>Formato de firma según el archivo: PAdES para PDF, XAdES envuelta para XML y CAdES (.p7m) para lo demás.</summary>
public static class FormatosFirma
{
    public const string Pades = "PADES";
    public const string Xades = "XADES";
    public const string Cades = "CADES";

    public static string De(string nombreArchivo, string? tipoContenido)
    {
        var ext = Path.GetExtension(nombreArchivo).ToLowerInvariant();
        if (ext == ".pdf" || tipoContenido == "application/pdf") return Pades;
        if (ext == ".xml" || tipoContenido is "application/xml" or "text/xml") return Xades;
        return Cades;
    }

    /// <summary>Nombre del archivo firmado: «-firmado» en PDF y XML; en los demás se envuelve en .p7m (una sola vez).</summary>
    public static string NombreFirmado(string original, string formato)
    {
        if (formato == Cades) return original.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase) ? original : original + ".p7m";
        var ext = Path.GetExtension(original);
        var b = Path.GetFileNameWithoutExtension(original);
        if (!b.EndsWith("-firmado", StringComparison.OrdinalIgnoreCase)) b += "-firmado";
        return b + ext;
    }

    public static string TipoContenido(string formato, string? original) => formato switch
    {
        Pades => "application/pdf",
        Xades => "application/xml",
        _ => "application/pkcs7-mime",
    };
}

public static class Identificaciones
{
    public static string? Normalizar(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var v = valor.Trim().ToUpperInvariant();
        foreach (var prefijo in new[] { "CPF-", "CPJ-", "NUP-", "DIDI-", "DIMEX-", "CPF", "CPJ" })
            if (v.StartsWith(prefijo, StringComparison.Ordinal)) { v = v[prefijo.Length..]; break; }
        var digitos = new string(v.Where(char.IsAsciiDigit).ToArray());
        if (digitos.Length == 0) return null;
        // Cédula física con provincia de dos dígitos (0P-TTTT-AAAA): se quita el cero de relleno.
        if (digitos.Length == 10 && digitos[0] == '0') digitos = digitos[1..];
        return digitos;
    }

    /// <summary>Para mostrar en páginas públicas sin exponer el número completo.</summary>
    public static string Enmascarar(string? normalizada)
        => string.IsNullOrEmpty(normalizada) || normalizada.Length < 4 ? "—" : new string('•', normalizada.Length - 3) + normalizada[^3..];
}

public enum EstadoFirmaRubrica { Pendiente, Completada, Rechazada, Cancelada, Vencida, Error }

/// <summary>
/// Firma de una versión con RÚBRICA (la persona firma con su tarjeta en el portal de RÚBRICA). El PDF firmado vuelve por la
/// entrega (aviso con HMAC) o por la consulta, se comprueba su huella y se guarda como versión nueva.
/// </summary>
public sealed class SolicitudFirmaRubrica : Entidad, IConCreacion
{
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public Guid UsuarioId { get; set; }
    /// <summary>Cédula normalizada de quien firma (la que RÚBRICA exige).</summary>
    public required string Identificacion { get; set; }
    /// <summary>Código del trámite en RÚBRICA (RUB-AAAA-NNNNNN).</summary>
    public string? Codigo { get; set; }
    /// <summary>Llave idempotente del trámite del lado del SGDI.</summary>
    public required string ReferenciaExterna { get; set; }
    public required string Calidad { get; set; }
    public EstadoFirmaRubrica Estado { get; set; } = EstadoFirmaRubrica.Pendiente;
    public string? HuellaOriginal { get; set; }
    public int? VersionResultado { get; set; }
    public string? Detalle { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    /// <summary>Firma de una persona externa invitada (no cuenta como firma de quien la pidió).</summary>
    public bool Externa { get; set; }
}

/// <summary>Entregas de RÚBRICA ya procesadas (para descartar repeticiones: el HMAC no tiene marca de tiempo).</summary>
public sealed class AvisoRubrica
{
    public required string EventoId { get; set; }
    public required string Codigo { get; set; }
    public required string Estado { get; set; }
    public DateTimeOffset RecibidoEn { get; set; }
}
