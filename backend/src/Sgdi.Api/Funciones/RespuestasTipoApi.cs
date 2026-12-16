using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record RespuestaTipoDto(Guid Id, string Uso, string Titulo, string Texto, bool Institucional);
public sealed record SolicitudRespuestaTipo([Required, MaxLength(20)] string Uso, [Required, MaxLength(80)] string Titulo, [Required, MaxLength(2000)] string Texto, bool Institucional);

/// <summary>
/// Respuestas tipo para atender o devolver trámites: las institucionales (de todos, las mantiene administración funcional)
/// y las personales de cada quien.
/// </summary>
public static class RespuestasTipo
{
    public const int MaximoPersonales = 30;
    private static readonly string[] Usos = ["atender", "devolver", "ambos"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/respuestas-tipo").WithTags("Recepción y distribución").RequireAuthorization();
        g.MapGet("/", Listar);
        g.MapPost("/", Crear);
        g.MapDelete("/{id:guid}", Borrar);
    }

    private static async Task<IResult> Listar(string? uso, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var q = db.RespuestasTipo.AsNoTracking().Where(r => r.UsuarioId == null || r.UsuarioId == yo);
        if (uso is "atender" or "devolver") q = q.Where(r => r.Uso == uso || r.Uso == "ambos");
        return Results.Ok(await q.OrderBy(r => r.UsuarioId != null).ThenBy(r => r.Titulo)
            .Select(r => new RespuestaTipoDto(r.Id, r.Uso, r.Titulo, r.Texto, r.UsuarioId == null)).ToListAsync(ct));
    }

    private static async Task<IResult> Crear(SolicitudRespuestaTipo s, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (!Usos.Contains(s.Uso)) return Respuestas.Validacion("uso", "Elija para qué sirve: atender, devolver o ambos.");
        if (s.Titulo.Trim().Length == 0 || s.Texto.Trim().Length < 3) return Respuestas.Validacion("texto", "Escriba un título y el texto.");
        if (s.Institucional && !(await permisos.EstadoAsync(yo, ct)).Permisos.Contains(Permisos.ParametrosGestionar))
            return Respuestas.Error("Solo administración funcional crea respuestas institucionales.", StatusCodes.Status403Forbidden);
        if (!s.Institucional && await db.RespuestasTipo.CountAsync(r => r.UsuarioId == yo, ct) >= MaximoPersonales)
            return Respuestas.Error($"Puede tener hasta {MaximoPersonales} respuestas propias; borre alguna primero.", 409);
        var r = new RespuestaTipo { UsuarioId = s.Institucional ? null : yo, Uso = s.Uso, Titulo = s.Titulo.Trim(), Texto = s.Texto.Trim(), CreadoEn = reloj.GetUtcNow() };
        db.RespuestasTipo.Add(r);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new RespuestaTipoDto(r.Id, r.Uso, r.Titulo, r.Texto, r.UsuarioId == null));
    }

    private static async Task<IResult> Borrar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var r = await db.RespuestasTipo.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || (r.UsuarioId is { } u && u != yo)) return Respuestas.NoEncontrado("La respuesta");
        if (r.UsuarioId is null && !(await permisos.EstadoAsync(yo, ct)).Permisos.Contains(Permisos.ParametrosGestionar))
            return Respuestas.Error("Solo administración funcional borra respuestas institucionales.", StatusCodes.Status403Forbidden);
        db.RespuestasTipo.Remove(r);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
