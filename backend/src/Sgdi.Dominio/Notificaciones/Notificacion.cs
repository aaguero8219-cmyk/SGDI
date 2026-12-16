using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Notificaciones;

public enum EstadoCorreo { NoAplica, Pendiente, Enviado, Error }

/// <summary>
/// Aviso para una persona (campana de la aplicación) y, si corresponde, por correo. El correo sale de una cola con
/// reintentos; nunca incluye el contenido de documentos confidenciales: solo el aviso y el enlace.
/// </summary>
public sealed class Notificacion : Entidad, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    /// <summary>Código del evento (distribucion.recibida, borrador.revision, prestamo.aprobado…).</summary>
    public required string Tipo { get; set; }
    public required string Titulo { get; set; }
    public string? Mensaje { get; set; }
    /// <summary>Ruta de la interfaz a la que lleva el aviso (/bandeja, /redactar/…).</summary>
    public string? Enlace { get; set; }
    public bool Leida { get; set; }
    public DateTimeOffset? LeidaEn { get; set; }
    public EstadoCorreo Correo { get; set; } = EstadoCorreo.NoAplica;
    public int IntentosCorreo { get; set; }
    public string? ErrorCorreo { get; set; }
    public DateTimeOffset? CorreoEnviadoEn { get; set; }
    public DateTimeOffset? ProximoIntento { get; set; }
    /// <summary>Identificador del correo en el servicio de envío (Correo InnovaSoft), para seguir su entrega.</summary>
    public string? IdCorreoExterno { get; set; }
    /// <summary>Dirección a la que se envió el correo (la de la persona en ese momento; puede cambiar después).</summary>
    public string? CorreoDestino { get; set; }
    /// <summary>Cuándo el servicio de correo confirmó que el servidor de destino aceptó el mensaje (webhook).</summary>
    public DateTimeOffset? CorreoConfirmadoEn { get; set; }
    /// <summary>Falta enviarlo como notificación push a los dispositivos de la persona (si tiene alguno suscrito).</summary>
    public bool PushPendiente { get; set; }
    /// <summary>Archivo que viaja con el correo (p. ej. el informe en PDF). Se borra al enviarse o al fallar definitivamente.</summary>
    public string? AdjuntoNombre { get; set; }
    public string? AdjuntoTipo { get; set; }
    public byte[]? Adjunto { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Dispositivo (navegador o aplicación instalada) suscrito a las notificaciones push de una persona.</summary>
public sealed class SuscripcionPush : Entidad, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    /// <summary>Dirección del servicio push del navegador (FCM, Mozilla, Windows, Apple).</summary>
    public required string Endpoint { get; set; }
    /// <summary>Llave pública del navegador (P-256) y secreto de autenticación, en base64url.</summary>
    public required string P256dh { get; set; }
    public required string Auth { get; set; }
    /// <summary>Descripción corta del dispositivo (navegador y sistema), para que la persona reconozca sus suscripciones.</summary>
    public string? Dispositivo { get; set; }
    public int Fallos { get; set; }
    public DateTimeOffset? UltimoEnvio { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Par de llaves VAPID con que el servidor firma sus envíos push (una sola fila; la privada va protegida).</summary>
public sealed class ClaveVapid : Entidad, IConCreacion
{
    public required string ClavePublica { get; set; }
    public required string ClavePrivadaProtegida { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Vínculo entre una cuenta local y una identidad externa (OpenID Connect): proveedor + sujeto.</summary>
public sealed class VinculoExterno : Entidad, IAuditable, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public required string Proveedor { get; set; }
    public required string Sujeto { get; set; }
    public string? Correo { get; set; }
    public DateTimeOffset? UltimoIngreso { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Pendiente que la persona pospuso desde el resumen de ingreso (no se le vuelve a mostrar hasta <see cref="Hasta"/>).
/// La clave identifica el elemento: «distribucion:{id}», «borrador:{id}», «tarea:{id}», «solicitud:{id}», «prestamo:{id}» o «aviso:{id}».
/// </summary>
public sealed class PendientePospuesto
{
    public Guid UsuarioId { get; set; }
    public required string Clave { get; set; }
    public DateTimeOffset Hasta { get; set; }
}

/// <summary>Última ejecución de una tarea periódica (resumen diario, etc.), para no repetirla entre reinicios o instancias.</summary>
public sealed class TareaProgramada
{
    public required string Codigo { get; set; }
    public DateTimeOffset UltimaEjecucion { get; set; }
}

/// <summary>Último resultado de la prueba automática de un servicio externo (correo, antivirus…), para el tablero de estado.</summary>
public sealed class ChequeoServicio : Entidad
{
    public required string Servicio { get; set; }
    public bool Ok { get; set; }
    public string? Detalle { get; set; }
    public DateTimeOffset RevisadoEn { get; set; }
    /// <summary>Último momento en que la prueba salió bien (para decir «funciona desde…» o «falla desde…»).</summary>
    public DateTimeOffset? UltimoOk { get; set; }
}
