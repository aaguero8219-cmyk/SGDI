using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;

namespace Sgdi.Dominio.Archivo;

/// <summary>Las dos formas de organizar el archivo: por la estructura orgánica (áreas) o por procesos.</summary>
public enum DimensionProductor { Organica, Procesos }

/// <summary>
/// Cómo trabaja la organización (lo decide en Parametrización): qué productor se exige a cada documento y expediente.
/// </summary>
public static class ModelosProductor
{
    /// <summary>Área productora obligatoria (estructura orgánica).</summary>
    public const string Organico = "Organico";
    /// <summary>Proceso productor obligatorio.</summary>
    public const string Procesos = "Procesos";
    /// <summary>Área y proceso obligatorios.</summary>
    public const string Ambos = "Ambos";
    /// <summary>Al menos uno de los dos.</summary>
    public const string Cualquiera = "Cualquiera";

    public static readonly string[] Todos = [Organico, Procesos, Ambos, Cualquiera];

    public static bool ExigeArea(string modelo) => modelo is Organico or Ambos;
    public static bool ExigeProceso(string modelo) => modelo is Procesos or Ambos;
}

/// <summary>
/// Nivel de una estructura (Fondo › Subfondo › Sección › Subsección, o Macroproceso › Proceso › Subproceso › Procedimiento).
/// Los niveles los define la organización: nombre, orden y si en ese nivel se pueden asociar documentos y expedientes.
/// </summary>
public sealed class NivelEstructura : Entidad, IAuditable
{
    public DimensionProductor Dimension { get; set; }
    public int Orden { get; set; }
    public required string Nombre { get; set; }
    /// <summary>Si los documentos y expedientes pueden asociarse a nodos de este nivel.</summary>
    public bool AdmiteDocumentos { get; set; }
}

/// <summary>
/// Nodo productor: un área de la estructura orgánica o un proceso. Tiene vigencia: si la organización cambia, el nodo se
/// cierra y se crea otro, y los documentos conservan el productor que tenían cuando se produjeron.
/// </summary>
public sealed class NodoProductor : Entidad, IAuditable, IConFechas
{
    public DimensionProductor Dimension { get; set; }
    public Guid NivelId { get; set; }
    public NivelEstructura? Nivel { get; set; }
    public required string Codigo { get; set; }
    public required string Nombre { get; set; }
    public string? Descripcion { get; set; }
    public Guid? PadreId { get; set; }
    public NodoProductor? Padre { get; set; }
    /// <summary>Unidad administrativa a la que corresponde (solo estructura orgánica): sirve para sugerir el área a cada persona.</summary>
    public Guid? UnidadId { get; set; }
    public Unidad? Unidad { get; set; }
    public Guid? ResponsableId { get; set; }
    public DateOnly? VigenteDesde { get; set; }
    public DateOnly? VigenteHasta { get; set; }
    public bool Activo { get; set; } = true;
    public int Orden { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
    /// <summary>Series del cuadro de clasificación que produce este nodo.</summary>
    public List<SerieProductor> Series { get; set; } = [];
}

/// <summary>Relación entre un nodo productor y una serie o subserie del cuadro de clasificación.</summary>
public sealed class SerieProductor
{
    public Guid NodoId { get; set; }
    public NodoProductor? Nodo { get; set; }
    public Guid SerieId { get; set; }
    public NodoClasificacion? Serie { get; set; }
}
