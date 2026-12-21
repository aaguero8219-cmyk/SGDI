using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Acuerdos;

// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────
// Gestión de sesiones y actas de órganos colegiados (Junta Directiva, Concejo, comisiones) del sector público.
// Base: Ley General de la Administración Pública (arts. 49 a 58, reformados por la Ley 10379 de 2023),
// Ley General de Control Interno (art. 22 e: legalización de libros por la Auditoría Interna),
// Ley 8454 (documentos y firmas digitales) y NTN-006 del Archivo Nacional (actualización 2026).
// ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

/// <summary>Art. 52.5 LGAP: las sesiones pueden ser virtuales; la híbrida combina asistentes en sala y por enlace.</summary>
public enum ModalidadSesion { Presencial, Virtual, Hibrida }

/// <summary>
/// Programada → convocada → en curso → finalizada. «Sin quórum» deja constancia de que no se pudo sesionar (art. 53 LGAP).
/// «Finalizada» va primero porque es el valor por defecto: las sesiones que se registran después de celebradas (sesión
/// anterior, matriz de Excel) no pasan por el flujo de la sesión.
/// </summary>
public enum EstadoSesionOrgano { Finalizada, Programada, Convocada, EnCurso, SinQuorum, Cancelada }

/// <summary>
/// En redacción (tras la sesión) → en revisión (circulada a los miembros para observaciones) → aprobada por el órgano en
/// una sesión posterior (art. 56.2) → firmada (Presidencia, disidentes y, si el órgano lo exige, Secretaría: art. 56.3)
/// → asentada en el libro de actas legalizado.
/// </summary>
public enum EstadoActaSesion { SinIniciar, EnRedaccion, EnRevision, Aprobada, Firmada, Asentada }

/// <summary>
/// Art. 56.2 LGAP vigente: transcripción literal de las intervenciones. «Resumen fiel» queda disponible para los órganos
/// cuya norma lo permita (proyecto de ley 25.169) sin cambiar los datos.
/// </summary>
public enum ModalidadActa { TranscripcionLiteral, ResumenFiel }

/// <summary>NTN-006: capítulo I aprobación del orden del día, capítulo II aprobación de actas, del III en adelante los temas.</summary>
public enum TipoPuntoSesion { AprobacionOrdenDelDia, AprobacionActas, Correspondencia, Informe, Resolucion, Mocion, AsuntosVarios, Otro }

public enum EstadoPunto { Pendiente, Conocido, Pospuesto, Retirado }

public enum TipoAsistente { Miembro, Invitado, Funcionario }

/// <summary>NTN-006 5.2.4.2: las ausencias se distinguen con y sin justificación.</summary>
public enum EstadoAsistencia { Presente, AusenteJustificado, AusenteSinJustificar }

public enum TipoVotacion { Acuerdo, OrdenDelDia, AprobacionActa, Urgencia, Otro }

/// <summary>
/// Absoluta: más de la mitad de los miembros con voto presentes (art. 54.3). Dos tercios de la totalidad: firmeza (art. 56.2).
/// Unanimidad de los presentes: inclusión de un asunto fuera del orden del día (art. 54.4).
/// </summary>
public enum MayoriaRequerida { Absoluta, DosTerciosTotalidad, Unanimidad }

public enum ResultadoVotacion { Aprobada, Rechazada }

/// <summary>
/// El miembro presente con voto no puede simplemente abstenerse: vota a favor o en contra. «Inhibido» es la abstención por
/// un motivo de impedimento (art. 230 LGAP) y lleva su justificación.
/// </summary>
public enum SentidoVotoSesion { AFavor, EnContra, Inhibido }

public enum EstadoObservacion { Pendiente, Incorporada, Rechazada }

public enum EstadoLibro { Abierto, Cerrado }

public enum TipoDocumentoSesion { Soporte, Convocatoria, Grabacion, Acta, Otro }

/// <summary>Un punto del orden del día; en el acta es un artículo dentro de su capítulo.</summary>
public sealed class PuntoSesion : Entidad, IAuditable, IConFechas
{
    public Guid SesionId { get; set; }
    public int Orden { get; set; }
    /// <summary>Capítulo (se muestra en romanos). I: orden del día, II: actas, III en adelante: temas.</summary>
    public int Capitulo { get; set; }
    /// <summary>Número del artículo en el acta («5», «16.1»). Es el «artículo» de los acuerdos que se tomen en él.</summary>
    public required string Numero { get; set; }
    public required string Titulo { get; set; }
    public string? Descripcion { get; set; }
    public TipoPuntoSesion Tipo { get; set; }
    /// <summary>Quién lo presenta o expone.</summary>
    public string? Expositor { get; set; }
    public EstadoPunto Estado { get; set; }
    /// <summary>Incluido fuera del orden del día por urgencia (art. 54.4 LGAP).</summary>
    public bool Urgente { get; set; }
    /// <summary>Deliberación: transcripción literal o resumen, según la modalidad de acta del órgano.</summary>
    public string? Deliberacion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Intervención de una persona en un punto (con la marca de tiempo de la grabación, para cotejar).</summary>
public sealed class IntervencionPunto : Entidad, IAuditable, IConFechas
{
    public Guid PuntoId { get; set; }
    public int Orden { get; set; }
    public Guid? UsuarioId { get; set; }
    public required string Orador { get; set; }
    public required string Texto { get; set; }
    /// <summary>Minuto de la grabación («01:12:30»).</summary>
    public string? MarcaTiempo { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Registro de asistencia: miembros (con o sin voto), invitados y funcionarios, con su modalidad y horas.</summary>
public sealed class AsistenteSesion : Entidad, IAuditable, IConFechas
{
    public Guid SesionId { get; set; }
    public int Orden { get; set; }
    public Guid? UsuarioId { get; set; }
    public required string Nombre { get; set; }
    public string? Cargo { get; set; }
    public TipoAsistente Tipo { get; set; }
    public EstadoAsistencia Estado { get; set; }
    public string? Justificacion { get; set; }
    public ModalidadSesion Modalidad { get; set; }
    /// <summary>Quien se conecta a distancia indica desde dónde (cantón y provincia), como pide la NTN-006.</summary>
    public string? Ubicacion { get; set; }
    public TimeOnly? HoraIngreso { get; set; }
    public TimeOnly? HoraSalida { get; set; }
    public bool ConVoto { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Una votación nominal: qué se votó, con qué mayoría, el resultado y, si fue un acuerdo, el acuerdo que generó.</summary>
public sealed class VotacionSesion : Entidad, IAuditable, IConCreacion
{
    public Guid SesionId { get; set; }
    public Guid? PuntoId { get; set; }
    public TipoVotacion Tipo { get; set; }
    /// <summary>Lo que se sometió a votación (título de la propuesta).</summary>
    public required string Objeto { get; set; }
    /// <summary>Texto de la propuesta tal como se votó (queda aunque se rechace).</summary>
    public string? TextoPropuesto { get; set; }
    public MayoriaRequerida Mayoria { get; set; }
    public int Presentes { get; set; }
    public int AFavor { get; set; }
    public int EnContra { get; set; }
    public int Inhibidos { get; set; }
    public ResultadoVotacion Resultado { get; set; }
    /// <summary>El empate lo resolvió la Presidencia con su voto de calidad (art. 49 LGAP).</summary>
    public bool VotoCalidad { get; set; }
    /// <summary>Se declaró la firmeza con dos tercios de la totalidad de los miembros (art. 56.2 LGAP).</summary>
    public bool Firme { get; set; }
    public int VotosFirmeza { get; set; }
    public Guid? AcuerdoId { get; set; }
    /// <summary>Número del acuerdo dentro del acta (NTN-006: se numeran desde 1 en cada acta).</summary>
    public int? NumeroEnActa { get; set; }
    /// <summary>Sesiones cuyas actas se aprobaron en esta votación.</summary>
    public string? ActasAprobadas { get; set; }
    public Guid RegistradoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>El voto de un miembro. El razonamiento del voto en contra es el voto salvado (art. 57 LGAP).</summary>
public sealed class VotoSesion : Entidad, IConCreacion
{
    public Guid VotacionId { get; set; }
    public Guid UsuarioId { get; set; }
    public required string Nombre { get; set; }
    public SentidoVotoSesion Sentido { get; set; }
    public string? Razonamiento { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Observación de un miembro al borrador del acta, antes de aprobarla. La Secretaría la incorpora o la rechaza.</summary>
public sealed class ObservacionActa : Entidad, IAuditable, IConFechas
{
    public Guid SesionId { get; set; }
    public Guid UsuarioId { get; set; }
    public required string Texto { get; set; }
    public EstadoObservacion Estado { get; set; }
    public string? Respuesta { get; set; }
    public Guid? ResueltoPorId { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Documento del expediente de la sesión (NTN-001 y NTN-006 5.5): soportes de cada punto, convocatoria, grabación, acta.</summary>
public sealed class DocumentoSesion : Entidad, IConCreacion
{
    public Guid SesionId { get; set; }
    public Guid? PuntoId { get; set; }
    public Guid DocumentoId { get; set; }
    public TipoDocumentoSesion Tipo { get; set; }
    public Guid VinculadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Tomo del libro de actas electrónico. Lo abre y lo cierra la Auditoría Interna (art. 22 e Ley General de Control Interno)
/// con su razón de apertura y de cierre; al cerrarse se emite el índice electrónico con la huella de cada acta.
/// </summary>
public sealed class LibroActas : Entidad, IAuditable, IConFechas
{
    public Guid OrganoId { get; set; }
    /// <summary>Número de tomo: consecutivo que nunca se reinicia.</summary>
    public int Tomo { get; set; }
    public int Anio { get; set; }
    public EstadoLibro Estado { get; set; }
    public DateTimeOffset AperturaEn { get; set; }
    public Guid AperturaPorId { get; set; }
    public Guid? AperturaDocumentoId { get; set; }
    public DateTimeOffset? CierreEn { get; set; }
    public Guid? CierrePorId { get; set; }
    public Guid? CierreDocumentoId { get; set; }
    public Guid? IndiceDocumentoId { get; set; }
    /// <summary>SHA-256 del índice electrónico emitido al cierre.</summary>
    public string? HuellaIndice { get; set; }
    public string? Observaciones { get; set; }
    /// <summary>Última verificación de integridad del tomo (manual o periódica) y su resultado.</summary>
    public DateTimeOffset? VerificadoEn { get; set; }
    public int VerificacionAlteradas { get; set; }
    public int VerificacionSinLeer { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Asiento del libro: el acta firmada, con la huella SHA-256 de la versión asentada para verificar su integridad.</summary>
public sealed class AsientoLibro : Entidad, IConCreacion
{
    public Guid LibroId { get; set; }
    public int Numero { get; set; }
    public Guid SesionId { get; set; }
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public required string Titulo { get; set; }
    public required string Huella { get; set; }
    public Guid AsentadoPorId { get; set; }
    /// <summary>Anulado por la Auditoría Interna con su razón de anulación: el asiento queda en el índice, marcado, y el acta vuelve a quedar por asentar.</summary>
    public bool Anulado { get; set; }
    public DateTimeOffset? AnuladoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Corrección o anulación de un asiento; la reposición se consigna sobre todo el tomo (asiento 0).</summary>
public enum TipoNotaAsiento { Correccion, Anulacion, Reposicion }

/// <summary>
/// Razón de corrección o de anulación que la Auditoría Interna consigna sobre un asiento (NTN-006 5.3.7). No toca el acta ni su huella:
/// queda como documento propio, firmado por la Auditoría, y se lista en el índice del tomo.
/// </summary>
public sealed class NotaAsiento : Entidad, IConCreacion
{
    public Guid LibroId { get; set; }
    public int AsientoNumero { get; set; }
    public TipoNotaAsiento Tipo { get; set; }
    public required string Texto { get; set; }
    public Guid? DocumentoId { get; set; }
    public Guid PorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Pendiente → procesando → lista (para revisar) → incorporada al acta. «Error» se puede reintentar.</summary>
public enum EstadoTranscripcion { Pendiente, Procesando, Lista, Error, Incorporada }

/// <summary>
/// Azure AI Speech (transcripción rápida, separa voces, hasta 5 horas), Azure OpenAI (gpt-4o-transcribe y la variante que
/// separa voces, archivos de hasta 25 MB) o un servidor propio compatible con la API de OpenAI (Whisper, el audio no sale).
/// </summary>
public enum ProveedorTranscripcion { AzureSpeech, AzureOpenAI, ServidorPropio }

/// <summary>
/// Transcripción automática de la grabación de una sesión. La máquina propone (texto, quién habla, en qué artículo) y la
/// Secretaría revisa antes de que algo entre al acta: el art. 56.2 LGAP exige transcripción literal y la grabación queda
/// en el expediente para cotejar.
/// </summary>
public sealed class TranscripcionSesion : Entidad, IAuditable, IConFechas
{
    public Guid SesionId { get; set; }
    /// <summary>Documento de la grabación (en el expediente de la sesión).</summary>
    public Guid DocumentoId { get; set; }
    public ProveedorTranscripcion Proveedor { get; set; }
    public EstadoTranscripcion Estado { get; set; }
    public string? Error { get; set; }
    public int Intentos { get; set; }
    public int? DuracionSegundos { get; set; }
    /// <summary>Segmentos reconocidos (JSON: inicio y duración en milisegundos, hablante y texto).</summary>
    public string? Segmentos { get; set; }
    /// <summary>Propuesta de la IA (JSON: asistente de cada hablante y artículo de cada turno). La Secretaría la corrige.</summary>
    public string? Propuesta { get; set; }
    public Guid SolicitadoPorId { get; set; }
    public DateTimeOffset? IniciadoEn { get; set; }
    public DateTimeOffset? TerminadoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
