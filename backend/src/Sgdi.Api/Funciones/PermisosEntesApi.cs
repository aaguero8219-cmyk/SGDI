using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudPermisoEnte(Guid EnteExternoId, Guid UnidadId, [Required, EmailAddress, MaxLength(200)] string Correo,
    [Required, MinLength(3), MaxLength(150)] string Cargo, DateOnly Desde, DateOnly Hasta, bool PermiteDescarga, bool TodosLosExpedientes,
    IReadOnlyList<Guid>? Expedientes, [Required, MinLength(10), MaxLength(2000)] string Motivo);
public sealed record PermisoEnteDto(Guid Id, string Codigo, string Persona, string Correo, string? Identificacion, Guid EnteExternoId, string Ente, Guid UnidadId,
    string Unidad, string Cargo, DateOnly Desde, DateOnly Hasta, bool PermiteDescarga, bool TodosLosExpedientes, IReadOnlyList<string> Expedientes, string Motivo,
    string Estado, string OtorgadoPor, DateTimeOffset CreadoEn, DateTimeOffset? RevocadoEn, string? MotivoRevocacion, bool PuedeRevocar);
public sealed record ExpedienteEnteDto(Guid Id, string Codigo, string Titulo, string Estado, int Documentos);
public sealed record ExpedienteOrganizacionDto(Guid Id, string Codigo, string Titulo, string? Descripcion, string Ente, string Unidad, string Estado,
    int Documentos, DateOnly Hasta, bool PermiteDescarga);

/// <summary>
/// Permisos de lectura para entes externos: la jefatura de un área (o quien gestiona los accesos) autoriza a una persona registrada en el
/// portal, que pertenece a un ente externo, a consultar los expedientes de ese ente que custodia su área. El permiso indica la vigencia,
/// si incluye la descarga, si abarca todos los expedientes del ente o solo los elegidos, y el motivo. En el portal, la persona ve esos
/// expedientes en «Expedientes de su organización». Nunca alcanza lo restringido ni lo confidencial. Todo queda en la bitácora.
/// </summary>
public static class PermisosEntesApi
{
    private const int MaxDiasVigencia = 366;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/permisos-entes").WithTags("Permisos de entes externos").RequireAuthorization();
        g.MapGet("/", Listar);
        g.MapGet("/opciones", Opciones);
        g.MapGet("/expedientes", ExpedientesDelEnte);
        g.MapGet("/cuenta", BuscarCuenta);
        g.MapPost("/", Otorgar);
        g.MapPost("/{id:guid}/revocar", Revocar);
    }

    public static void MapearPortal(RouteGroupBuilder conCuenta)
    {
        conCuenta.MapGet("/organizacion/expedientes", MisExpedientes);
        conCuenta.MapGet("/organizacion/expedientes/{id:guid}", MiExpediente);
        conCuenta.MapGet("/organizacion/expedientes/{id:guid}/documentos/{documentoId:guid}", Documento);
    }

    private static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

    // ───────────── Ámbito de quien otorga ─────────────

    private static async Task<bool> GestionaTodoAsync(HttpContext http, CancellationToken ct)
    {
        var p = (await http.RequestServices.GetRequiredService<ServicioPermisos>().EstadoAsync(http.User.IdObligatorio(), ct)).Permisos;
        return p.Contains(Permisos.SolicitudesGestionar) || p.Contains(Permisos.AccesosGestionarTodos);
    }

    /// <summary>Áreas en que la persona es jefatura vigente: su unidad principal y las adicionales. Null: puede en todas.</summary>
    internal static async Task<HashSet<Guid>?> AreasQueOtorgaAsync(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (await GestionaTodoAsync(http, ct)) return null;
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var jefe = await db.UsuariosRoles.AsNoTracking().Where(r => r.UsuarioId == yo && r.Rol!.Codigo == RolesSistema.Jefatura)
            .Select(r => r.VigenteHasta).ToListAsync(ct);
        if (!jefe.Any(v => v is null || v > ahora)) return [];
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo && x.Activo)
            .Select(x => new { x.UnidadId, Otras = x.UnidadesAdicionales.Select(a => a.UnidadId).ToList() }).FirstOrDefaultAsync(ct);
        if (u is null) return [];
        var areas = new HashSet<Guid>(u.Otras);
        if (u.UnidadId is { } p) areas.Add(p);
        return areas;
    }

    /// <summary>Expedientes que un permiso deja ver: del ente, custodiados por el área, no restringidos; todos o solo los elegidos.</summary>
    internal static IQueryable<Expediente> ExpedientesDe(SgdiDbContext db, PermisoEnteExterno p)
    {
        var q = db.Expedientes.AsNoTracking().Where(e => e.EnteExternoId == p.EnteExternoId && e.UnidadId == p.UnidadId
            && e.NivelAcceso != NivelesAcceso.Restringido && e.NivelAcceso != NivelesAcceso.Confidencial);
        if (!p.TodosLosExpedientes)
        {
            var ids = p.Expedientes.Select(x => x.ExpedienteId).ToList();
            q = q.Where(e => ids.Contains(e.Id));
        }
        return q;
    }

    /// <summary>Documentos registrados, públicos o de uso interno (nunca confidenciales ni restringidos).</summary>
    private static IQueryable<Documento> DocumentosVisibles(SgdiDbContext db, Guid expedienteId)
        => db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == expedienteId && d.Estado == EstadoDocumento.Registrado
            && (d.NivelAcceso == NivelesAcceso.Publico || d.NivelAcceso == NivelesAcceso.Interno));

    // ───────────── Interno ─────────────

    private static async Task<IResult> Opciones(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var areas = await AreasQueOtorgaAsync(http, db, reloj, ct);
        var unidades = await db.Unidades.AsNoTracking().Where(u => areas == null || areas.Contains(u.Id)).OrderBy(u => u.Nombre)
            .Select(u => new { u.Id, u.Nombre }).ToListAsync(ct);
        var entes = await db.EntesExternos.AsNoTracking().Where(e => e.Activo).OrderBy(e => e.Nombre)
            .Select(e => new { e.Id, e.Nombre, e.Tipo, e.Provincia }).ToListAsync(ct);
        return Results.Ok(new { puedeOtorgar = areas is null || areas.Count > 0, todas = areas is null, unidades, entes, maxDias = MaxDiasVigencia });
    }

    private static async Task<IResult> ExpedientesDelEnte(Guid ente, Guid unidad, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var areas = await AreasQueOtorgaAsync(http, db, reloj, ct);
        if (areas is not null && !areas.Contains(unidad)) return Respuestas.Error("Solo puede ver los expedientes de las áreas donde es jefatura.", 403);
        var l = await db.Expedientes.AsNoTracking().Where(e => e.EnteExternoId == ente && e.UnidadId == unidad
                && e.NivelAcceso != NivelesAcceso.Restringido && e.NivelAcceso != NivelesAcceso.Confidencial)
            .OrderByDescending(e => e.CreadoEn).Take(500)
            .Select(e => new ExpedienteEnteDto(e.Id, e.Codigo, e.Titulo, e.Estado.ToString(), e.Documentos.Count)).ToListAsync(ct);
        return Results.Ok(l);
    }

    /// <summary>Busca una cuenta del portal por su correo exacto (no se listan cuentas).</summary>
    private static async Task<IResult> BuscarCuenta(string correo, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (await AreasQueOtorgaAsync(http, db, reloj, ct) is { Count: 0 }) return Respuestas.Error("Solo la jefatura del área puede otorgar estos permisos.", 403);
        var c = (correo ?? "").Trim().ToLowerInvariant();
        if (c.Length < 5 || !c.Contains('@')) return Respuestas.Validacion("correo", "Escriba el correo con el que la persona se registró en el portal.");
        var cuenta = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Correo.ToLower() == c)
            .Select(x => new { x.NombreCompleto, x.Identificacion, verificada = x.CorreoVerificadoEn != null }).FirstOrDefaultAsync(ct);
        return cuenta is null ? Respuestas.NoEncontrado("Una cuenta del portal con ese correo") : Results.Ok(cuenta);
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct,
        string estado = "vigentes", Guid? ente = null, string? texto = null)
    {
        var areas = await AreasQueOtorgaAsync(http, db, reloj, ct);
        var yo = http.User.IdObligatorio();
        var hoy = Hoy(reloj);
        var q = db.PermisosEntes.AsNoTracking().Include(p => p.Cuenta).Include(p => p.Ente).Include(p => p.Unidad)
            .Include(p => p.Expedientes).ThenInclude(x => x.Expediente).AsQueryable();
        if (areas is not null) q = q.Where(p => areas.Contains(p.UnidadId) || p.OtorgadoPor == yo);
        if (ente is { } en) q = q.Where(p => p.EnteExternoId == en);
        if (estado == "vigentes") q = q.Where(p => p.RevocadoEn == null && p.Hasta >= hoy);
        var t = (texto ?? "").Trim().ToLower();
        if (t != "") q = q.Where(p => p.Cuenta!.NombreCompleto.ToLower().Contains(t) || p.Cuenta.Correo.ToLower().Contains(t) || p.Ente!.Nombre.ToLower().Contains(t));
        var l = await q.OrderByDescending(p => p.CreadoEn).Take(300).ToListAsync(ct);
        var ids = l.Select(p => p.OtorgadoPor).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(l.Select(p => new PermisoEnteDto(p.Id, p.Codigo, p.Cuenta!.NombreCompleto, p.Cuenta.Correo, p.Cuenta.Identificacion, p.EnteExternoId,
            p.Ente!.Nombre, p.UnidadId, p.Unidad!.Nombre, p.Cargo, p.Desde, p.Hasta, p.PermiteDescarga, p.TodosLosExpedientes,
            p.Expedientes.Select(x => x.Expediente!.Codigo).OrderBy(x => x).ToList(), p.Motivo, p.EstadoEn(hoy), nombres.GetValueOrDefault(p.OtorgadoPor) ?? "",
            p.CreadoEn, p.RevocadoEn, p.MotivoRevocacion, p.RevocadoEn is null && p.Hasta >= hoy && (areas is null || areas.Contains(p.UnidadId)))));
    }

    private static async Task<IResult> Otorgar(SolicitudPermisoEnte s, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var areas = await AreasQueOtorgaAsync(http, db, reloj, ct);
        if (areas is not null && !areas.Contains(s.UnidadId))
            return Respuestas.Error("Solo la jefatura del área que custodia los expedientes puede otorgar este permiso.", 403);
        var unidad = await db.Unidades.AsNoTracking().FirstOrDefaultAsync(u => u.Id == s.UnidadId, ct);
        if (unidad is null) return Respuestas.Validacion("unidadId", "El área no existe.");
        var ente = await db.EntesExternos.AsNoTracking().FirstOrDefaultAsync(e => e.Id == s.EnteExternoId && e.Activo, ct);
        if (ente is null) return Respuestas.Validacion("enteExternoId", "Elija un ente externo activo.");
        var correo = s.Correo.Trim().ToLowerInvariant();
        var cuenta = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo.ToLower() == correo, ct);
        if (cuenta is null) return Respuestas.Validacion("correo", "No hay una cuenta del portal con ese correo. Pida a la persona que se registre primero.");
        if (cuenta.CorreoVerificadoEn is null) return Respuestas.Validacion("correo", "La persona aún no confirmó su correo en el portal.");
        var hoy = Hoy(reloj);
        if (s.Desde < hoy) return Respuestas.Validacion("desde", "La vigencia no puede empezar antes de hoy.");
        if (s.Hasta < s.Desde) return Respuestas.Validacion("hasta", "La fecha final debe ser igual o posterior a la inicial.");
        if (s.Hasta > s.Desde.AddDays(MaxDiasVigencia)) return Respuestas.Validacion("hasta", "La vigencia no puede superar un año.");

        var elegidos = (s.Expedientes ?? []).Distinct().ToList();
        if (!s.TodosLosExpedientes)
        {
            if (elegidos.Count == 0) return Respuestas.Validacion("expedientes", "Elija al menos un expediente o marque «todos los expedientes del ente».");
            var validos = await db.Expedientes.AsNoTracking().CountAsync(e => elegidos.Contains(e.Id) && e.EnteExternoId == ente.Id && e.UnidadId == unidad.Id
                && e.NivelAcceso != NivelesAcceso.Restringido && e.NivelAcceso != NivelesAcceso.Confidencial, ct);
            if (validos != elegidos.Count) return Respuestas.Validacion("expedientes", "Hay expedientes que no son de ese ente, no los custodia el área o son restringidos o confidenciales.");
        }
        if (await db.PermisosEntes.AnyAsync(p => p.CuentaCiudadanaId == cuenta.Id && p.EnteExternoId == ente.Id && p.UnidadId == unidad.Id
                && p.RevocadoEn == null && p.Hasta >= hoy, ct))
            return Respuestas.Error("Esa persona ya tiene un permiso vigente para ese ente en esta área. Revóquelo antes de otorgar otro.", 409);

        var ahora = reloj.GetUtcNow();
        var prefijo = $"PEE-{ahora.Year}-";
        var n = await db.PermisosEntes.CountAsync(x => x.Codigo.StartsWith(prefijo), ct) + 1;
        var p = new PermisoEnteExterno
        {
            Codigo = $"{prefijo}{n:0000}", CuentaCiudadanaId = cuenta.Id, EnteExternoId = ente.Id, UnidadId = unidad.Id, Cargo = s.Cargo.Trim(),
            Desde = s.Desde, Hasta = s.Hasta, PermiteDescarga = s.PermiteDescarga, TodosLosExpedientes = s.TodosLosExpedientes, Motivo = s.Motivo.Trim(),
            OtorgadoPor = http.User.IdObligatorio(),
            Expedientes = s.TodosLosExpedientes ? [] : elegidos.Select(e => new PermisoEnteExpediente { ExpedienteId = e }).ToList(),
        };
        db.PermisosEntes.Add(p);
        await db.SaveChangesAsync(ct);
        var alcance = s.TodosLosExpedientes ? "todos los expedientes del ente" : $"{elegidos.Count} expediente(s)";
        var modo = s.PermiteDescarga ? "ver y descargar" : "solo ver";
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "permiso_ente.otorgado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Permiso {p.Codigo} a {cuenta.NombreCompleto} ({p.Cargo}, {ente.Nombre}) para {modo} {alcance} de {unidad.Nombre}, del {p.Desde:dd/MM/yyyy} al {p.Hasta:dd/MM/yyyy}. Motivo: {p.Motivo}",
            EntidadTipo: "PermisoEnte", EntidadId: p.Id.ToString()), ct);
        await PortalCiudadanoApi.EnviarAsync(http.RequestServices, cuenta.Correo, cuenta.NombreCompleto, $"Acceso a expedientes de {ente.Nombre}",
            $"Acceso a expedientes de {ente.Nombre}",
            $"{unidad.Nombre} le autorizó a {modo} {alcance} de {ente.Nombre} en el portal, del {p.Desde:dd/MM/yyyy} al {p.Hasta:dd/MM/yyyy}. Los encuentra en «Expedientes de su organización».",
            null, "/portal/expedientes", ct, tipo: "acceso.municipal", cuenta: cuenta.Id, textoBoton: "Ver en el portal");
        return Results.Created($"/api/permisos-entes/{p.Id}", new { p.Id, p.Codigo });
    }

    private static async Task<IResult> Revocar(Guid id, MotivoAcceso m, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.PermisosEntes.Include(x => x.Cuenta).Include(x => x.Ente).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("El permiso");
        var areas = await AreasQueOtorgaAsync(http, db, reloj, ct);
        if (areas is not null && !areas.Contains(p.UnidadId)) return Respuestas.Error("Solo la jefatura del área puede revocar este permiso.", 403);
        if (p.RevocadoEn is not null) return Respuestas.Error("El permiso ya estaba revocado.", 409);
        p.RevocadoEn = reloj.GetUtcNow(); p.RevocadoPor = http.User.IdObligatorio(); p.MotivoRevocacion = m.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "permiso_ente.revocado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Permiso {p.Codigo} de {p.Cuenta!.NombreCompleto} ({p.Ente!.Nombre}) revocado. Motivo: {p.MotivoRevocacion}",
            EntidadTipo: "PermisoEnte", EntidadId: p.Id.ToString()), ct);
        await PortalCiudadanoApi.EnviarAsync(http.RequestServices, p.Cuenta.Correo, p.Cuenta.NombreCompleto, $"Acceso revocado: {p.Ente.Nombre}",
            $"Acceso revocado: {p.Ente.Nombre}", $"Ya no puede consultar en el portal los expedientes de {p.Ente.Nombre}. Motivo: {p.MotivoRevocacion}",
            null, "/portal/expedientes", ct, tipo: "acceso.municipal", cuenta: p.CuentaCiudadanaId, textoBoton: "Abrir el portal");
        return Results.NoContent();
    }

    // ───────────── Portal ─────────────

    private static async Task<List<PermisoEnteExterno>> VigentesAsync(SgdiDbContext db, Guid cuenta, DateOnly hoy, CancellationToken ct)
        => await db.PermisosEntes.AsNoTracking().Include(p => p.Ente).Include(p => p.Unidad).Include(p => p.Expedientes)
            .Where(p => p.CuentaCiudadanaId == cuenta && p.RevocadoEn == null && p.Desde <= hoy && p.Hasta >= hoy).ToListAsync(ct);

    /// <summary>El permiso vigente que deja ver ese expediente (con descarga si alguno la da).</summary>
    private static async Task<(Expediente? E, PermisoEnteExterno? P)> ResolverAsync(SgdiDbContext db, Guid cuenta, Guid expedienteId, DateOnly hoy, CancellationToken ct)
    {
        PermisoEnteExterno? elegido = null;
        Expediente? exp = null;
        foreach (var p in await VigentesAsync(db, cuenta, hoy, ct))
        {
            var e = await ExpedientesDe(db, p).Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Id == expedienteId, ct);
            if (e is null) continue;
            exp = e;
            if (elegido is null || (p.PermiteDescarga && !elegido.PermiteDescarga)) elegido = p;
        }
        return (exp, elegido);
    }

    private static async Task<IResult> MisExpedientes(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var cuenta = PortalCiudadanoApi.CuentaDe(http.User);
        var hoy = Hoy(reloj);
        var permisos = await VigentesAsync(db, cuenta, hoy, ct);
        var lista = new Dictionary<Guid, ExpedienteOrganizacionDto>();
        foreach (var p in permisos)
        {
            var filas = await ExpedientesDe(db, p).OrderByDescending(e => e.CreadoEn).Take(500)
                .Select(e => new { e.Id, e.Codigo, e.Titulo, e.Descripcion, e.Estado,
                    Docs = e.Documentos.Count(d => d.Estado == EstadoDocumento.Registrado && (d.NivelAcceso == NivelesAcceso.Publico || d.NivelAcceso == NivelesAcceso.Interno)) })
                .ToListAsync(ct);
            foreach (var e in filas)
                if (!lista.TryGetValue(e.Id, out var ya) || (p.PermiteDescarga && !ya.PermiteDescarga) || p.Hasta > ya.Hasta)
                    lista[e.Id] = new ExpedienteOrganizacionDto(e.Id, e.Codigo, e.Titulo, e.Descripcion, p.Ente!.Nombre, p.Unidad!.Nombre,
                        e.Estado == EstadoExpediente.Abierto ? "Abierto" : "Cerrado", e.Docs, p.Hasta, p.PermiteDescarga || (ya?.PermiteDescarga ?? false));
        }
        var organizaciones = permisos.Select(p => new { ente = p.Ente!.Nombre, area = p.Unidad!.Nombre, p.Cargo, p.Desde, p.Hasta, p.PermiteDescarga, p.TodosLosExpedientes })
            .OrderBy(x => x.ente).ToList();
        return Results.Ok(new { organizaciones, expedientes = lista.Values.OrderBy(x => x.Ente).ThenByDescending(x => x.Codigo).ToList() });
    }

    private static async Task<IResult> MiExpediente(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var cuenta = PortalCiudadanoApi.CuentaDe(http.User);
        var (e, p) = await ResolverAsync(db, cuenta, id, Hoy(reloj), ct);
        if (e is null || p is null) return Respuestas.NoEncontrado("El expediente");
        var docs = await DocumentosVisibles(db, id).OrderBy(d => d.Folio).ThenBy(d => d.CreadoEn)
            .Select(d => new DocumentoAccesoDto(d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, d.Folio,
                d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.NombreArchivo).FirstOrDefault(),
                d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.Tamano).FirstOrDefault()))
            .ToListAsync(ct);
        return Results.Ok(new
        {
            expediente = new ExpedienteOrganizacionDto(e.Id, e.Codigo, e.Titulo, e.Descripcion, p.Ente!.Nombre, p.Unidad!.Nombre,
                e.Estado == EstadoExpediente.Abierto ? "Abierto" : "Cerrado", docs.Count, p.Hasta, p.PermiteDescarga),
            documentos = docs,
        });
    }

    /// <summary>Ver en línea o, si el permiso lo incluye, descargar. Cada consulta o descarga queda en la bitácora.</summary>
    private static async Task<IResult> Documento(Guid id, Guid documentoId, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct, bool descargar = false)
    {
        var cuenta = PortalCiudadanoApi.CuentaDe(http.User);
        var (e, p) = await ResolverAsync(db, cuenta, id, Hoy(reloj), ct);
        if (e is null || p is null || !await DocumentosVisibles(db, id).AnyAsync(d => d.Id == documentoId, ct)) return Respuestas.NoEncontrado("El documento");
        if (descargar && !p.PermiteDescarga) return Respuestas.Error("Su permiso es solo para ver los documentos en pantalla.", 403);
        var v = await db.Versiones.AsNoTracking().Include(a => a.Documento).Where(a => a.DocumentoId == documentoId && a.DestruidaEn == null)
            .OrderByDescending(a => a.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("El documento");
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) return Respuestas.Error("El archivo no pasó la verificación de integridad. Intente más tarde.", 500);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, descargar ? "permiso_ente.descarga" : "permiso_ente.consulta",
            Descripcion: $"{(descargar ? "Descarga" : "Consulta")} en el portal de {v.Documento!.Codigo} v{v.Numero} ({e.Codigo}) por {p.Ente!.Nombre} ({p.Codigo}).",
            EntidadTipo: "Documento", EntidadId: documentoId.ToString(), Usuario: http.User.FindFirstValue("unique_name")), ct);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = $"{(descargar ? "attachment" : "inline")}; filename*=UTF-8''{Uri.EscapeDataString(v.NombreArchivo)}";
        return Results.Bytes(ms.ToArray(), v.TipoContenido);
    }
}
