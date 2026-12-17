using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

public enum TipoCampoDocumental { Texto, Numero, Fecha, Lista, SiNo }

/// <summary>
/// Campo propio de un tipo documental (n.º de factura, monto, proveedor…): se pide al registrar, se muestra en la ficha y
/// se usa para buscar. Lo define la administración, sin programar.
/// </summary>
public sealed class CampoTipoDocumental : Entidad, IAuditable, IConFechas
{
    /// <summary>Código del tipo documental (catálogo tipo_documental).</summary>
    public required string TipoDocumental { get; set; }
    /// <summary>Identificador estable (minúsculas, números y guion bajo).</summary>
    public required string Clave { get; set; }
    public required string Etiqueta { get; set; }
    public TipoCampoDocumental Tipo { get; set; }
    public bool Obligatorio { get; set; }
    /// <summary>Opciones de una lista, separadas por salto de línea.</summary>
    public string? Opciones { get; set; }
    public string? Ayuda { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Valor de un campo propio en un documento. Número y fecha se guardan también tipados para buscar por rango.</summary>
public sealed class ValorMetadato : Entidad
{
    public Guid DocumentoId { get; set; }
    public required string Clave { get; set; }
    /// <summary>Valor normalizado (número con punto, fecha AAAA-MM-DD, «si»/«no»).</summary>
    public required string Valor { get; set; }
    public decimal? Numero { get; set; }
    public DateOnly? Fecha { get; set; }
}
