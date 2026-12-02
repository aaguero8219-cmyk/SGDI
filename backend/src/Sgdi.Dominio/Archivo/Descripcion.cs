using Sgdi.Dominio.Comun;

namespace Sgdi.Dominio.Archivo;

/// <summary>Nivel de descripción (ISAD(G) 3.1.4): el fondo, una sección, serie o subserie del cuadro, o un expediente.</summary>
public enum NivelDescripcion { Fondo, Seccion, Serie, Subserie, Expediente }

public enum EstadoDescripcion { Borrador, Revisada }

/// <summary>
/// Descripción archivística normalizada con la ISAD(G) (2.ª ed.). Solo se guarda lo que redacta el archivista: los
/// elementos que el sistema conoce (código, nivel, fechas extremas, volumen, productor, valoración y condiciones de acceso)
/// se calculan al mostrarla o exportarla, salvo que se escriban aquí para corregirlos.
/// </summary>
public sealed class DescripcionArchivistica : Entidad, IAuditable, IConFechas
{
    public NivelDescripcion Nivel { get; set; }
    /// <summary>Nodo del cuadro o expediente descrito; vacío (Guid.Empty) para el fondo.</summary>
    public Guid EntidadId { get; set; }
    public EstadoDescripcion Estado { get; set; } = EstadoDescripcion.Borrador;
    /// <summary>Visible en el portal público de consulta del archivo histórico.</summary>
    public bool Publicada { get; set; }
    /// <summary>Registro de autoridad del productor (ISAAR(CPF)), si no se toma del área productora.</summary>
    public Guid? AutoridadId { get; set; }

    // 3.1 Área de identificación (las que se dejan vacías se calculan)
    public string? Titulo { get; set; }
    public string? Fechas { get; set; }
    public string? VolumenSoporte { get; set; }
    // 3.2 Área de contexto
    public string? HistoriaArchivistica { get; set; }
    public string? FormaIngreso { get; set; }
    // 3.3 Área de contenido y estructura
    public string? AlcanceContenido { get; set; }
    public string? Valoracion { get; set; }
    public string? NuevosIngresos { get; set; }
    public string? Organizacion { get; set; }
    // 3.4 Área de condiciones de acceso y uso
    public string? CondicionesAcceso { get; set; }
    public string? CondicionesReproduccion { get; set; }
    public string? Lengua { get; set; }
    public string? CaracteristicasFisicas { get; set; }
    public string? InstrumentosDescripcion { get; set; }
    // 3.5 Área de documentación asociada
    public string? ExistenciaOriginales { get; set; }
    public string? ExistenciaCopias { get; set; }
    public string? UnidadesRelacionadas { get; set; }
    public string? NotaPublicaciones { get; set; }
    // 3.6 Área de notas
    public string? Notas { get; set; }
    // 3.7 Área de control de la descripción
    public string? NotaArchivero { get; set; }
    public string? ReglasNormas { get; set; }
    public string? FechasDescripcion { get; set; }

    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}

public enum TipoEntidadAutoridad { Institucion, Persona, Familia }

/// <summary>Registro de autoridad de un productor según la ISAAR(CPF) (2.ª ed.), exportable en EAC-CPF.</summary>
public sealed class RegistroAutoridad : Entidad, IAuditable, IConFechas
{
    // 5.1 Área de identificación
    public required string Codigo { get; set; }
    public TipoEntidadAutoridad Tipo { get; set; } = TipoEntidadAutoridad.Institucion;
    public required string FormaAutorizada { get; set; }
    public string? FormasParalelas { get; set; }
    public string? FormasNormalizadas { get; set; }
    public string? OtrasFormas { get; set; }
    public string? Identificadores { get; set; }
    // 5.2 Área de descripción
    public string? FechasExistencia { get; set; }
    public string? Historia { get; set; }
    public string? Lugares { get; set; }
    public string? EstatusJuridico { get; set; }
    public string? Funciones { get; set; }
    public string? Mandatos { get; set; }
    public string? EstructuraInterna { get; set; }
    public string? ContextoGeneral { get; set; }
    // 5.3 Área de relaciones (una por línea: «forma autorizada | categoría | fechas | descripción»)
    public string? Relaciones { get; set; }
    // 5.4 Área de control
    public string? Reglas { get; set; }
    public EstadoDescripcion Estado { get; set; } = EstadoDescripcion.Borrador;
    public string? NivelDetalle { get; set; }
    public string? Fuentes { get; set; }
    public string? NotasMantenimiento { get; set; }
    /// <summary>Nodo de la estructura orgánica o de procesos al que corresponde (opcional).</summary>
    public Guid? NodoProductorId { get; set; }
    public bool Publicada { get; set; }
    public DateTimeOffset CreadoEn { get; set; }
    public DateTimeOffset? ModificadoEn { get; set; }
}
