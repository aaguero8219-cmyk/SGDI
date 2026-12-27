using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

// ───────────── Datos personales y transparencia ─────────────

/// <summary>Qué datos personales contienen los documentos de una serie (ley de protección de datos personales).</summary>
public enum DatosPersonales { Ninguno, Personales, Sensibles }

/// <summary>Día no hábil para el cómputo de plazos (feriado o asueto). Si es anual, se repite cada año en el mismo día y mes.</summary>
public sealed class Feriado : Entidad, IAuditable, IConFechas
{
    public DateOnly Fecha { get; set; }
    public required string Nombre { get; set; }
    public bool Anual { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>
/// Tipo de solicitud: acceso a la información pública, derecho de petición o los derechos de la persona sobre sus datos
/// personales (acceso, rectificación, cancelación y oposición).
/// </summary>
public enum TipoSolicitud { InformacionPublica, Peticion, AccesoDatos, Rectificacion, Cancelacion, Oposicion }

/// <summary>Prevenida: se pidió a la persona aclarar o completar la solicitud (Ley 10554); el plazo se detiene hasta que subsane.</summary>
public enum EstadoSolicitud { Recibida, EnTramite, Atendida, Rechazada, Desistida, Prevenida }

public enum ResultadoSolicitud { Concedida, Parcial, Denegada, Inadmisible }

/// <summary>Solicitud de una persona externa, con su plazo legal en días hábiles, su trámite y su respuesta.</summary>
public sealed class SolicitudInformacion : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public TipoSolicitud Tipo { get; set; }
    public required string SolicitanteNombre { get; set; }
    public string? SolicitanteIdentificacion { get; set; }
    public string? SolicitanteCorreo { get; set; }
    public string? SolicitanteTelefono { get; set; }
    /// <summary>Aviso también por «sms» o «whatsapp» (además del correo); null = solo correo.</summary>
    public string? CanalAvisoMovil { get; set; }
    /// <summary>Medio o lugar para notificar la respuesta (correo, dirección…).</summary>
    public string? MedioNotificacion { get; set; }
    public string? Canal { get; set; }
    public required string Asunto { get; set; }
    public required string Detalle { get; set; }
    public DateTimeOffset RecibidaEn { get; set; }
    /// <summary>Documento registrado en SGDI con la solicitud (escrito, correo…).</summary>
    public Guid? DocumentoEntradaId { get; set; }
    public Documento? DocumentoEntrada { get; set; }
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public Guid? AsignadaA { get; set; }
    public Usuario? Asignado { get; set; }
    public EstadoSolicitud Estado { get; set; } = EstadoSolicitud.Recibida;
    /// <summary>Plazo legal en días hábiles y fecha de vencimiento (sin fines de semana ni feriados).</summary>
    public int PlazoDias { get; set; }
    public DateOnly Vence { get; set; }
    public int ProrrogaDias { get; set; }
    public string? MotivoProrroga { get; set; }
    /// <summary>Prevención (Ley 10554): qué se pidió aclarar o completar, cuándo y hasta cuándo puede subsanar (días hábiles).</summary>
    public string? Prevencion { get; set; }
    public DateTimeOffset? PrevenidaEn { get; set; }
    public DateOnly? SubsanarAntes { get; set; }
    /// <summary>Lo que la persona aportó al subsanar; desde ese día corre de nuevo el plazo completo.</summary>
    public string? Subsanacion { get; set; }
    public DateTimeOffset? SubsanadaEn { get; set; }
    public ResultadoSolicitud? Resultado { get; set; }
    public string? Respuesta { get; set; }
    /// <summary>Fundamento legal cuando se deniega o se entrega parcialmente (confidencialidad, datos personales…).</summary>
    public string? Fundamento { get; set; }
    public Guid? DocumentoRespuestaId { get; set; }
    public Documento? DocumentoRespuesta { get; set; }
    public DateTimeOffset? RespondidaEn { get; set; }
    public Guid? RespondidaPor { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<SolicitudDocumento> Documentos { get; set; } = [];
    /// <summary>Cuenta del portal ciudadano que la presentó (vacía si se registró en ventanilla).</summary>
    public Guid? CuentaCiudadanaId { get; set; }
    public CuentaCiudadana? CuentaCiudadana { get; set; }
    /// <summary>Huella SHA-256 de la clave para consultarla sin cuenta (número + clave). La clave solo se muestra al generarla.</summary>
    public string? ClaveConsultaHuella { get; set; }
    /// <summary>Trámite del catálogo del portal con que se presentó (null: solicitud de información, petición o datos personales).</summary>
    public Guid? TramiteId { get; set; }
    public TramitePortal? Tramite { get; set; }
    /// <summary>Respuestas a los campos propios del trámite (JSON: clave → valor).</summary>
    public string? DatosTramite { get; set; }
}

/// <summary>
/// Trámite que la organización publica en el portal: requisitos, campos propios, documentos obligatorios, la unidad que lo
/// atiende y su plazo en días hábiles. Se presenta como una solicitud (derecho de petición) con esos datos.
/// </summary>
public sealed class TramitePortal : Entidad, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>Requisitos en texto, uno por línea.</summary>
    public string? Requisitos { get; set; }
    /// <summary>Campos propios (JSON: lista de { clave, etiqueta, tipo, obligatorio, opciones, ayuda }).</summary>
    public string Campos { get; set; } = "[]";
    /// <summary>Nombres de los documentos que la persona debe adjuntar.</summary>
    public List<string> DocumentosObligatorios { get; set; } = [];
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public int PlazoDias { get; set; } = 10;
    public bool Activo { get; set; } = true;
    public int Orden { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Opinión de la persona sobre la atención recibida: una por solicitud o por documento presentado, al cerrarse.</summary>
public sealed class EncuestaSatisfaccion : Entidad
{
    public Guid? SolicitudId { get; set; }
    public Guid? DocumentoId { get; set; }
    /// <summary>1 (muy mala) a 5 (excelente).</summary>
    public int Puntaje { get; set; }
    /// <summary>¿Se resolvió lo que pidió?</summary>
    public bool? Resuelto { get; set; }
    public string? Comentario { get; set; }
    /// <summary>Unidad que atendió (para el tablero).</summary>
    public Guid? UnidadId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Archivo que la persona adjunta al presentar en el portal (PDF o imagen), cifrado como cualquier archivo del sistema.
/// Mientras la presentación no se confirma solo tiene <see cref="PresentacionId"/>; al confirmarse se liga a la solicitud.
/// </summary>
public sealed class AdjuntoSolicitud : Entidad
{
    public Guid? PresentacionId { get; set; }
    public Guid? SolicitudId { get; set; }
    public required string NombreArchivo { get; set; }
    public required string TipoContenido { get; set; }
    public required Sgdi.Dominio.Produccion.ArchivoCifrado Archivo { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Solicitud presentada en el portal sin cuenta, a la espera de que la persona confirme su correo con el código enviado.
/// Al confirmarse se registra la solicitud; las no confirmadas vencen y se descartan.
/// </summary>
public sealed class PresentacionPortal : Entidad
{
    public TipoSolicitud Tipo { get; set; }
    public required string Nombre { get; set; }
    public string? Identificacion { get; set; }
    public required string Correo { get; set; }
    public string? Telefono { get; set; }
    public string? CanalAvisoMovil { get; set; }
    public required string Asunto { get; set; }
    public required string Detalle { get; set; }
    public string? MedioNotificacion { get; set; }
    public required string CodigoHuella { get; set; }
    public int Intentos { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset Vence { get; set; }
    public Guid? SolicitudId { get; set; }
}

/// <summary>Documento que se entrega con la respuesta (normalmente una versión pública).</summary>
public sealed class SolicitudDocumento
{
    public Guid SolicitudId { get; set; }
    public Guid DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public DateTimeOffset AgregadoEn { get; set; }
}

/// <summary>
/// Cuenta de una persona externa en el portal de consulta: presenta solicitudes de información y ve sus respuestas.
/// No es un usuario del sistema: no tiene roles ni permisos y su sesión no sirve en la parte interna.
/// </summary>
/// <summary>
/// Constancia de cada correo enviado a una persona del portal ciudadano (activación, recuperación, acuse y respuesta de solicitudes).
/// Nunca guarda el contenido ni los códigos: solo a quién, qué asunto, cuándo y si el servicio de correo lo aceptó.
/// </summary>
public sealed class CorreoPortal : Entidad
{
    public DateTimeOffset CreadoEn { get; set; }
    public required string Para { get; set; }
    public required string Nombre { get; set; }
    public required string Asunto { get; set; }
    /// <summary>cuenta.activacion, cuenta.recuperacion, cuenta.existente, solicitud.recibo, solicitud.respuesta.</summary>
    public required string Tipo { get; set; }
    public bool Enviado { get; set; }
    public string? Error { get; set; }
    public string? IdCorreoExterno { get; set; }
    public Guid? CuentaCiudadanaId { get; set; }
    public Guid? SolicitudId { get; set; }
}

public sealed class CuentaCiudadana : Entidad, IConFechas
{
    public required string Correo { get; set; }
    public required string NombreCompleto { get; set; }
    public string? Identificacion { get; set; }
    public string? Telefono { get; set; }
    /// <summary>Canal móvil preferido para los avisos («sms» o «whatsapp»); null = solo correo.</summary>
    public string? CanalAvisoMovil { get; set; }
    /// <summary>Cédula comprobada con la tarjeta de Firma Digital (RÚBRICA). Con ella se entra sin contraseña; la Identificacion escrita a mano no sirve para eso.</summary>
    public string? CedulaFirma { get; set; }
    public DateTimeOffset? FirmaVinculadaEn { get; set; }
    public required string HashContrasena { get; set; }
    public DateTimeOffset? CorreoVerificadoEn { get; set; }
    public bool Activa { get; set; } = true;
    /// <summary>Cambia al cambiar la contraseña: invalida las sesiones abiertas.</summary>
    public int Sello { get; set; }
    public string? CodigoHuella { get; set; }
    public string? CodigoProposito { get; set; }
    public DateTimeOffset? CodigoExpira { get; set; }
    public int CodigoIntentos { get; set; }
    public int IntentosFallidos { get; set; }
    public DateTimeOffset? BloqueadaHasta { get; set; }
    public DateTimeOffset? UltimoIngreso { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Dispositivo de una persona del portal suscrito a las notificaciones push (avisos de sus trámites).</summary>
public sealed class SuscripcionPushCiudadana : Entidad
{
    public Guid CuentaCiudadanaId { get; set; }
    public CuentaCiudadana? Cuenta { get; set; }
    public required string Endpoint { get; set; }
    public required string P256dh { get; set; }
    public required string Auth { get; set; }
    public string? Dispositivo { get; set; }
    public int Fallos { get; set; }
    public DateTimeOffset? UltimoEnvio { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Llave de acceso (passkey) de una persona del portal: ingresa con huella, rostro o el PIN del celular.</summary>
public sealed class LlaveAccesoCiudadana : Entidad
{
    public Guid CuentaCiudadanaId { get; set; }
    public CuentaCiudadana? Cuenta { get; set; }
    public required byte[] CredencialId { get; set; }
    public required byte[] ClavePublica { get; set; }
    public long Contador { get; set; }
    public required string Nombre { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset? UltimoUso { get; set; }
}

public enum EstadoAccesoExpediente { Pendiente, Aprobada, Rechazada, Revocada }

/// <summary>
/// Solicitud de una persona de un gobierno local (cuenta del portal) para consultar un expediente. La resuelve la jefatura de
/// la unidad dueña del expediente; si la aprueba, la persona lo consulta en el portal (solo lectura) hasta la fecha de vencimiento.
/// </summary>
public sealed class SolicitudAccesoExpediente : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public Guid CuentaCiudadanaId { get; set; }
    public CuentaCiudadana? Cuenta { get; set; }
    /// <summary>Código del catálogo «municipalidad» y su nombre al momento de pedir (por si luego se edita el catálogo).</summary>
    public required string MunicipalidadCodigo { get; set; }
    public required string Municipalidad { get; set; }
    public required string Cargo { get; set; }
    public Guid ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public required string Motivo { get; set; }
    public EstadoAccesoExpediente Estado { get; set; } = EstadoAccesoExpediente.Pendiente;
    /// <summary>Último día en que puede consultarlo (incluido).</summary>
    public DateOnly? VenceEl { get; set; }
    /// <summary>Además de los públicos y de uso interno, ve los confidenciales del expediente. Los restringidos nunca.</summary>
    public bool IncluyeConfidenciales { get; set; }
    /// <summary>Puede además subir documentos al expediente; entran como aportes pendientes hasta que el responsable los incorpora.</summary>
    public bool PermiteSubir { get; set; }
    /// <summary>La habilitó directamente el gestor del expediente (sin que la persona la pidiera).</summary>
    public bool HabilitadaPorGestor { get; set; }
    /// <summary>Solo recibe documentos con firma digital válida: los que llegan sin firma se rechazan en vez de anotarse.</summary>
    public bool ExigeFirma { get; set; }
    public Guid? ResueltaPor { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    public string? Observacion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum EstadoAporte { Pendiente, Incorporado, Rechazado }

/// <summary>
/// Documento que una persona de un gobierno local sube desde el portal a un expediente al que tiene acceso con carga. Queda
/// como borrador (fuera del expediente) hasta que el responsable lo revisa, completa sus datos y lo aprueba: ahí se registra
/// como documento del expediente con su folio. El archivo se guarda cifrado desde que se sube.
/// </summary>
public sealed class AporteMunicipal : Entidad, IAuditable, IConCreacion
{
    public Guid AccesoId { get; set; }
    public SolicitudAccesoExpediente? Acceso { get; set; }
    public Guid ExpedienteId { get; set; }
    public required string Titulo { get; set; }
    public string? Descripcion { get; set; }
    public required string NombreArchivo { get; set; }
    public required string TipoContenido { get; set; }
    public required Sgdi.Dominio.Produccion.ArchivoCifrado Archivo { get; set; }
    /// <summary>Firma digital al subirlo: «valida» o «sin_firma» (las inválidas se rechazan y no llegan a guardarse).</summary>
    public string FirmaEstado { get; set; } = "sin_firma";
    /// <summary>Resultado legible de la revisión (firmantes y certificador, o «El documento no trae firma digital.»).</summary>
    public string? FirmaDetalle { get; set; }
    public EstadoAporte Estado { get; set; } = EstadoAporte.Pendiente;
    public Guid? DocumentoId { get; set; }
    public Guid? RevisadoPor { get; set; }
    public DateTimeOffset? RevisadoEn { get; set; }
    public string? Observacion { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

