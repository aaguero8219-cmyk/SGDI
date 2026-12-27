using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Seguridad;

public sealed class Usuario : Entidad, IAuditable, IConFechas
{
    public required string NombreUsuario { get; set; }
    public required string NombreCompleto { get; set; }
    public required string Correo { get; set; }
    public string? Cargo { get; set; }
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }

    [Sensible] public string? HashContrasena { get; set; }
    public DateTimeOffset? ContrasenaCambiadaEn { get; set; }
    /// <summary>Obliga a cambiar la contraseña en el próximo ingreso (alta o restablecimiento).</summary>
    public bool DebeCambiarContrasena { get; set; } = true;

    [Sensible] public string? SecretoMfaCifrado { get; set; }
    public bool MfaActivo { get; set; }

    public bool Activo { get; set; } = true;
    /// <summary>Preferencia personal: recibir los avisos también por correo.</summary>
    public bool NotificarPorCorreo { get; set; } = true;
    /// <summary>Categorías de avisos (CatalogoAvisos) que la persona no quiere recibir por correo; siguen llegando a la campana.</summary>
    public List<string> CorreoCategoriasDesactivadas { get; set; } = [];
    /// <summary>Identificación normalizada (cédula, DIMEX…). La usa el ingreso con firma digital y la firma certificada.</summary>
    public string? Identificacion { get; set; }
    public int IntentosFallidos { get; set; }
    public DateTimeOffset? BloqueadoHasta { get; set; }
    public DateTimeOffset? UltimoIngreso { get; set; }
    /// <summary>Se incrementa al cambiar permisos, roles o credenciales: invalida cachés y sesiones.</summary>
    public int SelloSeguridad { get; set; } = 1;

    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }

    public List<UsuarioRol> Roles { get; set; } = [];
    /// <summary>Otras unidades a las que pertenece la persona, además de <see cref="UnidadId"/>. Cuentan igual que la principal.</summary>
    public List<UsuarioUnidad> UnidadesAdicionales { get; set; } = [];

    public bool EstaBloqueado(DateTimeOffset ahora) => BloqueadoHasta is { } b && b > ahora;
}

/// <summary>Unidad adicional de una persona: ve y atiende lo de esa unidad según su rol, igual que en la principal.</summary>
public sealed class UsuarioUnidad
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public Guid UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
}

public sealed class Unidad : Entidad, IAuditable, IConFechas
{
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public Guid? UnidadPadreId { get; set; }
    /// <summary>Días de atraso tras los que lo vencido se escala a la jefatura (y al doble, a la superior). Nulo: el general; 0: no se escala.</summary>
    public int? DiasEscalamiento { get; set; }
    public bool Activa { get; set; } = true;
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

/// <summary>
/// Llave de acceso (passkey / WebAuthn) de una persona: huella, rostro, Windows Hello o una llave física.
/// SGDI guarda solo la clave pública; la privada nunca sale del dispositivo.
/// </summary>
public sealed class LlaveAcceso : Comun.Entidad
{
    public Guid UsuarioId { get; set; }
    public Usuario? Usuario { get; set; }
    public required byte[] CredencialId { get; set; }
    public required byte[] ClavePublica { get; set; }
    public long Contador { get; set; }
    public required string Nombre { get; set; }
    public Guid Aaguid { get; set; }
    public string? Transportes { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset? UltimoUso { get; set; }
}
