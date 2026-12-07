using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Seguridad;

public sealed class Rol : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>Roles base del sistema: no se pueden borrar ni renombrar su código.</summary>
    public bool DelSistema { get; set; }
    /// <summary>Agrupa el rol en el catálogo (gobierno, técnica, archivo, operación, control).</summary>
    public string? Categoria { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    public List<RolPermiso> Permisos { get; set; } = [];
}

/// <summary>Permiso atómico del catálogo (p. ej. <c>usuarios.gestionar</c>). Lo define el código, no el usuario.</summary>
public sealed class Permiso
{
    public required string Codigo { get; set; }
    public required string Modulo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>Permisos que exigen justificación o doble control en futuras fases.</summary>
    public bool Critico { get; set; }
}

public sealed class RolPermiso : IAuditable
{
    public Guid RolId { get; set; }
    public Rol? Rol { get; set; }
    public required string PermisoCodigo { get; set; }
    public Permiso? Permiso { get; set; }
}

/// <summary>Asignación de un rol a un usuario, opcionalmente con vigencia (elevación temporal).</summary>
public sealed class UsuarioRol : IAuditable
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public Guid RolId { get; set; }
    public Rol? Rol { get; set; }
    public DateTimeOffset AsignadoEn { get; set; }
    public Guid? AsignadoPor { get; set; }
    public DateTimeOffset? VigenteHasta { get; set; }
    /// <summary>Por qué se aceptó una combinación de funciones incompatibles o un acceso de emergencia.</summary>
    public string? Justificacion { get; set; }

    public bool Vigente(DateTimeOffset ahora) => VigenteHasta is null || VigenteHasta > ahora;
}

/// <summary>Sesión de ingreso con token de renovación rotativo (solo se guarda su huella SHA-256).</summary>
public sealed class Sesion : Entidad
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public required string HuellaRenovacion { get; set; }
    /// <summary>Huella del token anterior a la última rotación: si se reutiliza fuera de la gracia, se revoca la sesión.</summary>
    public string? HuellaAnterior { get; set; }
    public DateTimeOffset? RotadaEn { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset UltimoUso { get; set; }
    public DateTimeOffset ExpiraEn { get; set; }
    public DateTimeOffset? RevocadaEn { get; set; }
    public string? MotivoRevocacion { get; set; }
    public string? Ip { get; set; }
    public string? Agente { get; set; }

    public bool Activa(DateTimeOffset ahora) => RevocadaEn is null && ExpiraEn > ahora;
}
