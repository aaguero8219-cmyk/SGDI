using Sgdi.Api.Web;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Sgdi.Infraestructura.FirmaDigital;

namespace Sgdi.Api.Funciones;

/// <summary>Resultado de revisar las firmas de un archivo al subirlo.</summary>
/// <param name="Estado">«sin_firma», «valida», «invalida» o «no_verificable» (trae firmas, pero el servicio de validación no respondió).</param>
public sealed record RevisionFirmasDto(string Estado, string Mensaje, VerificacionPdfDto? Verificacion);

/// <summary>
/// Revisión automática de las firmas de todo archivo que se sube (registro, carga masiva, nueva versión y registro externo).
/// Las firmas se validan con el servicio de validación (DSS) contra la jerarquía nacional de certificadores registrados
/// (Ley 8454 de Certificados, Firmas Digitales y Documentos Electrónicos y su reglamento): integridad, cadena hasta la raíz
/// de confianza, vigencia y revocación a la fecha de firma, y uso «no repudio» del certificado. Una sola firma que no resulte
/// «Válida» rechaza el archivo; un archivo sin firma se admite, pero la pantalla le avisa a la persona.
/// </summary>
public static class RevisionFirmas
{
    public const string SinFirma = "sin_firma", Valida = "valida", Invalida = "invalida", NoVerificable = "no_verificable";

    /// <summary>
    /// Indica si el archivo trae una firma electrónica avanzada que el servicio sabe validar: PAdES (PDF con /ByteRange),
    /// XAdES (XML con xmldsig) o CAdES (.p7m/.p7s). Solo se mira el contenido, no lo que declara quien lo sube.
    /// </summary>
    public static bool PareceFirmado(byte[] bytes, string nombre)
    {
        if (bytes.Length < 8) return false;
        var ext = Path.GetExtension(nombre).TrimStart('.').ToLowerInvariant();
        if (Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-")
            return Contiene(bytes, "/ByteRange"u8) && (Contiene(bytes, "/Sig"u8) || Contiene(bytes, "/DocTimeStamp"u8));
        if (ext is "p7m" or "p7s") return bytes[0] == 0x30;
        if (ext is "xml" || bytes[0] == (byte)'<' || bytes.Length > 3 && bytes[0] == 0xEF && bytes[3] == (byte)'<')
            return Contiene(bytes, "http://www.w3.org/2000/09/xmldsig#"u8);
        return false;
    }

    private static bool Contiene(byte[] bytes, ReadOnlySpan<byte> patron) => bytes.AsSpan().IndexOf(patron) >= 0;

    /// <summary>
    /// Resultados recientes por huella SHA-256 del contenido: la pantalla revisa el archivo al elegirlo y el registro lo vuelve
    /// a revisar, y validar con el servicio toma segundos (cadena, CRL, OCSP). El mismo contenido da el mismo resultado durante
    /// unos minutos; «no_verificable» no se guarda, para reintentar en cuanto el servicio responda.
    /// </summary>
    private static readonly MemoryCache Recientes = new(new MemoryCacheOptions { SizeLimit = 500 });
    private static readonly TimeSpan VigenciaReciente = TimeSpan.FromMinutes(10);

    /// <summary>Vacía los resultados recientes (pruebas).</summary>
    internal static void OlvidarRecientes() => Recientes.Compact(1.0);

    /// <summary>Revisa las firmas del archivo. Nunca lanza por fallas del servicio: devuelve «no_verificable».</summary>
    public static async Task<RevisionFirmasDto> RevisarAsync(byte[] bytes, string nombre, ClienteFirmaDigital cliente, CancellationToken ct)
    {
        if (!PareceFirmado(bytes, nombre))
            return new(SinFirma, "El documento no trae firma digital.", null);
        var clave = Convert.ToHexString(SHA256.HashData(bytes));
        if (Recientes.TryGetValue(clave, out RevisionFirmasDto? previa) && previa is not null) return previa;
        var r = await ValidarAsync(bytes, cliente, ct);
        if (r.Estado != NoVerificable) Recientes.Set(clave, r, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = VigenciaReciente });
        return r;
    }

    private static async Task<RevisionFirmasDto> ValidarAsync(byte[] bytes, ClienteFirmaDigital cliente, CancellationToken ct)
    {
        if (!cliente.Configurado)
            return new(NoVerificable, "El documento trae firmas digitales, pero el servicio de validación de firmas no está configurado: no se puede comprobar que sean válidas.", null);
        VerificacionPdfDto v;
        try
        {
            var crudo = await cliente.ValidarAsync(bytes, ct, completa: false);
            // Si no se pudo consultar la revocación en ese momento (OCSP o CRL caídos, DNS), la firma no es inválida: se
            // vuelve a intentar en lugar de rechazar el documento por una falla pasajera.
            if (crudo.Firmas.Any(f => f.Subindicacion == "TRY_LATER"))
                return new(NoVerificable, "No se pudo consultar en este momento el estado de revocación de los certificados (servicio del BCCR). Intente de nuevo en unos minutos.", null);
            v = FirmaDigitalApi.Resumen(crudo, true);
        }
        catch (ServicioFirmaException ex)
        {
            // Un formato que el servicio rechaza (422) es una firma que no se puede validar: se trata como no válida.
            if (ex.Estado is >= 400 and < 500) return new(Invalida, $"El documento tiene firmas no válidas: {ex.Message}", null);
            return new(NoVerificable, $"No se pudieron validar las firmas del documento: {ex.Message} Intente de nuevo más tarde.", null);
        }
        if (v.Firmas == 0) return new(SinFirma, "El documento no trae firma digital.", v);
        if (v.ResultadoGeneral == "Válida")
            return new(Valida, v.Firmas == 1 ? "La firma digital del documento es válida." : $"Las {v.Firmas} firmas digitales del documento son válidas.", v);
        var malas = v.Detalle.Where(d => d.Resultado != "Válida").Select(d => $"{d.Firmante ?? "Firmante sin nombre"}: {d.Resultado.ToLowerInvariant()}. {d.Explicacion}");
        return new(Invalida, $"El documento tiene firmas no válidas y no se puede subir. {string.Join(" ", malas)}", v);
    }

    /// <summary>Error que corta la carga cuando una firma no es válida o no se pudo comprobar; null si se puede subir.</summary>
    public static IResult? Rechazo(RevisionFirmasDto r) => r.Estado switch
    {
        Invalida => Results.ValidationProblem(new Dictionary<string, string[]> { ["archivo"] = [r.Mensaje] }, title: "El documento tiene firmas no válidas."),
        NoVerificable => Respuestas.Error(r.Mensaje, 503),
        _ => null,
    };

    /// <summary>Lee el archivo subido y revisa sus firmas.</summary>
    public static async Task<RevisionFirmasDto> RevisarAsync(IFormFile archivo, ClienteFirmaDigital cliente, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await using (var s = archivo.OpenReadStream()) await s.CopyToAsync(ms, ct);
        return await RevisarAsync(ms.ToArray(), archivo.FileName, cliente, ct);
    }
}
