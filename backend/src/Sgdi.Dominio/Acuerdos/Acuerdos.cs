using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;

namespace Sgdi.Dominio.Acuerdos;

/// <summary>Rol de una persona dentro de un órgano colegiado. Una persona puede tener roles distintos en órganos distintos.</summary>
public enum RolOrgano { Secretaria, Presidencia, Miembro, Auditoria }

public enum TipoSesionOrgano { Ordinaria, Extraordinaria }

/// <summary>Solo los de ejecución y seguimiento periódico generan tareas; los demás se archivan al quedar en firme.</summary>
public enum TipoAcuerdo { Ejecucion, SeguimientoPeriodico, Informativo, TrasladoComision }

/// <summary>Periodicidad de los informes de un acuerdo de seguimiento periódico; el valor es la cantidad de meses.</summary>
public enum Periodicidad { Mensual = 1, Bimestral = 2, Trimestral = 3, Semestral = 6, Anual = 12 }

/// <summary>Pendiente → presentado por el responsable → aceptado o devuelto por la Secretaría (devuelto se vuelve a presentar).</summary>
public enum EstadoInforme { Pendiente, Presentado, Aceptado, Devuelto }

/// <summary>Ordinaria: queda en firme al aprobarse el acta. Definitiva o con dispensa de trámite: en firme de inmediato.</summary>
public enum AprobacionAcuerdo { Ordinaria, Definitiva, DispensaTramite }

/// <summary>
/// Ciclo de vida: pendiente de firmeza → en firme → por iniciar (comunicado; corre el plazo) → en proceso → en validación → cumplido.
/// «Vencido» no es un estado: es una marca calculada sobre Por iniciar y En proceso cuando pasó la fecha.
/// </summary>
public enum EstadoAcuerdo { Borrador, PendienteFirmeza, EnFirme, PorIniciar, EnProceso, EnValidacion, Cumplido, Archivado, Suspendido }

public enum PlazoAcuerdo { DiasHabiles, FechaFija, SinPlazo }

public enum RelacionVinculo { Soporte, Acta, Oficio, Evidencia, Certificacion }

public enum TipoAvance { Avance, Finalizacion }

public enum EstadoProrroga { Pendiente, Aprobada, Rechazada }

public enum ResultadoValidacion { Aprobado, Devuelto }

public enum TipoRecordatorio { Manual, Automatico, Escalamiento }

public enum EstadoImportacion { Procesando, EnRevision, Aceptada, Descartada, Error }

public enum OrigenAcuerdo { Manual, Ia, Matriz }

/// <summary>Recursos contra un acuerdo. El veto se registra igual: es la oposición de la Alcaldía en los concejos municipales.</summary>
public enum TipoRecurso { Revocatoria, Apelacion, Revision, ExtraordinarioRevision, Veto }

public enum ResultadoRecurso { Rechazado, AcogidoParcialmente, Acogido }

/// <summary>Cómo un acuerdo posterior afecta a otro anterior. Revocar o derogar deja al anterior sin efecto (se archiva).</summary>
public enum TipoRelacionAcuerdo { Modifica, Aclara, Revoca, Deroga }

public enum EstadoTraslado { Pendiente, Aprobado, Rechazado }

/// <summary>Concejo, Junta Directiva, comisión o comité cuyos acuerdos se controlan.</summary>
public sealed class OrganoColegiado : Entidad, IAuditable, IConFechas
{
    /// <summary>Prefijo del número de acuerdo (CM, JD…).</summary>
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public Guid? UnidadSecretariaId { get; set; }
    /// <summary>Plazo en días hábiles cuando el órgano no fija uno.</summary>
    public int PlazoDiasDefecto { get; set; } = 10;
    /// <summary>Días hábiles de atraso tras los que se escala a la jefatura del responsable (0: no se escala).</summary>
    public int DiasEscalamiento { get; set; } = 5;
    /// <summary>Serie del cuadro de clasificación para el expediente de seguimiento de cada acuerdo de ejecución.</summary>
    public string? Serie { get; set; }
    /// <summary>El acta queda aprobada sola cuando la firman digitalmente la Presidencia y la Secretaría del órgano.</summary>
    public bool FirmezaAlFirmarActa { get; set; }
    /// <summary>Sus acuerdos públicos y en firme se publican en el portal de transparencia.</summary>
    public bool PublicarEnPortal { get; set; }
    /// <summary>Integrantes con voto según su ley de creación, para el quórum y las mayorías. 0: se cuentan los miembros activos con voto.</summary>
    public int Integrantes { get; set; }
    /// <summary>Cómo se redactan las intervenciones en el acta (art. 56.2 LGAP).</summary>
    public ModalidadActa ModalidadActa { get; set; }
    /// <summary>Además de la Presidencia y los disidentes (art. 56.3 LGAP), firma la Secretaría (lo piden muchas normas especiales).</summary>
    public bool FirmaSecretariaEnActa { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class MiembroOrgano : Entidad, IAuditable, IConFechas
{
    public Guid OrganoId { get; set; }
    public Guid UsuarioId { get; set; }
    public RolOrgano Rol { get; set; }
    /// <summary>Cargo dentro del órgano (Presidente, Vicepresidente, Secretario, Tesorero, Vocal, Fiscal…), como se escribe en el acta.</summary>
    public string? Cargo { get; set; }
    /// <summary>Asiste con voz pero sin voto (fiscal, secretaría de actas, representante ejecutivo: art. 54.2 LGAP).</summary>
    public bool SinVoto { get; set; }
    /// <summary>Orden jerárquico en que se lista en el acta (NTN-006).</summary>
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class SesionOrgano : Entidad, IAuditable, IConFechas
{
    public Guid OrganoId { get; set; }
    /// <summary>Número de la sesión («12» o «12-2026»).</summary>
    public required string Numero { get; set; }
    public TipoSesionOrgano Tipo { get; set; }
    public DateOnly Fecha { get; set; }
    public Guid? ActaDocumentoId { get; set; }
    public bool ActaAprobada { get; set; }
    public DateTimeOffset? ActaAprobadaEn { get; set; }
    /// <summary>Sesión en la que se aprobó el acta de esta.</summary>
    public Guid? AprobadaEnSesionId { get; set; }
    /// <summary>Cuándo se avisó a la Secretaría de los puntos de seguimiento para el orden del día de esta sesión.</summary>
    public DateTimeOffset? OrdenDelDiaAvisadoEn { get; set; }

    // ── Gestión de la sesión y su acta (las sesiones registradas antes solo llevan número, fecha y acta) ──

    /// <summary>Consecutivo anual compartido por ordinarias y extraordinarias (NTN-006). 0 en las sesiones anteriores al módulo de actas.</summary>
    public int Consecutivo { get; set; }
    public ModalidadSesion Modalidad { get; set; }
    public string? Lugar { get; set; }
    public string? EnlaceVirtual { get; set; }
    public TimeOnly? HoraConvocada { get; set; }
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFin { get; set; }
    public EstadoSesionOrgano Estado { get; set; }
    public DateTimeOffset? ConvocadaEn { get; set; }
    public Guid? ConvocadaPorId { get; set; }
    /// <summary>Se sesionó en segunda convocatoria (quórum de la tercera parte: art. 53.2 LGAP).</summary>
    public bool SegundaConvocatoria { get; set; }
    /// <summary>Quien preside (Presidencia o quien la sustituye): firma el acta.</summary>
    public Guid? PresidePorId { get; set; }
    public int QuorumRequerido { get; set; }
    public int PresentesAlIniciar { get; set; }
    public string? MotivoCancelacion { get; set; }
    public EstadoActaSesion EstadoActa { get; set; }
    public DateTimeOffset? ActaCirculadaEn { get; set; }
    public DateOnly? ObservacionesHasta { get; set; }
    /// <summary>Correcciones que se consignan antes de las firmas (no se borra ni se enmienda el texto: NTN-006).</summary>
    public string? NotaCorreccion { get; set; }
    /// <summary>Expediente de la sesión: convocatoria, soportes de cada punto y acta.</summary>
    public Guid? ExpedienteId { get; set; }
    public DateTimeOffset? ActaFirmadaEn { get; set; }
    public Guid? LibroId { get; set; }
    public int? Asiento { get; set; }
    /// <summary>Texto del acta trabajado en Word (borrador depurado por la Secretaría); sin él, el acta se arma con los datos de la sesión.</summary>
    public Produccion.ArchivoCifrado? ActaDocx { get; set; }
    /// <summary>Cambia cada vez que el editor entrega una versión cerrada: invalida las sesiones del editor abiertas con la anterior.</summary>
    public int VersionActaDocx { get; set; }
    public DateTimeOffset? ActaDocxGuardadoEn { get; set; }
    /// <summary>PDF del acta publicado en el portal (se publica al aprobarse y se sustituye por la versión firmada).</summary>
    public Produccion.ArchivoCifrado? ActaPublica { get; set; }
    public DateTimeOffset? ActaPublicadaEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class TemaAcuerdo : Entidad, IAuditable, IConFechas
{
    public required string Nombre { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class Acuerdo : Entidad, IAuditable, IConFechas
{
    /// <summary>ÓRGANO-ARTÍCULO-SESIÓN-AÑO, único.</summary>
    public required string Numero { get; set; }
    public Guid OrganoId { get; set; }
    public Guid SesionId { get; set; }
    public required string Articulo { get; set; }
    public required string Titulo { get; set; }
    public required string Texto { get; set; }
    public string? Considerandos { get; set; }
    public TipoAcuerdo Tipo { get; set; }
    public Guid? TemaId { get; set; }
    public int? VotosFavor { get; set; }
    public int? VotosContra { get; set; }
    public string? VotantesContra { get; set; }
    public AprobacionAcuerdo Aprobacion { get; set; }
    public bool Firme { get; set; }
    public DateTimeOffset? FirmeEn { get; set; }
    /// <summary>Justificación de comunicar un acuerdo todavía pendiente de firmeza (queda en la bitácora).</summary>
    public string? ExcepcionFirmeza { get; set; }
    public EstadoAcuerdo Estado { get; set; } = EstadoAcuerdo.Borrador;
    public int Avance { get; set; }
    public PlazoAcuerdo PlazoTipo { get; set; } = PlazoAcuerdo.DiasHabiles;
    public int? PlazoDias { get; set; }
    public DateOnly? FechaFija { get; set; }
    public DateOnly? VenceEn { get; set; }
    /// <summary>Vencimiento antes de las prórrogas, para los indicadores.</summary>
    public DateOnly? VenceOriginal { get; set; }
    public DateTimeOffset? ComunicadoEn { get; set; }
    public DateTimeOffset? CumplidoEn { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    public Guid? ExpedienteId { get; set; }
    public Guid? OficioDocumentoId { get; set; }
    public int Recordatorios { get; set; }
    /// <summary>Último aviso automático enviado («5», «1», «vencido»), para no repetirlo.</summary>
    public string? UltimoAvisoAutomatico { get; set; }
    public DateTimeOffset? EscaladoEn { get; set; }
    public OrigenAcuerdo Origen { get; set; }
    public Guid? ImportacionId { get; set; }
    /// <summary>Suspensión ordenada por el órgano: el plazo se congela con los días hábiles que quedaban.</summary>
    public DateTimeOffset? SuspendidoEn { get; set; }
    public string? MotivoSuspension { get; set; }
    public EstadoAcuerdo? EstadoAntesDeSuspender { get; set; }
    public int? DiasRestantesAlSuspender { get; set; }
    /// <summary>Versión vigente del texto: sube con cada corrección de un error material.</summary>
    public int Version { get; set; } = 1;
    /// <summary>Seguimiento periódico: cada cuánto entrega informe el responsable y hasta cuándo.</summary>
    public Periodicidad? Periodicidad { get; set; }
    public DateOnly? FinPeriodicidad { get; set; }
    /// <summary>Retirado del portal de transparencia por la Secretaría, con justificación (queda en la bitácora).</summary>
    public bool RetiradoDelPortal { get; set; }
    public string? MotivoRetiroPortal { get; set; }
    public DateTimeOffset? RetiradoDelPortalEn { get; set; }
    public Guid? RetiradoDelPortalPorId { get; set; }
    public Guid CreadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class AsignacionAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid UsuarioId { get; set; }
    public Guid? UnidadId { get; set; }
    public bool Principal { get; set; }
    public DateTimeOffset? NotificadoEn { get; set; }
    public DateTimeOffset? AcuseEn { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class VinculoAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid DocumentoId { get; set; }
    public RelacionVinculo Relacion { get; set; }
    public Guid VinculadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class AvanceAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid UsuarioId { get; set; }
    public int Porcentaje { get; set; }
    public string? Comentario { get; set; }
    public Guid? DocumentoId { get; set; }
    public TipoAvance Tipo { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class ProrrogaAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid SolicitanteId { get; set; }
    public DateOnly? FechaActual { get; set; }
    public DateOnly FechaPropuesta { get; set; }
    public required string Motivo { get; set; }
    public EstadoProrroga Estado { get; set; } = EstadoProrroga.Pendiente;
    public Guid? ResueltoPorId { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public string? MotivoResolucion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class ValidacionAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public ResultadoValidacion Resultado { get; set; }
    public string? Motivo { get; set; }
    public Guid UsuarioId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class RecordatorioAcuerdo : Entidad, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid? EnviadoPorId { get; set; }
    public Guid DestinatarioId { get; set; }
    public bool CopiaJefatura { get; set; }
    public string? Mensaje { get; set; }
    public TipoRecordatorio Tipo { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Un acta subida para que la IA extraiga sus acuerdos como borradores. Guarda lo enviado y lo recibido, para auditoría.</summary>
public sealed class ImportacionActa : Entidad, IAuditable, IConFechas
{
    public Guid OrganoId { get; set; }
    public Guid? SesionId { get; set; }
    public Guid? DocumentoId { get; set; }
    public string? NombreArchivo { get; set; }
    public EstadoImportacion Estado { get; set; } = EstadoImportacion.Procesando;
    public string? ModeloIa { get; set; }
    public string? TextoEnviado { get; set; }
    public string? RespuestaIa { get; set; }
    public string? Error { get; set; }
    /// <summary>Número y fecha de sesión que detectó la IA (JSON).</summary>
    public string? SesionDetectada { get; set; }
    public Guid CreadoPorId { get; set; }
    public Guid? RevisadoPorId { get; set; }
    public DateTimeOffset? AceptadoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public sealed class BorradorAcuerdo : Entidad, IAuditable, IConFechas
{
    public Guid ImportacionId { get; set; }
    public int Orden { get; set; }
    public string? Articulo { get; set; }
    public required string Titulo { get; set; }
    public required string Texto { get; set; }
    public TipoAcuerdo Tipo { get; set; }
    public Guid? UnidadSugeridaId { get; set; }
    public Guid? ResponsableId { get; set; }
    public int? PlazoDias { get; set; }
    public bool Firme { get; set; }
    public string? Votacion { get; set; }
    public double Confianza { get; set; }
    public string? Cita { get; set; }
    public bool Incluir { get; set; } = true;
    public Guid? AcuerdoId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Recurso interpuesto contra un acuerdo. Si suspende la ejecución, el acuerdo queda suspendido hasta que se resuelva.</summary>
public sealed class RecursoAcuerdo : Entidad, IAuditable, IConFechas
{
    public Guid AcuerdoId { get; set; }
    public TipoRecurso Tipo { get; set; }
    public DateOnly Fecha { get; set; }
    public required string Recurrente { get; set; }
    public string? Detalle { get; set; }
    public Guid? DocumentoId { get; set; }
    public bool SuspendeEjecucion { get; set; }
    /// <summary>El recurso fue el que suspendió el acuerdo (al resolverse puede reactivarlo).</summary>
    public bool SuspendioAcuerdo { get; set; }
    public ResultadoRecurso? Resultado { get; set; }
    public string? Resolucion { get; set; }
    public Guid? ResolucionDocumentoId { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public Guid? ResueltoPorId { get; set; }
    public Guid RegistradoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Un acuerdo (el posterior) que modifica, aclara, revoca o deroga otro anterior.</summary>
public sealed class RelacionAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public Guid AnteriorId { get; set; }
    public TipoRelacionAcuerdo Tipo { get; set; }
    public string? Nota { get; set; }
    public Guid CreadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Texto que tuvo un acuerdo antes de corregir un error material. La versión vigente sigue en el acuerdo.</summary>
public sealed class VersionAcuerdo : Entidad, IAuditable, IConCreacion
{
    public Guid AcuerdoId { get; set; }
    public int Version { get; set; }
    public required string Titulo { get; set; }
    public required string Texto { get; set; }
    public string? Considerandos { get; set; }
    /// <summary>Por qué se corrigió (la justificación de pasar de esta versión a la siguiente).</summary>
    public required string Justificacion { get; set; }
    public Guid CorregidoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Traslado de un acuerdo a otra persona o unidad. Dentro de la misma unidad se aplica solo; fuera, lo aprueba la Secretaría.</summary>
public sealed class TrasladoAcuerdo : Entidad, IAuditable, IConFechas
{
    public Guid AcuerdoId { get; set; }
    public Guid SolicitanteId { get; set; }
    public Guid DestinoId { get; set; }
    public Guid? UnidadOrigenId { get; set; }
    public Guid? UnidadDestinoId { get; set; }
    public required string Motivo { get; set; }
    public EstadoTraslado Estado { get; set; } = EstadoTraslado.Pendiente;
    public Guid? ResueltoPorId { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public string? MotivoResolucion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Cada informe de un acuerdo de seguimiento periódico: su propio vencimiento, estado y evidencia.</summary>
public sealed class InformePeriodico : Entidad, IAuditable, IConFechas
{
    public Guid AcuerdoId { get; set; }
    public int Numero { get; set; }
    public DateOnly Vence { get; set; }
    public EstadoInforme Estado { get; set; } = EstadoInforme.Pendiente;
    public string? Comentario { get; set; }
    public Guid? DocumentoId { get; set; }
    public DateTimeOffset? PresentadoEn { get; set; }
    public Guid? PresentadoPorId { get; set; }
    public DateTimeOffset? RevisadoEn { get; set; }
    public Guid? RevisadoPorId { get; set; }
    public string? Observacion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
