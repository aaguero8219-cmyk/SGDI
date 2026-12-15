namespace Sgdi.Dominio.Notificaciones;

/// <summary>
/// Plantilla personalizada de un tipo de aviso (título y mensaje con variables). Sin registro, rige la predeterminada del
/// catálogo del sistema.
/// </summary>
public sealed class PlantillaNotificacion
{
    public required string Tipo { get; set; }
    public required string Titulo { get; set; }
    public string? Mensaje { get; set; }
    public Guid? ModificadoPor { get; set; }
    public DateTimeOffset ModificadoEn { get; set; }
}
