using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Seguridad;

/// <summary>
/// Suplencia temporal: durante el periodo, el suplente atiende la bandeja personal del titular (distribuciones y asignaciones) y,
/// si incluye la jefatura, la correspondencia de la unidad del titular. Todo lo que hace queda a su nombre, «en suplencia de» el
/// titular. Si incluye la firma, el suplente aprueba, firma o devuelve lo que espera la firma del titular, con su propia firma y
/// «en suplencia de» él (la firma digital sigue siendo personal). No encadena: el suplente no puede tener a su vez una suplencia vigente.
/// </summary>
public sealed class Delegacion : Entidad
{
    public Guid TitularId { get; set; }
    public Usuario? Titular { get; set; }
    public Guid SuplenteId { get; set; }
    public Usuario? Suplente { get; set; }
    /// <summary>Primer y último día de la suplencia (inclusive).</summary>
    public DateOnly Desde { get; set; }
    public DateOnly Hasta { get; set; }
    /// <summary>Incluye las funciones de jefatura sobre la unidad del titular (acuse y asignación de lo que llega a ella).</summary>
    public bool Jefatura { get; set; }
    /// <summary>Incluye la firma de los documentos que esperan la firma del titular (con la firma del suplente, en suplencia).</summary>
    public bool Firma { get; set; }
    public required string Motivo { get; set; }
    public Guid CreadaPor { get; set; }
    public DateTimeOffset CreadaEn { get; set; }
    public DateTimeOffset? RevocadaEn { get; set; }
    public Guid? RevocadaPor { get; set; }

    public bool VigenteEn(DateOnly dia) => RevocadaEn is null && Desde <= dia && dia <= Hasta;
}
