using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Archivo;

public enum EstadoCita { Reservada, Atendida, Cancelada, NoAsistio }

/// <summary>
/// Cita para la ventanilla: la persona reserva un espacio desde el portal (sin cuenta) y recibe un recordatorio el día antes.
/// Con el número y la clave puede cancelarla. Recepción la ve en la agenda del día y la marca como atendida o ausente.
/// </summary>
public sealed class CitaVentanilla : Entidad, IConFechas
{
    public required string Codigo { get; set; }
    public DateOnly Fecha { get; set; }
    public TimeOnly Hora { get; set; }
    public required string Motivo { get; set; }
    public string? Detalle { get; set; }
    public required string Nombre { get; set; }
    public required string Correo { get; set; }
    public string? Telefono { get; set; }
    public string? CanalAvisoMovil { get; set; }
    public EstadoCita Estado { get; set; } = EstadoCita.Reservada;
    public required string ClaveHuella { get; set; }
    public DateTimeOffset? RecordatorioEnviadoEn { get; set; }
    public Guid? AtendidaPorId { get; set; }
    public DateTimeOffset? CambioEstadoEn { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
