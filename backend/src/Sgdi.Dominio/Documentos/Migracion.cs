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
