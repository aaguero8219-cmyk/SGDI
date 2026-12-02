using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

// ───────────── Comité colegiado de selección y eliminación ─────────────

/// <summary>Integrante del comité que valora los documentos y aprueba tablas de plazos y actas de disposición.</summary>
public sealed class MiembroComite : Entidad, IAuditable, IConFechas
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    /// <summary>Cargo en el comité (presidencia, secretaría, integrante…): lo define la organización.</summary>
    public required string Cargo { get; set; }
    /// <summary>La secretaría convoca las sesiones, registra la asistencia y cierra la sesión (no por eso vota dos veces).</summary>
    public bool Secretaria { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum TipoSesion { Ordinaria, Extraordinaria }
public enum EstadoSesion { Convocada, Abierta, Cerrada, Anulada }

/// <summary>Sesión del comité: agenda, asistencia, votos y acuerdos. Al cerrarla, cada punto queda aprobado o rechazado.</summary>
public sealed class SesionComite : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public TipoSesion Tipo { get; set; }
    public DateTimeOffset Fecha { get; set; }
    public string? Lugar { get; set; }
    public EstadoSesion Estado { get; set; } = EstadoSesion.Convocada;
    public Guid ConvocadaPor { get; set; }
    public DateTimeOffset? AbiertaEn { get; set; }
    public DateTimeOffset? CerradaEn { get; set; }
    public Guid? CerradaPor { get; set; }
    public string? Observaciones { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<AsistenciaSesion> Asistencias { get; set; } = [];
    public List<PuntoAgenda> Puntos { get; set; } = [];
}

public sealed class AsistenciaSesion
{
    public Guid SesionId { get; set; }
    public Guid MiembroId { get; set; }
    public MiembroComite? Miembro { get; set; }
    public bool Presente { get; set; }
}

public enum TipoPunto { Acta, PropuestaPlazos }
public enum ResultadoPunto { Pendiente, Aprobado, Rechazado, SinQuorum }

/// <summary>Punto de la agenda: un acta de disposición o una propuesta de tabla de plazos, con su votación y su acuerdo.</summary>
public sealed class PuntoAgenda : Entidad
{
    public Guid SesionId { get; set; }
    public SesionComite? Sesion { get; set; }
    public int Orden { get; set; }
    public TipoPunto Tipo { get; set; }
    public Guid? ActaId { get; set; }
    public ActaDisposicion? Acta { get; set; }
    public Guid? PropuestaId { get; set; }
    public PropuestaPlazos? Propuesta { get; set; }
    public required string Descripcion { get; set; }
    public ResultadoPunto Resultado { get; set; } = ResultadoPunto.Pendiente;
    /// <summary>Número del acuerdo (código de la sesión y número de punto), al cerrar la sesión.</summary>
    public string? Acuerdo { get; set; }
    public int AFavor { get; set; }
    public int EnContra { get; set; }
    public int Abstenciones { get; set; }
    public List<VotoComite> Votos { get; set; } = [];
}

public enum SentidoVoto { AFavor, EnContra, Abstencion }

public sealed class VotoComite
{
    public Guid PuntoId { get; set; }
    public Guid MiembroId { get; set; }
    public MiembroComite? Miembro { get; set; }
    public SentidoVoto Sentido { get; set; }
    public string? Razonamiento { get; set; }
    public DateTimeOffset EmitidoEn { get; set; }
}

// ───────────── Tablas de plazos con aprobación ─────────────

/// <summary>PorAval: aprobada por el comité, espera la aprobación del ente rector externo para regir.</summary>
public enum EstadoPropuesta { Borrador, EnRevision, Aprobada, Rechazada, PorAval }

/// <summary>
/// Propuesta de cambio de la tabla de plazos (plazos y disposición de una o más series). No rige hasta que la aprueba el
/// comité; al aprobarse se aplica y queda una versión nueva en el historial de cada serie.
/// </summary>
public sealed class PropuestaPlazos : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Justificacion { get; set; }
    public EstadoPropuesta Estado { get; set; } = EstadoPropuesta.Borrador;
    public Guid CreadoPor { get; set; }
    public Usuario? Creador { get; set; }
    public DateTimeOffset? EnviadaEn { get; set; }
    public Guid? ResueltaPor { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    public string? Acuerdo { get; set; }
    public string? MotivoRechazo { get; set; }
    public DateOnly? VigenteDesde { get; set; }
    /// <summary>Aprobación del ente rector externo (resolución de la comisión nacional de selección y eliminación).</summary>
    public string? AvalEntidad { get; set; }
    public string? AvalNumero { get; set; }
    public DateOnly? AvalFecha { get; set; }
    public Guid? AvalDocumentoId { get; set; }
    public Guid? AvalRegistradoPor { get; set; }
    public DateTimeOffset? AvalRegistradoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<CambioPlazos> Cambios { get; set; } = [];
}

public sealed class CambioPlazos : Entidad
{
    public Guid PropuestaId { get; set; }
    public Guid SerieId { get; set; }
    public NodoClasificacion? Serie { get; set; }
    public int GestionAntes { get; set; }
    public int CentralAntes { get; set; }
    public DisposicionFinal DisposicionAntes { get; set; }
    public int GestionNueva { get; set; }
    public int CentralNueva { get; set; }
    public DisposicionFinal DisposicionNueva { get; set; }
    public string? JustificacionNueva { get; set; }
}

/// <summary>Versión de la tabla de plazos de una serie: qué regía, desde cuándo y por qué acuerdo.</summary>
public sealed class VersionRetencion : Entidad
{
    public Guid SerieId { get; set; }
    public int Version { get; set; }
    public int PlazoGestionAnios { get; set; }
    public int PlazoCentralAnios { get; set; }
    public DisposicionFinal Disposicion { get; set; }
    public string? Justificacion { get; set; }
    public DateOnly VigenteDesde { get; set; }
    public Guid? PropuestaId { get; set; }
    public string? Acuerdo { get; set; }
    /// <summary>Resolución externa que respalda la versión (aval del ente rector o declaratoria).</summary>
    public string? ResolucionExterna { get; set; }
    public Guid? RegistradaPor { get; set; }
    public DateTimeOffset RegistradaEn { get; set; }
}

// ───────────── Transferencias ─────────────

/// <summary>Transferencia programada de un área productora al archivo central (cronograma anual).</summary>
public sealed class CronogramaTransferencia : Entidad, IAuditable, IConFechas
{
    public int Anio { get; set; }
    public Guid AreaId { get; set; }
    public NodoProductor? Area { get; set; }
    public DateOnly FechaProgramada { get; set; }
    public string? Observaciones { get; set; }
    /// <summary>Acta de transferencia con la que se cumplió (vacía = pendiente).</summary>
    public Guid? ActaId { get; set; }
    public ActaDisposicion? Acta { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
