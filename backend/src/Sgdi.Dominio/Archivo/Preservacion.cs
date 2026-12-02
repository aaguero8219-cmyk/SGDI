using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Archivo;

public enum OrigenVerificacion { Programada, Manual }

/// <summary>
/// Una pasada de verificación de integridad: cada versión vigente se descifra, se autentica y su SHA-256 se compara con el
/// registrado al guardarla. La tarea recorre primero lo que lleva más tiempo sin verificarse.
/// </summary>
public sealed class VerificacionIntegridad : Entidad
{
    public OrigenVerificacion Origen { get; set; }
    public Guid? SolicitadaPor { get; set; }
    public DateTimeOffset IniciadaEn { get; set; }
    public DateTimeOffset? TerminadaEn { get; set; }
    public int Revisadas { get; set; }
    public int Integras { get; set; }
    public int Alteradas { get; set; }
    /// <summary>Formatos identificados en esta pasada (versiones que aún no tenían formato).</summary>
    public int FormatosIdentificados { get; set; }
    public long Bytes { get; set; }
}

/// <summary>Versión cuya huella no coincide o cuyo cifrado no se pudo autenticar. Queda abierta hasta que alguien la atiende.</summary>
public sealed class FalloIntegridad : Entidad
{
    public Guid VerificacionId { get; set; }
    public Guid DocumentoId { get; set; }
    public Guid VersionId { get; set; }
    public required string CodigoDocumento { get; set; }
    public int Numero { get; set; }
    public required string HuellaRegistrada { get; set; }
    public string? HuellaCalculada { get; set; }
    public required string Detalle { get; set; }
    public DateTimeOffset DetectadoEn { get; set; }
    public DateTimeOffset? AtendidoEn { get; set; }
    public Guid? AtendidoPor { get; set; }
    public string? Resolucion { get; set; }
}

public enum EstadoEntrega { Preparada, Entregada, Aceptada, Rechazada }

/// <summary>
/// Transferencia de expedientes del archivo histórico al Archivo Nacional (u otra institución receptora): un paquete de
/// preservación BagIt con METS y PREMIS, su huella y el registro de la entrega (oficio, quién recibe y la respuesta).
/// </summary>
public sealed class EntregaArchivoNacional : Entidad, IConCreacion
{
    public required string Codigo { get; set; }
    public required string Institucion { get; set; }
    public string? Descripcion { get; set; }
    public EstadoEntrega Estado { get; set; } = EstadoEntrega.Preparada;
    /// <summary>Identificadores de los expedientes del paquete, separados por coma.</summary>
    public required string Expedientes { get; set; }
    public int Documentos { get; set; }
    public int Archivos { get; set; }
    public long Bytes { get; set; }
    /// <summary>SHA-256 del paquete ZIP (el paquete se arma de forma determinista: se puede volver a descargar idéntico).</summary>
    public required string HuellaPaquete { get; set; }
    public long TamanoPaquete { get; set; }
    public DateTimeOffset GeneradoEn { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? EntregadoEn { get; set; }
    public string? MedioEntrega { get; set; }
    public string? OficioRemision { get; set; }
    public Guid? EntregadoPor { get; set; }
    public DateTimeOffset? RespuestaEn { get; set; }
    public string? RecibidoPor { get; set; }
    public string? NumeroRecibo { get; set; }
    public string? Observaciones { get; set; }
}
