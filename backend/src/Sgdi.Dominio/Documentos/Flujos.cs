using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

public enum TipoPaso { Revisar, Aprobar, VistoBueno }

/// <summary>A quién le toca un paso: una persona, cualquiera con un rol, cualquiera de una unidad, el responsable del expediente o quien inició el flujo.</summary>
public enum AsignacionPaso { Usuario, Rol, Unidad, ResponsableExpediente, Iniciador }

/// <summary>Paso de un flujo. <see cref="AlRechazar"/>: «fin» (el flujo termina rechazado) o el id del paso al que vuelve.</summary>
public sealed record PasoFlujo(string Id, string Nombre, TipoPaso Tipo, AsignacionPaso Asignacion, string? Valor, int PlazoDias, string AlRechazar);

/// <summary>Definición de un flujo de trabajo (diseñada en la pantalla visual). Cada cambio crea una versión nueva.</summary>
public sealed class FlujoDefinicion : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public bool Activo { get; set; } = true;
    /// <summary>Se ofrece solo para este tipo documental o esta serie (vacío = para todos).</summary>
    public string? TipoDocumental { get; set; }
    public string? Serie { get; set; }
    /// <summary>Pasos en orden, en JSON (lista de <see cref="PasoFlujo"/>).</summary>
    public required string Pasos { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum EstadoInstancia { EnCurso, Aprobado, Rechazado, Cancelado }

/// <summary>Un flujo en marcha sobre un documento; guarda una copia de los pasos con los que se inició.</summary>
public sealed class FlujoInstancia : Entidad
{
    public Guid DefinicionId { get; set; }
    public int DefinicionVersion { get; set; }
    public required string Nombre { get; set; }
    public required string Pasos { get; set; }
    public Guid DocumentoId { get; set; }
    public EstadoInstancia Estado { get; set; } = EstadoInstancia.EnCurso;
    public string? PasoActual { get; set; }
    public Guid IniciadoPor { get; set; }
    public DateTimeOffset IniciadoEn { get; set; }
    public DateTimeOffset? TerminadoEn { get; set; }
    public List<FlujoTarea> Tareas { get; set; } = [];
}

public enum EstadoTarea { Pendiente, Aprobada, Rechazada, Cancelada }

/// <summary>Tarea de un paso: asignada a una persona, a un rol o a una unidad (la atiende cualquiera de ellos).</summary>
public sealed class FlujoTarea : Entidad
{
    public Guid InstanciaId { get; set; }
    public FlujoInstancia? Instancia { get; set; }
    public required string PasoId { get; set; }
    public required string PasoNombre { get; set; }
    public TipoPaso Tipo { get; set; }
    public Guid? UsuarioId { get; set; }
    public Guid? RolId { get; set; }
    public Guid? UnidadId { get; set; }
    public EstadoTarea Estado { get; set; } = EstadoTarea.Pendiente;
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset? Vence { get; set; }
    public Guid? AtendidaPor { get; set; }
    public DateTimeOffset? AtendidaEn { get; set; }
    public string? Comentario { get; set; }
}
