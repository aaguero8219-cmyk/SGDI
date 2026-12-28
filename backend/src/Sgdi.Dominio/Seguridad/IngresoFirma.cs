using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Seguridad;

public enum EstadoIntentoFirma { Pendiente, Asignado, Descartado }

/// <summary>
/// Alguien se identificó con una firma digital válida, pero ninguna cuenta activa tiene su cédula. Se agrupa por cédula
/// (cuántas veces y cuándo) para que la administración la asigne a la cuenta correcta o descarte el intento.
/// </summary>
public sealed class IntentoFirmaSinCuenta : Entidad, IConCreacion
{
    public required string Identificacion { get; set; }
    public required string NombreCertificado { get; set; }
    public string? SerieCertificado { get; set; }
    /// <summary>«rubrica» o «agente».</summary>
    public required string Medio { get; set; }
    public int Veces { get; set; } = 1;
    public DateTimeOffset UltimoEn { get; set; }
    public EstadoIntentoFirma Estado { get; set; }
    public Guid? UsuarioAsignadoId { get; set; }
    public Guid? ResueltoPorId { get; set; }
    public DateTimeOffset? ResueltoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Un certificado con el que la persona ingresó con firma digital: permite notar cuando empieza a usar otra tarjeta.</summary>
public sealed class CertificadoIngreso : Entidad, IConCreacion
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public required string Serie { get; set; }
    public string? Emisor { get; set; }
    public string? NombreCertificado { get; set; }
    public required string Medio { get; set; }
    public int Veces { get; set; } = 1;
    public DateTimeOffset UltimoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
