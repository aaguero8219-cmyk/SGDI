using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

/// <summary>Registro de cada importación desde un sistema anterior (simulada o real), con su informe.</summary>
public sealed class ImportacionMigracion : Entidad, IConCreacion
{
    public required string NombreArchivo { get; set; }
    public required string HuellaSha256 { get; set; }
    public bool Simulacion { get; set; }
    public required string Estado { get; set; }
    public int ExpedientesNuevos { get; set; }
    public int DocumentosNuevos { get; set; }
    public int Versiones { get; set; }
    public int Omitidos { get; set; }
    public int Errores { get; set; }
    /// <summary>Informe completo (JSON) con los errores por fila.</summary>
    public string? Informe { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? FinalizadoEn { get; set; }
}

/// <summary>
/// Inventario leído de un origen externo (SharePoint o una carpeta de red) para migrarlo: carpetas, archivos y sus datos, en
/// JSON. Se guarda para no volver a leer el origen si el servidor se reinicia, y conserva el último ajuste de la pantalla.
/// </summary>
public sealed class InventarioMigracion : Entidad, IConCreacion
{
    /// <summary>«sharepoint» o «carpeta».</summary>
    public required string Origen { get; set; }
    public required string Descripcion { get; set; }
    public int Carpetas { get; set; }
    public int Archivos { get; set; }
    public long Tamano { get; set; }
    public required string Datos { get; set; }
    /// <summary>Último ajuste usado al simular o importar (JSON), para retomarlo.</summary>
    public string? Mapeo { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
