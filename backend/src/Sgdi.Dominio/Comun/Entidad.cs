namespace Sgdi.Dominio.Comun;

/// <summary>Base de las entidades con identificador UUID v7 (ordenable por tiempo, ideal para índices).</summary>
public abstract class Entidad
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
}

/// <summary>
/// Marca las entidades cuyos cambios se registran automáticamente en la bitácora
/// (valores antes y después, quién, cuándo y desde dónde).
/// </summary>
public interface IAuditable;

/// <summary>Entidades con fecha de creación mantenida por la infraestructura.</summary>
public interface IConCreacion
{
    DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Entidades con fechas de creación y modificación mantenidas por la infraestructura.</summary>
public interface IConFechas : IConCreacion
{
    DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Campos cuyo valor nunca se escribe en la bitácora (se enmascara).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SensibleAttribute : Attribute;

/// <summary>
/// Datos técnicos que mantiene un proceso del sistema con su propio registro en la bitácora (por ejemplo, la verificación
/// de integridad): su cambio no se registra como una modificación de la entidad.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class SinAuditoriaAttribute : Attribute;
