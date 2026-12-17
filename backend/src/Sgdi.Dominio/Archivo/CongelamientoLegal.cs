using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Archivo;

/// <summary>
/// Congelamiento legal (retención por litigio, auditoría o investigación): reúne expedientes y documentos —uno por uno o por
/// serie, unidad y fechas— que no se pueden eliminar, transferir ni anular mientras esté activo. Al levantarlo, cada elemento
/// vuelve a su estado salvo que otro congelamiento o un bloqueo propio lo siga reteniendo.
/// </summary>
public sealed class CongelamientoLegal : Entidad, IAuditable, IConFechas
{
    /// <summary>CL-AAAA-NNN.</summary>
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    /// <summary>Expediente judicial, oficio de la auditoría, número de denuncia…</summary>
    public string? Referencia { get; set; }
    public required string Motivo { get; set; }
    /// <summary>Criterios: series (códigos separados por coma), unidad y rango de fechas de creación. Vacíos = sin criterio.</summary>
    public string? Series { get; set; }
    public Guid? UnidadId { get; set; }
    public DateOnly? Desde { get; set; }
    public DateOnly? Hasta { get; set; }
    /// <summary>Si alcanza también lo que se cree después con esos criterios (se revisa periódicamente).</summary>
    public bool IncluyeNuevos { get; set; } = true;
    public bool Activo { get; set; } = true;
    public Guid CreadoPorId { get; set; }
    public Guid? LevantadoPorId { get; set; }
    public DateTimeOffset? LevantadoEn { get; set; }
    public string? MotivoLevantamiento { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<ElementoCongelado> Elementos { get; set; } = [];
}

/// <summary>Expediente o documento retenido por un congelamiento (agregado a mano o por los criterios).</summary>
public sealed class ElementoCongelado : Entidad
{
    public Guid CongelamientoId { get; set; }
    /// <summary>"Expediente" o "Documento".</summary>
    public required string EntidadTipo { get; set; }
    public Guid EntidadId { get; set; }
    /// <summary>true si se agregó a mano (no sale al recalcular los criterios).</summary>
    public bool Manual { get; set; }
    public DateTimeOffset AgregadoEn { get; set; }
}
