using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.FirmaDigital;

public enum EstadoInvitacionFirma { Pendiente, Firmada, Rechazada, Cancelada, Vencida }

/// <summary>
/// Invitación a una persona externa (proveedor, ciudadano, otra institución) para firmar un documento por un enlace seguro,
/// sin cuenta en SGDI. Método «codigo»: firma electrónica con código de un solo uso enviado al correo, y constancia con la
/// evidencia (huella del documento, hora, IP). Método «rubrica»: Firma Digital certificada con la tarjeta de la persona.
/// </summary>
public sealed class InvitacionFirma : Entidad, IConCreacion
{
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public required string Nombre { get; set; }
    public required string Correo { get; set; }
    public string? Identificacion { get; set; }
    public string? Mensaje { get; set; }
    /// <summary>"codigo" o "rubrica".</summary>
    public required string Metodo { get; set; }
    public EstadoInvitacionFirma Estado { get; set; } = EstadoInvitacionFirma.Pendiente;
    /// <summary>SHA-256 del enlace (el enlace en claro solo viaja en el correo).</summary>
    public required string TokenHuella { get; set; }
    public DateTimeOffset VenceEn { get; set; }
    /// <summary>Huella SHA-256 del archivo que se firma.</summary>
    public required string HuellaDocumento { get; set; }
    public string? CodigoHuella { get; set; }
    public DateTimeOffset? CodigoVenceEn { get; set; }
    public int Intentos { get; set; }
    public int CodigosEnviados { get; set; }
    public Guid CreadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? AbiertaEn { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    /// <summary>Nombre que la persona escribió al firmar.</summary>
    public string? NombreFirma { get; set; }
    public string? Ip { get; set; }
    public string? Agente { get; set; }
    public string? MotivoRechazo { get; set; }
    /// <summary>Trámite de RÚBRICA cuando el método es «rubrica».</summary>
    public Guid? FirmaRubricaId { get; set; }
    /// <summary>Sobre al que pertenece (firma de varias personas) y su turno; null en una invitación suelta.</summary>
    public Guid? SobreId { get; set; }
    public int Orden { get; set; }
    /// <summary>Persona de la institución que firma por enlace (null si es externa).</summary>
    public Guid? UsuarioId { get; set; }
    /// <summary>En un sobre en orden, false hasta que le toque (todavía no recibió su enlace).</summary>
    public bool Enviada { get; set; } = true;
    public DateTimeOffset? EnviadaEn { get; set; }
    public DateTimeOffset? UltimoRecordatorio { get; set; }
    public int Recordatorios { get; set; }
}
