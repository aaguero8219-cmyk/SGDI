using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Seguridad;

public enum EstadoVinculoFirma { Pendiente, Aprobada, Rechazada }

/// <summary>
/// Una persona pidió, desde «Mi perfil», que su cuenta quede ligada a la cédula de su certificado de firma digital (validada
/// por RÚBRICA). Si el nombre del certificado coincide con el de la cuenta se aplica de una vez; si no, queda pendiente
/// hasta que la administración la apruebe, para que nadie con una contraseña robada pueda ligar su propia tarjeta a otra cuenta.
/// </summary>
public sealed class SolicitudVinculoFirma : Entidad, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    /// <summary>Identificación normalizada que trae el certificado.</summary>
    public required string Identificacion { get; set; }
    public required string NombreCertificado { get; set; }
    public string? SerieCertificado { get; set; }
    public EstadoVinculoFirma Estado { get; set; }
    /// <summary>Se aplicó sola porque el nombre del certificado coincide con el de la cuenta.</summary>
    public bool Automatica { get; set; }
    public Guid? ResueltaPorId { get; set; }
    public DateTimeOffset? ResueltaEn { get; set; }
    public string? Motivo { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
