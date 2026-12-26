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

/// <summary>
/// Migración continua: cada noche vuelve a leer el mismo origen (biblioteca de SharePoint o carpeta de red) con el ajuste
/// guardado e importa solo lo nuevo. Lo ya migrado se omite por su referencia, así que repetirla no duplica nada.
/// </summary>
public sealed class MigracionProgramada : Entidad
{
    /// <summary>«sharepoint» o «carpeta».</summary>
    public required string Origen { get; set; }
    public required string Descripcion { get; set; }
    /// <summary>Biblioteca de SharePoint (vacía en una carpeta de red), ruta raíz y nivel de las carpetas de expediente.</summary>
    public string? Biblioteca { get; set; }
    public string? Raiz { get; set; }
    public int Nivel { get; set; }
    /// <summary>Ajuste de la pantalla (JSON de MapeoSp): serie por carpeta, valores por defecto, columnas.</summary>
    public required string Mapeo { get; set; }
    /// <summary>Hora de Costa Rica (0-23) a la que corre.</summary>
    public int Hora { get; set; } = 2;
    public bool Activa { get; set; } = true;
    public DateTimeOffset? UltimaCorrida { get; set; }
    public string? UltimoEstado { get; set; }
    public string? UltimoResumen { get; set; }
    /// <summary>Importaciones (lotes) de la última corrida, para el acta (separadas por coma).</summary>
    public string? UltimasImportaciones { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
