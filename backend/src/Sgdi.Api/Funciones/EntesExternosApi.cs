using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

public sealed record EnteExternoDto(Guid Id, string Nombre, string? Siglas, string? Identificacion, string? Contacto, string? Cargo, string? Correo,
    string? Telefono, string? Direccion, bool Activo, string Texto, DateTimeOffset? ModificadoEn, string? Tipo = null, string? Provincia = null, string? Canton = null);

public sealed record SolicitudEnteExterno(
    [Required, MaxLength(200)] string Nombre, [MaxLength(30)] string? Siglas, [MaxLength(30)] string? Identificacion,
    [MaxLength(160)] string? Contacto, [MaxLength(120)] string? Cargo, [MaxLength(254), EmailAddress] string? Correo,
    [MaxLength(40)] string? Telefono, [MaxLength(400)] string? Direccion, bool Activo = true, [MaxLength(30)] string? Tipo = null,
    [MaxLength(60)] string? Provincia = null, [MaxLength(80)] string? Canton = null);

/// <summary>Remitente o destinatario sugerido. <c>Valor</c> es el texto que queda en el documento.</summary>
public sealed record CorresponsalDto(string Valor, string Etiqueta, string? Detalle, string Tipo);

/// <summary>
/// Entes externos (mantenimiento) y búsqueda de corresponsales: las personas internas o los entes externos que se
/// eligen como remitente o destinatarios al registrar o redactar documentos.
/// </summary>
public static class EntesExternosApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/entes-externos").WithTags("Parametrización");
        g.MapGet("/", Listar).RequireAuthorization();
        g.MapGet("/tipos", () => Results.Ok(TiposEnteExterno.Nombres.Select(t => new { codigo = t.Key, nombre = t.Value }))).RequireAuthorization();
        // Quien registra o redacta puede agregar un ente que falte sin salir del formulario; editarlo es de parametrización.
        g.MapPost("/", Crear).RequiereAlgunPermiso(Permisos.CatalogosGestionar, Permisos.DocumentosCrear, Permisos.RecepcionGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.CatalogosGestionar);

        app.MapGet("/api/corresponsales", Corresponsales).WithTags("Parametrización")
            .RequiereAlgunPermiso(Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.RecepcionGestionar);
    }

    private static EnteExternoDto Dto(EnteExterno e) => new(e.Id, e.Nombre, e.Siglas, e.Identificacion, e.Contacto, e.Cargo, e.Correo, e.Telefono, e.Direccion,
        e.Activo, e.Texto(), e.ModificadoEn, e.Tipo, e.Provincia, e.Canton);

    private static IQueryable<EnteExterno> Filtrar(SgdiDbContext db, string? texto, bool soloActivos)
    {
        var q = db.EntesExternos.AsNoTracking();
        if (soloActivos) q = q.Where(e => e.Activo);
        var t = (texto ?? "").Trim();
        if (t == "") return q;
        var patron = $"%{t}%";
        return db.Database.IsNpgsql()
            ? q.Where(e => EF.Functions.ILike(e.Nombre, patron) || EF.Functions.ILike(e.Siglas ?? "", patron) || EF.Functions.ILike(e.Contacto ?? "", patron)
                || EF.Functions.ILike(e.Cargo ?? "", patron) || EF.Functions.ILike(e.Identificacion ?? "", patron) || EF.Functions.ILike(e.Correo ?? "", patron))
            : q.Where(e => e.Nombre.Contains(t) || (e.Siglas ?? "").Contains(t) || (e.Contacto ?? "").Contains(t));
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, string? texto = null, bool activos = false, string? tipo = null)
    {
        var q = Filtrar(db, texto, activos);
        // «gobierno_local» agrupa municipalidades y concejos municipales de distrito.
        if (tipo == "gobierno_local") q = q.Where(e => e.Tipo == TiposEnteExterno.Municipalidad || e.Tipo == TiposEnteExterno.ConcejoDistrito);
        else if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(e => e.Tipo == tipo);
        return Results.Ok((await q.OrderBy(e => e.Nombre).ThenBy(e => e.Contacto).Take(1000).ToListAsync(ct)).Select(Dto));
    }

    private static string? Limpio(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static void Copiar(SolicitudEnteExterno s, EnteExterno e)
    {
        e.Nombre = s.Nombre.Trim(); e.Siglas = Limpio(s.Siglas); e.Identificacion = Limpio(s.Identificacion); e.Contacto = Limpio(s.Contacto);
        e.Cargo = Limpio(s.Cargo); e.Correo = Limpio(s.Correo)?.ToLowerInvariant(); e.Telefono = Limpio(s.Telefono); e.Direccion = Limpio(s.Direccion); e.Activo = s.Activo;
        e.Tipo = Limpio(s.Tipo); e.Provincia = Limpio(s.Provincia); e.Canton = Limpio(s.Canton);
    }

    /// <summary>Mismo nombre y mismo contacto (sin distinguir mayúsculas) es el mismo ente.</summary>
    private static Task<bool> RepetidoAsync(SgdiDbContext db, SolicitudEnteExterno s, Guid? excepto, CancellationToken ct)
    {
        var nombre = s.Nombre.Trim().ToLower();
        var contacto = (Limpio(s.Contacto) ?? "").ToLower();
        return db.EntesExternos.AnyAsync(e => e.Id != excepto && e.Nombre.ToLower() == nombre && (e.Contacto ?? "").ToLower() == contacto, ct);
    }

    private static async Task<IResult> Crear(SolicitudEnteExterno s, SgdiDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(s.Nombre)) return Respuestas.Validacion("nombre", "Indique el nombre de la institución, empresa o persona.");
        if (!TiposEnteExterno.Valido(Limpio(s.Tipo))) return Respuestas.Validacion("tipo", "Tipo de ente no válido.");
        if (await RepetidoAsync(db, s, null, ct)) return Respuestas.Validacion("nombre", "Ese ente externo ya existe con el mismo contacto.");
        var e = new EnteExterno { Nombre = "" };
        Copiar(s, e);
        db.EntesExternos.Add(e);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/entes-externos/{e.Id}", Dto(e));
    }

    private static async Task<IResult> Editar(Guid id, SolicitudEnteExterno s, SgdiDbContext db, CancellationToken ct)
    {
        var e = await db.EntesExternos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Respuestas.NoEncontrado("El ente externo");
        if (string.IsNullOrWhiteSpace(s.Nombre)) return Respuestas.Validacion("nombre", "Indique el nombre de la institución, empresa o persona.");
        if (!TiposEnteExterno.Valido(Limpio(s.Tipo))) return Respuestas.Validacion("tipo", "Tipo de ente no válido.");
        if (await RepetidoAsync(db, s, id, ct)) return Respuestas.Validacion("nombre", "Ese ente externo ya existe con el mismo contacto.");
        Copiar(s, e);
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(e));
    }

    /// <summary>Texto de una persona interna como remitente o destinatario: «Nombre, Cargo, Unidad».</summary>
    public static string TextoInterno(string nombre, string? cargo, string? unidad)
        => string.Join(", ", new[] { nombre, cargo, unidad }.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim()));

    private static async Task<IResult> Corresponsales(SgdiDbContext db, CancellationToken ct, string? texto = null, string? tipo = null)
    {
        if (tipo == "externo")
        {
            var entes = await Filtrar(db, texto, true).OrderBy(e => e.Nombre).ThenBy(e => e.Contacto).Take(30).ToListAsync(ct);
            return Results.Ok(entes.Select(e => new CorresponsalDto(e.Texto(),
                e.Contacto is null ? e.Nombre : $"{e.Contacto} — {e.Nombre}",
                string.Join(" · ", new[] { e.Cargo, e.Siglas, e.Correo }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } d ? d : null, "externo"))
                .DistinctBy(c => c.Valor));
        }
        var t = (texto ?? "").Trim();
        var patron = $"%{t}%";
        var npg = db.Database.IsNpgsql();
        var personas = await db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && (t == "" || (npg
                ? EF.Functions.ILike(u.NombreCompleto, patron) || EF.Functions.ILike(u.Correo, patron) || EF.Functions.ILike(u.Cargo ?? "", patron)
                    || (u.Unidad != null && EF.Functions.ILike(u.Unidad.Nombre, patron))
                : u.NombreCompleto.Contains(t))))
            .OrderBy(u => u.NombreCompleto).Take(30)
            .Select(u => new { u.NombreCompleto, u.Cargo, Unidad = u.Unidad != null ? u.Unidad.Nombre : null, u.Correo }).ToListAsync(ct);
        // El valor es el texto: dos cuentas con el mismo nombre, cargo y unidad se ofrecen una sola vez.
        return Results.Ok(personas.Select(p => new CorresponsalDto(TextoInterno(p.NombreCompleto, p.Cargo, p.Unidad), p.NombreCompleto,
            string.Join(" · ", new[] { p.Cargo, p.Unidad }.Where(x => !string.IsNullOrWhiteSpace(x))) is { Length: > 0 } d ? d : p.Correo, "interno"))
            .DistinctBy(c => c.Valor));
    }
}
