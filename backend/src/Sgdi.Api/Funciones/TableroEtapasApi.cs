using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>Tiempo de una etapa: cuántos casos se midieron, promedio y mediana en días corridos.</summary>
public sealed record MedidaEtapa(string Etapa, int Casos, double? Promedio, double? Mediana);
public sealed record EtapasUnidad(Guid? UnidadId, string Unidad, int Tramites, IReadOnlyList<MedidaEtapa> Etapas, string? Cuello, double? TotalPromedio);
public sealed record EtapasGestion(int Meses, string? TipoDocumental, IReadOnlyList<string> Nombres, EtapasUnidad General, IReadOnlyList<EtapasUnidad> PorUnidad,
    IReadOnlyList<string> NombresRedaccion, EtapasUnidad Redaccion);

public sealed record SemanaMapa(DateOnly Inicio, string Etiqueta, bool Pasada, bool Actual);
public sealed record FilaMapa(Guid UnidadId, string Unidad, int Anteriores, IReadOnlyList<int> Celdas, int Vencidos, int Total);
public sealed record MapaVencimientos(IReadOnlyList<SemanaMapa> Semanas, IReadOnlyList<FilaMapa> Filas, int Maximo, DateOnly Hoy);

/// <summary>
/// Dónde se detiene el trabajo: tiempo de cada etapa del ciclo de la correspondencia (registro, distribución, recepción,
/// asignación y atención) y de la producción documental (redacción, revisión, firma), por unidad; y el mapa de calor de
/// vencimientos (unidades × semanas). Solo conteos y tiempos: no expone títulos.
/// </summary>
public static class TableroEtapasApi
{
    public static readonly string[] Etapas = ["Registro → distribución", "Distribución → recepción", "Recepción → asignación", "Atención", "Total"];
    public static readonly string[] EtapasRedaccion = ["Redacción", "Revisión", "Firma y emisión", "Total"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/tablero/gestion/etapas", Obtener).WithTags("Reportes").RequierePermiso(Permisos.ReportesVer);
        app.MapGet("/api/tablero/gestion/mapa-vencimientos", Mapa).WithTags("Reportes").RequierePermiso(Permisos.ReportesVer);
    }

    /// <summary>Un caso medido: la unidad y la duración (en días) de cada etapa, null si no aplica o aún no ocurre.</summary>
    public sealed record Caso(Guid? UnidadId, double?[] Dias);

    private static double? Dias(DateTimeOffset? desde, DateTimeOffset? hasta)
        => desde is { } a && hasta is { } b && b >= a ? (b - a).TotalHours / 24 : null;

    public static MedidaEtapa Medir(string etapa, IEnumerable<double?> valores)
    {
        var v = valores.Where(x => x is not null).Select(x => x!.Value).Order().ToList();
        if (v.Count == 0) return new(etapa, 0, null, null);
        var mediana = v.Count % 2 == 1 ? v[v.Count / 2] : (v[v.Count / 2 - 1] + v[v.Count / 2]) / 2;
        return new(etapa, v.Count, Math.Round(v.Average(), 1), Math.Round(mediana, 1));
    }

    /// <summary>Agrupa casos: medidas por etapa y la etapa más lenta (sin contar el total).</summary>
    public static EtapasUnidad Resumir(Guid? unidadId, string unidad, IReadOnlyList<Caso> casos, IReadOnlyList<string> nombres)
    {
        var medidas = nombres.Select((n, i) => Medir(n, casos.Select(c => c.Dias[i]))).ToList();
        var parciales = medidas.Take(nombres.Count - 1).Where(m => m.Promedio is not null).ToList();
        var cuello = parciales.Count > 1 ? parciales.MaxBy(m => m.Promedio)!.Etapa : null;
        return new(unidadId, unidad, casos.Count, medidas, cuello, medidas[^1].Promedio);
    }

    private static async Task<IResult> Obtener(SgdiDbContext db, TimeProvider reloj, CancellationToken ct, int meses = 6, string? tipo = null)
    {
        meses = Math.Clamp(meses, 1, 24);
        var desde = reloj.GetUtcNow().AddMonths(-meses);
        tipo = string.IsNullOrWhiteSpace(tipo) ? null : tipo.Trim();

        var q = db.Distribuciones.AsNoTracking().Where(d => d.OrigenId == null && d.Tipo == TipoDistribucion.Tramite && d.CreadoEn >= desde
            && d.Documento!.Estado != EstadoDocumento.Anulado);
        if (tipo is not null) q = q.Where(d => d.Documento!.TipoDocumental == tipo);
        var tramites = await q.Select(d => new { d.Id, d.UnidadDestinoId, d.CreadoEn, d.RecibidoEn, d.AtendidoEn, DocCreado = d.Documento!.CreadoEn })
            .Take(20_000).ToListAsync(ct);
        var ids = tramites.Select(t => t.Id).ToList();
        var asignaciones = (await db.Distribuciones.AsNoTracking().Where(a => a.OrigenId != null && ids.Contains(a.OrigenId.Value) && a.Asignacion)
                .Select(a => new { Origen = a.OrigenId!.Value, a.CreadoEn, a.AtendidoEn }).ToListAsync(ct))
            .GroupBy(a => a.Origen).ToDictionary(g => g.Key, g => g.OrderBy(a => a.CreadoEn).ToList());

        var casos = tramites.Select(t =>
        {
            var asig = asignaciones.GetValueOrDefault(t.Id);
            var primera = asig?.FirstOrDefault();
            var atendido = asig?.Where(a => a.AtendidoEn != null).Select(a => a.AtendidoEn).Max() ?? t.AtendidoEn;
            var inicioAtencion = primera?.CreadoEn ?? t.RecibidoEn ?? t.CreadoEn;
            return new Caso(t.UnidadDestinoId, [
                Dias(t.DocCreado, t.CreadoEn),
                Dias(t.CreadoEn, t.RecibidoEn),
                primera is null ? null : Dias(t.RecibidoEn ?? t.CreadoEn, primera.CreadoEn),
                Dias(inicioAtencion, atendido),
                Dias(t.DocCreado, atendido),
            ]);
        }).ToList();

        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var porUnidad = casos.GroupBy(c => c.UnidadId)
            .Select(g => Resumir(g.Key, g.Key is { } u ? unidades.GetValueOrDefault(u, "Unidad") : "Sin unidad", g.ToList(), Etapas))
            .OrderByDescending(e => e.TotalPromedio ?? -1).ThenByDescending(e => e.Tramites).ToList();

        var qb = db.Borradores.AsNoTracking().Where(b => b.Estado == EstadoBorrador.Emitido && b.CreadoEn >= desde);
        if (tipo is not null) qb = qb.Where(b => b.TipoDocumental == tipo);
        var borradores = await qb.Select(b => new { b.UnidadId, b.CreadoEn, b.EnviadoEn, b.RevisadoEn, Emitido = b.Documento != null ? b.Documento.CreadoEn : (DateTimeOffset?)null })
            .Take(20_000).ToListAsync(ct);
        var casosRed = borradores.Select(b => new Caso(b.UnidadId, [
            Dias(b.CreadoEn, b.EnviadoEn ?? b.RevisadoEn ?? b.Emitido),
            Dias(b.EnviadoEn, b.RevisadoEn),
            Dias(b.RevisadoEn ?? b.EnviadoEn ?? b.CreadoEn, b.Emitido),
            Dias(b.CreadoEn, b.Emitido),
        ])).ToList();

        return Results.Ok(new EtapasGestion(meses, tipo, Etapas, Resumir(null, "Toda la organización", casos, Etapas), porUnidad,
            EtapasRedaccion, Resumir(null, "Producción documental", casosRed, EtapasRedaccion)));
    }

    /// <summary>Lunes de la semana de una fecha.</summary>
    public static DateOnly Lunes(DateOnly d) => d.AddDays(-(((int)d.DayOfWeek + 6) % 7));

    /// <summary>Arma el mapa: <paramref name="atras"/> semanas pasadas, la actual y <paramref name="adelante"/> futuras.</summary>
    public static MapaVencimientos Armar(IEnumerable<(Guid Unidad, DateOnly Limite)> abiertos, IReadOnlyDictionary<Guid, string> nombres, DateOnly hoy,
        int atras = 8, int adelante = 4)
    {
        var actual = Lunes(hoy);
        var primera = actual.AddDays(-7 * atras);
        var total = atras + 1 + adelante;
        var cultura = CultureInfo.GetCultureInfo("es-CR");
        var semanas = Enumerable.Range(0, total).Select(i =>
        {
            var ini = primera.AddDays(7 * i);
            return new SemanaMapa(ini, ini.ToString("d MMM", cultura).Replace(".", ""), ini < actual, ini == actual);
        }).ToList();
        var filas = abiertos.Where(a => a.Limite < actual.AddDays(7 * (adelante + 1))).GroupBy(a => a.Unidad).Select(g =>
        {
            var celdas = new int[total];
            var anteriores = 0;
            foreach (var (_, limite) in g)
            {
                var i = (Lunes(limite).DayNumber - primera.DayNumber) / 7;
                if (i < 0) anteriores++; else celdas[i]++;
            }
            return new FilaMapa(g.Key, nombres.GetValueOrDefault(g.Key, "Unidad"), anteriores, celdas, g.Count(x => x.Limite < hoy), g.Count());
        }).OrderByDescending(f => f.Vencidos).ThenByDescending(f => f.Total).ToList();
        var maximo = filas.Count == 0 ? 0 : filas.Max(f => Math.Max(f.Anteriores, f.Celdas.Max()));
        return new MapaVencimientos(semanas, filas, maximo, hoy);
    }

    private static async Task<IResult> Mapa(SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var abiertos = await TableroGestionApi.AbiertasQuery(db).Where(d => d.FechaLimite != null)
            .Select(d => new { d.UnidadDestinoId, Limite = d.FechaLimite!.Value }).Take(50_000).ToListAsync(ct);
        var nombres = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return Results.Ok(Armar(abiertos.Select(a => (a.UnidadDestinoId, a.Limite)), nombres, hoy));
    }
}
