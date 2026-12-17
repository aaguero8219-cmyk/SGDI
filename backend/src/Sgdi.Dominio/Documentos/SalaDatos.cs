using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

/// <summary>
/// Sala de datos: acceso de solo lectura a un expediente o documento para una persona externa (abogado, auditor, perito),
/// por un enlace que vence. Entra con un código que llega a su correo; cada copia lleva una marca de agua con su nombre y
/// cada consulta queda registrada.
/// </summary>
public sealed class SalaDatos : Entidad, IConCreacion
{
    /// <summary>"Expediente" o "Documento".</summary>
    public required string EntidadTipo { get; set; }
    public Guid EntidadId { get; set; }
    public required string Nombre { get; set; }
    public required string Correo { get; set; }
    public string? Organizacion { get; set; }
    public string? Motivo { get; set; }
    public required string TokenHuella { get; set; }
    public DateTimeOffset VenceEn { get; set; }
    public bool Activa { get; set; } = true;
    public string? CodigoHuella { get; set; }
    public DateTimeOffset? CodigoVenceEn { get; set; }
    public int CodigosEnviados { get; set; }
    public int Intentos { get; set; }
    /// <summary>Huella de la sesión abierta con el código (vale unas horas).</summary>
    public string? SesionHuella { get; set; }
    public DateTimeOffset? SesionVenceEn { get; set; }
    public Guid CreadoPorId { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? RevocadaEn { get; set; }
    public Guid? RevocadaPorId { get; set; }
}

/// <summary>Cada consulta en una sala de datos (entrada, lista o descarga de un documento).</summary>
public sealed class AccesoSalaDatos
{
    public long Id { get; set; }
    public Guid SalaId { get; set; }
    public required string Accion { get; set; }
    public Guid? DocumentoId { get; set; }
    public string? Ip { get; set; }
    public string? Agente { get; set; }
    public DateTimeOffset En { get; set; }
}
