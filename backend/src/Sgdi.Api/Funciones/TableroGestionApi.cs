using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record IndicadorGestion(string Clave, string Etiqueta, double? Valor, double? Anterior, string Unidad, bool MayorEsMejor);
public sealed record UnidadGestion(string Codigo, string Unidad, int Recibidos, int Atendidos, int Pendientes, int Vencidos, int? EnPlazoPct, double? DiasPromedio);
public sealed record CuelloBotella(string Flujo, string Paso, int Atendidas, int Pendientes, int Vencidas, double? HorasPromedio, double? HorasMaximo);
public sealed record MesGestion(string Mes, int Documentos, int Firmas, int Atendidos, int Vencidos);
public sealed record AhorroPapel(int DocumentosElectronicos, int? PctElectronicos, long Paginas, long Hojas, double Arboles, double AguaLitros, double Co2Kg, double Colones,
    IReadOnlyDictionary<string, double> Factores);
/// <summary>
/// Plazos de hoy en una unidad: trámites abiertos según su fecha límite (vencidos, vencen hoy, en los próximos 3 días, en plazo
/// y sin fecha), cuántos vencidos ya se escalaron, el mayor atraso y el plazo de escalamiento que rige (null: el general).
/// </summary>
public sealed record PlazoUnidad(string Codigo, string Unidad, int Abiertos, int Vencidos, int VencenHoy, int Proximos, int EnPlazo, int SinFecha,
    int Escalados, int? MayorAtraso, int DiasEscalamiento);
public sealed record TableroGestion(int Meses, DateTimeOffset Desde, DateTimeOffset Hasta, IReadOnlyList<IndicadorGestion> Indicadores, IReadOnlyList<UnidadGestion> PorUnidad,
    IReadOnlyList<CuelloBotella> Cuellos, IReadOnlyList<MesGestion> PorMes, AhorroPapel Papel, DateTimeOffset Generado, IReadOnlyList<PlazoUnidad>? PlazosHoy = null);

/// <summary>
/// Tablero para la gerencia: cumplimiento de plazos por unidad, cuellos de botella de los flujos de aprobación, volumen y
/// firma digital por mes, uso del sistema y el papel que se dejó de imprimir. Solo conteos y tiempos: no expone títulos.
/// Cada indicador trae el valor del período anterior de la misma duración para mostrar la tendencia.
/// </summary>
public static class TableroGestionApi
{
    private sealed record FilaDist(Guid UnidadDestinoId, DateTimeOffset CreadoEn, DateTimeOffset? AtendidoEn, DateOnly? FechaLimite, EstadoDistribucion Estado);

    // Factores de referencia para estimar el ahorro de papel (por hoja tamaño carta de 75 g/m²).
    private const double HojasPorArbol = 8333, LitrosPorHoja = 10, Co2KgPorHoja = 0.0046, ColonesPorHoja = 35;

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/tablero/gestion", Obtener).WithTags("Reportes").RequierePermiso(Permisos.ReportesVer);

    internal static async Task<IResult> Obtener(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct, int meses = 6)
    {
        meses = Math.Clamp(meses, 1, 24);
        var ahora = reloj.GetUtcNow();
        var inicioMes = new DateTimeOffset(ahora.Year, ahora.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var desde = inicioMes.AddMonths(-(meses - 1));
        var antes = desde.AddMonths(-meses);
        var hoy = DateOnly.FromDateTime(ahora.UtcDateTime);

        // ── Trámites distribuidos a las unidades (con fecha límite = medibles) ──
        var dist = await db.Distribuciones.AsNoTracking().Where(d => d.Tipo == TipoDistribucion.Tramite && d.CreadoEn >= antes)
            .Select(d => new FilaDist(d.UnidadDestinoId, d.CreadoEn, d.AtendidoEn, d.FechaLimite, d.Estado)).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => (u.Codigo, u.Nombre), ct);
        bool Atendido(EstadoDistribucion e) => e is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta;
        bool ATiempo(DateTimeOffset? at, DateOnly? lim) => at is { } a && lim is { } l && DateOnly.FromDateTime(a.UtcDateTime) <= l;
        bool Vencido(EstadoDistribucion e, DateOnly? lim) => !Atendido(e) && lim is { } l && l < hoy;
        int? Pct(int parte, int total) => total == 0 ? null : (int)Math.Round(100.0 * parte / total);

        var actuales = dist.Where(d => d.CreadoEn >= desde).ToList();
        var previas = dist.Where(d => d.CreadoEn < desde).ToList();
        int? Cumplimiento(List<FilaDist> l) { var conLimite = l.Where(d => Atendido(d.Estado) && d.FechaLimite != null).ToList(); return Pct(conLimite.Count(d => ATiempo(d.AtendidoEn, d.FechaLimite)), conLimite.Count); }
        var porUnidad = actuales.GroupBy(d => d.UnidadDestinoId).Select(g =>
        {
            var atendidos = g.Where(d => Atendido(d.Estado)).ToList();
            var conLimite = atendidos.Where(d => d.FechaLimite != null).ToList();
            var dias = atendidos.Where(d => d.AtendidoEn != null).Select(d => (d.AtendidoEn!.Value - d.CreadoEn).TotalDays).ToList();
            var (cod, nom) = unidades.GetValueOrDefault(g.Key, ("?", "Unidad eliminada"));
            return new UnidadGestion(cod, nom, g.Count(), atendidos.Count, g.Count(d => !Atendido(d.Estado)), g.Count(d => Vencido(d.Estado, d.FechaLimite)),
                Pct(conLimite.Count(d => ATiempo(d.AtendidoEn, d.FechaLimite)), conLimite.Count), dias.Count == 0 ? null : Math.Round(dias.Average(), 1));
        }).OrderByDescending(u => u.Vencidos).ThenBy(u => u.EnPlazoPct ?? 101).ThenByDescending(u => u.Recibidos).ToList();

        // ── Flujos de aprobación: tiempo de cada paso ──
        var tareas = await db.FlujosTareas.AsNoTracking().Where(t => t.CreadaEn >= desde || t.Estado == EstadoTarea.Pendiente)
            .Select(t => new { Flujo = t.Instancia!.Nombre, t.PasoNombre, t.Estado, t.CreadaEn, t.AtendidaEn, t.Vence }).ToListAsync(ct);
        var cuellos = tareas.GroupBy(t => (t.Flujo, t.PasoNombre)).Select(g =>
        {
            var horas = g.Where(t => t.AtendidaEn != null && t.Estado != EstadoTarea.Cancelada).Select(t => (t.AtendidaEn!.Value - t.CreadaEn).TotalHours).ToList();
            var pend = g.Where(t => t.Estado == EstadoTarea.Pendiente).ToList();
            // Lo que sigue pendiente también pesa: su espera hasta hoy cuenta para el máximo.
            var espera = pend.Select(t => (ahora - t.CreadaEn).TotalHours).ToList();
            return new CuelloBotella(g.Key.Flujo, g.Key.PasoNombre, horas.Count, pend.Count, pend.Count(t => t.Vence is { } v && v < ahora),
                horas.Count == 0 ? null : Math.Round(horas.Average(), 1), horas.Concat(espera).DefaultIfEmpty().Max() is var m && m > 0 ? Math.Round(m, 1) : null);
        }).OrderByDescending(c => c.Vencidas).ThenByDescending(c => c.HorasPromedio ?? 0).ThenByDescending(c => c.Pendientes).Take(10).ToList();

        // ── Volumen y firma ──
        var docs = await db.Documentos.AsNoTracking().Where(d => d.CreadoEn >= antes && d.Estado != EstadoDocumento.Eliminado)
            .Select(d => new { d.CreadoEn, d.Soporte }).ToListAsync(ct);
        var firmas = await db.Firmas.AsNoTracking().Where(f => f.FirmadoEn >= antes).Select(f => f.FirmadoEn).ToListAsync(ct);
        var porMes = Enumerable.Range(0, meses).Select(i => desde.AddMonths(i)).Select(m =>
        {
            var fin = m.AddMonths(1);
            return new MesGestion(m.ToString("yyyy-MM"), docs.Count(d => d.CreadoEn >= m && d.CreadoEn < fin), firmas.Count(f => f >= m && f < fin),
                dist.Count(d => d.AtendidoEn >= m && d.AtendidoEn < fin), dist.Count(d => d.FechaLimite is { } l && l >= DateOnly.FromDateTime(m.UtcDateTime)
                    && l < DateOnly.FromDateTime(fin.UtcDateTime) && l < hoy && (!Atendido(d.Estado) || !ATiempo(d.AtendidoEn, d.FechaLimite))));
        }).ToList();

        // ── Solicitudes de información en plazo ──
        var sol = await db.Solicitudes.AsNoTracking().Where(s => s.RecibidaEn >= antes && s.RespondidaEn != null)
            .Select(s => new { s.RecibidaEn, s.RespondidaEn, s.Vence }).ToListAsync(ct);
        int? SolPlazo(bool actual) { var l = sol.Where(s => (s.RecibidaEn >= desde) == actual).ToList(); return Pct(l.Count(s => DateOnly.FromDateTime(s.RespondidaEn!.Value.UtcDateTime) <= s.Vence), l.Count); }

        // ── Uso y papel ──
        var activos = await db.Usuarios.CountAsync(u => u.Activo && u.UltimoIngreso >= ahora.AddDays(-30), ct);
        var totalUsuarios = await db.Usuarios.CountAsync(u => u.Activo, ct);
        var expAbiertos = await db.Expedientes.CountAsync(e => e.Estado == EstadoExpediente.Abierto, ct);
        var electronicos = await db.Documentos.AsNoTracking().Where(d => d.CreadoEn >= desde && d.Estado != EstadoDocumento.Eliminado && d.Soporte == "ELE").Select(d => d.Id).ToListAsync(ct);
        var totalPeriodo = docs.Count(d => d.CreadoEn >= desde);
        var versiones = await db.Versiones.AsNoTracking().Where(v => electronicos.Contains(v.DocumentoId)).Select(v => new { v.DocumentoId, v.Numero, v.Paginas }).ToListAsync(ct);
        long paginas = versiones.GroupBy(v => v.DocumentoId).Sum(g => (long)(g.MaxBy(v => v.Numero)!.Paginas ?? 1));
        // Un documento electrónico sin versiones (solo metadatos) cuenta como una hoja.
        paginas = Math.Max(paginas, electronicos.Count);
        var hojas = paginas;
        var papel = new AhorroPapel(electronicos.Count, Pct(electronicos.Count, totalPeriodo), paginas, hojas, Math.Round(hojas / HojasPorArbol, 2), Math.Round(hojas * LitrosPorHoja),
            Math.Round(hojas * Co2KgPorHoja, 1), Math.Round(hojas * ColonesPorHoja),
            new Dictionary<string, double> { ["hojasPorArbol"] = HojasPorArbol, ["litrosPorHoja"] = LitrosPorHoja, ["co2KgPorHoja"] = Co2KgPorHoja, ["colonesPorHoja"] = ColonesPorHoja });

        var docsAct = docs.Count(d => d.CreadoEn >= desde);
        var docsAnt = docs.Count(d => d.CreadoEn < desde);
        var firmasAct = firmas.Count(f => f >= desde);
        var vencAct = actuales.Count(d => Vencido(d.Estado, d.FechaLimite));
        var diasAct = actuales.Where(d => d.AtendidoEn != null).Select(d => (d.AtendidoEn!.Value - d.CreadoEn).TotalDays).ToList();
        var diasAnt = previas.Where(d => d.AtendidoEn != null).Select(d => (d.AtendidoEn!.Value - d.CreadoEn).TotalDays).ToList();
        var indicadores = new List<IndicadorGestion>
        {
            new("cumplimiento", "Trámites atendidos en plazo", Cumplimiento(actuales), Cumplimiento(previas), "%", true),
            new("dias", "Días promedio de atención", diasAct.Count == 0 ? null : Math.Round(diasAct.Average(), 1), diasAnt.Count == 0 ? null : Math.Round(diasAnt.Average(), 1), "días", false),
            new("vencidos", "Trámites vencidos sin atender", vencAct, null, "", false),
            new("solicitudes", "Solicitudes de información en plazo", SolPlazo(true), SolPlazo(false), "%", true),
            new("documentos", "Documentos registrados", docsAct, docsAnt, "", true),
            new("firmas", "Firmas digitales", firmasAct, firmas.Count - firmasAct, "", true),
            new("expedientes", "Expedientes abiertos", expAbiertos, null, "", true),
            new("uso", "Personas activas (30 días)", Pct(activos, totalUsuarios), null, "%", true),
        };
        var plazos = await PlazosHoyAsync(db, await parametros.EnteroAsync(ClavesParametro.EscalamientoDias, 3, ct), hoy, ct);
        return Results.Ok(new TableroGestion(meses, desde, ahora, indicadores, porUnidad, cuellos, porMes, papel, ahora, plazos));
    }

    /// <summary>
    /// Foto de hoy, sin importar el período: todos los trámites abiertos (pendientes o recibidos) de cada unidad por su fecha límite.
    /// Primero las unidades con más vencidos y mayor atraso.
    /// </summary>
    internal static async Task<List<PlazoUnidad>> PlazosHoyAsync(SgdiDbContext db, int diasGeneral, DateOnly hoy, CancellationToken ct)
    {
        var abiertas = await db.Distribuciones.AsNoTracking()
            .Where(d => d.Tipo == TipoDistribucion.Tramite && (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida))
            .Select(d => new { d.UnidadDestinoId, d.FechaLimite, d.Escalamiento }).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => new { u.Codigo, u.Nombre, u.DiasEscalamiento }, ct);
        var proximo = hoy.AddDays(3);
        return abiertas.GroupBy(d => d.UnidadDestinoId).Select(g =>
        {
            var u = unidades.GetValueOrDefault(g.Key);
            var vencidas = g.Where(d => d.FechaLimite < hoy).ToList();
            return new PlazoUnidad(u?.Codigo ?? "?", u?.Nombre ?? "Unidad eliminada", g.Count(), vencidas.Count, g.Count(d => d.FechaLimite == hoy),
                g.Count(d => d.FechaLimite > hoy && d.FechaLimite <= proximo), g.Count(d => d.FechaLimite > proximo), g.Count(d => d.FechaLimite == null),
                vencidas.Count(d => d.Escalamiento > 0), vencidas.Count == 0 ? null : vencidas.Max(d => hoy.DayNumber - d.FechaLimite!.Value.DayNumber),
                u?.DiasEscalamiento ?? diasGeneral);
        }).OrderByDescending(p => p.Vencidos).ThenByDescending(p => p.MayorAtraso ?? 0).ThenByDescending(p => p.VencenHoy + p.Proximos).ThenBy(p => p.Unidad).ToList();
    }
}
