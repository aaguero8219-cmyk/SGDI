using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

/// <summary>
/// Búsqueda de documentos que una persona guarda con nombre (por ejemplo «Oficios de la Contraloría») para repetirla, y que
/// opcionalmente le avisa cuando se registra un documento nuevo que la cumple y que puede ver.
/// </summary>
public sealed class BusquedaGuardada : Entidad
{
    public Guid UsuarioId { get; set; }
    public required string Nombre { get; set; }
    /// <summary>Filtros de la lista de documentos, como cadena de consulta (texto=…&amp;tipo=…).</summary>
    public required string Filtros { get; set; }
    public bool Alerta { get; set; }
    /// <summary>Hasta cuándo se revisaron documentos nuevos para la alerta.</summary>
    public DateTimeOffset UltimaRevision { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Texto de uso frecuente para atender o devolver un trámite: personal (de una persona) o institucional (de todos).</summary>
public sealed class RespuestaTipo : Entidad
{
    /// <summary>Null: institucional (la mantiene administración funcional).</summary>
    public Guid? UsuarioId { get; set; }
    /// <summary>atender, devolver o ambos.</summary>
    public required string Uso { get; set; }
    public required string Titulo { get; set; }
    public required string Texto { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
