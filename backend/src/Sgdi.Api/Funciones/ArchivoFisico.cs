using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record UbicacionDto(Guid Id, string Codigo, string Nombre, TipoUbicacion Tipo, Guid? PadreId, int? Capacidad, string? Observaciones, bool Activa,
    int Expedientes, string Ruta);
public sealed record SolicitudUbicacion([Required, MaxLength(40)] string Codigo, [Required, MaxLength(160)] string Nombre, TipoUbicacion Tipo, Guid? PadreId,
    [Range(1, 100000)] int? Capacidad, [MaxLength(500)] string? Observaciones);
public sealed record ExpedienteFisicoDto(Guid Id, string Codigo, string? Titulo, string NivelAcceso, FaseArchivo Fase, string? PrestadoA);
public sealed record SolicitudUbicar(Guid? UbicacionId, [Required, MinLength(5), MaxLength(500)] string Motivo, [Range(0, 100000)] int? Folios, Guid? ActaId);
public sealed record MovimientoDto(Guid Id, string? Desde, string? Hacia, string Motivo, string? Acta, int? Folios, string? Usuario, DateTimeOffset CreadoEn);

/// <summary>
/// Archivo físico: ubicaciones topográficas (edificio › depósito › estante › caja) con capacidad, y la ubicación y los
/// movimientos de las carpetas en papel de cada expediente (ingreso, reubicación, transferencia con su acta).
/// </summary>
public static class ArchivoFisico
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ubicaciones").WithTags("Archivo físico");
        g.MapGet("/", Listar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/{id:guid}/expedientes", Contenido).RequierePermiso(Permisos.ExpedientesVer);
        g.MapPost("/", Crear).RequierePermiso(Permisos.ArchivoFisicoGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ArchivoFisicoGestionar);
        g.MapPost("/{id:guid}/desactivar", Desactivar).RequierePermiso(Permisos.ArchivoFisicoGestionar);
        app.MapPost("/api/expedientes/{id:guid}/ubicacion", Ubicar).WithTags("Archivo físico").RequierePermiso(Permisos.ArchivoFisicoGestionar);
        app.MapGet("/api/expedientes/{id:guid}/movimientos", Movimientos).WithTags("Archivo físico").RequierePermiso(Permisos.ExpedientesVer);
    }

    /// <summary>Ruta legible de una ubicación (Edificio › Depósito › Estante › Caja).</summary>
    internal static string Ruta(Guid? id, IReadOnlyDictionary<Guid, UbicacionFisica> todas)
    {
        var partes = new List<string>();
        for (var x = id is { } i ? todas.GetValueOrDefault(i) : null; x is not null && partes.Count < 10; x = x.PadreId is { } p ? todas.GetValueOrDefault(p) : null)
            partes.Insert(0, x.Nombre);
        return string.Join(" › ", partes);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
    {
        var todas = await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        var ocupacion = await db.Expedientes.AsNoTracking().Where(e => e.UbicacionId != null).GroupBy(e => e.UbicacionId!.Value)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return Results.Ok(todas.Values.OrderBy(u => Ruta(u.Id, todas)).Select(u => new UbicacionDto(u.Id, u.Codigo, u.Nombre, u.Tipo, u.PadreId, u.Capacidad, u.Observaciones, u.Activa,
            ocupacion.GetValueOrDefault(u.Id), Ruta(u.Id, todas))));
    }

    /// <summary>Expedientes guardados en la ubicación. Quien gestiona el archivo físico ve todos; los demás, solo los que pueden ver.</summary>
    private static async Task<IResult> Contenido(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var gestiona = sol.Permisos.Contains(Permisos.ArchivoFisicoGestionar);
        var visibles = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Select(e => e.Id);
        var lista = await db.Expedientes.AsNoTracking().Where(e => e.UbicacionId == id && (gestiona || visibles.Contains(e.Id))).OrderBy(e => e.Codigo)
            .Select(e => new
            {
                e.Id, e.Codigo, e.Titulo, e.NivelAcceso, e.Fase, Visible = visibles.Contains(e.Id),
                Prestado = db.Prestamos.Where(p => p.ExpedienteId == e.Id && p.Tipo == TipoPrestamo.Fisico && p.Estado == EstadoPrestamo.Entregado).Select(p => p.Solicitante!.NombreCompleto).FirstOrDefault(),
            }).ToListAsync(ct);
        return Results.Ok(lista.Select(e => new ExpedienteFisicoDto(e.Id, e.Codigo, e.Visible ? e.Titulo : null, e.NivelAcceso, e.Fase, e.Prestado)));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudUbicacion s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (await db.Ubicaciones.AnyAsync(u => u.Codigo == codigo && u.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe una ubicación con ese código.");
        if (s.PadreId is { } pid)
        {
            var todas = await db.Ubicaciones.AsNoTracking().Select(u => new { u.Id, u.PadreId, u.Tipo }).ToDictionaryAsync(u => u.Id, ct);
            if (!todas.TryGetValue(pid, out var padre)) return Respuestas.Validacion("padreId", "La ubicación superior no existe.");
            if (padre.Tipo == TipoUbicacion.Caja) return Respuestas.Validacion("padreId", "Una caja no contiene otras ubicaciones.");
            for (Guid? x = pid; x is not null; x = todas.GetValueOrDefault(x.Value)?.PadreId)
                if (x == id) return Respuestas.Validacion("padreId", "La ubicación superior no puede ser una de las que contiene.");
        }
        return null;
    }

    private static async Task<IResult> Crear(SolicitudUbicacion s, SgdiDbContext db, CancellationToken ct)
    {
        if (await ValidarAsync(s, null, db, ct) is { } e) return e;
        var u = new UbicacionFisica { Codigo = s.Codigo.Trim().ToUpperInvariant(), Nombre = s.Nombre.Trim(), Tipo = s.Tipo, PadreId = s.PadreId, Capacidad = s.Capacidad, Observaciones = s.Observaciones?.Trim() };
        db.Ubicaciones.Add(u);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/ubicaciones/{u.Id}", new { u.Id });
    }

    private static async Task<IResult> Editar(Guid id, SolicitudUbicacion s, SgdiDbContext db, CancellationToken ct)
    {
        var u = await db.Ubicaciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("La ubicación");
        if (await ValidarAsync(s, id, db, ct) is { } e) return e;
        var ocupados = await db.Expedientes.CountAsync(x => x.UbicacionId == id, ct);
        if (s.Capacidad is { } cap && cap < ocupados) return Respuestas.Validacion("capacidad", $"Ya contiene {ocupados} expedientes.");
        u.Codigo = s.Codigo.Trim().ToUpperInvariant(); u.Nombre = s.Nombre.Trim(); u.Tipo = s.Tipo; u.PadreId = s.PadreId; u.Capacidad = s.Capacidad; u.Observaciones = s.Observaciones?.Trim();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Desactivar(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var u = await db.Ubicaciones.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null) return Respuestas.NoEncontrado("La ubicación");
        if (await db.Expedientes.AnyAsync(x => x.UbicacionId == id, ct)) return Respuestas.Error("Todavía contiene expedientes: reubíquelos primero.", 409);
        u.Activa = false;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Registra la carpeta física del expediente en una ubicación (o su salida del archivo) y deja el movimiento.</summary>
    private static async Task<IResult> Ubicar(Guid id, SolicitudUbicar s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var e = await db.Expedientes.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return Respuestas.NoEncontrado("El expediente");
        if (e.UbicacionId == s.UbicacionId) return Respuestas.Validacion("ubicacionId", "El expediente ya está en esa ubicación.");
        if (await db.Prestamos.AnyAsync(p => p.ExpedienteId == id && p.Tipo == TipoPrestamo.Fisico && p.Estado == EstadoPrestamo.Entregado, ct))
            return Respuestas.Error("La carpeta está prestada: registre su devolución antes de reubicarla.", 409);
        if (s.UbicacionId is { } uid)
        {
            var u = await db.Ubicaciones.AsNoTracking().FirstOrDefaultAsync(x => x.Id == uid && x.Activa, ct);
            if (u is null) return Respuestas.Validacion("ubicacionId", "La ubicación no existe o está inactiva.");
            if (u.Capacidad is { } cap && await db.Expedientes.CountAsync(x => x.UbicacionId == uid, ct) >= cap)
                return Respuestas.Validacion("ubicacionId", $"{u.Nombre} está llena ({cap} expedientes).");
        }
        if (s.ActaId is { } aid && !await db.Actas.AnyAsync(a => a.Id == aid && a.Tipo == TipoActa.Transferencia, ct))
            return Respuestas.Validacion("actaId", "El acta indicada no existe o no es de transferencia.");
        var desde = e.UbicacionId;
        e.UbicacionId = s.UbicacionId;
        e.TieneFisico = true;
        db.Movimientos.Add(new MovimientoFisico { ExpedienteId = id, DesdeId = desde, HaciaId = s.UbicacionId, Motivo = s.Motivo.Trim(), Folios = s.Folios, ActaId = s.ActaId, UsuarioId = http.User.IdObligatorio() });
        await db.SaveChangesAsync(ct);
        var todas = await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.movimiento_fisico",
            Descripcion: $"Carpeta de {e.Codigo}: {(desde is null ? "ingreso" : Ruta(desde, todas))} → {(s.UbicacionId is null ? "fuera del archivo" : Ruta(s.UbicacionId, todas))}. {s.Motivo.Trim()}",
            EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Movimientos(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!sol.Permisos.Contains(Permisos.ArchivoFisicoGestionar) && !await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).AnyAsync(e => e.Id == id, ct))
            return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var todas = await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        var lista = await db.Movimientos.AsNoTracking().Where(m => m.ExpedienteId == id).OrderByDescending(m => m.CreadoEn)
            .Select(m => new { m.Id, m.DesdeId, m.HaciaId, m.Motivo, Acta = m.Acta != null ? m.Acta.Codigo : null, m.Folios, Usuario = m.Usuario!.NombreCompleto, m.CreadoEn }).ToListAsync(ct);
        return Results.Ok(lista.Select(m => new MovimientoDto(m.Id, m.DesdeId is null ? null : Ruta(m.DesdeId, todas), m.HaciaId is null ? null : Ruta(m.HaciaId, todas),
            m.Motivo, m.Acta, m.Folios, m.Usuario, m.CreadoEn)));
    }
}
