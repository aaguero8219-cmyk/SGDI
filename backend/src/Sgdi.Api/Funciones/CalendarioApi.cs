using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record Vencimiento(string Clase, Guid Id, Guid? DocumentoId, string Codigo, string Titulo, DateOnly Fecha, string? Responsable, string Estado, string Enlace);

/// <summary>
/// Calendario de vencimientos: trámites y solicitudes de información abiertos con fecha límite, de la persona («mios») o de la
/// unidad a su cargo («unidad», jefatura o su suplente). Se puede descargar como .ics para el calendario personal.
/// </summary>
public static class CalendarioVencimientos
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/calendario").WithTags("Recepción y distribución").RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("/vencimientos", Listar);
        g.MapGet("/vencimientos.ics", Ics);
    }

    private static Guid? UnidadACargo(Solicitante sol, Guid? pedida)
    {
        var unidades = new List<Guid>();
        if (sol.UnidadId is { } propia && sol.Permisos.Contains(Permisos.DocumentosUnidad)) unidades.Add(propia);
        unidades.AddRange(sol.UnidadesSuplidas);
        return pedida is { } p ? (unidades.Contains(p) ? p : null) : unidades.Count > 0 ? unidades[0] : null;
    }

    public static async Task<(List<Vencimiento>? Lista, string? Error)> ConsultarAsync(SgdiDbContext db, Solicitante sol, string? ambito, Guid? unidadId,
        DateOnly desde, DateOnly hasta, CancellationToken ct)
    {
        var abiertas = db.Distribuciones.AsNoTracking().Where(d => d.Tipo == TipoDistribucion.Tramite && d.FechaLimite != null
            && d.FechaLimite >= desde && d.FechaLimite <= hasta && (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida)
            && d.Documento!.Estado != EstadoDocumento.Anulado);
        var solicitudes = db.Solicitudes.AsNoTracking().Where(s => (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite)
            && s.Vence >= desde && s.Vence <= hasta);
        if (ambito == "unidad")
        {
            if (UnidadACargo(sol, unidadId) is not { } u) return (null, "No tiene a cargo la correspondencia de una unidad.");
            // Lo dirigido a la unidad que ya se asignó a alguien se muestra una sola vez (por la asignación).
            abiertas = abiertas.Where(d => d.UnidadDestinoId == u && !db.Distribuciones.Any(h => h.OrigenId == d.Id && h.Asignacion
                && (h.Estado == EstadoDistribucion.Pendiente || h.Estado == EstadoDistribucion.Recibida)));
            solicitudes = solicitudes.Where(s => s.UnidadId == u);
        }
        else
        {
            var personas = sol.Suplidos.Append(sol.UsuarioId).ToList();
            abiertas = abiertas.Where(d => (d.UsuarioDestinoId != null && personas.Contains(d.UsuarioDestinoId.Value))
                || (d.UsuarioDestinoId == null && d.UnidadDestinoId == sol.UnidadId));
            solicitudes = solicitudes.Where(s => s.AsignadaA != null && personas.Contains(s.AsignadaA.Value));
        }
        var docs = await abiertas.OrderBy(d => d.FechaLimite).Take(500).Select(d => new
        {
            d.Id, d.DocumentoId, Codigo = d.Documento!.NumeroOficial ?? d.Documento.Codigo, d.Documento.Titulo, Fecha = d.FechaLimite!.Value,
            Responsable = d.UsuarioDestino != null ? d.UsuarioDestino.NombreCompleto : d.UnidadDestino!.Nombre, d.Estado,
        }).ToListAsync(ct);
        // Lo que la persona no puede ver (p. ej. restringido) aparece sin título.
        var ids = docs.Select(d => d.DocumentoId).Distinct().ToList();
        var visibles = (await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking().Where(d => ids.Contains(d.Id)), sol).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var lista = docs.Select(d => new Vencimiento("tramite", d.Id, d.DocumentoId, d.Codigo, visibles.Contains(d.DocumentoId) ? d.Titulo : "Documento de acceso reservado",
            d.Fecha, d.Responsable, d.Estado == EstadoDistribucion.Pendiente ? "Pendiente" : "Recibido", $"/documentos/{d.DocumentoId}")).ToList();
        if (sol.Permisos.Contains(Permisos.SolicitudesGestionar) || sol.Permisos.Contains(Permisos.SolicitudesAtender))
            lista.AddRange((await solicitudes.OrderBy(s => s.Vence).Take(200).Select(s => new { s.Id, s.Codigo, s.Asunto, s.Vence, s.Estado, s.AsignadaA }).ToListAsync(ct))
                .Select(s => new Vencimiento("solicitud", s.Id, null, s.Codigo, s.Asunto, s.Vence, null, s.Estado == EstadoSolicitud.Recibida ? "Recibida" : "En trámite",
                    $"/solicitudes/{s.Id}")));
        return (lista.OrderBy(v => v.Fecha).ThenBy(v => v.Codigo).ToList(), null);
    }

    private static async Task<IResult> Listar(string? mes, string? ambito, Guid? unidadId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        TimeProvider reloj, CancellationToken ct)
    {
        var hoy = RecepcionDistribucion.Hoy(reloj);
        var inicio = mes is { Length: 7 } && DateOnly.TryParseExact(mes + "-01", "yyyy-MM-dd", out var m) ? m : new DateOnly(hoy.Year, hoy.Month, 1);
        // La cuadrícula del mes empieza el lunes anterior y abarca 6 semanas.
        var desde = inicio.AddDays(-(((int)inicio.DayOfWeek + 6) % 7));
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (lista, error) = await ConsultarAsync(db, sol, ambito, unidadId, desde, desde.AddDays(41), ct);
        if (error is not null) return Respuestas.Error(error, 403);
        var vencidos = (await ConsultarAsync(db, sol, ambito, unidadId, hoy.AddYears(-1), hoy.AddDays(-1), ct)).Lista?.Count ?? 0;
        return Results.Ok(new { mes = inicio.ToString("yyyy-MM"), desde, hasta = desde.AddDays(41), hoy, vencidos, puedeUnidad = UnidadACargo(sol, null) is not null, items = lista });
    }

    /// <summary>
    /// Archivo .ics con los vencimientos desde hace 30 días hasta dentro de 6 meses. Por confidencialidad solo lleva el número del
    /// documento, no su título: el calendario personal puede sincronizarse fuera de la institución.
    /// </summary>
    private static async Task<IResult> Ics(string? ambito, Guid? unidadId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = RecepcionDistribucion.Hoy(reloj);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (lista, error) = await ConsultarAsync(db, sol, ambito, unidadId, hoy.AddDays(-30), hoy.AddMonths(6), ct);
        if (error is not null) return Respuestas.Error(error, 403);
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        return Results.File(Encoding.UTF8.GetBytes(Generar(lista!, sistema, url, reloj.GetUtcNow())), "text/calendar; charset=utf-8", $"vencimientos-{hoy:yyyyMMdd}.ics");
    }

    public static string Generar(IEnumerable<Vencimiento> lista, string sistema, string? url, DateTimeOffset ahora)
    {
        var sb = new StringBuilder();
        void L(string s)
        {
            // Líneas de hasta 75 octetos (RFC 5545), continuadas con un espacio.
            var bytes = Encoding.UTF8.GetBytes(s);
            if (bytes.Length <= 75) { sb.Append(s).Append("\r\n"); return; }
            var actual = new StringBuilder();
            var largo = 0;
            foreach (var ch in s.EnumerateRunes())
            {
                var n = ch.Utf8SequenceLength;
                if (largo + n > 74) { sb.Append(actual).Append("\r\n "); actual.Clear(); largo = 0; }
                actual.Append(ch); largo += n;
            }
            sb.Append(actual).Append("\r\n");
        }
        static string E(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r", "").Replace("\n", "\\n");
        L("BEGIN:VCALENDAR"); L("VERSION:2.0"); L($"PRODID:-//{E(sistema)}//Vencimientos//ES"); L("CALSCALE:GREGORIAN"); L("METHOD:PUBLISH");
        L($"X-WR-CALNAME:{E(sistema)} · vencimientos");
        foreach (var v in lista)
        {
            L("BEGIN:VEVENT");
            L($"UID:{v.Clase}-{v.Id}@sgdi");
            L($"DTSTAMP:{ahora.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}");
            L($"DTSTART;VALUE=DATE:{v.Fecha:yyyyMMdd}");
            L($"DTEND;VALUE=DATE:{v.Fecha.AddDays(1):yyyyMMdd}");
            L($"SUMMARY:{E((v.Clase == "solicitud" ? "Vence solicitud " : "Vence trámite ") + v.Codigo)}");
            if (url is not null) L($"URL:{url}{v.Enlace}");
            L($"DESCRIPTION:{E((v.Responsable is null ? "" : "A cargo de " + v.Responsable + ". ") + "Ábralo en " + sistema + " para ver el detalle.")}");
            L("TRANSP:TRANSPARENT");
            L("BEGIN:VALARM"); L("ACTION:DISPLAY"); L("TRIGGER:-P1D"); L($"DESCRIPTION:{E("Mañana vence " + v.Codigo)}"); L("END:VALARM");
            L("END:VEVENT");
        }
        L("END:VCALENDAR");
        return sb.ToString();
    }
}
