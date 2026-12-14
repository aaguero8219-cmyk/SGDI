using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record CifraMesDto(string Mes, int Recibidas, int Respondidas);
public sealed record CifraTipoDto(string Tipo, int Total, int Plazo);
public sealed record CifrasTransparenciaDto(int Anio, int Recibidas, int Respondidas, int EnTramite, int? ConcedidasPct, int? EnPlazoPct, double? PromedioDiasHabiles,
    int DelPortal, IReadOnlyList<CifraMesDto> PorMes, IReadOnlyList<CifraTipoDto> PorTipo, bool ArchivoActivo, int SeriesPublicadas, int ExpedientesPublicados,
    DateTimeOffset Actualizado);

/// <summary>
/// Cifras públicas de transparencia para la portada del portal: solo agregados (conteos, porcentajes y promedios), nunca datos de
/// personas ni asuntos. Se calculan como mucho cada 10 minutos para no cargar la base con cada visita.
/// </summary>
public static class TransparenciaPublicaApi
{
    private static readonly SemaphoreSlim Candado = new(1, 1);
    private static (DateTimeOffset Hasta, CifrasTransparenciaDto Datos)? cache;

    public static void Mapear(IEndpointRouteBuilder app) =>
        app.MapGet("/api/publico/transparencia", Obtener).WithTags("Portal de consulta").AllowAnonymous();

    private static async Task<IResult> Obtener(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        if (cache is { } c && c.Hasta > ahora) return Results.Ok(c.Datos);
        await Candado.WaitAsync(ct);
        try
        {
            if (cache is { } c2 && c2.Hasta > ahora) return Results.Ok(c2.Datos);
            var datos = await CalcularAsync(db, parametros, reloj, ct);
            cache = (ahora.AddMinutes(10), datos);
            return Results.Ok(datos);
        }
        finally { Candado.Release(); }
    }

    private static async Task<CifrasTransparenciaDto> CalcularAsync(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var zona = await SolicitudesApi.ZonaAsync(parametros, ct);
        var hoy = await SolicitudesApi.HoyAsync(parametros, reloj, ct);
        DateOnly Local(DateTimeOffset f) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(f, zona).DateTime);

        // Los últimos 12 meses completos más el actual; el año en curso sale de ahí mismo.
        var primerMes = new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-11);
        var desde = new DateTimeOffset(primerMes.ToDateTime(TimeOnly.MinValue), zona.GetUtcOffset(primerMes.ToDateTime(TimeOnly.MinValue))).ToUniversalTime();
        // primerMes siempre cae en enero del año en curso o antes: cubre también las cifras del año.
        var filas = await db.Solicitudes.AsNoTracking().Where(s => s.RecibidaEn >= desde || s.RespondidaEn >= desde)
            .Select(s => new { s.Tipo, s.Estado, s.Resultado, s.RecibidaEn, s.RespondidaEn, s.Vence, Portal = s.CuentaCiudadanaId != null }).ToListAsync(ct);
        var enTramite = await db.Solicitudes.CountAsync(s => s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite, ct);
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);

        var delAnio = filas.Where(f => Local(f.RecibidaEn).Year == hoy.Year).ToList();
        var respondidas = filas.Where(f => f.RespondidaEn is { } r && Local(r).Year == hoy.Year
            && (f.Estado == EstadoSolicitud.Atendida || f.Estado == EstadoSolicitud.Rechazada)).ToList();
        int? Pct(int parte, int total) => total == 0 ? null : (int)Math.Round(100.0 * parte / total);
        var concedidas = respondidas.Count(f => f.Resultado is ResultadoSolicitud.Concedida or ResultadoSolicitud.Parcial);
        var enPlazo = respondidas.Count(f => Local(f.RespondidaEn!.Value) <= f.Vence);
        double? promedio = respondidas.Count == 0 ? null
            : Math.Round(respondidas.Average(f => Math.Max(0, CalendarioHabil.Restantes(Local(f.RecibidaEn), Local(f.RespondidaEn!.Value), feriados))), 1);

        var meses = Enumerable.Range(0, 12).Select(i => primerMes.AddMonths(i)).ToList();
        var porMes = meses.Select(m => new CifraMesDto($"{m:yyyy-MM}",
            filas.Count(f => Local(f.RecibidaEn) is var d && d.Year == m.Year && d.Month == m.Month),
            filas.Count(f => f.RespondidaEn is { } r && Local(r) is var d && d.Year == m.Year && d.Month == m.Month
                && (f.Estado == EstadoSolicitud.Atendida || f.Estado == EstadoSolicitud.Rechazada)))).ToList();
        var porTipo = new List<CifraTipoDto>();
        foreach (var t in Enum.GetValues<TipoSolicitud>())
            porTipo.Add(new CifraTipoDto(t.ToString(), delAnio.Count(f => f.Tipo == t), await SolicitudesApi.PlazoAsync(t, parametros, ct)));

        var archivoActivo = await parametros.BooleanoAsync(ClavesParametro.PortalActivo, false, ct);
        int series = 0, expedientes = 0;
        if (archivoActivo)
        {
            var publicadas = await db.Descripciones.AsNoTracking().Where(d => d.Publicada).Select(d => d.Nivel).ToListAsync(ct);
            series = publicadas.Count(n => n is NivelDescripcion.Serie or NivelDescripcion.Subserie);
            expedientes = publicadas.Count(n => n == NivelDescripcion.Expediente);
        }

        return new CifrasTransparenciaDto(hoy.Year, delAnio.Count, respondidas.Count, enTramite, Pct(concedidas, respondidas.Count), Pct(enPlazo, respondidas.Count),
            promedio, delAnio.Count(f => f.Portal), porMes, porTipo, archivoActivo, series, expedientes, reloj.GetUtcNow());
    }
}
