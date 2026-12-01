using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record CambioPlazosDto(Guid SerieId, [Range(0, 100)] int Gestion, [Range(0, 100)] int Central, DisposicionFinal Disposicion, [MaxLength(1000)] string? Justificacion);
public sealed record SolicitudPropuesta([Required, MinLength(10), MaxLength(4000)] string Justificacion, [Required] IReadOnlyList<CambioPlazosDto> Cambios);
public sealed record SolicitudResolver([MaxLength(1000)] string? Motivo);

/// <summary>
/// Tablas de plazos con aprobación: los cambios de plazos y disposición de las series se proponen, los aprueba el comité
/// (en sesión, si es colegiado, o una persona con «Aprobar disposición») y al aprobarse rigen y quedan en el historial.
/// </summary>
public static class PlazosApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/plazos").WithTags("Tablas de plazos");
        g.MapGet("/", Listar).RequiereAlgunPermiso(Permisos.ClasificacionGestionar, Permisos.DisposicionAprobar);
        g.MapGet("/{id:guid}", Obtener).RequiereAlgunPermiso(Permisos.ClasificacionGestionar, Permisos.DisposicionAprobar);
        g.MapPost("/", Crear).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapDelete("/{id:guid}", Descartar).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPost("/{id:guid}/enviar", Enviar).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPost("/{id:guid}/aprobar", (Guid id, SolicitudResolver s, HttpContext h, SgdiDbContext db, IServicioParametros p, IRegistroBitacora b, TimeProvider r, ServicioNotificaciones n, CancellationToken ct)
            => Resolver(id, true, s, h, db, p, b, r, n, ct)).RequierePermiso(Permisos.DisposicionAprobar);
        g.MapPost("/{id:guid}/rechazar", (Guid id, SolicitudResolver s, HttpContext h, SgdiDbContext db, IServicioParametros p, IRegistroBitacora b, TimeProvider r, ServicioNotificaciones n, CancellationToken ct)
            => Resolver(id, false, s, h, db, p, b, r, n, ct)).RequierePermiso(Permisos.DisposicionAprobar);
        app.MapGet("/api/clasificacion/{id:guid}/historial", Historial).WithTags("Tablas de plazos").RequierePermiso(Permisos.ExpedientesVer);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, EstadoPropuesta? estado = null)
        => Results.Ok(await db.PropuestasPlazos.AsNoTracking().Where(p => estado == null || p.Estado == estado).OrderByDescending(p => p.CreadoEn).Take(300)
            .Select(p => new { p.Id, p.Codigo, p.Justificacion, p.Estado, Creador = p.Creador!.NombreCompleto, p.CreadoEn, p.EnviadaEn, p.ResueltaEn, p.Acuerdo, p.VigenteDesde, Series = p.Cambios.Count })
            .ToListAsync(ct));

    private static async Task<IResult> Obtener(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var p = await db.PropuestasPlazos.AsNoTracking().Include(x => x.Creador).Include(x => x.Cambios).ThenInclude(c => c.Serie).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La propuesta");
        var resolvio = p.ResueltaPor is { } r ? await db.Usuarios.AsNoTracking().Where(u => u.Id == r).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) : null;
        return Results.Ok(new
        {
            p.Id, p.Codigo, p.Justificacion, p.Estado, p.CreadoPor, Creador = p.Creador?.NombreCompleto, p.CreadoEn, p.EnviadaEn, p.ResueltaEn, Resolvio = resolvio,
            p.Acuerdo, p.MotivoRechazo, p.VigenteDesde,
            Cambios = p.Cambios.OrderBy(c => c.Serie!.Codigo).Select(c => new
            {
                c.SerieId, Serie = c.Serie!.Codigo, NombreSerie = c.Serie.Nombre, c.GestionAntes, c.CentralAntes, c.DisposicionAntes,
                c.GestionNueva, c.CentralNueva, c.DisposicionNueva, c.JustificacionNueva,
            }),
        });
    }

    private static async Task<IResult?> ValidarAsync(SolicitudPropuesta s, SgdiDbContext db, CancellationToken ct)
    {
        if (s.Cambios.Count is 0 or > 200) return Respuestas.Validacion("cambios", "Incluya entre 1 y 200 series.");
        if (s.Cambios.Select(c => c.SerieId).Distinct().Count() != s.Cambios.Count) return Respuestas.Validacion("cambios", "Una serie aparece dos veces.");
        var ids = s.Cambios.Select(c => c.SerieId).ToList();
        var series = await db.Clasificacion.AsNoTracking().Where(n => ids.Contains(n.Id) && n.Tipo != TipoNodoClasificacion.Seccion).ToDictionaryAsync(n => n.Id, ct);
        if (series.Count != ids.Count) return Respuestas.Validacion("cambios", "Todas deben ser series o subseries del cuadro.");
        if (s.Cambios.All(c => series[c.SerieId] is var n && n.PlazoGestionAnios == c.Gestion && n.PlazoCentralAnios == c.Central && n.Disposicion == c.Disposicion
                && (c.Justificacion is null || c.Justificacion == n.Justificacion)))
            return Respuestas.Validacion("cambios", "La propuesta no cambia nada respecto de la tabla vigente.");
        return null;
    }

    private static List<CambioPlazos> Cambios(SolicitudPropuesta s, Dictionary<Guid, NodoClasificacion> series, Guid propuesta)
        => s.Cambios.Select(c => new CambioPlazos
        {
            PropuestaId = propuesta, SerieId = c.SerieId, GestionAntes = series[c.SerieId].PlazoGestionAnios, CentralAntes = series[c.SerieId].PlazoCentralAnios,
            DisposicionAntes = series[c.SerieId].Disposicion, GestionNueva = c.Gestion, CentralNueva = c.Central, DisposicionNueva = c.Disposicion,
            JustificacionNueva = string.IsNullOrWhiteSpace(c.Justificacion) ? null : c.Justificacion.Trim(),
        }).ToList();

    private static async Task<IResult> Crear(SolicitudPropuesta s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, ct) is { } e) return e;
        var ids = s.Cambios.Select(c => c.SerieId).ToList();
        var series = await db.Clasificacion.AsNoTracking().Where(n => ids.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
        var p = new PropuestaPlazos { Codigo = await consecutivos.SiguienteAsync("propuesta_plazos", ct), Justificacion = s.Justificacion.Trim(), CreadoPor = http.User.IdObligatorio() };
        p.Cambios = Cambios(s, series, p.Id);
        db.PropuestasPlazos.Add(p);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "plazos.propuesta", Descripcion: $"Propuesta {p.Codigo} de cambio de la tabla de plazos ({p.Cambios.Count} serie(s)).",
            EntidadTipo: "PropuestaPlazos", EntidadId: p.Id.ToString()), ct);
        return Results.Created($"/api/plazos/{p.Id}", new { p.Id, p.Codigo });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudPropuesta s, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var p = await db.PropuestasPlazos.Include(x => x.Cambios).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La propuesta");
        if (p.Estado != EstadoPropuesta.Borrador) return Respuestas.Error("Solo se editan propuestas en borrador.", 409);
        if (p.CreadoPor != http.User.IdObligatorio()) return Respuestas.Error("Solo quien la redactó la edita.", 403);
        if (await ValidarAsync(s, db, ct) is { } e) return e;
        var ids = s.Cambios.Select(c => c.SerieId).ToList();
        var series = await db.Clasificacion.AsNoTracking().Where(n => ids.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
        db.RemoveRange(p.Cambios);
        p.Justificacion = s.Justificacion.Trim();
        p.Cambios = Cambios(s, series, p.Id);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Descartar(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var p = await db.PropuestasPlazos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La propuesta");
        if (p.Estado != EstadoPropuesta.Borrador || p.CreadoPor != http.User.IdObligatorio()) return Respuestas.Error("Solo quien la redactó descarta un borrador.", 409);
        db.PropuestasPlazos.Remove(p);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Enviar(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, ServicioNotificaciones avisos, CancellationToken ct)
    {
        var p = await db.PropuestasPlazos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La propuesta");
        if (p.Estado != EstadoPropuesta.Borrador) return Respuestas.Error("La propuesta ya se envió.", 409);
        p.Estado = EstadoPropuesta.EnRevision; p.EnviadaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "plazos.envio", Descripcion: $"Propuesta {p.Codigo} enviada al comité.", EntidadTipo: "PropuestaPlazos", EntidadId: id.ToString()), ct);
        await avisos.APermisoAsync(Permisos.DisposicionAprobar, new Aviso("plazos.propuesta", $"Tabla de plazos por aprobar: {p.Codigo}", p.Justificacion, "/plazos"), p.CreadoPor, ct);
        return Results.NoContent();
    }

    /// <summary>Aprobación o rechazo directo (sin comité colegiado). Con comité colegiado, se decide en sesión.</summary>
    private static async Task<IResult> Resolver(Guid id, bool aprobar, SolicitudResolver s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora,
        TimeProvider reloj, ServicioNotificaciones avisos, CancellationToken ct)
    {
        if (await parametros.BooleanoAsync(ClavesParametro.ComiteColegiado, false, ct)) return Respuestas.Error("Con el comité colegiado, las propuestas se deciden en sesión del comité.", 409);
        var yo = http.User.IdObligatorio();
        var p = await db.PropuestasPlazos.Include(x => x.Cambios).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La propuesta");
        if (p.Estado != EstadoPropuesta.EnRevision) return Respuestas.Error("La propuesta no está en revisión.", 409);
        if (p.CreadoPor == yo) return Respuestas.Error("Segregación de funciones: quien propone no aprueba.", 403);
        if (!aprobar && (s.Motivo is null || s.Motivo.Trim().Length < 10)) return Respuestas.Validacion("motivo", "Indique el motivo del rechazo (mínimo 10 caracteres).");
        if (aprobar) await AplicarAsync(db, p, null, yo, reloj.GetUtcNow(), ct);
        else { p.Estado = EstadoPropuesta.Rechazada; p.MotivoRechazo = s.Motivo!.Trim(); p.ResueltaPor = yo; p.ResueltaEn = reloj.GetUtcNow(); }
        await db.SaveChangesAsync(ct);
        await RegistrarResolucionAsync(bitacora, avisos, p, aprobar, yo, ct);
        return Results.NoContent();
    }

    internal static async Task RegistrarResolucionAsync(IRegistroBitacora bitacora, ServicioNotificaciones avisos, PropuestaPlazos p, bool aprobada, Guid? actor, CancellationToken ct)
    {
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, aprobada ? "plazos.aprobacion" : "plazos.rechazo", Severidad: SeveridadEvento.Media,
            Descripcion: aprobada ? $"Aprobación de {p.Codigo}{(p.Acuerdo is null ? "" : $" (acuerdo {p.Acuerdo})")}: rige desde {p.VigenteDesde:yyyy-MM-dd}."
                : $"Rechazo de {p.Codigo}{(p.Acuerdo is null ? "" : $" (acuerdo {p.Acuerdo})")}: {p.MotivoRechazo}",
            EntidadTipo: "PropuestaPlazos", EntidadId: p.Id.ToString(),
            Detalle: p.Cambios.Select(c => new { c.SerieId, antes = new { c.GestionAntes, c.CentralAntes, c.DisposicionAntes }, despues = new { c.GestionNueva, c.CentralNueva, c.DisposicionNueva } })), ct);
        await avisos.AUsuariosAsync([p.CreadoPor], new Aviso(aprobada ? "plazos.aprobada" : "plazos.rechazada",
            $"Tabla de plazos {(aprobada ? "aprobada" : "rechazada")}: {p.Codigo}", aprobada ? "Los nuevos plazos ya rigen." : p.MotivoRechazo ?? "", "/plazos"), actor, ct);
    }

    /// <summary>Aplica una propuesta aprobada: cambia las series y deja una versión nueva en el historial de cada una.</summary>
    internal static async Task AplicarAsync(SgdiDbContext db, PropuestaPlazos p, string? acuerdo, Guid? actor, DateTimeOffset ahora, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(ahora.UtcDateTime);
        var ids = p.Cambios.Select(c => c.SerieId).ToList();
        var series = await db.Clasificacion.Where(n => ids.Contains(n.Id)).ToDictionaryAsync(n => n.Id, ct);
        var ultimas = await db.VersionesRetencion.Where(v => ids.Contains(v.SerieId)).GroupBy(v => v.SerieId)
            .Select(g => new { g.Key, Max = g.Max(v => v.Version) }).ToDictionaryAsync(x => x.Key, x => x.Max, ct);
        foreach (var c in p.Cambios)
        {
            var n = series[c.SerieId];
            var version = ultimas.GetValueOrDefault(c.SerieId);
            if (version == 0)
            {
                // Primera vez que se versiona: lo que regía hasta hoy queda como versión 1.
                db.VersionesRetencion.Add(new VersionRetencion
                {
                    SerieId = n.Id, Version = 1, PlazoGestionAnios = n.PlazoGestionAnios, PlazoCentralAnios = n.PlazoCentralAnios, Disposicion = n.Disposicion,
                    Justificacion = n.Justificacion, VigenteDesde = DateOnly.FromDateTime(n.CreadoEn.UtcDateTime), RegistradaEn = ahora,
                });
                version = 1;
            }
            n.PlazoGestionAnios = c.GestionNueva; n.PlazoCentralAnios = c.CentralNueva; n.Disposicion = c.DisposicionNueva;
            if (c.JustificacionNueva is not null) n.Justificacion = c.JustificacionNueva;
            db.VersionesRetencion.Add(new VersionRetencion
            {
                SerieId = n.Id, Version = version + 1, PlazoGestionAnios = c.GestionNueva, PlazoCentralAnios = c.CentralNueva, Disposicion = c.DisposicionNueva,
                Justificacion = n.Justificacion, VigenteDesde = hoy, PropuestaId = p.Id, Acuerdo = acuerdo, RegistradaPor = actor, RegistradaEn = ahora,
            });
        }
        p.Estado = EstadoPropuesta.Aprobada; p.Acuerdo = acuerdo; p.ResueltaPor = actor; p.ResueltaEn = ahora; p.VigenteDesde = hoy;
    }

    private static async Task<IResult> Historial(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var propuestas = await db.PropuestasPlazos.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Codigo, ct);
        var versiones = await db.VersionesRetencion.AsNoTracking().Where(v => v.SerieId == id).OrderByDescending(v => v.Version).ToListAsync(ct);
        return Results.Ok(versiones.Select(v => new
        {
            v.Version, v.PlazoGestionAnios, v.PlazoCentralAnios, v.Disposicion, v.Justificacion, v.VigenteDesde, v.Acuerdo,
            Propuesta = v.PropuestaId is { } pid ? propuestas.GetValueOrDefault(pid) : null,
        }));
    }
}
