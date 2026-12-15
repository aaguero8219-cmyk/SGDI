using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Documentos;

/// <summary>
/// Vista guardada del explorador de la unidad: una carpeta y un conjunto de condiciones que la persona armó (a mano o con
/// ayuda de la IA) para volver a consultar con un clic. Puede compartirla con su unidad.
/// </summary>
public sealed class VistaGuardada : Entidad, IConFechas
{
    public Guid UsuarioId { get; set; }
    /// <summary>Unidad de quien la creó: las compartidas las ve esa unidad.</summary>
    public Guid? UnidadId { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    /// <summary>Definición en JSON: ámbito, vista del árbol, carpeta, combinación, condiciones, texto y orden.</summary>
    public required string Definicion { get; set; }
    public bool Compartida { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
