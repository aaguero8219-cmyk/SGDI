using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record ResumenElementoDto(string Clave, string Tipo, Guid Id, string Titulo, string? Detalle, string? Enlace, DateTimeOffset Fecha, DateOnly? Vence,
    string? Urgencia, bool PuedeRecibir, bool Obligatorio);
public sealed record ResumenGrupoDto(string Codigo, string Nombre, string Clase, string? Color, int Total, int Vencidos, int PorVencer, IReadOnlyList<ResumenElementoDto> Elementos);
public sealed record ResumenIngresoDto(int Avisos, int Pendientes, int Vencidos, DateTimeOffset? UltimoIngreso, DateTimeOffset? MasReciente, IReadOnlyList<ResumenGrupoDto> Grupos);
public sealed record ResumenPosponer([Required, MaxLength(60)] string Clave);
public sealed record ResumenVistos([MaxLength(200)] Guid[] Ids);

/// <summary>
/// Resumen al ingresar: reúne en una sola vista los pendientes reales de la persona (trámites de su bandeja, borradores por
/// revisar o firmar, tareas de flujo, solicitudes de información y préstamos vencidos) y sus avisos sin leer, agrupados y
/// ordenados por urgencia. Los avisos se marcan como vistos (queda constancia en la bitácora); los pendientes solo salen al
/// atenderse o se posponen hasta el día siguiente.
/// </summary>
public static class ResumenIngresoApi
{
    private const int PorGrupo = 50;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/resumen-ingreso").WithTags("Resumen al ingresar").RequireAuthorization();
        g.MapGet("/", Obtener);
        g.MapPost("/posponer", Posponer);
        g.MapPost("/vistos", Vistos);
    }

    private static async Task<DateOnly> HoyAsync(IServicioParametros p, TimeProvider reloj, CancellationToken ct) => await SolicitudesApi.HoyAsync(p, reloj, ct);

    private static string? Urgencia(DateOnly? vence, DateOnly hoy) => vence is not { } v ? null : v < hoy ? "vencido" : v == hoy ? "hoy" : v <= hoy.AddDays(2) ? "pronto" : null;

    private static async Task<IResult> Obtener(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var ahora = reloj.GetUtcNow();
        var hoy = await HoyAsync(parametros, reloj, ct);
        var pospuestos = (await db.Pospuestos.AsNoTracking().Where(p => p.UsuarioId == yo && p.Hasta > ahora).Select(p => p.Clave).ToListAsync(ct)).ToHashSet();
        var grupos = new List<ResumenGrupoDto>();

        void Agregar(string codigo, string nombre, string clase, string? color, List<ResumenElementoDto> todos)
        {
            var visibles = todos.Where(e => !pospuestos.Contains(e.Clave)).ToList();
            if (visibles.Count == 0) return;
            var orden = visibles.OrderBy(e => e.Urgencia switch { "vencido" => 0, "hoy" => 1, "pronto" => 2, _ => 3 }).ThenBy(e => e.Vence ?? DateOnly.MaxValue)
                .ThenByDescending(e => e.Fecha).ToList();
            grupos.Add(new ResumenGrupoDto(codigo, nombre, clase, color, visibles.Count, visibles.Count(e => e.Urgencia == "vencido"),
                visibles.Count(e => e.Urgencia is "hoy" or "pronto"), orden.Take(PorGrupo).ToList()));
        }

        // ── Pendientes: requieren acción ──
        if (sol.Permisos.Contains(Permisos.DocumentosVer))
        {
            var dist = await RecepcionDistribucion.Mias(db, sol).Where(d => d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida)
                .OrderByDescending(d => d.CreadoEn).Take(300)
                .Select(d => new { d.Id, d.DocumentoId, d.Documento!.Codigo, d.Documento.Titulo, d.Documento.Remitente, d.Tipo, d.Estado, d.FechaLimite, d.CreadoEn, d.Instruccion,
                    Envia = d.Remitente != null ? d.Remitente.NombreCompleto : null }).ToListAsync(ct);
            Agregar("bandeja", "Documentos recibidos", "accion", "#1e4fd8", dist.Where(d => d.Tipo == TipoDistribucion.Tramite).Select(d => new ResumenElementoDto(
                "distribucion:" + d.Id, "distribucion", d.Id, $"{d.Codigo} · {d.Titulo}",
                string.Join(" · ", new[] { d.Remitente ?? d.Envia, d.Instruccion, d.Estado == EstadoDistribucion.Pendiente ? "sin acuse de recibo" : "recibido, por atender" }.Where(x => !string.IsNullOrWhiteSpace(x))),
                $"/documentos/{d.DocumentoId}", d.CreadoEn, d.FechaLimite, Urgencia(d.FechaLimite, hoy), d.Estado == EstadoDistribucion.Pendiente, false)).ToList());
            Agregar("copias", "Copias para su conocimiento", "conocimiento", "#0d7680", dist.Where(d => d.Tipo == TipoDistribucion.Copia && d.Estado == EstadoDistribucion.Pendiente)
                .Select(d => new ResumenElementoDto("distribucion:" + d.Id, "distribucion", d.Id, $"{d.Codigo} · {d.Titulo}", d.Remitente ?? d.Envia,
                    $"/documentos/{d.DocumentoId}", d.CreadoEn, null, null, true, false)).ToList());

            var tareas = await FlujosApi.MiasQuery(db, sol).AsNoTracking().OrderBy(t => t.CreadaEn).Take(200)
                .Select(t => new { t.Id, t.PasoNombre, t.CreadaEn, t.Vence, Flujo = t.Instancia!.Nombre,
                    Doc = db.Documentos.Where(d => d.Id == t.Instancia.DocumentoId).Select(d => d.Codigo + " · " + d.Titulo).FirstOrDefault() }).ToListAsync(ct);
            Agregar("tareas", "Tareas de flujo", "accion", "#0d7680", tareas.Select(t =>
            {
                DateOnly? v = t.Vence is { } x ? DateOnly.FromDateTime(x.UtcDateTime) : null;
                return new ResumenElementoDto("tarea:" + t.Id, "tarea", t.Id, $"{t.PasoNombre}: {t.Doc}", t.Flujo, "/tareas", t.CreadaEn, v, Urgencia(v, hoy), false, false);
            }).ToList());
        }

        var borradores = await db.Borradores.AsNoTracking()
            .Where(b => (b.Estado == EstadoBorrador.EnRevision && b.RevisorId == yo) || (b.Estado == EstadoBorrador.Aprobado && (b.FirmanteId ?? b.AutorId) == yo))
            .OrderBy(b => b.ModificadoEn ?? b.CreadoEn).Take(200)
            .Select(b => new { b.Id, b.Titulo, b.Estado, b.TipoDocumental, Fecha = b.ModificadoEn ?? b.CreadoEn, Autor = b.Autor != null ? b.Autor.NombreCompleto : null }).ToListAsync(ct);
        Agregar("revisar", "Borradores por revisar", "accion", "#6d4bd8", borradores.Where(b => b.Estado == EstadoBorrador.EnRevision).Select(b => new ResumenElementoDto(
            "borrador:" + b.Id, "borrador", b.Id, b.Titulo, $"{b.TipoDocumental} · de {b.Autor}", $"/redactar/{b.Id}", b.Fecha, null,
            ahora - b.Fecha > TimeSpan.FromDays(3) ? "pronto" : null, false, false)).ToList());
        Agregar("firmar", "Documentos por firmar", "accion", "#6d4bd8", borradores.Where(b => b.Estado == EstadoBorrador.Aprobado).Select(b => new ResumenElementoDto(
            "borrador:" + b.Id, "borrador", b.Id, b.Titulo, $"{b.TipoDocumental} · aprobado, listo para firma", $"/redactar/{b.Id}", b.Fecha, null,
            ahora - b.Fecha > TimeSpan.FromDays(2) ? "pronto" : null, false, false)).ToList());

        if (sol.Permisos.Contains(Permisos.SolicitudesGestionar) || sol.Permisos.Contains(Permisos.SolicitudesAtender))
        {
            var gestiona = sol.Permisos.Contains(Permisos.SolicitudesGestionar);
            var sols = await db.Solicitudes.AsNoTracking()
                .Where(s => (s.Estado == EstadoSolicitud.Recibida || s.Estado == EstadoSolicitud.EnTramite)
                    && (s.AsignadaA == yo || (sol.UnidadId != null && s.UnidadId == sol.UnidadId) || (gestiona && s.Estado == EstadoSolicitud.Recibida)))
                .OrderBy(s => s.Vence).Take(200)
                .Select(s => new { s.Id, s.Codigo, s.Asunto, s.Estado, s.Vence, s.RecibidaEn, s.SolicitanteNombre, Portal = s.CuentaCiudadanaId != null }).ToListAsync(ct);
            Agregar("solicitudes", "Solicitudes de información", "accion", "#126f50", sols.Select(s => new ResumenElementoDto("solicitud:" + s.Id, "solicitud", s.Id,
                $"{s.Codigo} · {s.Asunto}", $"{s.SolicitanteNombre}{(s.Portal ? " · portal ciudadano" : "")}{(s.Estado == EstadoSolicitud.Recibida ? " · sin asignar" : "")}",
                $"/solicitudes/{s.Id}", s.RecibidaEn, s.Vence, Urgencia(s.Vence, hoy), false, false)).ToList());
        }

        var prestamos = await db.Prestamos.AsNoTracking()
            .Where(p => p.SolicitanteId == yo && (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital))
                && p.VenceEn != null && p.VenceEn < ahora.AddDays(2))
            .Select(p => new { p.Id, p.Codigo, p.VenceEn, Exp = p.Expediente != null ? p.Expediente.Codigo + " · " + p.Expediente.Titulo : null }).ToListAsync(ct);
        Agregar("prestamos", "Préstamos por devolver", "accion", "#946200", prestamos.Select(p =>
        {
            var v = DateOnly.FromDateTime(p.VenceEn!.Value.UtcDateTime);
            return new ResumenElementoDto("prestamo:" + p.Id, "prestamo", p.Id, $"{p.Codigo} · {p.Exp}", "Préstamo de expediente", "/prestamos", p.VenceEn.Value, v, Urgencia(v, hoy), false, false);
        }).ToList());

        // ── Avisos sin leer: para su conocimiento (el resumen diario sobra aquí: lo reemplaza esta vista) ──
        var avisos = await db.Notificaciones.AsNoTracking().Where(n => n.UsuarioId == yo && !n.Leida && !n.Tipo.StartsWith("resumen."))
            .OrderByDescending(n => n.CreadoEn).Take(300).Select(n => new { n.Id, n.Tipo, n.Titulo, n.Mensaje, n.Enlace, n.CreadoEn }).ToListAsync(ct);
        foreach (var cat in avisos.GroupBy(a => CatalogoAvisos.De(a.Tipo)).OrderBy(c => c.Key.Obligatoria ? 0 : 1))
            Agregar("aviso-" + cat.Key.Codigo, cat.Key.Nombre, cat.Key.Obligatoria ? "seguridad" : "aviso", cat.Key.Color, cat.Select(a => new ResumenElementoDto(
                "aviso:" + a.Id, "aviso", a.Id, a.Titulo, a.Mensaje, a.Enlace, a.CreadoEn, null, null, false, cat.Key.Obligatoria)).ToList());

        var ultimo = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.UltimoIngreso).FirstOrDefaultAsync(ct);
        var todos = grupos.SelectMany(x => x.Elementos).ToList();
        var orden = new[] { "seguridad", "accion", "conocimiento", "aviso" };
        var ordenados = grupos.OrderBy(x => Array.IndexOf(orden, x.Clase)).ThenByDescending(x => x.Vencidos).ThenByDescending(x => x.Total).ToList();
        return Results.Ok(new ResumenIngresoDto(grupos.Where(x => x.Clase is "aviso" or "seguridad").Sum(x => x.Total),
            grupos.Where(x => x.Clase is "accion" or "conocimiento").Sum(x => x.Total), grupos.Sum(x => x.Vencidos), ultimo,
            todos.Count == 0 ? null : todos.Max(e => e.Fecha), ordenados));
    }

    /// <summary>Oculta un pendiente hasta el día siguiente a la hora del resumen diario. Los avisos de seguridad no se posponen.</summary>
    private static async Task<IResult> Posponer(ResumenPosponer s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var partes = s.Clave.Split(':', 2);
        if (partes.Length != 2 || !Guid.TryParse(partes[1], out var id) || partes[0] is not ("distribucion" or "borrador" or "tarea" or "solicitud" or "prestamo" or "aviso"))
            return Respuestas.Validacion("clave", "Elemento no válido.");
        if (partes[0] == "aviso")
        {
            var tipo = await db.Notificaciones.Where(n => n.Id == id && n.UsuarioId == yo).Select(n => n.Tipo).FirstOrDefaultAsync(ct);
            if (tipo is null) return Respuestas.NoEncontrado("El aviso");
            if (CatalogoAvisos.De(tipo).Obligatoria) return Respuestas.Error("Los avisos de seguridad no se posponen: confírmelos.", 409);
        }
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        var hora = await parametros.EnteroAsync(ClavesParametro.CorreoHoraResumen, 7, ct);
        var local = TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), zona).Date.AddDays(1).AddHours(hora);
        var hasta = new DateTimeOffset(local, zona.GetUtcOffset(local)).ToUniversalTime();
        var p = await db.Pospuestos.FirstOrDefaultAsync(x => x.UsuarioId == yo && x.Clave == s.Clave, ct);
        if (p is null) db.Pospuestos.Add(new PendientePospuesto { UsuarioId = yo, Clave = s.Clave, Hasta = hasta });
        else p.Hasta = hasta;
        // Limpieza oportunista de lo ya vencido.
        await db.Pospuestos.Where(x => x.UsuarioId == yo && x.Hasta < reloj.GetUtcNow()).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { hasta });
    }

    /// <summary>Marca avisos como vistos y deja constancia (quién, cuántos y cuáles) en la bitácora.</summary>
    private static async Task<IResult> Vistos(ResumenVistos s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (s.Ids is not { Length: > 0 }) return Results.NoContent();
        var ahora = reloj.GetUtcNow();
        var lista = await db.Notificaciones.Where(n => n.UsuarioId == yo && !n.Leida && s.Ids.Contains(n.Id)).ToListAsync(ct);
        foreach (var n in lista) { n.Leida = true; n.LeidaEn = ahora; }
        await db.SaveChangesAsync(ct);
        if (lista.Count > 0)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "aviso.visto",
                Descripcion: $"Confirmó haber visto {lista.Count} aviso(s) desde el resumen de ingreso: {string.Join("; ", lista.Take(10).Select(n => n.Titulo))}{(lista.Count > 10 ? "…" : "")}.",
                EntidadTipo: "Usuario", EntidadId: yo.ToString(), Detalle: new { ids = lista.Select(n => n.Id), tipos = lista.Select(n => n.Tipo).Distinct() }), ct);
        return Results.Ok(new { marcados = lista.Count });
    }
}
