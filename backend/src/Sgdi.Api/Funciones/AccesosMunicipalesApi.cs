using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudAccesoPortal([Required, MaxLength(60)] string Municipalidad, [Required, MinLength(3), MaxLength(150)] string Cargo,
    [Required, MinLength(3), MaxLength(60)] string Expediente, [Required, MinLength(20), MaxLength(2000)] string Motivo);
public sealed record AprobacionAcceso(DateOnly VenceEl, bool IncluyeConfidenciales, [MaxLength(1000)] string? Observacion, bool PermiteSubir = false, bool ExigeFirma = false);
public sealed record HabilitacionAcceso(Guid ExpedienteId, [Required, EmailAddress, MaxLength(200)] string Correo, [Required, MaxLength(60)] string Municipalidad,
    [Required, MinLength(3), MaxLength(150)] string Cargo, DateOnly VenceEl, bool IncluyeConfidenciales, bool PermiteSubir, [MaxLength(1000)] string? Observacion, bool ExigeFirma = false);
public sealed record IncorporacionAporte([Required, MaxLength(300)] string Titulo, [MaxLength(2000)] string? Asunto, [Required, MaxLength(60)] string TipoDocumental,
    [Required, MaxLength(10)] string NivelAcceso, DateOnly? FechaDocumento, [MaxLength(500)] string? PalabrasClave, IReadOnlyDictionary<string, string?>? Metadatos = null);
public sealed record AportePortalDto(Guid Id, string Titulo, string NombreArchivo, string Estado, string? Documento, string? Observacion, DateTimeOffset CreadoEn,
    string FirmaEstado = RevisionFirmas.SinFirma, string? FirmaDetalle = null);
public sealed record AporteInternoDto(Guid Id, string Titulo, string? Descripcion, string NombreArchivo, long Tamano, string Estado, string Persona, string Cargo,
    string Municipalidad, string Acceso, Guid ExpedienteId, string Expediente, string TituloExpediente, Guid? DocumentoId, string? Documento, string? Observacion,
    string? RevisadoPor, DateTimeOffset? RevisadoEn, DateTimeOffset CreadoEn, bool PuedeIncorporar, string FirmaEstado, string? FirmaDetalle);
public sealed record MotivoAcceso([Required, MinLength(5), MaxLength(1000)] string Motivo);

public sealed record MunicipalidadDto(string Codigo, string Nombre, string? Provincia);
public sealed record AccesoPortalDto(string Codigo, string Municipalidad, string Cargo, string Expediente, string? TituloExpediente, string Estado,
    DateOnly? VenceEl, bool Vigente, string? Observacion, DateTimeOffset CreadoEn, DateTimeOffset? ResueltaEn, bool PermiteSubir = false, bool ExigeFirma = false);
public sealed record DocumentoAccesoDto(Guid Id, string Codigo, string Titulo, string? TipoDocumental, DateOnly? Fecha, int? Folio, string? NombreArchivo, long Tamano);
public sealed record AccesoInternoDto(Guid Id, string Codigo, string Persona, string Correo, string? Identificacion, string Municipalidad, string Cargo,
    Guid ExpedienteId, string Expediente, string TituloExpediente, string? Unidad, string Motivo, string Estado, DateOnly? VenceEl, bool IncluyeConfidenciales,
    string? Observacion, string? ResueltaPor, DateTimeOffset? ResueltaEn, DateTimeOffset CreadoEn, bool PuedeResolver, bool PermiteSubir, bool HabilitadaPorGestor, bool ExigeFirma);

/// <summary>
/// Acceso de gobiernos locales a expedientes: una persona con cuenta en el portal elige su municipalidad (catálogo «municipalidad»),
/// indica su cargo, el expediente y el motivo. La jefatura de la unidad dueña del expediente la aprueba (con fecha de vencimiento)
/// o la rechaza; aprobada, la persona consulta el expediente en el portal en solo lectura. Todo queda en la bitácora.
/// </summary>
public static partial class AccesosMunicipalesApi
{
    public const string Catalogo = "municipalidad";
    private const int MaxDiasVigencia = 366;

    /// <summary>Rutas del portal: la lista pública de municipalidades y, con sesión de ciudadano, las solicitudes.</summary>
    public static void MapearPortal(RouteGroupBuilder publico, RouteGroupBuilder conCuenta)
    {
        publico.MapGet("/municipalidades", Municipalidades);
        conCuenta.MapGet("/accesos", MisAccesos);
        conCuenta.MapPost("/accesos", Solicitar);
        conCuenta.MapGet("/accesos/{codigo}", MiAcceso);
        conCuenta.MapGet("/accesos/{codigo}/documentos/{documentoId:guid}", Consultar);
        conCuenta.MapPost("/accesos/{codigo}/aportes", Subir).DisableAntiforgery();
        conCuenta.MapGet("/accesos/{codigo}/aportes/{aporteId:guid}/comprobante", Comprobante);
    }

    /// <summary>Rutas internas: la jefatura dueña (o quien gestiona solicitudes) revisa, aprueba, rechaza o revoca.</summary>
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/accesos-municipales").WithTags("Accesos de municipalidades").RequireAuthorization();
        g.MapGet("/", Listar);
        g.MapPost("/{id:guid}/aprobar", Aprobar);
        g.MapPost("/{id:guid}/rechazar", Rechazar);
        g.MapPost("/{id:guid}/revocar", Revocar);
        g.MapGet("/cuenta", BuscarCuenta);
        g.MapPost("/habilitar", Habilitar);
        g.MapGet("/aportes", Aportes);
        g.MapGet("/aportes/{id:guid}/archivo", ArchivoAporte);
        g.MapPost("/aportes/{id:guid}/incorporar", Incorporar);
        g.MapPost("/aportes/{id:guid}/rechazar", RechazarAporte);
    }

    // ───────────── Portal ─────────────

    private static async Task<IResult> Municipalidades(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == Catalogo && c.Activo).OrderBy(c => c.Nombre)
            .Select(c => new MunicipalidadDto(c.Codigo, c.Nombre, c.Descripcion)).ToListAsync(ct));

    private static Guid Cuenta(ClaimsPrincipal u) => PortalCiudadanoApi.CuentaDe(u);

    private static bool Vigente(SolicitudAccesoExpediente s, DateOnly hoy) => s.Estado == EstadoAccesoExpediente.Aprobada && s.VenceEl is { } v && v >= hoy;

    private static DateOnly Hoy(TimeProvider reloj) => DateOnly.FromDateTime(reloj.GetLocalNow().DateTime);

    private static async Task<IResult> MisAccesos(HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var hoy = Hoy(reloj);
        var l = await db.AccesosExpediente.AsNoTracking().Include(x => x.Expediente).Where(x => x.CuentaCiudadanaId == id)
            .OrderByDescending(x => x.CreadoEn).Take(100).ToListAsync(ct);
        return Results.Ok(l.Select(x => DtoPortal(x, hoy)));
    }

    private static AccesoPortalDto DtoPortal(SolicitudAccesoExpediente x, DateOnly hoy)
    {
        var vigente = Vigente(x, hoy);
        var estado = x.Estado == EstadoAccesoExpediente.Aprobada && !vigente ? "Vencida" : x.Estado.ToString();
        // El título del expediente solo se muestra si la solicitud se aprobó (pedir un código no revela de qué trata).
        return new AccesoPortalDto(x.Codigo, x.Municipalidad, x.Cargo, x.Expediente?.Codigo ?? "", x.Estado == EstadoAccesoExpediente.Aprobada ? x.Expediente?.Titulo : null,
            estado, x.VenceEl, vigente, x.Observacion, x.CreadoEn, x.ResueltaEn, vigente && x.PermiteSubir, x.ExigeFirma);
    }

    private static async Task<IResult> Solicitar(SolicitudAccesoPortal s, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var muni = await db.Catalogos.AsNoTracking().FirstOrDefaultAsync(c => c.Catalogo == Catalogo && c.Codigo == s.Municipalidad && c.Activo, ct);
        if (muni is null) return Respuestas.Validacion("municipalidad", "Elija su municipalidad de la lista.");
        var codigoExp = s.Expediente.Trim().ToUpperInvariant();
        // Los restringidos no se pueden pedir desde el portal; la respuesta es la misma que si no existiera.
        var exp = await db.Expedientes.AsNoTracking().Where(e => e.Codigo.ToUpper() == codigoExp && e.NivelAcceso != NivelesAcceso.Restringido)
            .Select(e => new { e.Id, e.Codigo, e.Titulo, e.UnidadId, e.ResponsableId }).FirstOrDefaultAsync(ct);
        if (exp is null) return Respuestas.Validacion("expediente", "No encontramos un expediente con ese código que se pueda solicitar. Revise el código que le indicaron.");
        if (await db.AccesosExpediente.AnyAsync(x => x.CuentaCiudadanaId == id && x.ExpedienteId == exp.Id && x.Estado == EstadoAccesoExpediente.Pendiente, ct))
            return Respuestas.Error("Ya tiene una solicitud pendiente para ese expediente.", 409);
        if (await db.AccesosExpediente.CountAsync(x => x.CuentaCiudadanaId == id && x.Estado == EstadoAccesoExpediente.Pendiente, ct) >= 10)
            return Respuestas.Error("Tiene 10 solicitudes pendientes: espere a que se resuelvan antes de presentar otra.", 409);

        var ahora = reloj.GetUtcNow();
        var prefijo = $"AEX-{ahora.Year}-";
        var n = await db.AccesosExpediente.CountAsync(x => x.Codigo.StartsWith(prefijo), ct) + 1;
        var sol = new SolicitudAccesoExpediente
        {
            Codigo = $"{prefijo}{n:0000}", CuentaCiudadanaId = id, MunicipalidadCodigo = muni.Codigo, Municipalidad = muni.Nombre,
            Cargo = s.Cargo.Trim(), ExpedienteId = exp.Id, Motivo = s.Motivo.Trim(),
        };
        db.AccesosExpediente.Add(sol);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.solicitud",
            Descripcion: $"{sol.Municipalidad} ({sol.Cargo}) pide acceso a {exp.Codigo} con {sol.Codigo}.", EntidadTipo: "Expediente", EntidadId: exp.Id.ToString(),
            Usuario: http.User.FindFirstValue("unique_name")), ct);
        var resolutores = await ResolutoresAsync(db, exp.UnidadId, exp.ResponsableId, ahora, ct);
        await avisos.AUsuariosAsync(resolutores, new Aviso("acceso.municipal", $"Acceso solicitado a {exp.Codigo}",
            $"{sol.Municipalidad} ({sol.Cargo}) pide consultar «{exp.Titulo}». Apruébelo o rechácelo.", "/accesos-municipales"), null, ct);
        return Results.Created($"/api/ciudadano/accesos/{sol.Codigo}", new AccesoPortalDto(sol.Codigo, sol.Municipalidad, sol.Cargo, exp.Codigo, null,
            sol.Estado.ToString(), null, false, null, sol.CreadoEn, null));
    }

    private static async Task<IResult> MiAcceso(string codigo, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var x = await db.AccesosExpediente.AsNoTracking().Include(a => a.Expediente).FirstOrDefaultAsync(a => a.Codigo == codigo && a.CuentaCiudadanaId == id, ct);
        if (x is null) return Respuestas.NoEncontrado("La solicitud");
        var hoy = Hoy(reloj);
        var dto = DtoPortal(x, hoy);
        var documentos = Vigente(x, hoy)
            ? await DocumentosVisibles(db, x).OrderBy(d => d.Folio ?? int.MaxValue).ThenBy(d => d.CreadoEn)
                .Select(d => new DocumentoAccesoDto(d.Id, d.NumeroOficial ?? d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, d.Folio,
                    d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.NombreArchivo).FirstOrDefault(),
                    d.Versiones.Where(v => v.DestruidaEn == null).OrderByDescending(v => v.Numero).Select(v => v.Tamano).FirstOrDefault()))
                .ToListAsync(ct)
            : [];
        var aportes = await db.AportesMunicipales.AsNoTracking().Where(a => a.AccesoId == x.Id).OrderByDescending(a => a.CreadoEn)
            .Select(a => new AportePortalDto(a.Id, a.Titulo, a.NombreArchivo, a.Estado.ToString(),
                a.DocumentoId == null ? null : db.Documentos.Where(d => d.Id == a.DocumentoId).Select(d => d.Codigo).FirstOrDefault(), a.Observacion, a.CreadoEn,
                a.FirmaEstado, a.FirmaDetalle))
            .ToListAsync(ct);
        return Results.Ok(new { solicitud = dto, documentos, aportes });
    }

    /// <summary>Documentos vigentes del expediente que la aprobación deja ver: públicos y de uso interno, y confidenciales si se incluyeron.</summary>
    private static IQueryable<Documento> DocumentosVisibles(SgdiDbContext db, SolicitudAccesoExpediente x)
        => db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == x.ExpedienteId && d.Estado == EstadoDocumento.Registrado
            && (d.NivelAcceso == NivelesAcceso.Publico || d.NivelAcceso == NivelesAcceso.Interno || (x.IncluyeConfidenciales && d.NivelAcceso == NivelesAcceso.Confidencial)));

    /// <summary>Consulta en línea (se abre en el navegador, no como descarga). Cada apertura queda en la bitácora.</summary>
    private static async Task<IResult> Consultar(string codigo, Guid documentoId, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var x = await db.AccesosExpediente.AsNoTracking().FirstOrDefaultAsync(a => a.Codigo == codigo && a.CuentaCiudadanaId == id, ct);
        if (x is null || !Vigente(x, Hoy(reloj)) || !await DocumentosVisibles(db, x).AnyAsync(d => d.Id == documentoId, ct)) return Respuestas.NoEncontrado("El documento");
        var v = await db.Versiones.AsNoTracking().Include(a => a.Documento).Where(a => a.DocumentoId == documentoId && a.DestruidaEn == null)
            .OrderByDescending(a => a.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("El documento");
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) return Respuestas.Error("El archivo no pasó la verificación de integridad. Intente más tarde.", 500);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.consulta",
            Descripcion: $"Consulta en el portal de {v.Documento!.Codigo} v{v.Numero} por {x.Municipalidad} ({x.Codigo}).",
            EntidadTipo: "Documento", EntidadId: documentoId.ToString(), Usuario: http.User.FindFirstValue("unique_name")), ct);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = $"inline; filename*=UTF-8''{Uri.EscapeDataString(v.NombreArchivo)}";
        return Results.Bytes(ms.ToArray(), v.TipoContenido);
    }

    // ───────────── Interno ─────────────

    /// <summary>Jefaturas de la unidad dueña; sin jefatura, la persona responsable del expediente.</summary>
    private static async Task<List<Guid>> ResolutoresAsync(SgdiDbContext db, Guid? unidadId, Guid? responsableId, DateTimeOffset ahora, CancellationToken ct)
    {
        var l = unidadId is { } u ? await Acuerdos.AmbitoAcuerdos.JefaturasAsync(db, u, ahora, ct) : [];
        if (l.Count == 0 && responsableId is { } r) l.Add(r);
        return l;
    }

    private static async Task<bool> GestionaAsync(HttpContext http, CancellationToken ct)
        => (await http.RequestServices.GetRequiredService<ServicioPermisos>().EstadoAsync(http.User.IdObligatorio(), ct)).Permisos.Contains(Permisos.SolicitudesGestionar);

    private static async Task<bool> PuedeResolverAsync(SgdiDbContext db, HttpContext http, Guid? unidadExpediente, DateTimeOffset ahora, CancellationToken ct)
    {
        var u = http.User;
        if (await GestionaAsync(http, ct)) return true;
        return unidadExpediente is { } un && (await Acuerdos.AmbitoAcuerdos.JefaturasAsync(db, un, ahora, ct)).Contains(u.IdObligatorio());
    }

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct,
        string estado = "pendientes", Guid? expedienteId = null)
    {
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var gestiona = await GestionaAsync(http, ct);
        // Las unidades donde la persona es jefatura vigente.
        var miUnidad = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo).Select(x => x.UnidadId).FirstOrDefaultAsync(ct);
        var jefe = miUnidad is { } mu && (await Acuerdos.AmbitoAcuerdos.JefaturasAsync(db, mu, ahora, ct)).Contains(yo);
        var q = db.AccesosExpediente.AsNoTracking().Include(x => x.Cuenta).Include(x => x.Expediente).ThenInclude(e => e!.Unidad).AsQueryable();
        // Con un expediente indicado, quien lo gestiona (nivel Administrar) ve todos sus accesos.
        var gestorExp = expedienteId is { } eid && await NivelAsync(acceso, yo, eid, ct) >= NivelPermiso.Administrar;
        if (expedienteId is { } fid) q = q.Where(x => x.ExpedienteId == fid);
        if (!gestiona && !gestorExp) q = q.Where(x => (jefe && x.Expediente!.UnidadId == miUnidad) || x.Expediente!.ResponsableId == yo || x.ResueltaPor == yo);
        if (estado == "pendientes") q = q.Where(x => x.Estado == EstadoAccesoExpediente.Pendiente);
        var l = await q.OrderByDescending(x => x.CreadoEn).Take(300).ToListAsync(ct);
        var ids = l.Where(x => x.ResueltaPor != null).Select(x => x.ResueltaPor!.Value).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(l.Select(x => new AccesoInternoDto(x.Id, x.Codigo, x.Cuenta!.NombreCompleto, x.Cuenta.Correo, x.Cuenta.Identificacion, x.Municipalidad, x.Cargo,
            x.ExpedienteId, x.Expediente!.Codigo, x.Expediente.Titulo, x.Expediente.Unidad?.Nombre, x.Motivo,
            x.Estado == EstadoAccesoExpediente.Aprobada && !Vigente(x, Hoy(reloj)) ? "Vencida" : x.Estado.ToString(), x.VenceEl, x.IncluyeConfidenciales,
            x.Observacion, x.ResueltaPor is { } r ? nombres.GetValueOrDefault(r) : null, x.ResueltaEn, x.CreadoEn,
            gestiona || gestorExp || (jefe && x.Expediente.UnidadId == miUnidad) || x.Expediente.ResponsableId == yo || x.ResueltaPor == yo,
            x.PermiteSubir, x.HabilitadaPorGestor, x.ExigeFirma)));
    }

    private static async Task<(SolicitudAccesoExpediente? S, IResult? Error)> CargarParaResolverAsync(Guid id, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var s = await db.AccesosExpediente.Include(x => x.Expediente).Include(x => x.Cuenta).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return (null, Respuestas.NoEncontrado("La solicitud"));
        var yo = http.User.IdObligatorio();
        var puede = s.Expediente!.ResponsableId == yo || s.ResueltaPor == yo || await PuedeResolverAsync(db, http, s.Expediente.UnidadId, reloj.GetUtcNow(), ct)
            || await NivelAsync(http.RequestServices.GetRequiredService<ControlAccesoDocumentos>(), yo, s.ExpedienteId, ct) >= NivelPermiso.Administrar;
        return puede ? (s, null) : (null, Respuestas.Error("Solo la jefatura de la unidad dueña o quien gestiona el expediente puede resolver esta solicitud.", 403));
    }

    private static async Task<IResult> Aprobar(Guid id, AprobacionAcceso a, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (s, error) = await CargarParaResolverAsync(id, http, db, reloj, ct);
        if (s is null) return error!;
        if (s.Estado != EstadoAccesoExpediente.Pendiente) return Respuestas.Error("La solicitud ya se resolvió.", 409);
        var hoy = Hoy(reloj);
        if (a.VenceEl < hoy || a.VenceEl > hoy.AddDays(MaxDiasVigencia)) return Respuestas.Validacion("venceEl", "La fecha de vencimiento debe estar entre hoy y un año.");
        s.Estado = EstadoAccesoExpediente.Aprobada; s.VenceEl = a.VenceEl; s.IncluyeConfidenciales = a.IncluyeConfidenciales && s.Expediente!.NivelAcceso != NivelesAcceso.Restringido;
        s.Observacion = string.IsNullOrWhiteSpace(a.Observacion) ? null : a.Observacion.Trim();
        s.PermiteSubir = a.PermiteSubir && s.Expediente!.Estado == EstadoExpediente.Abierto;
        s.ExigeFirma = s.PermiteSubir && a.ExigeFirma;
        s.ResueltaPor = http.User.IdObligatorio(); s.ResueltaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.aprobada",
            Descripcion: $"Acceso a {s.Expediente!.Codigo} aprobado a {s.Municipalidad} ({s.Codigo}) hasta el {a.VenceEl:dd/MM/yyyy}{(s.IncluyeConfidenciales ? ", con confidenciales" : "")}{(s.PermiteSubir ? ", con carga de documentos" : "")}{(s.ExigeFirma ? " (solo con firma digital)" : "")}.",
            EntidadTipo: "Expediente", EntidadId: s.ExpedienteId.ToString()), ct);
        await AvisarAsync(http, s, $"Acceso aprobado: {s.Expediente.Codigo}",
            $"Puede consultar el expediente «{s.Expediente.Titulo}» en el portal hasta el {a.VenceEl:dd/MM/yyyy}." + (s.PermiteSubir ? " También puede subirle documentos" + (s.ExigeFirma ? ", siempre con firma digital válida." : ".") : "") + (s.Observacion is null ? "" : $" Observación: {s.Observacion}"), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Rechazar(Guid id, MotivoAcceso m, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (s, error) = await CargarParaResolverAsync(id, http, db, reloj, ct);
        if (s is null) return error!;
        if (s.Estado != EstadoAccesoExpediente.Pendiente) return Respuestas.Error("La solicitud ya se resolvió.", 409);
        s.Estado = EstadoAccesoExpediente.Rechazada; s.Observacion = m.Motivo.Trim(); s.ResueltaPor = http.User.IdObligatorio(); s.ResueltaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.rechazada",
            Descripcion: $"Acceso a {s.Expediente!.Codigo} rechazado a {s.Municipalidad} ({s.Codigo}): {s.Observacion}", EntidadTipo: "Expediente", EntidadId: s.ExpedienteId.ToString()), ct);
        await AvisarAsync(http, s, $"Solicitud {s.Codigo} rechazada", $"Su solicitud de acceso al expediente {s.Expediente.Codigo} fue rechazada. Motivo: {s.Observacion}", ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Revocar(Guid id, MotivoAcceso m, HttpContext http, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (s, error) = await CargarParaResolverAsync(id, http, db, reloj, ct);
        if (s is null) return error!;
        if (s.Estado != EstadoAccesoExpediente.Aprobada) return Respuestas.Error("Solo se revoca un acceso aprobado.", 409);
        s.Estado = EstadoAccesoExpediente.Revocada; s.Observacion = m.Motivo.Trim(); s.ResueltaPor = http.User.IdObligatorio(); s.ResueltaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.revocada",
            Descripcion: $"Acceso a {s.Expediente!.Codigo} revocado a {s.Municipalidad} ({s.Codigo}): {s.Observacion}", EntidadTipo: "Expediente", EntidadId: s.ExpedienteId.ToString()), ct);
        await AvisarAsync(http, s, $"Acceso revocado: {s.Expediente.Codigo}", $"Ya no puede consultar el expediente {s.Expediente.Codigo}. Motivo: {s.Observacion}", ct);
        return Results.NoContent();
    }

    private static async Task<NivelPermiso> NivelAsync(ControlAccesoDocumentos acceso, Guid usuario, Guid expedienteId, CancellationToken ct)
        => await acceso.NivelExpedienteAsync(await acceso.SolicitanteAsync(usuario, ct), expedienteId, ct);

    // ───────────── Habilitación directa por el gestor ─────────────

    /// <summary>Busca una cuenta del portal por su correo exacto (no se listan cuentas: evita exponer a quienes usan el portal).</summary>
    private static async Task<IResult> BuscarCuenta(string correo, SgdiDbContext db, CancellationToken ct)
    {
        var c = (correo ?? "").Trim().ToLowerInvariant();
        if (c.Length < 5 || !c.Contains('@')) return Respuestas.Validacion("correo", "Escriba el correo con el que la persona se registró en el portal.");
        var cuenta = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Correo.ToLower() == c)
            .Select(x => new { x.NombreCompleto, x.Identificacion, verificada = x.CorreoVerificadoEn != null }).FirstOrDefaultAsync(ct);
        return cuenta is null ? Respuestas.NoEncontrado("Una cuenta del portal con ese correo") : Results.Ok(cuenta);
    }

    /// <summary>
    /// Quien gestiona el expediente (nivel Administrar: decide quién tiene acceso) habilita directamente a una persona con cuenta en
    /// el portal, con fecha de vencimiento y, si quiere, con permiso para subir documentos.
    /// </summary>
    private static async Task<IResult> Habilitar(HabilitacionAcceso h, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (await NivelAsync(acceso, yo, h.ExpedienteId, ct) < NivelPermiso.Administrar)
            return Respuestas.Error("Solo quien gestiona el expediente (nivel Administrar) puede habilitar el acceso desde el portal.", 403);
        var exp = await db.Expedientes.FirstOrDefaultAsync(e => e.Id == h.ExpedienteId, ct);
        if (exp is null) return Respuestas.NoEncontrado("El expediente");
        if (exp.NivelAcceso == NivelesAcceso.Restringido) return Respuestas.Validacion("expedienteId", "Un expediente restringido no se puede consultar desde el portal.");
        var correo = h.Correo.Trim().ToLowerInvariant();
        var cuenta = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo.ToLower() == correo, ct);
        if (cuenta is null) return Respuestas.Validacion("correo", "No hay una cuenta del portal con ese correo. Pida a la persona que se registre primero.");
        if (cuenta.CorreoVerificadoEn is null) return Respuestas.Validacion("correo", "La persona aún no confirmó su correo en el portal.");
        var muni = await db.Catalogos.AsNoTracking().FirstOrDefaultAsync(c => c.Catalogo == Catalogo && c.Codigo == h.Municipalidad && c.Activo, ct);
        if (muni is null) return Respuestas.Validacion("municipalidad", "Elija la municipalidad de la lista.");
        var hoy = Hoy(reloj);
        if (h.VenceEl < hoy || h.VenceEl > hoy.AddDays(MaxDiasVigencia)) return Respuestas.Validacion("venceEl", "La fecha de vencimiento debe estar entre hoy y un año.");
        if (await db.AccesosExpediente.AnyAsync(x => x.CuentaCiudadanaId == cuenta.Id && x.ExpedienteId == exp.Id
                && (x.Estado == EstadoAccesoExpediente.Pendiente || (x.Estado == EstadoAccesoExpediente.Aprobada && x.VenceEl >= hoy)), ct))
            return Respuestas.Error("Esa persona ya tiene un acceso vigente o una solicitud pendiente para este expediente.", 409);

        var ahora = reloj.GetUtcNow();
        var prefijo = $"AEX-{ahora.Year}-";
        var n = await db.AccesosExpediente.CountAsync(x => x.Codigo.StartsWith(prefijo), ct) + 1;
        var s = new SolicitudAccesoExpediente
        {
            Codigo = $"{prefijo}{n:0000}", CuentaCiudadanaId = cuenta.Id, Cuenta = cuenta, MunicipalidadCodigo = muni.Codigo, Municipalidad = muni.Nombre,
            Cargo = h.Cargo.Trim(), ExpedienteId = exp.Id, Expediente = exp, Motivo = "Habilitada por quien gestiona el expediente.",
            Estado = EstadoAccesoExpediente.Aprobada, VenceEl = h.VenceEl, IncluyeConfidenciales = h.IncluyeConfidenciales,
            PermiteSubir = h.PermiteSubir && exp.Estado == EstadoExpediente.Abierto, HabilitadaPorGestor = true,
            ExigeFirma = h.PermiteSubir && h.ExigeFirma,
            Observacion = string.IsNullOrWhiteSpace(h.Observacion) ? null : h.Observacion.Trim(), ResueltaPor = yo, ResueltaEn = ahora,
        };
        db.AccesosExpediente.Add(s);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.habilitada",
            Descripcion: $"Acceso a {exp.Codigo} habilitado a {cuenta.NombreCompleto} ({s.Municipalidad}) hasta el {h.VenceEl:dd/MM/yyyy}{(s.PermiteSubir ? ", con carga de documentos" : "")}{(s.ExigeFirma ? " (solo con firma digital)" : "")} ({s.Codigo}).",
            EntidadTipo: "Expediente", EntidadId: exp.Id.ToString()), ct);
        await AvisarAsync(http, s, $"Tiene acceso al expediente {exp.Codigo}",
            $"Puede consultar el expediente «{exp.Titulo}» en el portal hasta el {h.VenceEl:dd/MM/yyyy}." + (s.PermiteSubir ? " También puede subirle documentos" + (s.ExigeFirma ? ", siempre con firma digital válida" : "") + "; se incorporan cuando el responsable los revisa." : "")
            + (s.Observacion is null ? "" : $" Observación: {s.Observacion}"), ct);
        return Results.Created($"/api/accesos-municipales?expedienteId={exp.Id}", new { s.Id, s.Codigo });
    }

    // ───────────── Aportes: documentos que suben desde el portal ─────────────

    public const int MaxAporteMb = 20;
    public const int MaxAportesPendientes = 20;

    /// <summary>La persona sube un documento: queda pendiente (fuera del expediente) hasta que el responsable lo revisa y lo incorpora.</summary>
    private static async Task<IResult> Subir(string codigo, HttpRequest req, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, TimeProvider reloj,
        IRegistroBitacora bitacora, ServicioNotificaciones avisos, ClienteFirmaDigital firmas, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var x = await db.AccesosExpediente.Include(a => a.Expediente).FirstOrDefaultAsync(a => a.Codigo == codigo && a.CuentaCiudadanaId == id, ct);
        if (x is null || !Vigente(x, Hoy(reloj)) || !x.PermiteSubir) return Respuestas.Error("Su acceso no le permite subir documentos a este expediente.", 403);
        if (x.Expediente!.Estado != EstadoExpediente.Abierto) return Respuestas.Error("El expediente está cerrado: ya no recibe documentos.", 409);
        if (!req.HasFormContentType) return Respuestas.Validacion("archivo", "Adjunte un archivo.");
        var form = await req.ReadFormAsync(ct);
        var titulo = form["titulo"].ToString().Trim();
        var descripcion = form["descripcion"].ToString().Trim();
        if (titulo.Length is < 3 or > 300) return Respuestas.Validacion("titulo", "Indique de qué se trata el documento (de 3 a 300 caracteres).");
        if (descripcion.Length > 2000) return Respuestas.Validacion("descripcion", "La descripción admite hasta 2000 caracteres.");
        var archivo = form.Files.GetFile("archivo");
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte un archivo.");
        if (archivo.Length > MaxAporteMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El archivo supera el máximo de {MaxAporteMb} MB.");
        if (await db.AportesMunicipales.CountAsync(a => a.AccesoId == x.Id && a.Estado == EstadoAporte.Pendiente, ct) >= MaxAportesPendientes)
            return Respuestas.Error($"Tiene {MaxAportesPendientes} documentos esperando revisión: espere a que los revisen antes de subir más.", 409);
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        if (PortalCiudadanoApi.TipoAdjunto(bytes) is not { } tipo) return Respuestas.Validacion("archivo", "Solo se aceptan archivos PDF, JPG o PNG.");
        var nombre = Documentos.NombreSeguro(archivo.FileName);
        if (!nombre.EndsWith("." + tipo.Ext, StringComparison.OrdinalIgnoreCase) && !(tipo.Ext == "jpg" && nombre.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)))
            nombre = Path.GetFileNameWithoutExtension(nombre) + "." + tipo.Ext;
        // Seguridad del archivo antes de cualquier otra cosa: antivirus obligatorio (sin análisis no se recibe) y, en los PDF,
        // ningún contenido activo (código, acciones que ejecutan programas, archivos incrustados), vía habitual del ransomware.
        if (await AnalizarAsync(http, bytes, ct) is { } bloqueo)
        {
            if (bloqueo.Amenaza is { } amenaza)
                await BloqueosAntivirus.RegistrarAsync(db, bitacora, avisos, amenaza, $"portal: carga de {x.Municipalidad} a {x.Expediente.Codigo} ({x.Codigo})",
                    null, http.User.FindFirstValue("unique_name"), ct);
            return bloqueo.Resultado;
        }
        if (ContenidoActivoPdf(bytes) is { } activo)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "acceso_municipal.aporte_contenido_activo", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Se rechazó «{titulo}» ({nombre}) que {x.Municipalidad} intentó subir a {x.Expediente.Codigo}: el PDF trae {activo}.", "Expediente", x.ExpedienteId.ToString(),
                Detalle: new { acceso = x.Codigo, activo, sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) }, Usuario: http.User.FindFirstValue("unique_name")), ct);
            return Respuestas.Validacion("archivo", $"El archivo fue rechazado por seguridad: el PDF trae {activo}. Guárdelo de nuevo como PDF sin contenido activo (por ejemplo, «Imprimir a PDF») e intente otra vez.");
        }
        // Firma digital: si trae, se valida contra la jerarquía nacional (Ley 8454); una firma no válida rechaza la carga y,
        // si no se pudo comprobar (servicio de validación o del BCCR caído), se pide reintentar. Sin firma se admite y se anota.
        var revision = await RevisionFirmas.RevisarAsync(bytes, nombre, firmas, ct);
        if (RevisionFirmas.Rechazo(revision) is { } rechazo)
        {
            if (revision.Estado == RevisionFirmas.Invalida)
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acceso_municipal.aporte_firma_invalida", ResultadoEvento.Denegado, SeveridadEvento.Media,
                    $"Se rechazó «{titulo}» ({nombre}) que {x.Municipalidad} intentó subir a {x.Expediente.Codigo}: firma digital no válida.", "Expediente", x.ExpedienteId.ToString(),
                    Detalle: new { acceso = x.Codigo, revision.Mensaje }, Usuario: http.User.FindFirstValue("unique_name")), ct);
            // A la persona del portal no se le muestran detalles técnicos del servicio de validación.
            return revision.Estado == RevisionFirmas.NoVerificable
                ? Respuestas.Error("El documento trae firma digital, pero en este momento no se pudo comprobar si es válida. Intente de nuevo en unos minutos.", 503)
                : rechazo;
        }
        if (x.ExigeFirma && revision.Estado != RevisionFirmas.Valida)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acceso_municipal.aporte_sin_firma", ResultadoEvento.Denegado, SeveridadEvento.Info,
                $"Se rechazó «{titulo}» ({nombre}) que {x.Municipalidad} intentó subir a {x.Expediente.Codigo}: el acceso exige firma digital y el documento no la trae.",
                "Expediente", x.ExpedienteId.ToString(), Detalle: new { acceso = x.Codigo }, Usuario: http.User.FindFirstValue("unique_name")), ct);
            return Respuestas.Validacion("archivo", "Este expediente solo recibe documentos con firma digital válida. Fírmelo con su Firma Digital (en PDF) e intente de nuevo.");
        }
        var detalleFirma = revision.Estado == RevisionFirmas.Valida && revision.Verificacion is { } ver
            ? revision.Mensaje + " " + string.Join("; ", ver.Detalle.Select(d => d.Firmante ?? "Firmante sin nombre"))
            : revision.Mensaje;
        if (detalleFirma.Length > 1000) detalleFirma = detalleFirma[..1000];
        var cifrado = await almacenamiento.GuardarArchivoAsync(bytes, NivelesAcceso.Confidencial, ct);
        var a = new AporteMunicipal
        {
            AccesoId = x.Id, ExpedienteId = x.ExpedienteId, Titulo = titulo, Descripcion = descripcion.Length == 0 ? null : descripcion,
            NombreArchivo = nombre, TipoContenido = tipo.Tipo, Archivo = cifrado,
            FirmaEstado = revision.Estado == RevisionFirmas.Valida ? RevisionFirmas.Valida : RevisionFirmas.SinFirma, FirmaDetalle = detalleFirma,
        };
        db.AportesMunicipales.Add(a);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acceso_municipal.aporte",
            Descripcion: $"{x.Municipalidad} subió «{titulo}» ({nombre}, {bytes.Length:N0} bytes, {(a.FirmaEstado == RevisionFirmas.Valida ? "con firma digital válida" : "sin firma digital")}) al expediente {x.Expediente.Codigo}; queda pendiente de revisión.",
            EntidadTipo: "Expediente", EntidadId: x.ExpedienteId.ToString(), Detalle: new { acceso = x.Codigo, sha256 = cifrado.HuellaSha256, firma = a.FirmaEstado, a.FirmaDetalle }, Usuario: http.User.FindFirstValue("unique_name")), ct);
        var revisores = await ResolutoresAsync(db, x.Expediente.UnidadId, x.Expediente.ResponsableId, reloj.GetUtcNow(), ct);
        if (x.Expediente.ResponsableId is { } resp && !revisores.Contains(resp)) revisores.Add(resp);
        if (x.ResueltaPor is { } quien && !revisores.Contains(quien)) revisores.Add(quien);
        await avisos.AUsuariosAsync(revisores, new Aviso("acceso.aporte", $"Documento por revisar en {x.Expediente.Codigo}",
            $"{x.Municipalidad} subió «{titulo}». Revíselo, complete sus datos e incorpórelo al expediente.", "/accesos-municipales?vista=aportes"), null, ct);
        return Results.Ok(new AportePortalDto(a.Id, a.Titulo, a.NombreArchivo, a.Estado.ToString(), null, null, a.CreadoEn, a.FirmaEstado, a.FirmaDetalle));
    }

    /// <summary>Recibo PDF de un documento que la persona subió (lo puede descargar en cualquier momento).</summary>
    private static async Task<IResult> Comprobante(string codigo, Guid aporteId, HttpContext http, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var id = Cuenta(http.User);
        var a = await db.AportesMunicipales.AsNoTracking()
            .Include(x => x.Acceso!).ThenInclude(s => s.Cuenta)
            .Include(x => x.Acceso!).ThenInclude(s => s.Expediente)
            .FirstOrDefaultAsync(x => x.Id == aporteId && x.Acceso!.Codigo == codigo && x.Acceso.CuentaCiudadanaId == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El documento");
        var documento = a.DocumentoId is { } did ? await db.Documentos.Where(d => d.Id == did).Select(d => d.Codigo).FirstOrDefaultAsync(ct) : null;
        var pdf = await ComprobanteAporte.GenerarAsync(parametros, a, documento, ct);
        return Results.File(pdf, "application/pdf", $"recibo-{ComprobanteAporte.Recibo(a.Acceso!.Codigo, a.Id)}.pdf");
    }

    /// <summary>
    /// Canal de recepción «WEB» para lo que llega del portal. Si la organización nunca lo creó, se crea; si lo desactivó, se respeta
    /// y el documento queda sin canal.
    /// </summary>
    private static async Task<string?> CanalWebAsync(SgdiDbContext db, CancellationToken ct)
    {
        var web = await db.Catalogos.FirstOrDefaultAsync(c => c.Catalogo == "canal_recepcion" && c.Codigo == "WEB", ct);
        if (web is not null) return web.Activo ? "WEB" : null;
        var orden = await db.Catalogos.Where(c => c.Catalogo == "canal_recepcion").Select(c => (int?)c.Orden).MaxAsync(ct) ?? 0;
        db.Catalogos.Add(new Sgdi.Dominio.Parametrizacion.ElementoCatalogo { Catalogo = "canal_recepcion", Codigo = "WEB", Nombre = "Portal web", Orden = orden + 1 });
        await db.SaveChangesAsync(ct);
        return "WEB";
    }

    internal sealed record Bloqueo(IResult Resultado, string? Amenaza);

    /// <summary>
    /// Antivirus obligatorio para lo que llega del portal (aunque en el resto del sistema no lo sea): si el antivirus no está
    /// configurado o no responde, no se recibe. Solo en desarrollo, sin antivirus configurado, se deja pasar con una advertencia.
    /// Devuelve null si el archivo salió limpio.
    /// </summary>
    internal static async Task<Bloqueo?> AnalizarAsync(HttpContext http, byte[] bytes, CancellationToken ct)
    {
        var sp = http.RequestServices;
        var av = sp.GetService<IAnalizadorAntivirus>();
        var noDisponible = new Bloqueo(Respuestas.Error("En este momento no podemos revisar el archivo con el antivirus, así que no se puede recibir. Intente de nuevo en unos minutos.", 503), null);
        if (av is null || !av.Configurado)
        {
            if (sp.GetRequiredService<IHostEnvironment>().IsDevelopment())
            {
                sp.GetRequiredService<ILoggerFactory>().CreateLogger("AccesosMunicipales").LogWarning("Antivirus sin configurar: en desarrollo se recibe la carga del portal sin analizar.");
                return null;
            }
            return noDisponible;
        }
        ResultadoAntivirus veredicto;
        try
        {
            await using var sesion = await av.AbrirAsync(ct);
            if (sesion is null) return noDisponible;
            for (var i = 0; i < bytes.Length; i += 64 * 1024)
                await sesion.EnviarAsync(bytes.AsMemory(i, Math.Min(64 * 1024, bytes.Length - i)), ct);
            veredicto = await sesion.TerminarAsync(ct);
        }
        catch (Exception ex) when (ex is AntivirusNoDisponibleException or IOException or System.Net.Sockets.SocketException)
        {
            return noDisponible;
        }
        if (!veredicto.Limpio)
            return new(Respuestas.Validacion("archivo", "El archivo fue rechazado: el antivirus detectó contenido malicioso. Revise su equipo antes de volver a intentarlo."),
                veredicto.Amenaza ?? "desconocida");
        return veredicto.Analizado ? null : noDisponible;
    }

    /// <summary>
    /// Contenido activo de un PDF que no se acepta desde el portal: JavaScript, acciones que lanzan programas o abren
    /// recursos, archivos incrustados y contenido multimedia. Se buscan los nombres PDF en el contenido, también en su forma
    /// codificada (#4A = J) y dentro de los flujos de objetos comprimidos (/ObjStm con FlateDecode), donde un PDF puede
    /// esconder esos diccionarios. Un flujo de objetos que no se puede descomprimir o que se infla de forma desmedida
    /// (bomba de compresión) también se rechaza. Devuelve qué se encontró, o null si no hay nada.
    /// </summary>
    internal static string? ContenidoActivoPdf(byte[] bytes)
    {
        if (bytes.Length < 5 || System.Text.Encoding.ASCII.GetString(bytes, 0, 5) != "%PDF-") return null;
        // Latin-1 convierte cada byte en un carácter: las posiciones del texto coinciden con las del archivo.
        var texto = System.Text.Encoding.Latin1.GetString(bytes);
        if (BuscarActivo(texto) is { } directo) return directo;
        var total = 0L;
        foreach (System.Text.RegularExpressions.Match m in InicioFlujo().Matches(texto))
        {
            var inicio = m.Index + m.Length;
            var fin = texto.IndexOf("endstream", inicio, StringComparison.Ordinal);
            if (fin < 0) break;
            var dic = texto[Math.Max(0, texto.LastIndexOf("obj", m.Index, StringComparison.Ordinal))..m.Index];
            var dicNormal = Normalizar(dic);
            if (!dicNormal.Contains("/ObjStm", StringComparison.Ordinal)) continue;
            if (!dicNormal.Contains("/FlateDecode", StringComparison.Ordinal)) return "objetos comprimidos con un formato que no se puede revisar";
            var contenido = Descomprimir(bytes.AsSpan(inicio, fin - inicio).ToArray(), MaxObjetosComprimidos - total);
            if (contenido is null) return "objetos comprimidos dañados o desproporcionados";
            total += contenido.Length;
            if (BuscarActivo(System.Text.Encoding.Latin1.GetString(contenido)) is { } oculto) return oculto;
        }
        return null;
    }

    /// <summary>Máximo que se descomprime de los flujos de objetos de un PDF (los reales ocupan unos cuantos KB).</summary>
    private const long MaxObjetosComprimidos = 32L * 1024 * 1024;

    [System.Text.RegularExpressions.GeneratedRegex(@"stream\r?\n")]
    private static partial System.Text.RegularExpressions.Regex InicioFlujo();

    private static string Normalizar(string t)
        => System.Text.RegularExpressions.Regex.Replace(t, "#([0-9A-Fa-f]{2})", m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString());

    private static string? BuscarActivo(string texto)
    {
        var normal = Normalizar(texto);
        (string Patron, string Nombre)[] reglas =
        [
            (@"/JavaScript\b", "código JavaScript"), (@"/JS\b", "código JavaScript"), (@"/Launch\b", "una acción que ejecuta programas"),
            (@"/EmbeddedFiles?\b", "archivos incrustados"), (@"/RichMedia\b", "contenido multimedia activo"), (@"/SubmitForm\b", "un formulario que envía datos a internet"),
            (@"/ImportData\b", "una acción que importa datos externos"),
        ];
        foreach (var (patron, nombre) in reglas)
            if (System.Text.RegularExpressions.Regex.IsMatch(normal, patron)) return nombre;
        return null;
    }

    /// <summary>Descomprime un flujo FlateDecode sin pasar de <paramref name="maximo"/> bytes; null si está dañado o se pasa.</summary>
    private static byte[]? Descomprimir(byte[] datos, long maximo)
    {
        foreach (var crudo in new[] { false, true })
            try
            {
                using var origen = new MemoryStream(datos, crudo ? 2 : 0, Math.Max(0, datos.Length - (crudo ? 2 : 0)));
                using Stream z = crudo ? new System.IO.Compression.DeflateStream(origen, System.IO.Compression.CompressionMode.Decompress)
                    : new System.IO.Compression.ZLibStream(origen, System.IO.Compression.CompressionMode.Decompress);
                using var salida = new MemoryStream();
                var buf = new byte[81920];
                int n;
                while ((n = z.Read(buf)) > 0)
                {
                    if (salida.Length + n > maximo) return null;
                    salida.Write(buf, 0, n);
                }
                return salida.ToArray();
            }
            catch (InvalidDataException) when (!crudo)
            {
                // Algunos generadores omiten la cabecera zlib: se reintenta como deflate puro.
            }
            catch (InvalidDataException)
            {
                return null;
            }
        return null;
    }

    private static async Task<IResult> Aportes(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct,
        string estado = "pendientes", Guid? expedienteId = null)
    {
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var gestiona = await GestionaAsync(http, ct);
        var miUnidad = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        var jefe = miUnidad is { } mu && (await Acuerdos.AmbitoAcuerdos.JefaturasAsync(db, mu, ahora, ct)).Contains(yo);
        var editorExp = expedienteId is { } eid && await NivelAsync(acceso, yo, eid, ct) >= NivelPermiso.Editar;
        var q = db.AportesMunicipales.AsNoTracking().Include(a => a.Acceso).ThenInclude(s => s!.Cuenta).Include(a => a.Acceso).ThenInclude(s => s!.Expediente).AsQueryable();
        if (expedienteId is { } fid) q = q.Where(a => a.ExpedienteId == fid);
        if (!gestiona && !editorExp)
            q = q.Where(a => a.Acceso!.Expediente!.ResponsableId == yo || a.Acceso.ResueltaPor == yo || (jefe && a.Acceso.Expediente!.UnidadId == miUnidad));
        if (estado == "pendientes") q = q.Where(a => a.Estado == EstadoAporte.Pendiente);
        var l = await q.OrderByDescending(a => a.CreadoEn).Take(300).ToListAsync(ct);
        var docs = l.Where(a => a.DocumentoId != null).Select(a => a.DocumentoId!.Value).ToList();
        var codigos = await db.Documentos.AsNoTracking().Where(d => docs.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Codigo, ct);
        var revisores = l.Where(a => a.RevisadoPor != null).Select(a => a.RevisadoPor!.Value).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => revisores.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        // Incorpora quien puede agregar documentos al expediente (nivel Editar), como en cualquier registro.
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var niveles = new Dictionary<Guid, NivelPermiso>();
        foreach (var e in l.Select(a => a.ExpedienteId).Distinct()) niveles[e] = await acceso.NivelExpedienteAsync(sol, e, ct);
        return Results.Ok(l.Select(a => new AporteInternoDto(a.Id, a.Titulo, a.Descripcion, a.NombreArchivo, a.Archivo.Tamano, a.Estado.ToString(),
            a.Acceso!.Cuenta!.NombreCompleto, a.Acceso.Cargo, a.Acceso.Municipalidad, a.Acceso.Codigo, a.ExpedienteId, a.Acceso.Expediente!.Codigo, a.Acceso.Expediente.Titulo,
            a.DocumentoId, a.DocumentoId is { } d ? codigos.GetValueOrDefault(d) : null, a.Observacion, a.RevisadoPor is { } r ? nombres.GetValueOrDefault(r) : null, a.RevisadoEn,
            a.CreadoEn, a.Estado == EstadoAporte.Pendiente && niveles[a.ExpedienteId] >= NivelPermiso.Editar, a.FirmaEstado, a.FirmaDetalle)));
    }

    private static async Task<(AporteMunicipal? A, IResult? Error)> CargarAporteAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        NivelPermiso minimo, CancellationToken ct)
    {
        var a = await db.AportesMunicipales.Include(x => x.Acceso).ThenInclude(s => s!.Cuenta).Include(x => x.Acceso).ThenInclude(s => s!.Expediente)
            .FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return (null, Respuestas.NoEncontrado("El documento subido"));
        if (await NivelAsync(acceso, http.User.IdObligatorio(), a.ExpedienteId, ct) < minimo)
            return (null, Respuestas.Error("Su acceso al expediente no le permite revisar los documentos que le suben.", 403));
        return (a, null);
    }

    private static async Task<IResult> ArchivoAporte(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, error) = await CargarAporteAsync(id, http, db, acceso, NivelPermiso.Descargar, ct);
        if (a is null) return error!;
        var bytes = await almacenamiento.LeerArchivoAsync(a.Archivo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acceso_municipal.aporte_consulta",
            Descripcion: $"Revisión del archivo «{a.Titulo}» subido por {a.Acceso!.Municipalidad} a {a.Acceso.Expediente!.Codigo}.", EntidadTipo: "Expediente", EntidadId: a.ExpedienteId.ToString()), ct);
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentDisposition = $"inline; filename*=UTF-8''{Uri.EscapeDataString(a.NombreArchivo)}";
        return Results.Bytes(bytes, a.TipoContenido);
    }

    /// <summary>
    /// El responsable completa los datos y lo aprueba: se registra como documento del expediente (folio, cifrado, bitácora) con las
    /// mismas validaciones que un registro normal. Remitente: la persona y su municipalidad; canal: portal web.
    /// </summary>
    private static async Task<IResult> Incorporar(Guid id, IncorporacionAporte i, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor,
        ClienteFirmaDigital firmas, ILogger<AporteMunicipal> log, TimeProvider reloj, CancellationToken ct)
    {
        var (a, error) = await CargarAporteAsync(id, http, db, acceso, NivelPermiso.Editar, ct);
        if (a is null) return error!;
        if (a.Estado != EstadoAporte.Pendiente) return Respuestas.Error("Ese documento ya se revisó.", 409);
        var s = a.Acceso!;
        var exp = s.Expediente!;
        var remitente = $"{s.Cuenta!.NombreCompleto} ({s.Cargo}, {s.Municipalidad})";
        if (remitente.Length > 250) remitente = remitente[..250];
        var canal = await CanalWebAsync(db, ct);
        var para = exp.UnidadId is { } un ? await db.Unidades.AsNoTracking().Where(u => u.Id == un).Select(u => u.Nombre).FirstOrDefaultAsync(ct) : null;
        var datos = new DatosDocumento(i.Titulo.Trim(), string.IsNullOrWhiteSpace(i.Asunto) ? a.Descripcion : i.Asunto.Trim(), i.TipoDocumental, i.NivelAcceso, "ELE", canal,
            remitente, para ?? exp.Titulo, i.FechaDocumento, i.PalabrasClave, exp.Id, exp.UnidadId,
            // Entra desde fuera (una municipalidad): es correspondencia dirigida a la unidad dueña del expediente.
            EsCorrespondencia: true, UnidadesDestino: exp.UnidadId is { } ud ? [ud] : null, Metadatos: i.Metadatos);
        var bytes = await almacenamiento.LeerArchivoAsync(a.Archivo, ct);
        using var flujo = new MemoryStream(bytes);
        var archivo = new FormFile(flujo, 0, bytes.Length, "archivo", a.NombreArchivo) { Headers = new HeaderDictionary(), ContentType = a.TipoContenido };
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var (doc, err) = await Documentos.RegistrarNucleoAsync(datos, archivo, sol, db, acceso, consecutivos, almacenamiento, parametros, bitacora, productor, firmas, log,
            null, ct, estricto: true);
        if (doc is null) return err!;
        a.Estado = EstadoAporte.Incorporado; a.DocumentoId = doc.Id; a.RevisadoPor = sol.UsuarioId; a.RevisadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acceso_municipal.aporte_incorporado",
            Descripcion: $"«{a.Titulo}», subido por {s.Municipalidad} ({s.Codigo}) {(a.FirmaEstado == RevisionFirmas.Valida ? "con firma digital válida" : "sin firma digital")}, se incorporó a {exp.Codigo} como {doc.Codigo}, folio {doc.Folio}.",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
        await AvisarAsync(http, s, $"Documento incorporado a {exp.Codigo}", $"Su documento «{a.Titulo}» se revisó y quedó incorporado al expediente como {doc.Codigo}.", ct);
        return Results.Ok(new { doc.Id, doc.Codigo, doc.Folio });
    }

    private static async Task<IResult> RechazarAporte(Guid id, MotivoAcceso m, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (a, error) = await CargarAporteAsync(id, http, db, acceso, NivelPermiso.Editar, ct);
        if (a is null) return error!;
        if (a.Estado != EstadoAporte.Pendiente) return Respuestas.Error("Ese documento ya se revisó.", 409);
        a.Estado = EstadoAporte.Rechazado; a.Observacion = m.Motivo.Trim(); a.RevisadoPor = http.User.IdObligatorio(); a.RevisadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acceso_municipal.aporte_rechazado",
            Descripcion: $"No se incorporó «{a.Titulo}», subido por {a.Acceso!.Municipalidad} a {a.Acceso.Expediente!.Codigo}: {a.Observacion}", EntidadTipo: "Expediente", EntidadId: a.ExpedienteId.ToString()), ct);
        await AvisarAsync(http, a.Acceso, $"Documento no incorporado a {a.Acceso.Expediente.Codigo}", $"Su documento «{a.Titulo}» no se incorporó al expediente. Motivo: {a.Observacion}", ct);
        return Results.NoContent();
    }

    /// <summary>Correo a la persona del portal con el enlace a su solicitud.</summary>
    private static Task<bool> AvisarAsync(HttpContext http, SolicitudAccesoExpediente s, string titulo, string cuerpo, CancellationToken ct)
        => PortalCiudadanoApi.EnviarAsync(http.RequestServices, s.Cuenta!.Correo, s.Cuenta.NombreCompleto, titulo, titulo, cuerpo, null, $"/portal/expedientes/{s.Codigo}", ct,
            tipo: "acceso.municipal", cuenta: s.CuentaCiudadanaId, textoBoton: "Ver en el portal");
}
