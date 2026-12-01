using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Archivo;

/// <summary>Productor resuelto (área y proceso) o el error de validación con el campo que lo causa.</summary>
public sealed record ProductorResuelto(Guid? AreaId, Guid? ProcesoId, string? Campo = null, string? Error = null)
{
    public bool Ok => Error is null;
}

public sealed record NodoResumen(Guid Id, string Codigo, string Nombre, string Ruta);

/// <summary>
/// Regla archivística central: todo documento y expediente queda ligado a su área productora (estructura orgánica) y/o a su
/// proceso productor, según el modelo que elige la organización. Un documento dentro de un expediente hereda el productor del
/// expediente. Si la persona no indica área, se sugiere la que corresponde a su unidad.
/// </summary>
public sealed class ServicioProductor(SgdiDbContext db, IServicioParametros parametros)
{
    public async Task<string> ModeloAsync(CancellationToken ct)
    {
        var m = await parametros.TextoAsync(ClavesParametro.ModeloProductor, ct);
        return ModelosProductor.Todos.Contains(m) ? m! : ModelosProductor.Organico;
    }

    /// <summary>Área sugerida para una unidad administrativa: el nodo orgánico vigente ligado a esa unidad (o a la más cercana hacia arriba).</summary>
    public async Task<Guid?> AreaDeUnidadAsync(Guid? unidadId, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var actual = unidadId;
        for (var i = 0; actual is not null && i < 10; i++)
        {
            var nodo = await db.NodosProductores.AsNoTracking()
                .Where(n => n.Dimension == DimensionProductor.Organica && n.UnidadId == actual && n.Activo && (n.VigenteHasta == null || n.VigenteHasta >= hoy) && n.Nivel!.AdmiteDocumentos)
                .OrderByDescending(n => n.Nivel!.Orden).Select(n => (Guid?)n.Id).FirstOrDefaultAsync(ct);
            if (nodo is not null) return nodo;
            actual = await db.Unidades.AsNoTracking().Where(u => u.Id == actual).Select(u => u.UnidadPadreId).FirstOrDefaultAsync(ct);
        }
        return null;
    }

    private async Task<string?> ValidarNodoAsync(Guid id, DimensionProductor dim, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var n = await db.NodosProductores.AsNoTracking().Include(x => x.Nivel).FirstOrDefaultAsync(x => x.Id == id, ct);
        var que = dim == DimensionProductor.Organica ? "El área productora" : "El proceso productor";
        if (n is null || n.Dimension != dim) return $"{que} no existe.";
        if (!n.Activo || n.VigenteHasta is { } h && h < hoy) return $"{que} «{n.Nombre}» ya no está vigente.";
        if (n.Nivel is { AdmiteDocumentos: false }) return $"En el nivel «{n.Nivel.Nombre}» no se asocian documentos: elija uno más específico.";
        return null;
    }

    /// <summary>
    /// Resuelve el productor de un expediente o documento. Con expediente, hereda el del expediente. Sin él, valida los nodos
    /// indicados, sugiere el área de la unidad si falta y comprueba lo que exige el modelo.
    /// </summary>
    public async Task<ProductorResuelto> ResolverAsync(Guid? areaId, Guid? procesoId, Guid? expedienteId, Guid? unidadId, string? serie, CancellationToken ct,
        IReadOnlyCollection<Guid?>? conservados = null)
    {
        if (expedienteId is { } eid)
        {
            var e = await db.Expedientes.AsNoTracking().Where(x => x.Id == eid).Select(x => new { x.AreaProductoraId, x.ProcesoProductorId }).FirstOrDefaultAsync(ct);
            if (e is not null) return new ProductorResuelto(e.AreaProductoraId, e.ProcesoProductorId);
        }
        var modelo = await ModeloAsync(ct);
        // Lo que el registro ya tenía se conserva aunque el nodo haya cerrado su vigencia (vale para lo ya producido).
        bool Nuevo(Guid id) => conservados is null || !conservados.Contains(id);
        if (areaId is { } a && Nuevo(a) && await ValidarNodoAsync(a, DimensionProductor.Organica, ct) is { } ea) return new ProductorResuelto(null, null, "areaProductoraId", ea);
        if (procesoId is { } p && Nuevo(p) && await ValidarNodoAsync(p, DimensionProductor.Procesos, ct) is { } ep) return new ProductorResuelto(null, null, "procesoProductorId", ep);
        if (areaId is null && modelo != ModelosProductor.Procesos) areaId = await AreaDeUnidadAsync(unidadId, ct);
        if (ModelosProductor.ExigeArea(modelo) && areaId is null)
            return new ProductorResuelto(null, null, "areaProductoraId", "Indique el área productora: todo documento y expediente debe estar ligado a su área.");
        if (ModelosProductor.ExigeProceso(modelo) && procesoId is null)
            return new ProductorResuelto(null, null, "procesoProductorId", "Indique el proceso productor: todo documento y expediente debe estar ligado a su proceso.");
        if (modelo == ModelosProductor.Cualquiera && areaId is null && procesoId is null)
            return new ProductorResuelto(null, null, "areaProductoraId", "Indique el área o el proceso productor.");
        if (!string.IsNullOrEmpty(serie) && await parametros.BooleanoAsync(ClavesParametro.ValidarSerieProductor, false, ct))
        {
            var nodos = new[] { areaId, procesoId }.Where(x => x is not null).Select(x => x!.Value).ToList();
            var conSeries = await db.SeriesProductores.AsNoTracking().Where(s => nodos.Contains(s.NodoId)).Select(s => new { s.NodoId, s.Serie!.Codigo }).ToListAsync(ct);
            if (conSeries.Count > 0 && !conSeries.Any(s => s.Codigo == serie))
                return new ProductorResuelto(null, null, "serie", "La serie no corresponde al área o proceso productor según el cuadro de clasificación.");
        }
        return new ProductorResuelto(areaId, procesoId);
    }

    /// <summary>Solo valida los nodos indicados (vigentes, de su estructura y de un nivel que admite documentos), sin exigir el modelo.</summary>
    public async Task<ProductorResuelto> ValidarNodosAsync(Guid? areaId, Guid? procesoId, CancellationToken ct)
    {
        if (areaId is { } a && await ValidarNodoAsync(a, DimensionProductor.Organica, ct) is { } ea) return new ProductorResuelto(null, null, "areaProductoraId", ea);
        if (procesoId is { } p && await ValidarNodoAsync(p, DimensionProductor.Procesos, ct) is { } ep) return new ProductorResuelto(null, null, "procesoProductorId", ep);
        return new ProductorResuelto(areaId, procesoId);
    }

    /// <summary>Ruta legible de cada nodo (Fondo › Sección › Subsección).</summary>
    public async Task<Dictionary<Guid, NodoResumen>> ResumenesAsync(CancellationToken ct)
    {
        var todos = await db.NodosProductores.AsNoTracking().Select(n => new { n.Id, n.Codigo, n.Nombre, n.PadreId }).ToDictionaryAsync(n => n.Id, ct);
        string Ruta(Guid id)
        {
            var partes = new List<string>();
            for (Guid? x = id; x is { } v && todos.TryGetValue(v, out var n) && partes.Count < 12; x = n.PadreId) partes.Insert(0, n.Nombre);
            return string.Join(" › ", partes);
        }
        return todos.Values.ToDictionary(n => n.Id, n => new NodoResumen(n.Id, n.Codigo, n.Nombre, Ruta(n.Id)));
    }

    /// <summary>El nodo y todos sus descendientes (para filtrar por área o proceso incluyendo lo que está debajo).</summary>
    public async Task<List<Guid>> ConDescendientesAsync(Guid id, CancellationToken ct)
    {
        var todos = await db.NodosProductores.AsNoTracking().Select(n => new { n.Id, n.PadreId }).ToListAsync(ct);
        var r = new List<Guid> { id };
        for (var i = 0; i < r.Count; i++) r.AddRange(todos.Where(n => n.PadreId == r[i]).Select(n => n.Id));
        return r;
    }
}
