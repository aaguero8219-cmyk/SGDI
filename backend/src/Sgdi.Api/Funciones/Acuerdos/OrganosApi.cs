using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>Órganos colegiados, sus miembros, sus sesiones (y la aprobación de actas, que da firmeza) y el catálogo de temas.</summary>
public static class OrganosApi
{
    public sealed record SolicitudOrgano(
        [Required, MaxLength(12)] string Codigo, [Required, MaxLength(200)] string Nombre, [MaxLength(1000)] string? Descripcion,
        Guid? UnidadSecretariaId, [Range(1, 365)] int PlazoDiasDefecto, [Range(0, 90)] int DiasEscalamiento, [MaxLength(60)] string? Serie, bool Activo = true,
        bool FirmezaAlFirmarActa = false, bool PublicarEnPortal = false,
        [Range(0, 99)] int Integrantes = 0, ModalidadActa ModalidadActa = ModalidadActa.TranscripcionLiteral, bool FirmaSecretariaEnActa = false);

    public sealed record SolicitudMiembro([Required] Guid UsuarioId, RolOrgano Rol, [MaxLength(80)] string? Cargo = null, bool SinVoto = false, [Range(0, 99)] int Orden = 0);

    public sealed record SolicitudSesion([Required, MaxLength(20)] string Numero, TipoSesionOrgano Tipo, DateOnly Fecha, Guid? ActaDocumentoId);

    /// <summary>El acta de la sesión se aprobó en la sesión <see cref="AprobadaEnSesionId"/>: sus acuerdos ordinarios quedan en firme.</summary>
    public sealed record SolicitudAprobarActa(Guid? AprobadaEnSesionId, Guid? ActaDocumentoId);

    public sealed record SolicitudActa([Required] Guid ActaDocumentoId);

    public sealed record SolicitudTema([Required, MaxLength(100)] string Nombre, bool Activo = true);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos").WithTags("Acuerdos");
        g.MapGet("/organos", Organos).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/organos", CrearOrgano).RequierePermiso(Permisos.AcuerdosAdministrar);
        g.MapPut("/organos/{id:guid}", EditarOrgano).RequierePermiso(Permisos.AcuerdosAdministrar);
        g.MapGet("/organos/{id:guid}/miembros", Miembros).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/organos/{id:guid}/miembros", GuardarMiembro).RequierePermiso(Permisos.AcuerdosAdministrar);
        g.MapDelete("/organos/{id:guid}/miembros/{usuarioId:guid}", QuitarMiembro).RequierePermiso(Permisos.AcuerdosAdministrar);
        g.MapGet("/organos/{id:guid}/sesiones", Sesiones).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/organos/{id:guid}/sesiones", CrearSesion).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPut("/sesiones/{sid:guid}/acta", AsociarActa).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapPost("/sesiones/{sid:guid}/aprobar-acta", AprobarActa).RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapGet("/temas", Temas).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/temas", CrearTema).RequierePermiso(Permisos.AcuerdosAdministrar);
        g.MapPut("/temas/{id:guid}", EditarTema).RequierePermiso(Permisos.AcuerdosAdministrar);
    }

    private static async Task<IResult> Organos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        var lista = await db.OrganosColegiados.AsNoTracking().OrderBy(o => o.Nombre).ToListAsync(ct);
        var cuentas = await db.MiembrosOrgano.AsNoTracking().Where(m => m.Activo).GroupBy(m => m.OrganoId).Select(x => new { x.Key, n = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.n, ct);
        var unidades = await db.Unidades.AsNoTracking().Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
        return Results.Ok(lista.Select(o => new
        {
            o.Id, o.Codigo, o.Nombre, o.Descripcion, o.UnidadSecretariaId, unidadSecretaria = o.UnidadSecretariaId is { } u ? unidades.GetValueOrDefault(u) : null,
            o.PlazoDiasDefecto, o.DiasEscalamiento, o.Serie, o.Activo, o.FirmezaAlFirmarActa, o.PublicarEnPortal, miembros = cuentas.GetValueOrDefault(o.Id),
            o.Integrantes, o.ModalidadActa, o.FirmaSecretariaEnActa,
            soyMiembro = amb.OrganosMiembro.Contains(o.Id), soySecretaria = amb.EsSecretaria(o.Id),
        }));
    }

    private static async Task<IResult?> ValidarOrganoAsync(SolicitudOrgano s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (!codigo.All(c => char.IsLetterOrDigit(c))) return Respuestas.Validacion("codigo", "El código lleva solo letras y números (CM, JD, CHAC…): forma parte del número de cada acuerdo.");
        if (await db.OrganosColegiados.AnyAsync(o => o.Codigo == codigo && o.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya hay un órgano con ese código.");
        if (s.UnidadSecretariaId is { } u && !await db.Unidades.AnyAsync(x => x.Id == u, ct)) return Respuestas.Validacion("unidadSecretariaId", "La unidad no existe.");
        return null;
    }

    private static async Task<IResult> CrearOrgano(SolicitudOrgano s, SgdiDbContext db, CancellationToken ct)
    {
        if (await ValidarOrganoAsync(s, null, db, ct) is { } e) return e;
        var o = new OrganoColegiado
        {
            Codigo = s.Codigo.Trim().ToUpperInvariant(), Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), UnidadSecretariaId = s.UnidadSecretariaId,
            PlazoDiasDefecto = s.PlazoDiasDefecto, DiasEscalamiento = s.DiasEscalamiento, Serie = string.IsNullOrWhiteSpace(s.Serie) ? null : s.Serie.Trim(), Activo = s.Activo,
            FirmezaAlFirmarActa = s.FirmezaAlFirmarActa, PublicarEnPortal = s.PublicarEnPortal,
            Integrantes = s.Integrantes, ModalidadActa = s.ModalidadActa, FirmaSecretariaEnActa = s.FirmaSecretariaEnActa,
        };
        db.OrganosColegiados.Add(o);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/organos/{o.Id}", new { o.Id });
    }

    private static async Task<IResult> EditarOrgano(Guid id, SolicitudOrgano s, SgdiDbContext db, CancellationToken ct)
    {
        var o = await db.OrganosColegiados.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (o is null) return Respuestas.NoEncontrado("El órgano");
        if (await ValidarOrganoAsync(s, id, db, ct) is { } e) return e;
        var codigo = s.Codigo.Trim().ToUpperInvariant();
        if (codigo != o.Codigo && await db.Acuerdos.AnyAsync(a => a.OrganoId == id, ct))
            return Respuestas.Validacion("codigo", "El órgano ya tiene acuerdos numerados con su código: no se puede cambiar.");
        o.Codigo = codigo; o.Nombre = s.Nombre.Trim(); o.Descripcion = s.Descripcion?.Trim(); o.UnidadSecretariaId = s.UnidadSecretariaId;
        o.PlazoDiasDefecto = s.PlazoDiasDefecto; o.DiasEscalamiento = s.DiasEscalamiento; o.Serie = string.IsNullOrWhiteSpace(s.Serie) ? null : s.Serie.Trim(); o.Activo = s.Activo;
        o.FirmezaAlFirmarActa = s.FirmezaAlFirmarActa; o.PublicarEnPortal = s.PublicarEnPortal;
        o.Integrantes = s.Integrantes; o.ModalidadActa = s.ModalidadActa; o.FirmaSecretariaEnActa = s.FirmaSecretariaEnActa;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Miembros(Guid id, SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await (from m in db.MiembrosOrgano.AsNoTracking()
                             join u in db.Usuarios.AsNoTracking() on m.UsuarioId equals u.Id
                             where m.OrganoId == id && m.Activo
                             orderby m.Orden, m.Rol, u.NombreCompleto
                             select new { m.Id, m.UsuarioId, nombre = u.NombreCompleto, u.NombreUsuario, m.Rol, m.Cargo, m.SinVoto, m.Orden }).ToListAsync(ct));

    private static async Task<IResult> GuardarMiembro(Guid id, SolicitudMiembro s, SgdiDbContext db, CancellationToken ct)
    {
        if (!await db.OrganosColegiados.AnyAsync(o => o.Id == id, ct)) return Respuestas.NoEncontrado("El órgano");
        if (!await db.Usuarios.AnyAsync(u => u.Id == s.UsuarioId && u.Activo, ct)) return Respuestas.Validacion("usuarioId", "La persona no existe o está inactiva.");
        var m = await db.MiembrosOrgano.FirstOrDefaultAsync(x => x.OrganoId == id && x.UsuarioId == s.UsuarioId, ct);
        var cargo = string.IsNullOrWhiteSpace(s.Cargo) ? null : s.Cargo.Trim();
        if (m is null) db.MiembrosOrgano.Add(new MiembroOrgano { OrganoId = id, UsuarioId = s.UsuarioId, Rol = s.Rol, Cargo = cargo, SinVoto = s.SinVoto, Orden = s.Orden });
        else { m.Rol = s.Rol; m.Activo = true; m.Cargo = cargo; m.SinVoto = s.SinVoto; m.Orden = s.Orden; }
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarMiembro(Guid id, Guid usuarioId, SgdiDbContext db, CancellationToken ct)
    {
        var m = await db.MiembrosOrgano.FirstOrDefaultAsync(x => x.OrganoId == id && x.UsuarioId == usuarioId && x.Activo, ct);
        if (m is null) return Respuestas.NoEncontrado("El miembro");
        m.Activo = false;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Sesiones(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var sesiones = await db.SesionesOrgano.AsNoTracking().Where(s => s.OrganoId == id).OrderByDescending(s => s.Fecha).ThenByDescending(s => s.CreadoEn).ToListAsync(ct);
        var cuentas = await db.Acuerdos.AsNoTracking().Where(a => a.OrganoId == id).GroupBy(a => a.SesionId)
            .Select(x => new { x.Key, total = x.Count(), pendientes = x.Count(a => a.Estado == EstadoAcuerdo.PendienteFirmeza) }).ToDictionaryAsync(x => x.Key, ct);
        var numeros = sesiones.ToDictionary(s => s.Id, s => s.Numero);
        return Results.Ok(sesiones.Select(s => new
        {
            s.Id, s.Numero, s.Tipo, s.Fecha, s.ActaDocumentoId, s.ActaAprobada, s.ActaAprobadaEn, s.AprobadaEnSesionId,
            aprobadaEn = s.AprobadaEnSesionId is { } x ? numeros.GetValueOrDefault(x) : null,
            acuerdos = cuentas.GetValueOrDefault(s.Id)?.total ?? 0, pendientesFirmeza = cuentas.GetValueOrDefault(s.Id)?.pendientes ?? 0,
        }));
    }

    private static async Task<IResult> CrearSesion(Guid id, SolicitudSesion s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!await db.OrganosColegiados.AnyAsync(o => o.Id == id && o.Activo, ct)) return Respuestas.NoEncontrado("El órgano");
        if (!amb.EsSecretaria(id)) return Respuestas.Error("Solo la Secretaría del órgano registra sus sesiones.", 403);
        var numero = s.Numero.Trim();
        if (await db.SesionesOrgano.AnyAsync(x => x.OrganoId == id && x.Numero == numero, ct)) return Respuestas.Validacion("numero", "Ya hay una sesión con ese número.");
        if (s.ActaDocumentoId is { } d && await VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
        var sesion = new SesionOrgano { OrganoId = id, Numero = numero, Tipo = s.Tipo, Fecha = s.Fecha, ActaDocumentoId = s.ActaDocumentoId };
        db.SesionesOrgano.Add(sesion);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/sesiones/{sesion.Id}", new { sesion.Id });
    }

    /// <summary>Al aprobarse el acta, los acuerdos ordinarios de la sesión quedan en firme; los que ya tienen responsable se comunican.</summary>
    private static async Task<IResult> AprobarActa(Guid sid, SolicitudAprobarActa s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, ServicioActas actas, CancellationToken ct)
    {
        var sesion = await db.SesionesOrgano.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (sesion is null) return Respuestas.NoEncontrado("La sesión");
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(sesion.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano aprueba actas.", 403);
        if (sesion.ActaAprobada) return Respuestas.Error("El acta de esta sesión ya está aprobada.", 409);
        if (s.AprobadaEnSesionId is { } en)
        {
            var otra = await db.SesionesOrgano.AsNoTracking().FirstOrDefaultAsync(x => x.Id == en && x.OrganoId == sesion.OrganoId, ct);
            if (otra is null || otra.Id == sid) return Respuestas.Validacion("aprobadaEnSesionId", "Elija una sesión posterior del mismo órgano.");
            if (otra.Fecha < sesion.Fecha) return Respuestas.Validacion("aprobadaEnSesionId", "El acta se aprueba en una sesión posterior.");
        }
        if (s.ActaDocumentoId is { } d)
        {
            if (await VerificarDocumentoAsync(db, acceso, amb.UsuarioId, d, ct) is { } err) return err;
            sesion.ActaDocumentoId = d;
        }
        var (firmes, comunicados) = await servicio.AprobarActaAsync(sesion, s.AprobadaEnSesionId, amb.UsuarioId, "por la Secretaría", ct);
        var portal = await actas.PublicarAlAprobarAsync(sesion, amb.UsuarioId, ct);
        return Results.Ok(new { firmes, comunicados, portal });
    }

    /// <summary>
    /// Asocia el documento del acta a la sesión sin aprobarla. Si el órgano da firmeza al firmar el acta y ya la firmaron
    /// la Presidencia y la Secretaría, queda aprobada en el acto.
    /// </summary>
    private static async Task<IResult> AsociarActa(Guid sid, SolicitudActa s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, CancellationToken ct)
    {
        var sesion = await db.SesionesOrgano.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (sesion is null) return Respuestas.NoEncontrado("La sesión");
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.EsSecretaria(sesion.OrganoId)) return Respuestas.Error("Solo la Secretaría del órgano asocia el acta.", 403);
        if (sesion.ActaAprobada) return Respuestas.Error("El acta de esta sesión ya está aprobada.", 409);
        if (await VerificarDocumentoAsync(db, acceso, amb.UsuarioId, s.ActaDocumentoId, ct) is { } err) return err;
        sesion.ActaDocumentoId = s.ActaDocumentoId;
        await db.SaveChangesAsync(ct);
        var aprobada = await servicio.ActaFirmadaAsync(s.ActaDocumentoId, ct) > 0;
        return Results.Ok(new { aprobada });
    }

    /// <summary>El documento existe y la persona puede verlo.</summary>
    internal static async Task<IResult?> VerificarDocumentoAsync(SgdiDbContext db, ControlAccesoDocumentos acceso, Guid usuarioId, Guid documentoId, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(usuarioId, ct);
        return await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == documentoId, ct)
            ? null : Respuestas.Validacion("documentoId", "El documento no existe o no tiene acceso a él.");
    }

    private static async Task<IResult> Temas(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.TemasAcuerdo.AsNoTracking().OrderBy(t => t.Nombre).Select(t => new { t.Id, t.Nombre, t.Activo }).ToListAsync(ct));

    private static async Task<IResult> CrearTema(SolicitudTema s, SgdiDbContext db, CancellationToken ct)
    {
        var nombre = s.Nombre.Trim();
        if (await db.TemasAcuerdo.AnyAsync(t => t.Nombre == nombre, ct)) return Respuestas.Validacion("nombre", "Ese tema ya existe.");
        var t = new TemaAcuerdo { Nombre = nombre, Activo = s.Activo };
        db.TemasAcuerdo.Add(t);
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/acuerdos/temas/{t.Id}", new { t.Id });
    }

    private static async Task<IResult> EditarTema(Guid id, SolicitudTema s, SgdiDbContext db, CancellationToken ct)
    {
        var t = await db.TemasAcuerdo.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return Respuestas.NoEncontrado("El tema");
        var nombre = s.Nombre.Trim();
        if (await db.TemasAcuerdo.AnyAsync(x => x.Nombre == nombre && x.Id != id, ct)) return Respuestas.Validacion("nombre", "Ese tema ya existe.");
        t.Nombre = nombre; t.Activo = s.Activo;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
