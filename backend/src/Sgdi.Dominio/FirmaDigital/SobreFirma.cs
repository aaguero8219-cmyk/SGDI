using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.FirmaDigital;

public enum EstadoSobreFirma { EnCurso, Completado, Rechazado, Cancelado, Vencido }

/// <summary>
/// Sobre de firma: un documento que firman varias personas (internas o externas) con código por correo, en orden o todas a
/// la vez, con recordatorios automáticos y una constancia única al final. Cada firmante es una <see cref="InvitacionFirma"/>.
/// </summary>
public sealed class SobreFirma : Entidad, IConCreacion
{
    public Guid DocumentoId { get; set; }
    public int VersionNumero { get; set; }
    public required string Titulo { get; set; }
    public string? Mensaje { get; set; }
    /// <summary>En orden: cada firmante recibe su enlace cuando firmó el anterior.</summary>
    public bool EnOrden { get; set; }
    /// <summary>Cada cuántos días se recuerda a quien no ha firmado (0 = nunca).</summary>
    public int RecordatorioDias { get; set; }
    public EstadoSobreFirma Estado { get; set; } = EstadoSobreFirma.EnCurso;
    public DateTimeOffset VenceEn { get; set; }
    public required string HuellaDocumento { get; set; }
    public Guid CreadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
}
