using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Integraciones;

/// <summary>Cómo agrupa en expedientes lo que llega de un sistema.</summary>
public enum ModoExpediente
{
    /// <summary>Documentos sueltos (con su serie).</summary>
    Ninguno,
    /// <summary>Todo va a un mismo expediente abierto.</summary>
    Fijo,
    /// <summary>Un expediente por trámite: el sistema envía la clave del trámite y SGDI lo busca o lo abre.</summary>
    PorClave,
}

public enum TipoMetadato { Texto, Numero, Fecha, Lista }

/// <summary>Metadato propio de un sistema (número de trámite, identificación del cliente…), con sus reglas.</summary>
public sealed record CampoMetadato(string Clave, string Nombre, TipoMetadato Tipo, bool Obligatorio, string? Opciones = null, string? Patron = null, string? Ayuda = null);

/// <summary>
/// Perfil de archivado automático de un sistema conectado: los valores que se usan cuando el sistema no los envía, los que
/// puede enviar, los que están fijos y los metadatos que exige. Con él, lo que llega por la API se archiva sin intervención.
/// </summary>
public sealed class PerfilArchivado : Entidad, IConFechas
{
    public Guid ClienteApiId { get; set; }
    public ClienteApi? Cliente { get; set; }
    public bool Activo { get; set; } = true;
    public string? TipoDocumental { get; set; }
    /// <summary>Códigos permitidos separados por coma; vacío = cualquiera del catálogo.</summary>
    public string? TiposPermitidos { get; set; }
    public string NivelAcceso { get; set; } = "INT";
    /// <summary>El sistema no puede elegir el nivel de acceso: siempre el del perfil.</summary>
    public bool NivelFijo { get; set; }
    public string? Serie { get; set; }
    public string? SeriesPermitidas { get; set; }
    public Guid? AreaProductoraId { get; set; }
    public Guid? ProcesoProductorId { get; set; }
    public Guid? UnidadId { get; set; }
    /// <summary>El área y el proceso del perfil no se pueden cambiar desde la solicitud.</summary>
    public bool ProductorFijo { get; set; } = true;
    public ModoExpediente ModoExpediente { get; set; } = ModoExpediente.Ninguno;
    public Guid? ExpedienteFijoId { get; set; }
    /// <summary>Serie y nivel de los expedientes que se abren solos (modo por clave).</summary>
    public string? SerieExpediente { get; set; }
    /// <summary>El sistema puede pedir que se cierre el expediente del trámite (se genera el índice sellado).</summary>
    public bool PermitirCierre { get; set; } = true;
    /// <summary>Si llega otro archivo con la misma referencia, se guarda como versión nueva (si no, se rechaza).</summary>
    public bool PermitirVersiones { get; set; } = true;
    /// <summary>Metadatos propios del sistema, en JSON (lista de CampoMetadato).</summary>
    public string? Metadatos { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum EstadoRecepcion { Archivado, NuevaVersion, Duplicado, Rechazado }

/// <summary>Registro de cada envío de un sistema (aceptado o rechazado): para monitorear la integración.</summary>
public sealed class RecepcionAutomatica : Entidad
{
    public Guid ClienteApiId { get; set; }
    public required string Referencia { get; set; }
    public EstadoRecepcion Estado { get; set; }
    public Guid? DocumentoId { get; set; }
    public string? CodigoDocumento { get; set; }
    public string? CodigoExpediente { get; set; }
    public string? NombreArchivo { get; set; }
    public long Tamano { get; set; }
    public string? HuellaSha256 { get; set; }
    public string? Errores { get; set; }
    public string? Ip { get; set; }
    public int Milisegundos { get; set; }
    public DateTimeOffset RecibidoEn { get; set; }
}
