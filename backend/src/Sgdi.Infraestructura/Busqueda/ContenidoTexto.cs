using NpgsqlTypes;

namespace Sgdi.Infraestructura.Busqueda;

public enum EstadoExtraccion { Extraido, SinTexto, Omitido, Error }

/// <summary>
/// Texto extraído de una versión (PDF, Office, texto u OCR de imágenes) con su vector de búsqueda en español.
/// Solo se indexan los niveles de acceso parametrizados: este texto no está cifrado. Se borra al destruir la versión.
/// </summary>
public sealed class ContenidoTexto
{
    public Guid VersionId { get; set; }
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public EstadoExtraccion Estado { get; set; }
    public string? Metodo { get; set; }
    public string? Texto { get; set; }
    public NpgsqlTsVector? Vector { get; set; }
    public int Caracteres { get; set; }
    public string? Detalle { get; set; }
    public DateTimeOffset ProcesadoEn { get; set; }
}
