using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.FirmaDigital;

public enum TipoSesionFirma { Firma, Ingreso }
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
