using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Integraciones;

public enum TipoClienteApi { Api, Scim }
public enum EstadoEntrega { Pendiente, Entregada, Fallida, Descartada }

/// <summary>
/// Sistema conectado. Actúa con una cuenta de servicio propia (sus roles y los accesos por documento aplican igual que a
/// una persona). La clave se muestra una sola vez: se guarda solo su huella. Formato: sgdi_{prefijo}_{secreto}.
/// </summary>
public sealed class ClienteApi : Entidad, IAuditable, IConCreacion
{
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public TipoClienteApi Tipo { get; set; } = TipoClienteApi.Api;
    public Guid UsuarioServicioId { get; set; }
    /// <summary>Parte pública de la clave (identifica al cliente sin revelar el secreto).</summary>
    public required string Prefijo { get; set; }
    /// <summary>SHA-256 de la clave completa.</summary>
    public required string HuellaClave { get; set; }
    public bool Activo { get; set; } = true;
    public DateTimeOffset? VenceEn { get; set; }
    /// <summary>Direcciones o redes permitidas (CIDR) separadas por coma; vacío = cualquiera.</summary>
    public string? IpsPermitidas { get; set; }
    public DateTimeOffset? UltimoUso { get; set; }
    public string? UltimaIp { get; set; }
    public Guid CreadoPor { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Suscripción a eventos: se envía un POST firmado (HMAC-SHA256) con solo identificadores; el receptor consulta la API con su clave.</summary>
public sealed class SuscripcionWebhook : Entidad, IAuditable, IConCreacion
{
    public Guid ClienteApiId { get; set; }
    public ClienteApi? Cliente { get; set; }
    public required string Url { get; set; }
    /// <summary>Acciones suscritas separadas por coma (por ejemplo documento.registro,expediente.cierre).</summary>
    public required string Eventos { get; set; }
    /// <summary>Secreto de firma, cifrado con Data Protection.</summary>
    public required string SecretoCifrado { get; set; }
    public bool Activa { get; set; } = true;
    public int FallosSeguidos { get; set; }
    public DateTimeOffset? UltimaEntrega { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

public sealed class EntregaWebhook : Entidad, IConCreacion
{
    public Guid SuscripcionId { get; set; }
    public required string Evento { get; set; }
    public required string Cuerpo { get; set; }
    public EstadoEntrega Estado { get; set; } = EstadoEntrega.Pendiente;
    public int Intentos { get; set; }
    public DateTimeOffset ProximoIntento { get; set; }
    public int? CodigoRespuesta { get; set; }
    public string? UltimoError { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
}

/// <summary>Eventos que se pueden publicar a otros sistemas (subconjunto de acciones de la bitácora, solo con resultado exitoso).</summary>
public static class EventosPublicables
{
    public static readonly IReadOnlyDictionary<string, string> Catalogo = new Dictionary<string, string>
    {
        ["documento.registro"] = "Documento registrado",
        ["documento.nueva_version"] = "Nueva versión de un documento",
        ["documento.emision"] = "Documento emitido desde una plantilla",
        ["documento.firma"] = "Firma electrónica simple",
        ["documento.firma_certificada"] = "Firma digital certificada",
        ["documento.anulacion"] = "Documento anulado",
        ["documento.reclasificacion"] = "Documento reclasificado",
        ["documento.traslado"] = "Documento movido de expediente",
        ["documento.distribucion"] = "Documento distribuido",
        ["distribucion.atencion"] = "Distribución atendida",
        ["expediente.apertura"] = "Expediente abierto",
        ["expediente.cierre"] = "Expediente cerrado",
        ["expediente.reapertura"] = "Expediente reabierto",
        ["disposicion.ejecucion"] = "Acta de disposición ejecutada",
        ["prestamo.solicitud"] = "Préstamo solicitado",
        ["prestamo.devolucion"] = "Préstamo devuelto",
        ["lote.cierre"] = "Lote de digitalización cerrado",
        ["acuerdo.registro"] = "Acuerdo registrado",
        ["acuerdo.comunicado"] = "Acuerdo comunicado a sus responsables",
        ["acuerdo.recurso"] = "Recurso o veto registrado contra un acuerdo",
        ["acuerdo.informe_presentado"] = "Informe periódico de un acuerdo presentado",
        ["acuerdo.cumplido"] = "Acuerdo cumplido",
        ["acuerdo.suspendido"] = "Acuerdo suspendido",
        ["acuerdo.reactivado"] = "Acuerdo reactivado",
        ["acuerdo.corregido"] = "Error material corregido en un acuerdo",
        ["acuerdo.sin_efecto"] = "Acuerdo dejado sin efecto",
    };
}
