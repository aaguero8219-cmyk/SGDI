using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>Cifras de una unidad en el período del informe: lo que llegó, lo atendido y cómo está hoy.</summary>
public sealed record CifrasUnidad(int Recibidos, int Atendidos, int? EnPlazoPct, int Abiertos, int Vencidos, int PorVencer, int? MayorAtraso, int Escalados)
{
    public bool SinMovimiento => Recibidos == 0 && Atendidos == 0 && Abiertos == 0;
}

/// <summary>
/// Informe periódico a las jefaturas (semanal o mensual, según el parámetro): por cada unidad, lo recibido y atendido en el
/// período, el cumplimiento de plazos y lo que hoy está vencido o por vencer. Va a la campana y, con la categoría «Resumen»
/// activa, por correo. Solo cifras: no menciona documentos. Corre con el resumen diario y una sola vez por período.
/// </summary>
public static class InformeJefaturas
{
    public const string Codigo = "informe-jefaturas";
    private static readonly string[] Dias = ["lunes", "martes", "miércoles", "jueves", "viernes"];

    /// <summary>¿Toca hoy? Semanal: el día elegido. Mensual: el primer día hábil del mes (el día 1 si se cuenta en naturales).</summary>
    public static bool Toca(string frecuencia, string dia, DateOnly hoy, DateOnly? ultimo, IReadOnlyCollection<Feriado>? feriados)
    {
        if (frecuencia == "semanal")
        {
            var i = Array.IndexOf(Dias, dia);
            var elegido = (DayOfWeek)((i < 0 ? 0 : i) + 1);
            return hoy.DayOfWeek == elegido && (ultimo is null || hoy.DayNumber - ultimo.Value.DayNumber >= 6);
        }
        if (frecuencia == "mensual")
        {
            var primero = new DateOnly(hoy.Year, hoy.Month, 1);
            if (feriados is not null) while (!CalendarioHabil.EsHabil(primero, feriados)) primero = primero.AddDays(1);
            return hoy == primero && (ultimo is null || ultimo.Value.Year != hoy.Year || ultimo.Value.Month != hoy.Month);
        }
        return false;
    }

    /// <summary>Período que cubre: la semana anterior (7 días) o el mes anterior completo.</summary>
    public static (DateOnly Desde, DateOnly Hasta) Periodo(string frecuencia, DateOnly hoy)
        => frecuencia == "mensual"
            ? (new DateOnly(hoy.Year, hoy.Month, 1).AddMonths(-1), new DateOnly(hoy.Year, hoy.Month, 1).AddDays(-1))
            : (hoy.AddDays(-7), hoy.AddDays(-1));

    public static async Task<int> EnviarSiTocaAsync(SgdiDbContext db, ServicioNotificaciones avisos, ServicioPermisos permisos, IServicioParametros parametros,
        DateOnly hoy, IReadOnlyCollection<Feriado>? feriados, bool forzar, CancellationToken ct)
    {
        var frecuencia = (await parametros.TextoAsync(ClavesParametro.InformeJefaturas, ct) ?? "semanal").Trim().ToLowerInvariant();
        if (frecuencia is not ("semanal" or "mensual")) return 0;
        var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
        var ultimo = tarea is null ? (DateOnly?)null : DateOnly.FromDateTime(tarea.UltimaEjecucion.UtcDateTime);
        if (!forzar && !Toca(frecuencia, (await parametros.TextoAsync(ClavesParametro.InformeDiaSemana, ct) ?? "lunes").Trim().ToLowerInvariant(), hoy, ultimo, feriados))
            return 0;
        if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
        tarea.UltimaEjecucion = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return await EnviarAsync(db, avisos, permisos, frecuencia, hoy, feriados, ct, parametros);
    }

    /// <summary>Envía el informe a las jefaturas de cada unidad con movimiento. Devuelve cuántos avisos se crearon.</summary>
    public static async Task<int> EnviarAsync(SgdiDbContext db, ServicioNotificaciones avisos, ServicioPermisos permisos, string frecuencia, DateOnly hoy,
        IReadOnlyCollection<Feriado>? feriados, CancellationToken ct, IServicioParametros? parametros = null)
    {
        var (desde, hasta) = Periodo(frecuencia, hoy);
        var cifras = await CifrasAsync(db, desde, hasta, hoy, feriados, ct);
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        var personas = await db.Usuarios.AsNoTracking().Where(u => u.Activo && u.UnidadId != null).Select(u => new { u.Id, Unidad = u.UnidadId!.Value }).ToListAsync(ct);
        var creados = 0;
        foreach (var (unidad, c) in cifras)
        {
            if (c.SinMovimiento || !unidades.TryGetValue(unidad, out var nombre)) continue;
            var jefaturas = new List<Guid>();
            foreach (var p in personas.Where(p => p.Unidad == unidad))
                if ((await permisos.EstadoAsync(p.Id, ct)).Permisos.Contains(Permisos.DocumentosUnidad)) jefaturas.Add(p.Id);
            if (jefaturas.Count == 0) continue;
            var aviso = Aviso(nombre, frecuencia, desde, hasta, c);
            // Con el informe en PDF (cifras comparadas con el período anterior y carga por persona), para reenviarlo o archivarlo.
            if (parametros is not null && await InformesUnidad.ArmarAsync(db, parametros, unidad, desde, hasta, hoy, ct) is { } inf)
            {
                var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
                aviso = aviso with { Adjunto = new AdjuntoCorreo(InformesUnidad.NombreArchivo(inf, desde, hasta) + ".pdf", "application/pdf",
                    InformesUnidad.Pdf(empresa, inf.Titulo, inf.Rango, inf.Filas, inf.Carga, DateTimeOffset.UtcNow)) };
            }
            await avisos.AGrupoAsync(jefaturas, aviso, null, ct);
            creados += jefaturas.Count;
        }
        return creados;
    }

    public static Aviso Aviso(string unidad, string frecuencia, DateOnly desde, DateOnly hasta, CifrasUnidad c)
    {
        var periodo = frecuencia == "mensual" ? "mensual" : "semanal";
        var rango = $"del {desde:dd/MM} al {hasta:dd/MM/yyyy}";
        var partes = new List<string>
        {
            $"Del período: {c.Recibidos} recibido(s), {c.Atendidos} atendido(s)" + (c.EnPlazoPct is { } p ? $", {p} % en plazo" : ""),
            $"Hoy: {c.Abiertos} abierto(s), {c.Vencidos} vencido(s), {c.PorVencer} por vencer en 3 días" + (c.MayorAtraso is { } m ? $"; el más atrasado lleva {m} día(s)" : ""),
        };
        if (c.Escalados > 0) partes.Add($"{c.Escalados} vencido(s) ya escalado(s)");
        var texto = string.Join(". ", partes) + ".";
        return new Aviso("resumen.unidad", $"Informe {periodo} de {unidad}", texto, "/explorador", Datos: new Dictionary<string, string?>
        {
            ["unidad"] = unidad, ["periodo"] = rango, ["frecuencia"] = periodo, ["recibidos"] = c.Recibidos.ToString(), ["atendidos"] = c.Atendidos.ToString(),
            ["en_plazo"] = c.EnPlazoPct is { } q ? $"{q} %" : "—", ["abiertos"] = c.Abiertos.ToString(), ["vencidos"] = c.Vencidos.ToString(),
            ["por_vencer"] = c.PorVencer.ToString(), ["detalle"] = texto,
        });
    }

    /// <summary>Cifras de trámites por unidad destino (sin contar dos veces lo de la unidad que ya se asignó a alguien).</summary>
    public static async Task<Dictionary<Guid, CifrasUnidad>> CifrasAsync(SgdiDbContext db, DateOnly desde, DateOnly hasta, DateOnly hoy,
        IReadOnlyCollection<Feriado>? feriados, CancellationToken ct)
    {
        var inicio = new DateTimeOffset(desde.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var fin = new DateTimeOffset(hasta.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var filas = await db.Distribuciones.AsNoTracking()
            .Where(d => d.Tipo == TipoDistribucion.Tramite
                && ((d.CreadoEn >= inicio && d.CreadoEn < fin) || (d.AtendidoEn >= inicio && d.AtendidoEn < fin)
                    || d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida)
                && !(d.UsuarioDestinoId == null && db.Distribuciones.Any(a => a.OrigenId == d.Id && a.Estado != EstadoDistribucion.Devuelta)))
            .Select(d => new { d.UnidadDestinoId, d.CreadoEn, d.AtendidoEn, d.FechaLimite, d.Estado, d.Escalamiento }).ToListAsync(ct);
        var porVencer = CalendarioHabil.Mas(hoy, 3, feriados);
        return filas.GroupBy(f => f.UnidadDestinoId).ToDictionary(g => g.Key, g =>
        {
            var abiertas = g.Where(f => f.Estado is EstadoDistribucion.Pendiente or EstadoDistribucion.Recibida).ToList();
            var vencidas = abiertas.Where(f => f.FechaLimite < hoy).ToList();
            var atendidas = g.Where(f => f.Estado == EstadoDistribucion.Atendida && f.AtendidoEn >= inicio && f.AtendidoEn < fin).ToList();
            var conLimite = atendidas.Where(f => f.FechaLimite != null).ToList();
            int? pct = conLimite.Count == 0 ? null
                : (int)Math.Round(100.0 * conLimite.Count(f => DateOnly.FromDateTime(f.AtendidoEn!.Value.UtcDateTime) <= f.FechaLimite) / conLimite.Count);
            return new CifrasUnidad(g.Count(f => f.CreadoEn >= inicio && f.CreadoEn < fin), atendidas.Count, pct, abiertas.Count, vencidas.Count,
                abiertas.Count(f => f.FechaLimite >= hoy && f.FechaLimite <= porVencer),
                vencidas.Count == 0 ? null : vencidas.Max(f => -CalendarioHabil.Dias(hoy, f.FechaLimite!.Value, feriados)), vencidas.Count(f => f.Escalamiento > 0));
        });
    }
}
