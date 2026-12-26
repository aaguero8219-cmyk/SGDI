using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Privacidad;

/// <summary>
/// Aviso de privacidad (Ley 8968, art. 5: información previa al titular). Cada publicación es una versión nueva e inmutable,
/// para saber qué texto aceptó cada persona.
/// </summary>
public sealed class AvisoPrivacidad : Entidad
{
    public int Version { get; set; }
    public required string Texto { get; set; }
    public DateTimeOffset PublicadoEn { get; set; }
    public Guid PublicadoPor { get; set; }
}

/// <summary>Consentimiento informado de un titular (Ley 8968, art. 5): qué versión del aviso aceptó, para qué, cuándo y desde dónde.</summary>
public sealed class ConsentimientoDatos : Entidad
{
    public Guid? CuentaCiudadanaId { get; set; }
    public required string Correo { get; set; }
    public required string Finalidad { get; set; }
    public int VersionAviso { get; set; }
    public DateTimeOffset OtorgadoEn { get; set; }
    public string? Ip { get; set; }
    public DateTimeOffset? RevocadoEn { get; set; }
}

public enum EstadoIncidenteDatos { Abierto, Notificado, Cerrado }

/// <summary>
/// Vulneración de seguridad de datos personales (Reglamento a la Ley 8968, Decreto 37554-JP): se registra al detectarse y se
/// avisa a los titulares afectados dentro del plazo reglamentario, con lo ocurrido, los datos comprometidos y las medidas.
/// </summary>
public sealed class IncidenteDatos : Entidad
{
    public required string Codigo { get; set; }
    public DateTimeOffset DetectadoEn { get; set; }
    public required string Descripcion { get; set; }
    public required string DatosAfectados { get; set; }
    public int? PersonasAfectadas { get; set; }
    public string? Medidas { get; set; }
    public EstadoIncidenteDatos Estado { get; set; }
    public DateOnly AvisarAntes { get; set; }
    public DateTimeOffset? TitularesAvisadosEn { get; set; }
    public int TitularesAvisados { get; set; }
    public DateTimeOffset? AgenciaAvisadaEn { get; set; }
    public DateTimeOffset? CerradoEn { get; set; }
    public string? Cierre { get; set; }
    public DateOnly? AlertadoEl { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public enum FrecuenciaReporte { Semanal, Mensual }

/// <summary>Reporte que una persona recibe por correo cada semana o cada mes, en CSV.</summary>
public sealed class ReporteProgramado : Entidad
{
    public Guid UsuarioId { get; set; }
    public required string Seccion { get; set; }
    public FrecuenciaReporte Frecuencia { get; set; }
    public bool Activo { get; set; } = true;
    public DateOnly? UltimoEnvio { get; set; }
    public string? UltimoError { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>
/// Notificación formal de un documento a una persona en el medio que señaló (LGAP arts. 239-247; Ley 8687 de Notificaciones
/// Judiciales, art. 38): queda la constancia de transmisión, el día en que se tiene por notificada y, si abre el enlace, el acuse.
/// </summary>
public sealed class NotificacionFormal : Entidad
{
    public required string Codigo { get; set; }
    public Guid DocumentoId { get; set; }
    public int Version { get; set; }
    public required string HuellaDocumento { get; set; }
    public required string Destinatario { get; set; }
    public required string Correo { get; set; }
    public string? Mensaje { get; set; }
    public DateTimeOffset EnviadaEn { get; set; }
    public string? IdExterno { get; set; }
    public string? Error { get; set; }
    public DateOnly? TenidaPorNotificadaEl { get; set; }
    public required string HuellaToken { get; set; }
    public DateTimeOffset? AbiertaEn { get; set; }
    public string? AbiertaIp { get; set; }
    public int Aperturas { get; set; }
    public Guid CreadoPor { get; set; }
}
