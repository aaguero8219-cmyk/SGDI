namespace Sgdi.Dominio.Bitacora;

public enum ResultadoEvento { Exito, Fallo, Denegado }

public enum SeveridadEvento { Info, Media, Alta, Critica }

/// <summary>Categorías de la bitácora (filtrables y parametrizables en alertas).</summary>
public static class CategoriasBitacora
{
    public const string Autenticacion = "autenticacion";
    public const string Acceso = "acceso";
    public const string Datos = "datos";
    public const string Seguridad = "seguridad";
    public const string Configuracion = "configuracion";
    public const string Auditoria = "auditoria";
    public const string Sistema = "sistema";
}

/// <summary>
/// Evento inmutable de auditoría. Al sellarse recibe una secuencia y una huella SHA-256 encadenada
/// con la del evento anterior: alterar o borrar cualquier evento rompe la cadena y se detecta.
/// En la base, un disparador impide UPDATE (salvo el sellado) y DELETE.
/// </summary>
public sealed class EventoBitacora
{
    public long Id { get; set; }
    public DateTimeOffset Fecha { get; set; }
    public required string Categoria { get; set; }
    public required string Accion { get; set; }
    public ResultadoEvento Resultado { get; set; }
    public SeveridadEvento Severidad { get; set; }

    public Guid? UsuarioId { get; set; }
    public string? Usuario { get; set; }
    public string? Ip { get; set; }
    public string? Agente { get; set; }
    public string? Correlacion { get; set; }
    public Guid? SesionId { get; set; }

    public string? EntidadTipo { get; set; }
    public string? EntidadId { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>JSON con los valores anteriores (solo campos modificados).</summary>
    public string? Antes { get; set; }
    /// <summary>JSON con los valores nuevos.</summary>
    public string? Despues { get; set; }
    /// <summary>JSON con datos adicionales (ruta, permiso exigido, motivo…).</summary>
    public string? Detalle { get; set; }

    public long? Secuencia { get; set; }
    public string? HuellaPrevia { get; set; }
    public string? Huella { get; set; }
    public DateTimeOffset? SelladoEn { get; set; }
}
