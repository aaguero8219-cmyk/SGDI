using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Ia;

/// <summary>
/// Calcula las incrustaciones para la búsqueda por significado, en lotes pequeños:
/// <list type="bullet">
/// <item>Documentos públicos y de uso interno con texto extraído: el texto de la versión vigente, partido en pasajes.</item>
/// <item>Expedientes públicos y de uso interno: título, descripción, serie y los títulos de sus documentos que pueden ir a la IA.</item>
/// </list>
/// Borra lo que dejó de poder ir a la IA (cambio de nivel, anulación) o se calculó con otro modelo. Sin IA, no hace nada.
/// </summary>
public sealed class IndexadorSemantico(IServiceScopeFactory fabrica, IndiceVectorial indice, ILogger<IndexadorSemantico> log) : BackgroundService
{
    /// <summary>Largo de cada pasaje y cuánto se solapa con el siguiente (para no cortar una idea a la mitad).</summary>
    public const int Pasaje = 1200, Solape = 200;
    /// <summary>Pasajes como máximo por documento (unos 40 000 caracteres).</summary>
    public const int MaxPasajes = 40;
    private const int PorLlamada = 64;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            var hechos = 0;
            try { hechos = await LoteAsync(8, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al calcular incrustaciones."); }
            await Task.Delay(hechos > 0 ? TimeSpan.FromSeconds(5) : TimeSpan.FromMinutes(2), ct);
        }
    }

    /// <summary>Parte un texto en pasajes de ~<see cref="Pasaje"/> caracteres, cortando en fin de párrafo u oración cuando se puede.</summary>
    public static IReadOnlyList<string> Pasajes(string? texto)
    {
        var t = string.Join(' ', (texto ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var r = new List<string>();
        var i = 0;
        while (i < t.Length && r.Count < MaxPasajes)
        {
            var fin = Math.Min(t.Length, i + Pasaje);
            if (fin < t.Length)
            {
                // Retrocede hasta un punto o un espacio, sin dejar el pasaje en menos de la mitad.
                var corte = t.LastIndexOfAny(['.', ';', ':', '?', '!'], fin - 1, fin - i - Pasaje / 2);
                if (corte < 0) corte = t.LastIndexOf(' ', fin - 1, fin - i - Pasaje / 2);
                if (corte > i) fin = corte + 1;
            }
            r.Add(t[i..fin].Trim());
            if (fin >= t.Length) break;
            var siguiente = fin - Solape;
            var espacio = t.IndexOf(' ', Math.Max(siguiente, i + 1));
            i = espacio > 0 && espacio < fin ? espacio + 1 : fin;
        }
        return r.Where(p => p.Length > 0).ToList();
    }

    /// <summary>Lo que se incrusta de un pasaje: con el título delante, para que el vector sepa de qué documento es.</summary>
    public static string ParaIncrustar(string titulo, string? asunto, string pasaje)
        => $"Título: {titulo}\n" + (string.IsNullOrWhiteSpace(asunto) ? "" : $"Asunto: {asunto}\n") + "\n" + pasaje;

    public async Task<int> LoteAsync(int tamano, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var ia = alcance.ServiceProvider.GetRequiredService<ClienteIa>();
        if (!ia.BusquedaSemantica) return 0;
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var niveles = PoliticaIa.Niveles.ToList();
        var modelo = Modelo(ia);

        var borrados = await db.FragmentosSemanticos.Where(f => f.Modelo != modelo
                || (f.EntidadTipo == FragmentoSemantico.Documento && !db.Documentos.Any(d => d.Id == f.EntidadId && niveles.Contains(d.NivelAcceso) && d.Estado == EstadoDocumento.Registrado))
                || (f.EntidadTipo == FragmentoSemantico.Expediente && !db.Expedientes.Any(e => e.Id == f.EntidadId && niveles.Contains(e.NivelAcceso))))
            .ExecuteDeleteAsync(ct);
        if (borrados > 0) indice.Invalidar();

        var hechos = await DocumentosAsync(db, ia, modelo, niveles, tamano, ct);
        hechos += await ExpedientesAsync(db, ia, modelo, niveles, tamano * 4, ct);
        if (hechos > 0) indice.Invalidar();
        return hechos;
    }

    public static string Modelo(ClienteIa ia) => $"{ia.ModeloIncrustaciones}/{ia.Dimensiones}";

    private static async Task<int> DocumentosAsync(SgdiDbContext db, ClienteIa ia, string modelo, List<string> niveles, int tamano, CancellationToken ct)
    {
        var pendientes = await db.Contenidos.AsNoTracking()
            .Where(c => c.Estado == EstadoExtraccion.Extraido && c.Texto != null)
            .Join(db.Documentos.Where(d => niveles.Contains(d.NivelAcceso) && d.Estado == EstadoDocumento.Registrado), c => c.DocumentoId, d => d.Id, (c, d) => new { c, d })
            .Where(x => x.c.VersionNumero == x.d.Versiones.Where(v => v.DestruidaEn == null).Max(v => v.Numero))
            .Where(x => !db.FragmentosSemanticos.Any(f => f.EntidadTipo == FragmentoSemantico.Documento && f.EntidadId == x.d.Id && f.VersionNumero == x.c.VersionNumero))
            .OrderByDescending(x => x.d.CreadoEn).Take(tamano)
            .Select(x => new { x.d.Id, x.d.Titulo, x.d.Asunto, x.c.VersionNumero, x.c.Texto }).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;
        var nuevos = pendientes.SelectMany(p => Pasajes(p.Texto).Select((t, i) => (p.Id, p.VersionNumero, Indice: i, Texto: t, Entrada: ParaIncrustar(p.Titulo, p.Asunto, t)))).ToList();
        var vectores = await IncrustarAsync(ia, nuevos.Select(n => n.Entrada).ToList(), ct);
        var ids = pendientes.Select(p => p.Id).ToList();
        await db.FragmentosSemanticos.Where(f => f.EntidadTipo == FragmentoSemantico.Documento && ids.Contains(f.EntidadId)).ExecuteDeleteAsync(ct);
        var ahora = DateTimeOffset.UtcNow;
        for (var i = 0; i < nuevos.Count; i++)
            db.FragmentosSemanticos.Add(new FragmentoSemantico
            {
                EntidadTipo = FragmentoSemantico.Documento, EntidadId = nuevos[i].Id, VersionNumero = nuevos[i].VersionNumero, Indice = nuevos[i].Indice,
                Texto = nuevos[i].Texto, Modelo = modelo, Vector = ClienteIa.ABytes(vectores[i]), CreadoEn = ahora,
            });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return pendientes.Count;
    }

    private static async Task<int> ExpedientesAsync(SgdiDbContext db, ClienteIa ia, string modelo, List<string> niveles, int tamano, CancellationToken ct)
    {
        // Pendiente: sin vector, o cambió desde que se calculó (el expediente o sus documentos).
        var pendientes = await db.Expedientes.AsNoTracking().Where(e => niveles.Contains(e.NivelAcceso))
            .Select(e => new
            {
                e.Id, e.Codigo, e.Titulo, e.Descripcion, e.Serie,
                Cambio = e.Documentos.Max(d => (DateTimeOffset?)(d.ModificadoEn ?? d.CreadoEn)) > (e.ModificadoEn ?? e.CreadoEn)
                    ? e.Documentos.Max(d => (DateTimeOffset?)(d.ModificadoEn ?? d.CreadoEn)) : (e.ModificadoEn ?? e.CreadoEn),
                Calculado = db.FragmentosSemanticos.Where(f => f.EntidadTipo == FragmentoSemantico.Expediente && f.EntidadId == e.Id).Max(f => (DateTimeOffset?)f.CreadoEn),
            })
            .Where(x => x.Calculado == null || x.Calculado < x.Cambio)
            .OrderByDescending(x => x.Cambio).Take(tamano).ToListAsync(ct);
        if (pendientes.Count == 0) return 0;
        var ids = pendientes.Select(p => p.Id).ToList();
        var titulos = (await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId != null && ids.Contains(d.ExpedienteId.Value) && niveles.Contains(d.NivelAcceso) && d.Estado == EstadoDocumento.Registrado)
                .OrderBy(d => d.CreadoEn).Select(d => new { ExpedienteId = d.ExpedienteId!.Value, d.Titulo }).ToListAsync(ct))
            .GroupBy(d => d.ExpedienteId).ToDictionary(g => g.Key, g => g.Select(x => x.Titulo).Take(60).ToList());
        var series = (await db.Clasificacion.AsNoTracking().Select(n => new { n.Codigo, n.Nombre }).ToListAsync(ct))
            .GroupBy(n => n.Codigo).ToDictionary(g => g.Key, g => g.First().Nombre);
        var textos = pendientes.Select(p =>
        {
            var b = new StringBuilder($"Expediente {p.Codigo}: {p.Titulo}\n");
            if (!string.IsNullOrWhiteSpace(p.Descripcion)) b.Append(p.Descripcion).Append('\n');
            if (p.Serie is not null) b.Append("Serie: ").Append(series.GetValueOrDefault(p.Serie, p.Serie)).Append('\n');
            if (titulos.TryGetValue(p.Id, out var t)) b.Append("Documentos: ").AppendJoin("; ", t);
            var s = b.ToString();
            return s.Length > 6000 ? s[..6000] : s;
        }).ToList();
        var vectores = await IncrustarAsync(ia, textos, ct);
        await db.FragmentosSemanticos.Where(f => f.EntidadTipo == FragmentoSemantico.Expediente && ids.Contains(f.EntidadId)).ExecuteDeleteAsync(ct);
        var ahora = DateTimeOffset.UtcNow;
        for (var i = 0; i < pendientes.Count; i++)
            db.FragmentosSemanticos.Add(new FragmentoSemantico
            {
                EntidadTipo = FragmentoSemantico.Expediente, EntidadId = pendientes[i].Id, Indice = 0, Texto = textos[i].Length > 2000 ? textos[i][..2000] : textos[i],
                Modelo = modelo, Vector = ClienteIa.ABytes(vectores[i]), CreadoEn = ahora,
            });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();
        return pendientes.Count;
    }

    private static async Task<float[][]> IncrustarAsync(ClienteIa ia, IReadOnlyList<string> textos, CancellationToken ct)
    {
        var r = new List<float[]>(textos.Count);
        for (var i = 0; i < textos.Count; i += PorLlamada)
            r.AddRange(await ia.IncrustarAsync(textos.Skip(i).Take(PorLlamada).ToList(), ct));
        return r.ToArray();
    }
}
