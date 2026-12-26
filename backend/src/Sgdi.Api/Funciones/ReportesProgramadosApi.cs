using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Privacidad;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record NuevoReporteProgramado([Required, MaxLength(30)] string Seccion, FrecuenciaReporte Frecuencia);

/// <summary>
/// Reportes programados: cada persona con permiso de reportes elige secciones del resumen y las recibe por correo en CSV cada
/// lunes (semanal) o el primer día hábil del mes (mensual). Si pierde el permiso o se desactiva, deja de recibirlos.
/// </summary>
public static class ReportesProgramadosApi
{
    private static readonly Dictionary<string, string> Nombres = new()
    {
        ["documentos"] = "Documentos por mes", ["tipos"] = "Documentos por tipo", ["niveles"] = "Documentos por nivel de acceso", ["unidades"] = "Documentos por unidad",
        ["fases"] = "Expedientes por fase", ["prestamos"] = "Préstamos", ["distribucion"] = "Distribución y tiempos de atención", ["productores"] = "Productores documentales",
        ["solicitudes"] = "Estadística de solicitudes de información",
    };

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/reportes/programados").WithTags("Reportes").RequierePermiso(Permisos.ReportesVer);
        g.MapGet("", Listar);
        g.MapPost("", Crear);
        g.MapDelete("/{id:guid}", Quitar);
        g.MapPost("/{id:guid}/enviar", EnviarAhora);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var filas = await db.ReportesProgramados.AsNoTracking().Where(r => r.UsuarioId == yo).OrderBy(r => r.Seccion).ToListAsync(ct);
        return Results.Ok(new
        {
            secciones = Nombres.Select(n => new { codigo = n.Key, nombre = n.Value }),
            filas = filas.Select(r => new { r.Id, r.Seccion, nombre = Nombres.GetValueOrDefault(r.Seccion, r.Seccion), r.Frecuencia, r.Activo, r.UltimoEnvio, r.UltimoError }),
        });
    }

    private static async Task<IResult> Crear(NuevoReporteProgramado s, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (!Nombres.ContainsKey(s.Seccion)) return Respuestas.Validacion("seccion", "Reporte desconocido.");
        var yo = http.User.IdObligatorio();
        if (await db.ReportesProgramados.AnyAsync(r => r.UsuarioId == yo && r.Seccion == s.Seccion, ct)) return Respuestas.Error("Ya tiene programado ese reporte.", 409);
        if (await db.ReportesProgramados.CountAsync(r => r.UsuarioId == yo, ct) >= 20) return Respuestas.Error("Puede programar hasta 20 reportes.", 409);
        var r = new ReporteProgramado { UsuarioId = yo, Seccion = s.Seccion, Frecuencia = s.Frecuencia, CreadoEn = reloj.GetUtcNow() };
        db.ReportesProgramados.Add(r);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { r.Id });
    }

    private static async Task<IResult> Quitar(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var r = await db.ReportesProgramados.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (r is null) return Results.NotFound();
        db.ReportesProgramados.Remove(r);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EnviarAhora(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var r = await db.ReportesProgramados.FirstOrDefaultAsync(x => x.Id == id && x.UsuarioId == yo, ct);
        if (r is null) return Results.NotFound();
        var error = await EnviarAsync(http.RequestServices, r, ct);
        return error is null ? Results.NoContent() : Respuestas.Error(error, 503);
    }

    private static async Task<byte[]?> CsvAsync(IServiceProvider sp, string seccion, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        if (seccion != "solicitudes") return await BusquedaReportes.CsvAsync(seccion, db, reloj, 12, ct);
        var anio = (await SolicitudesApi.HoyAsync(sp.GetRequiredService<IServicioParametros>(), reloj, ct)).Year;
        var e = await SolicitudesApi.EstadisticaAsync(db, anio, ct);
        string[] campos = ["anio", "tipo", "recibidas", "atendidas", "rechazadas", "desistidas", "abiertas", "en_plazo", "fuera_de_plazo", "prorrogas", "prevenciones", "promedio_dias_habiles"];
        return DatosAbiertosApi.Csv(campos, e.PorTipo.Append(e.Total).Select(t => new object?[] { anio, t.Tipo, t.Recibidas, t.Atendidas, t.Rechazadas, t.Desistidas, t.Abiertas,
            t.EnPlazo, t.FueraDePlazo, t.Prorrogas, t.Prevenciones, t.PromedioDiasHabiles }));
    }

    /// <summary>Envía el reporte; devuelve el error, o null si salió.</summary>
    private static async Task<string?> EnviarAsync(IServiceProvider sp, ReporteProgramado r, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var correo = sp.GetRequiredService<IProveedorCorreo>();
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        var hoy = await SolicitudesApi.HoyAsync(parametros, reloj, ct);
        var ahora = reloj.GetUtcNow();
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == r.UsuarioId)
            .Select(x => new { x.Correo, x.NombreCompleto, x.Activo,
                permiso = x.Roles.Any(ro => (ro.VigenteHasta == null || ro.VigenteHasta > ahora) && ro.Rol!.Activo && ro.Rol.Permisos.Any(p => p.PermisoCodigo == Permisos.ReportesVer)) })
            .FirstOrDefaultAsync(ct);
        string? error = null;
        if (u is null || !u.Activo || !u.permiso) { r.Activo = false; error = "La persona ya no tiene permiso para ver reportes."; }
        else if (string.IsNullOrWhiteSpace(u.Correo)) error = "La persona no tiene correo registrado.";
        else if (!correo.Configurado) error = "El servicio de correo no está configurado.";
        else
        {
            try
            {
                var csv = await CsvAsync(sp, r.Seccion, ct) ?? [];
                var nombre = Nombres.GetValueOrDefault(r.Seccion, r.Seccion);
                var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
                var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
                string E(string s) => WebUtility.HtmlEncode(s);
                var periodo = r.Frecuencia == FrecuenciaReporte.Semanal ? "semanal" : "mensual";
                var html = $"<p>Hola {E(u.NombreCompleto)}:</p><p>Adjunto encontrará el reporte {periodo} <b>{E(nombre)}</b> al {hoy:dd/MM/yyyy}, en CSV (se abre con Excel).</p>" +
                    $"<p>Puede cambiar o quitar sus reportes programados en {E(sistema)}, en Reportes.</p><p>{E(empresa)}</p>";
                var texto = $"Hola {u.NombreCompleto}:\n\nAdjunto el reporte {periodo} «{nombre}» al {hoy:dd/MM/yyyy}, en CSV.\n\nPuede cambiar o quitar sus reportes programados en {sistema}, en Reportes.";
                await correo.EnviarAsync(new MensajeCorreo(u.Correo.Trim(), u.NombreCompleto, $"Reporte {periodo}: {nombre}", html, texto,
                    [new AdjuntoCorreo($"{r.Seccion}-{hoy:yyyy-MM-dd}.csv", "text/csv", csv)], Etiquetas: ["sgdi", "reporte.programado"]),
                    await parametros.TextoAsync(ClavesParametro.CorreoRemitenteNombre, ct) ?? sistema, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { error = "No se pudo enviar: " + ex.Message; }
        }
        r.UltimoEnvio = hoy;
        r.UltimoError = error is null ? null : error[..Math.Min(error.Length, 500)];
        await db.SaveChangesAsync(ct);
        return error;
    }

    /// <summary>Envía los reportes que tocan: semanales el lunes, mensuales el primer día hábil del mes, desde las 6:00. Lo llama la tarea periódica.</summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        if (reloj.GetUtcNow().ToOffset(TimeSpan.FromHours(-6)).Hour < 6) return;
        var hoy = await SolicitudesApi.HoyAsync(sp.GetRequiredService<IServicioParametros>(), reloj, ct);
        var lunes = hoy.AddDays(-(((int)hoy.DayOfWeek + 6) % 7));
        var mes = new DateOnly(hoy.Year, hoy.Month, 1);
        var pendientes = await db.ReportesProgramados.Where(r => r.Activo && (r.UltimoEnvio == null
            || (r.Frecuencia == FrecuenciaReporte.Semanal && r.UltimoEnvio < lunes) || (r.Frecuencia == FrecuenciaReporte.Mensual && r.UltimoEnvio < mes)))
            .Take(100).ToListAsync(ct);
        foreach (var r in pendientes) await EnviarAsync(sp, r, ct);
    }
}
