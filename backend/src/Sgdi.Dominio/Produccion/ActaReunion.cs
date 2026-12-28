using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Produccion;

/// <summary>Etapas del acta de reunión asistida.</summary>
public enum EstadoActaReunion
{
    /// <summary>Datos, participantes y agenda; todavía sin grabación.</summary>
    Preparacion,
    /// <summary>Grabando desde el navegador: llegan partes de 30 segundos.</summary>
    Grabando,
    /// <summary>En cola o en el servicio de transcripción.</summary>
    Transcribiendo,
    /// <summary>Transcrita: la IA está proponiendo el acta.</summary>
    Redactando,
    /// <summary>Propuesta lista para revisar.</summary>
    Lista,
    /// <summary>Falló la transcripción o la propuesta (se puede reintentar).</summary>
    Error,
    /// <summary>El acta se pasó al documento y se trabaja en la redacción (revisión y firmas).</summary>
    EnDocumento,
    /// <summary>Emitida y archivada en su expediente con sus anexos.</summary>
    Archivada,
}

/// <summary>
/// Acta de reunión asistida: los datos de la reunión, la grabación (desde el navegador o subida), la transcripción por voces
/// y la propuesta de la IA (puntos, acuerdos con responsable y plazo, pendientes). Nada entra al acta sin revisión: la persona
/// corrige la propuesta y la pasa al borrador, que sigue el camino normal de revisión, firmas y emisión. Al emitirse, el acta
/// queda en el expediente anual de actas de la unidad, con la grabación y la transcripción como anexos confidenciales.
/// </summary>
public sealed class ActaReunion : Entidad, IAuditable, IConFechas
{
    /// <summary>Borrador del acta (tipo documental ACT).</summary>
    public Guid BorradorId { get; set; }
    public Borrador? Borrador { get; set; }
    public required string Titulo { get; set; }
    public DateOnly Fecha { get; set; }
    public string? HoraInicio { get; set; }
    public string? HoraFin { get; set; }
    public string? Lugar { get; set; }
    /// <summary>Presencial, Virtual o Mixta.</summary>
    public string Modalidad { get; set; } = "Presencial";
    public Guid? UnidadId { get; set; }
    /// <summary>Participantes (JSON: lista de <see cref="ParticipanteActa"/>).</summary>
    public string Participantes { get; set; } = "[]";
    /// <summary>Puntos de agenda (JSON: lista de textos).</summary>
    public string Agenda { get; set; } = "[]";
    /// <summary>La propuesta transcribe las intervenciones (literal) en vez de resumirlas.</summary>
    public bool Literal { get; set; }
    public EstadoActaReunion Estado { get; set; } = EstadoActaReunion.Preparacion;

    // ── Grabación ──
    public ArchivoCifrado? Grabacion { get; set; }
    public string? GrabacionNombre { get; set; }
    public string? GrabacionTipo { get; set; }
    public int? DuracionSegundos { get; set; }
    /// <summary>Cuándo quien grabó confirmó que los participantes saben que se graba.</summary>
    public DateTimeOffset? ConsentimientoEn { get; set; }
    public DateTimeOffset? GrabacionIniciadaEn { get; set; }

    // ── Transcripción y propuesta ──
    /// <summary>Segmentos reconocidos (JSON: inicio y duración en ms, hablante y texto).</summary>
    public string? Segmentos { get; set; }
    /// <summary>Voz → participante (JSON: «1» → nombre), propuesta por la IA y corregida por la persona.</summary>
    public string? Hablantes { get; set; }
    /// <summary>Propuesta del acta (JSON: <see cref="PropuestaActaReunion"/>), editable antes de pasarla al documento.</summary>
    public string? Propuesta { get; set; }
    public bool PropuestaPorIa { get; set; }
    public string? Error { get; set; }
    public int Intentos { get; set; }
    public DateTimeOffset? IniciadoEn { get; set; }
    public DateTimeOffset? TerminadoEn { get; set; }

    // ── Archivo ──
    public Guid? DocumentoId { get; set; }
    public Guid? GrabacionDocumentoId { get; set; }
    public Guid? TranscripcionDocumentoId { get; set; }
    public DateTimeOffset? ArchivadaEn { get; set; }

    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Parte de una grabación hecha en el navegador (llega cada 30 segundos; al terminar se unen en orden).</summary>
public sealed class ParteGrabacionActa : Entidad
{
    public Guid ActaId { get; set; }
    public int Indice { get; set; }
    public required ArchivoCifrado Archivo { get; set; }
    public DateTimeOffset RecibidaEn { get; set; }
}

/// <summary>Participante de la reunión: del personal (con usuario) o externo.</summary>
public sealed record ParticipanteActa(Guid? UsuarioId, string Nombre, string? Cargo, string? Entidad, string Papel, string Asistencia);

/// <summary>Papeles y asistencia de los participantes.</summary>
public static class PapelesActa
{
    public const string Preside = "Preside";
    public const string Secretaria = "Secretaría";
    public const string Asistente = "Asistente";
    public const string Invitado = "Invitado";
    public static readonly IReadOnlySet<string> Todos = new HashSet<string> { Preside, Secretaria, Asistente, Invitado };
    public static readonly IReadOnlySet<string> Asistencias = new HashSet<string> { "Presente", "Ausente", "Justificada" };
    public static readonly IReadOnlySet<string> Modalidades = new HashSet<string> { "Presencial", "Virtual", "Mixta" };
}

/// <summary>Un punto tratado en la reunión.</summary>
public sealed record PuntoActaReunion(string Titulo, string Desarrollo, int? Segundo);

/// <summary>Un acuerdo: qué se acordó, quién lo atiende y para cuándo.</summary>
public sealed record AcuerdoActaReunion(string Texto, string? Responsable, string? Plazo, int? Segundo);

/// <summary>Propuesta del acta: resumen, puntos, acuerdos, pendientes y lo que no se dijo y hay que completar.</summary>
public sealed record PropuestaActaReunion(string? Resumen, IReadOnlyList<PuntoActaReunion> Puntos, IReadOnlyList<AcuerdoActaReunion> Acuerdos,
    IReadOnlyList<string> Pendientes, IReadOnlyList<string> Faltantes);
