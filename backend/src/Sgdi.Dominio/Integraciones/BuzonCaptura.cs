using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Integraciones;

/// <summary>
/// Buzón de correo que el sistema revisa solo (IMAP, sirve con Microsoft 365, Gmail o el servidor propio): cada mensaje nuevo
/// se registra como documento con sus adjuntos, a nombre de la persona responsable y con la clasificación del buzón.
/// </summary>
public sealed class BuzonCaptura : Entidad, IConFechas
{
    public required string Nombre { get; set; }
    public required string Servidor { get; set; }
    public int Puerto { get; set; } = 993;
    public bool Ssl { get; set; } = true;
    public required string Usuario { get; set; }
    /// <summary>Contraseña o contraseña de aplicación, protegida con la protección de datos del sistema.</summary>
    [Sensible] public required string ContrasenaCifrada { get; set; }
    public string Carpeta { get; set; } = "INBOX";
    /// <summary>Carpeta a la que se mueve lo capturado (se crea si no existe); vacía = solo se marca como leído.</summary>
    public string? CarpetaCapturados { get; set; } = "SGDI";
    public Guid ResponsableId { get; set; }
    public required string NivelAcceso { get; set; }
    public required string Serie { get; set; }
    public string? TipoDocumental { get; set; }
    /// <summary>Si el asunto o el cuerpo traen el número de un expediente abierto, el correo se archiva en él.</summary>
    public bool ArchivarPorNumero { get; set; } = true;
    /// <summary>Dominios o correos aceptados separados por coma; vacío = cualquiera.</summary>
    public string? Remitentes { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset? UltimaRevision { get; set; }
    public string? UltimoError { get; set; }
    public int Capturados { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
