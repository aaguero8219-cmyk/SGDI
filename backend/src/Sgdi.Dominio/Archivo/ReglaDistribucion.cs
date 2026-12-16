using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

/// <summary>
/// Regla de distribución automática: si la correspondencia cumple todas sus condiciones (remitente o asunto contiene un texto,
/// tipo documental), se sugiere enviarla a la unidad indicada con el plazo indicado. Se evalúan por orden.
/// </summary>
public sealed class ReglaDistribucion : Entidad
{
    public required string Nombre { get; set; }
    public string? RemitenteContiene { get; set; }
    public string? AsuntoContiene { get; set; }
    public string? TipoDocumental { get; set; }
    public Guid UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public TipoDistribucion Tipo { get; set; } = TipoDistribucion.Tramite;
    /// <summary>Días hábiles para atender (solo trámite). Sin valor, se usa el plazo del tipo documental o el general.</summary>
    public int? PlazoDias { get; set; }
    public string? Instruccion { get; set; }
    public int Orden { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }

    /// <summary>¿La cumple este documento? (sin distinguir mayúsculas ni tildes).</summary>
    public bool Cumple(string? remitente, string? asunto, string? tipoDocumental)
    {
        if (RemitenteContiene is null && AsuntoContiene is null && TipoDocumental is null) return false;
        if (RemitenteContiene is not null && !Contiene(remitente, RemitenteContiene)) return false;
        if (AsuntoContiene is not null && !Contiene(asunto, AsuntoContiene)) return false;
        if (TipoDocumental is not null && !string.Equals(TipoDocumental, tipoDocumental, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static bool Contiene(string? texto, string buscado)
        => texto is not null && System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(texto, buscado,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;
}
