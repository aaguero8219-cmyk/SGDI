using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

/// <summary>
/// Permiso de lectura que la jefatura de un área da a una persona registrada en el portal que pertenece a un ente externo
/// (p. ej. una municipalidad): ve en el portal los expedientes de esa organización que custodia el área, todos o solo los
/// elegidos, dentro de la vigencia. Puede incluir la descarga de los documentos. Nunca alcanza expedientes ni documentos
/// restringidos o confidenciales.
/// </summary>
public sealed class PermisoEnteExterno : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public Guid CuentaCiudadanaId { get; set; }
    public CuentaCiudadana? Cuenta { get; set; }
    public Guid EnteExternoId { get; set; }
    public EnteExterno? Ente { get; set; }
    /// <summary>Área que custodia los expedientes y otorga el permiso.</summary>
    public Guid UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    /// <summary>Cargo de la persona en el ente externo.</summary>
    public required string Cargo { get; set; }
    /// <summary>Vigencia, ambos días incluidos.</summary>
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    /// <summary>Además de ver en pantalla, puede descargar los documentos.</summary>
    public bool PermiteDescarga { get; set; }
    /// <summary>Todos los expedientes del ente en el área (también los que se abran después); si no, solo los elegidos.</summary>
    public bool TodosLosExpedientes { get; set; }
    public required string Motivo { get; set; }
    public Guid OtorgadoPor { get; set; }
    public DateTimeOffset? RevocadoEn { get; set; }
    public Guid? RevocadoPor { get; set; }
    public string? MotivoRevocacion { get; set; }
    public List<PermisoEnteExpediente> Expedientes { get; set; } = [];
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }

    public bool Vigente(DateOnly hoy) => RevocadoEn is null && Desde <= hoy && hoy <= Hasta;

    public string EstadoEn(DateOnly hoy) => RevocadoEn is not null ? "Revocado" : hoy < Desde ? "Programado" : hoy > Hasta ? "Vencido" : "Vigente";
}

/// <summary>Expediente elegido en un permiso que no abarca todos los del ente.</summary>
public sealed class PermisoEnteExpediente
{
    public Guid PermisoId { get; set; }
    public Guid ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
}
