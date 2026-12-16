using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

/// <summary>
/// Expediente modelo de un tipo de trámite (licitación, contratación, reclamo…): datos con que nace el expediente y la lista
/// de documentos que debe reunir. Cada expediente abierto con él muestra qué falta.
/// </summary>
public sealed class ModeloExpediente : Entidad, IConFechas
{
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public string? Serie { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    /// <summary>Documentos que debe tener (JSON: lista de <see cref="RequisitoModelo"/>, en orden).</summary>
    public string Requisitos { get; set; } = "[]";
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Un documento que el expediente debe reunir: por tipo documental, obligatorio u opcional.</summary>
public sealed record RequisitoModelo(string Nombre, string TipoDocumental, bool Obligatorio = true);
