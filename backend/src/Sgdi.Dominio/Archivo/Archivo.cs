using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

public enum TipoNodoClasificacion { Seccion, Serie, Subserie }

/// <summary>Disposición final al vencer los plazos de la tabla de retención.</summary>
public enum DisposicionFinal { Conservacion, Eliminacion, Seleccion }

/// <summary>Fase del ciclo de vida de un expediente (archivo de gestión → central → histórico, o eliminado).</summary>
public enum FaseArchivo { Gestion, Central, Historico, Eliminado }

/// <summary>
/// Nodo del cuadro de clasificación: sección (unidad productora o función), serie o subserie documental.
/// Las series y subseries llevan la tabla de retención (plazos y disposición final).
/// </summary>
public sealed class NodoClasificacion : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public TipoNodoClasificacion Tipo { get; set; }
    public Guid? PadreId { get; set; }
    public NodoClasificacion? Padre { get; set; }
    public List<NodoClasificacion> Hijos { get; set; } = [];
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    /// <summary>Años en el archivo de gestión, contados desde el cierre del expediente.</summary>
    public int PlazoGestionAnios { get; set; }
    /// <summary>Años en el archivo central, contados desde la transferencia.</summary>
    public int PlazoCentralAnios { get; set; }
    public DisposicionFinal Disposicion { get; set; } = DisposicionFinal.Conservacion;
    public string NivelAccesoSugerido { get; set; } = NivelesAcceso.Interno;
    /// <summary>Normativa o criterio que justifica los plazos (valor administrativo, legal, fiscal, histórico).</summary>
    public string? Justificacion { get; set; }
    /// <summary>Datos personales que contienen los documentos de la serie (inventario de datos personales).</summary>
    public DatosPersonales DatosPersonales { get; set; }
    /// <summary>Declaratoria de valor científico-cultural: se conserva siempre y no se puede eliminar.</summary>
    public bool DeclaratoriaValor { get; set; }
    public string? DeclaratoriaNumero { get; set; }
    public DateOnly? DeclaratoriaFecha { get; set; }
    public string? DeclaratoriaObservacion { get; set; }
    public int Orden { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }

    public bool LlevaRetencion => Tipo != TipoNodoClasificacion.Seccion;
    /// <summary>
    /// Evento que inicia el plazo de gestión (por ejemplo, «Fin de la relación laboral» o «Vencimiento del contrato»).
    /// Vacío: el plazo corre desde el cierre del expediente. Con evento, corre desde la fecha del evento registrada en el
    /// expediente; mientras no se registre, el expediente no vence.
    /// </summary>
    public string? EventoRetencion { get; set; }
}

public enum TipoActa { Transferencia, Conservacion, Eliminacion }

public enum EstadoActa { PorAprobar, Aprobada, Rechazada, Ejecutada }

/// <summary>
/// Acta de disposición documental: transferencia al archivo central, paso al histórico o eliminación.
/// La propone quien gestiona el archivo y la aprueba otra persona (segregación de funciones).
/// </summary>
public sealed class ActaDisposicion : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public TipoActa Tipo { get; set; }
    public EstadoActa Estado { get; set; } = EstadoActa.PorAprobar;
    public required string Justificacion { get; set; }
    public Guid CreadoPor { get; set; }
    public Usuario? Creador { get; set; }
    public Guid? AprobadoPor { get; set; }
    public Usuario? Aprobador { get; set; }
    public DateTimeOffset? AprobadoEn { get; set; }
    public string? MotivoRechazo { get; set; }
    public Guid? EjecutadoPor { get; set; }
    public DateTimeOffset? EjecutadoEn { get; set; }
    /// <summary>Acuerdo del comité que la aprobó o rechazó (si se aprueba en sesión).</summary>
    public string? Acuerdo { get; set; }
    /// <summary>Recepción en el archivo central (transferencias): quién cotejó la lista de remisión y cuándo.</summary>
    public Guid? RecibidoPor { get; set; }
    public DateTimeOffset? RecibidoEn { get; set; }
    public string? ObservacionesRecepcion { get; set; }
    /// <summary>
    /// Aval externo de una eliminación (resolución o acuerdo del ente rector), cuando la organización lo exige antes de
    /// destruir: entidad, número, fecha y, si se registró en SGDI, el documento de la resolución.
    /// </summary>
    public string? AvalEntidad { get; set; }
    public string? AvalNumero { get; set; }
    public DateOnly? AvalFecha { get; set; }
    public Guid? AvalDocumentoId { get; set; }
    public Guid? AvalRegistradoPor { get; set; }
    public DateTimeOffset? AvalRegistradoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<ActaExpediente> Expedientes { get; set; } = [];
    public List<ActaDocumento> Documentos { get; set; } = [];
}

public sealed class ActaExpediente
{
    public Guid ActaId { get; set; }
    public ActaDisposicion? Acta { get; set; }
    public Guid ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    /// <summary>Resumen al momento de la propuesta: el acta sigue siendo evidencia aunque el expediente se elimine.</summary>
    public required string Codigo { get; set; }
    public required string Titulo { get; set; }
    public int Documentos { get; set; }
    public int Versiones { get; set; }
    public long Bytes { get; set; }
    /// <summary>Área y proceso productor al proponer el acta (texto: se conserva aunque la estructura cambie).</summary>
    public string? Productor { get; set; }
    // Lista de remisión: datos del inventario al proponer el acta.
    public DateOnly? FechaInicial { get; set; }
    public DateOnly? FechaFinal { get; set; }
    public int? Folios { get; set; }
    public string? Soporte { get; set; }
    public string? Ubicacion { get; set; }
    public string? Serie { get; set; }
    /// <summary>Cotejo en la recepción: true recibido conforme, false faltante o con diferencias.</summary>
    public bool? Recibido { get; set; }
    public string? ObservacionRecepcion { get; set; }
}

public enum TipoPrestamo { Digital, Fisico }

public enum EstadoPrestamo { Solicitado, Aprobado, Rechazado, Entregado, Devuelto, Cancelado }

/// <summary>
/// Préstamo de un expediente. El digital aprobado concede, mientras esté vigente, acceso de lectura al expediente y sus
/// documentos aunque su nivel no lo permita; el físico controla la salida y devolución de la carpeta.
/// </summary>
public sealed class Prestamo : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public Guid ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public Guid SolicitanteId { get; set; }
    public Usuario? Solicitante { get; set; }
    public TipoPrestamo Tipo { get; set; }
    public required string Motivo { get; set; }
    public int Dias { get; set; }
    public EstadoPrestamo Estado { get; set; } = EstadoPrestamo.Solicitado;
    public Guid? GestionadoPor { get; set; }
    public Usuario? Gestor { get; set; }
    public DateTimeOffset? AprobadoEn { get; set; }
    public DateTimeOffset? VenceEn { get; set; }
    public DateTimeOffset? EntregadoEn { get; set; }
    public DateTimeOffset? DevueltoEn { get; set; }
    public string? Observaciones { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum TipoDistribucion { Tramite, Copia }

public enum EstadoDistribucion { Pendiente, Recibida, Atendida, Devuelta }

/// <summary>
/// Envío de un documento a una unidad o persona, para trámite o como copia informativa. Concede a quien lo recibe
/// acceso de lectura al documento (los restringidos siguen exigiendo su permiso).
/// </summary>
public sealed class Distribucion : Entidad, IAuditable, IConFechas
{
    public Guid DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public Guid UnidadDestinoId { get; set; }
    public Unidad? UnidadDestino { get; set; }
    /// <summary>Vacío = a toda la unidad (lo atiende cualquiera de sus integrantes).</summary>
    public Guid? UsuarioDestinoId { get; set; }
    public Usuario? UsuarioDestino { get; set; }
    public TipoDistribucion Tipo { get; set; }
    public string? Instruccion { get; set; }
    public DateOnly? FechaLimite { get; set; }
    public EstadoDistribucion Estado { get; set; } = EstadoDistribucion.Pendiente;
    public Guid EnviadoPor { get; set; }
    public Usuario? Remitente { get; set; }
    public Guid? AtendidoPor { get; set; }
    public DateTimeOffset? RecibidoEn { get; set; }
    public DateTimeOffset? AtendidoEn { get; set; }
    public string? Respuesta { get; set; }
    /// <summary>Asignación interna: la jefatura o la persona administrativa la dirige a un funcionario de su unidad, con plazo.</summary>
    public bool Asignacion { get; set; }
    /// <summary>Distribución a la unidad de la que salió la asignación: se cierra cuando el funcionario la atiende.</summary>
    public Guid? OrigenId { get; set; }
    public Guid? RecibidoPor { get; set; }
    /// <summary>Último día en que se envió un recordatorio de esta asignación.</summary>
    public DateOnly? UltimoRecordatorio { get; set; }
    /// <summary>Escalamiento por atraso ya avisado: 0 ninguno, 1 a la jefatura de la unidad, 2 a la jefatura superior.</summary>
    public int Escalamiento { get; set; }
    /// <summary>Suplencia por la que se reasignó al suplente: al terminar, si sigue abierta, vuelve a la persona titular.</summary>
    public Guid? SuplenciaId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>Acuse de recibo de un documento que llegó a una unidad, dado por su jefatura o su personal administrativo.</summary>
public sealed class AcuseUnidad : Entidad
{
    public Guid DocumentoId { get; set; }
    public Guid UnidadId { get; set; }
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public DateTimeOffset Fecha { get; set; }
}
