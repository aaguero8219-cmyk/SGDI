using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Seguridad;

/// <summary>Suplencia vigente que atiende una persona. UnidadJefatura: unidad del titular cuando la suplencia incluye su jefatura.</summary>
public sealed record SuplenciaActiva(Guid DelegacionId, Guid TitularId, string Titular, Guid? UnidadJefatura, string? Unidad, DateOnly Hasta);

/// <summary>Cálculo de suplencias vigentes (por día, en UTC como el resto de los plazos de la bandeja).</summary>
public static class Suplencias
{
    /// <summary>Jefaturas que una persona puede suplir a la vez (el filtro de documentos compara con cada una).</summary>
    public const int MaxJefaturasSuplidas = 3;

    public static DateOnly Dia(DateTimeOffset ahora) => DateOnly.FromDateTime(ahora.UtcDateTime);

    /// <summary>
    /// Suplencias que la persona atiende hoy. La jefatura solo cuenta si el titular la tiene de verdad (permiso de correspondencia de
    /// la unidad y una unidad asignada): la suplencia no da más de lo que tiene quien se ausenta.
    /// </summary>
    public static async Task<List<SuplenciaActiva>> ComoSuplenteAsync(SgdiDbContext db, ServicioPermisos permisos, Guid usuario, DateTimeOffset ahora, CancellationToken ct)
    {
        var hoy = Dia(ahora);
        var lista = await db.Delegaciones.AsNoTracking()
            .Where(d => d.SuplenteId == usuario && d.RevocadaEn == null && d.Desde <= hoy && d.Hasta >= hoy && d.Titular!.Activo)
            .Select(d => new { d.Id, d.TitularId, Titular = d.Titular!.NombreCompleto, d.Jefatura, d.Titular.UnidadId, Unidad = d.Titular.Unidad != null ? d.Titular.Unidad.Nombre : null, d.Hasta })
            .ToListAsync(ct);
        var r = new List<SuplenciaActiva>(lista.Count);
        foreach (var d in lista)
        {
            Guid? jefatura = null;
            if (d.Jefatura && d.UnidadId is { } unidad && (await permisos.EstadoAsync(d.TitularId, ct)).Permisos.Contains(Permisos.DocumentosUnidad)) jefatura = unidad;
            r.Add(new SuplenciaActiva(d.Id, d.TitularId, d.Titular, jefatura, jefatura is null ? null : d.Unidad, d.Hasta));
        }
        return r;
    }

    /// <summary>Suplentes vigentes hoy de cada titular (para copiarles los avisos de la bandeja).</summary>
    public static async Task<Dictionary<Guid, List<(Guid Suplente, string Titular)>>> SuplentesDeAsync(SgdiDbContext db, IReadOnlyCollection<Guid> titulares, DateTimeOffset ahora, CancellationToken ct)
    {
        if (titulares.Count == 0) return [];
        var hoy = Dia(ahora);
        var lista = await db.Delegaciones.AsNoTracking()
            .Where(d => titulares.Contains(d.TitularId) && d.RevocadaEn == null && d.Desde <= hoy && d.Hasta >= hoy && d.Suplente!.Activo)
            .Select(d => new { d.TitularId, d.SuplenteId, Titular = d.Titular!.NombreCompleto }).ToListAsync(ct);
        return lista.GroupBy(x => x.TitularId).ToDictionary(g => g.Key, g => g.Select(x => (x.SuplenteId, x.Titular)).Distinct().ToList());
    }
}
