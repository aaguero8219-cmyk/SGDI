using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Documentos;

/// <summary>Nivel de acceso efectivo de una persona sobre un documento o expediente (cada nivel incluye a los anteriores).</summary>
public enum NivelPermiso
{
    Ninguno = 0,
    /// <summary>Consultar la ficha y el historial.</summary>
    Ver = 1,
    /// <summary>Además, descargar o visualizar el archivo.</summary>
    Descargar = 2,
    /// <summary>Además, subir versiones, modificar datos, distribuir y agregar documentos (expedientes).</summary>
    Editar = 3,
    /// <summary>Además, anular, cerrar o reabrir y gestionar quién tiene acceso.</summary>
    Administrar = 4,
}

/// <summary>
/// Permiso explícito sobre un documento o un expediente para una persona, una unidad o un rol, con vencimiento opcional.
/// Una entrada <see cref="Negado"/> quita todo acceso a ese sujeto aunque su rol o su unidad se lo dieran (la negación gana).
/// Exactamente uno de DocumentoId/ExpedienteId y uno de UsuarioId/UnidadId/RolId tienen valor.
/// </summary>
public sealed class PermisoRecurso : Entidad, IAuditable, IConCreacion
{
    public Guid? DocumentoId { get; set; }
    public Documento? Documento { get; set; }
    public Guid? ExpedienteId { get; set; }
    public Expediente? Expediente { get; set; }
    public Guid? UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public Guid? RolId { get; set; }
    public Rol? Rol { get; set; }
    public NivelPermiso Nivel { get; set; } = NivelPermiso.Ver;
    public bool Negado { get; set; }
    public DateTimeOffset? VenceEn { get; set; }
    public string? Motivo { get; set; }
    public Guid OtorgadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}
