using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

public enum TipoUbicacion { Edificio, Deposito, Estante, Caja, Otro }

/// <summary>Ubicación topográfica del archivo físico (edificio › depósito › estante › caja), con capacidad opcional.</summary>
public sealed class UbicacionFisica : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public TipoUbicacion Tipo { get; set; }
    public Guid? PadreId { get; set; }
    public UbicacionFisica? Padre { get; set; }
    /// <summary>Cantidad máxima de expedientes (cajas) o de unidades contenidas; vacío = sin límite.</summary>
    public int? Capacidad { get; set; }
    public string? Observaciones { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Movimiento de la carpeta física de un expediente entre ubicaciones (ingreso, reubicación o transferencia).</summary>
public sealed class MovimientoFisico : Entidad, IConCreacion
{
    public Guid ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public Guid? DesdeId { get; set; }
    public UbicacionFisica? Desde { get; set; }
    public Guid? HaciaId { get; set; }
    public UbicacionFisica? Hacia { get; set; }
    public required string Motivo { get; set; }
    /// <summary>Acta de transferencia que respalda el traslado, si lo hay.</summary>
    public Guid? ActaId { get; set; }
    public ActaDisposicion? Acta { get; set; }
    public int? Folios { get; set; }
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Documento suelto (sin expediente) incluido en un acta de disposición, con su resumen como evidencia.</summary>
public sealed class ActaDocumento
{
    public Guid ActaId { get; set; }
    public ActaDisposicion? Acta { get; set; }
    public Guid DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public required string Codigo { get; set; }
    public required string Titulo { get; set; }
    public int Versiones { get; set; }
    public long Bytes { get; set; }
    /// <summary>Área y proceso productor al proponer el acta (texto: se conserva aunque la estructura cambie).</summary>
    public string? Productor { get; set; }
}

public enum EstadoLote { Abierto, EnControl, Cerrado, Anulado }
public enum EstadoItemLote { Pendiente, Aprobado, Rechazado, Registrado }

/// <summary>
/// Lote de digitalización: imágenes o PDF escaneados en masa, con datos por defecto, control de calidad por otra persona y
/// registro final como documentos (cifrados, foliados en el expediente destino si lo hay).
/// </summary>
public sealed class LoteDigitalizacion : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Descripcion { get; set; }
    public Guid? ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public required string TipoDocumental { get; set; }
    public string NivelAcceso { get; set; } = NivelesAcceso.Interno;
    public string? Serie { get; set; }
    public Guid? UnidadId { get; set; }
    public Guid? AreaProductoraId { get; set; }
    public Guid? ProcesoProductorId { get; set; }
    public EstadoLote Estado { get; set; } = EstadoLote.Abierto;
    /// <summary>Digitalización con valor legal (copia auténtica, NTN de digitalización): exige 300 ppi o más y certifica cada documento al cerrar.</summary>
    public bool CopiaAutentica { get; set; }
    public int? ResolucionPpi { get; set; }
    public string? ModoColor { get; set; }
    public string? Escaner { get; set; }
    public Guid CreadoPor { get; set; }
    public Usuario? Creador { get; set; }
    public Guid? ControladoPor { get; set; }
    public DateTimeOffset? CerradoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<ItemLote> Items { get; set; } = [];
}

/// <summary>Una imagen o PDF del lote, ya cifrado en el almacenamiento, con sus datos y el resultado del control de calidad.</summary>
public sealed class ItemLote : Entidad, IAuditable, IConCreacion
{
    public Guid LoteId { get; set; }
    public LoteDigitalizacion? Lote { get; set; }
    public int Orden { get; set; }
    public required string Titulo { get; set; }
    public DateOnly? FechaDocumento { get; set; }
    public required string NombreArchivo { get; set; }
    public required string TipoContenido { get; set; }
    public long Tamano { get; set; }
    public required string HuellaSha256 { get; set; }
    public required string Proveedor { get; set; }
    public required string Ubicacion { get; set; }
    [Sensible] public required string DekEnvuelta { get; set; }
    public required string KekId { get; set; }
    public int? Paginas { get; set; }
    /// <summary>Advertencias automáticas (archivo muy liviano, PDF sin texto, OCR con poco texto…).</summary>
    public string? Alertas { get; set; }
    public EstadoItemLote Estado { get; set; } = EstadoItemLote.Pendiente;
    public string? Observacion { get; set; }
    public Guid? DocumentoId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }

    // Datos propios del ítem (si faltan, rigen los del lote). La IA los propone al separar una captura.
    public string? TipoDocumental { get; set; }
    public string? Asunto { get; set; }
    public string? Remitente { get; set; }
    public string? PalabrasClave { get; set; }
    /// <summary>Los datos los propuso la IA (quien digitaliza los revisa; el control de calidad lo ve).</summary>
    public bool SugeridoIa { get; set; }
    public double? ConfianzaIa { get; set; }
    public string? NotaIa { get; set; }
    /// <summary>Captura (escaneo o PDF de varios documentos) de la que salió, con sus páginas.</summary>
    public Guid? CapturaId { get; set; }
    public int? PaginaDesde { get; set; }
    public int? PaginaHasta { get; set; }
}

public enum ModoSeparacion { Ia, Unico, HojaSeparadora, CadaN }
public enum EstadoCaptura { Recibida, Procesando, Lista, Error }

/// <summary>
/// Una pasada de escaneo (desde el agente) o un PDF con varios documentos: el servidor reconoce el texto, quita las hojas en
/// blanco, separa los documentos (con IA o por regla) y deja cada uno como ítem del lote.
/// </summary>
public sealed class CapturaDigitalizacion : Entidad, IConCreacion
{
    public Guid LoteId { get; set; }
    public LoteDigitalizacion? Lote { get; set; }
    public Guid UsuarioId { get; set; }
    /// <summary>«escaner» (agente) o «pdf» (archivo subido).</summary>
    public required string Origen { get; set; }
    public ModoSeparacion Modo { get; set; } = ModoSeparacion.Ia;
    public int? CadaN { get; set; }
    public bool QuitarEnBlanco { get; set; } = true;
    public EstadoCaptura Estado { get; set; } = EstadoCaptura.Recibida;
    public int Paginas { get; set; }
    public int PaginasEnBlanco { get; set; }
    public int Documentos { get; set; }
    public bool UsoIa { get; set; }
    public bool Ocr { get; set; }
    public string? Dispositivo { get; set; }
    public string? Detalle { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? TerminadaEn { get; set; }
}

/// <summary>Autorización de un solo uso para que el agente del equipo envíe páginas escaneadas a un lote.</summary>
public sealed class SesionEscaneo : Entidad, IConCreacion
{
    public required string HuellaToken { get; set; }
    public required string Codigo { get; set; }
    public Guid LoteId { get; set; }
    public Guid UsuarioId { get; set; }
    public DateTimeOffset VenceEn { get; set; }
    public DateTimeOffset? UsadaEn { get; set; }
    public Guid? CapturaId { get; set; }
    public int PaginasRecibidas { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
