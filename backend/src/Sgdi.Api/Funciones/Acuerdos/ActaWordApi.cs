using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// El acta en Word: mientras es borrador (en redacción o en revisión de los miembros), la Secretaría la depura en el editor
/// de oficina o en Word de escritorio; al aprobarse ya no se edita y de ese Word salen el PDF para firma y el del portal.
/// También la publicación del acta aprobada en el portal de transparencia.
/// </summary>
public static class ActaWordApi
{
    public sealed record SolicitudRetirar([Required, MaxLength(500)] string Motivo);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos/sesiones/{sid:guid}/acta").WithTags("Acuerdos · Actas");
        string[] gestion = [Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar];
        g.MapPost("/word", Crear).RequiereAlgunPermiso(gestion);
        g.MapDelete("/word", Quitar).RequiereAlgunPermiso(gestion);
        g.MapGet("/word", Descargar).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPut("/word", Subir).RequiereAlgunPermiso(gestion).DisableAntiforgery();
        g.MapPost("/word/guardar", GuardarAhora).RequiereAlgunPermiso(gestion);
        g.MapGet("/editor", Editor).RequierePermiso(Permisos.AcuerdosVer);
        g.MapPost("/publicar", Publicar).RequiereAlgunPermiso(gestion);
        g.MapPost("/retirar-portal", Retirar).RequiereAlgunPermiso(gestion);

        // Las llama el servidor de documentos (sin sesión): las protege el enlace firmado y, en el retorno, su JWT.
        var o = app.MapGroup("/api/oficina").WithTags("Redacción");
        o.MapGet("/acta/{sid:guid}", Archivo).AllowAnonymous();
        o.MapPost("/retorno-acta/{sid:guid}", Retorno).AllowAnonymous();
    }

    internal static string Clave(SesionOrgano s) => ServicioOficina.ClaveDocumento("a", s.Id, s.VersionActaDocx);

    /// <summary>El Word del acta se edita mientras es borrador: en redacción o circulado para observaciones.</summary>
    internal static bool Editable(EstadoActaSesion estado) => estado is EstadoActaSesion.EnRedaccion or EstadoActaSesion.EnRevision;

    /// <summary>Sin el servidor de documentos el Word del acta no se podría convertir a PDF (borrador, firma y portal).</summary>
    private static IResult SinOficina => Respuestas.Error("El editor de oficina no está configurado: el acta se arma con los datos de la sesión.", 409);

    private static string Nombre(OrganoColegiado o, SesionOrgano s) => $"acta-{o.Codigo}-{s.Numero}";

    private static IResult? NoEditable(ActasApi.Contexto ctx)
        => Editable(ctx.EstadoActa) ? null
            : Respuestas.Error(ctx.EstadoActa < EstadoActaSesion.EnRedaccion ? "El acta se redacta una vez levantada la sesión."
                : "El acta ya está aprobada: no se edita. Las correcciones se hacen constar en la nota de corrección.", 409);

    private static async Task GuardarAsync(SesionOrgano s, byte[] docx, ServicioAlmacenamiento almacenamiento, TimeProvider reloj, bool nuevaClave, CancellationToken ct)
    {
        var anterior = s.ActaDocx;
        s.ActaDocx = await almacenamiento.GuardarArchivoAsync(docx, NivelesAcceso.Interno, ct);
        s.ActaDocxGuardadoEn = reloj.GetUtcNow();
        if (nuevaClave) s.VersionActaDocx++;
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
    }

    /// <summary>
    /// Antes de circular el acta, pide al editor abierto que entregue los cambios y espera a que lleguen (hasta 20 s).
    /// Devuelve el motivo si no llegaron a tiempo.
    /// </summary>
    internal static async Task<string?> AsegurarGuardadoAsync(SesionOrgano s, SgdiDbContext db, ServicioOficina oficina, TimeProvider reloj, CancellationToken ct)
    {
        if (s.ActaDocx is null || !oficina.Configurado) return null;
        var antes = s.ActaDocxGuardadoEn;
        if (await oficina.ForzarGuardadoAsync(Clave(s), ct) != ResultadoGuardado.Pedido) return null;
        var limite = reloj.GetUtcNow().AddSeconds(20);
        while (reloj.GetUtcNow() < limite)
        {
            await Task.Delay(400, ct);
            var actual = await db.SesionesOrgano.AsNoTracking().Where(x => x.Id == s.Id).Select(x => x.ActaDocxGuardadoEn).FirstAsync(ct);
            if (actual != antes) { await db.Entry(s).ReloadAsync(ct); return null; }
        }
        return "El editor no entregó los cambios del acta a tiempo. Espere unos segundos y vuelva a intentarlo.";
    }

    /// <summary>Pasa el acta a Word con el texto que se arma de los datos de la sesión (o lo vuelve a generar, descartando lo editado).</summary>
    private static async Task<IResult> Crear(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas,
        ServicioAlmacenamiento almacenamiento, ServicioOficina oficina, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct, bool regenerar = false)
    {
        if (!oficina.Configurado) return SinOficina;
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (NoEditable(ctx) is { } ne) return ne;
        var s = ctx.Sesion;
        if (s.ActaDocx is not null && !regenerar) return Respuestas.Error("El acta ya está en Word.", 409);
        var docx = WordActa.Generar(await actas.DatosAsync(s, true, ct));
        await GuardarAsync(s, docx, almacenamiento, reloj, nuevaClave: true, ct);
        await db.SaveChangesAsync(ct);
        await ActasApi.BitacoraAsync(bitacora, regenerar ? "acta.word_regenerado" : "acta.word_creado",
            regenerar ? $"Se volvió a generar el Word del acta {s.Numero} con los datos de la sesión (se descartó lo editado)." : $"Se pasó a Word el acta {s.Numero} para depurarla.", s, ct);
        return Results.Ok(new { s.VersionActaDocx });
    }

    /// <summary>Descarta el Word: el acta vuelve a armarse con los datos de la sesión.</summary>
    private static async Task<IResult> Quitar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (NoEditable(ctx) is { } ne) return ne;
        var s = ctx.Sesion;
        if (s.ActaDocx is not { } anterior) return Results.NoContent();
        s.ActaDocx = null; s.ActaDocxGuardadoEn = null; s.VersionActaDocx++;
        await db.SaveChangesAsync(ct);
        await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await ActasApi.BitacoraAsync(bitacora, "acta.word_descartado", $"Se descartó el Word del acta {s.Numero}: se arma de nuevo con los datos de la sesión.", s, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Descargar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (ctx.Sesion.ActaDocx is not { } a) return Respuestas.NoEncontrado("El Word del acta");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "acta.word_descarga", Descripcion: $"Descarga del Word del acta {ctx.Organo.Codigo}-{ctx.Sesion.Numero}.",
            EntidadTipo: "SesionOrgano", EntidadId: sid.ToString()), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await almacenamiento.LeerArchivoAsync(a, ct), DocumentoWord.TipoContenido, Nombre(ctx.Organo, ctx.Sesion) + ".docx");
    }

    /// <summary>Reemplaza el Word con uno trabajado en Word de escritorio. Cambia la clave: un editor abierto ya no guarda encima.</summary>
    private static async Task<IResult> Subir(Guid sid, IFormFile? archivo, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAlmacenamiento almacenamiento, ServicioOficina oficina, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!oficina.Configurado) return SinOficina;
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (NoEditable(ctx) is { } ne) return ne;
        if (await OficinaApi.LeerDocxAsync(archivo, ct) is not { } docx) return Respuestas.Validacion("archivo", "Elija un documento de Word (.docx) de hasta 50 MB.");
        await GuardarAsync(ctx.Sesion, docx, almacenamiento, reloj, nuevaClave: true, ct);
        await db.SaveChangesAsync(ct);
        await ActasApi.BitacoraAsync(bitacora, "acta.word_cargado", $"Se cargó desde Word de escritorio el acta {ctx.Sesion.Numero}.", ctx.Sesion, ct);
        return Results.Ok(new { ctx.Sesion.VersionActaDocx });
    }

    private static async Task<IResult> GuardarAhora(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioOficina oficina, TimeProvider reloj,
        CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (await AsegurarGuardadoAsync(ctx.Sesion, db, oficina, reloj, ct) is { } e) return Respuestas.Error(e, 409);
        return Results.Ok(new { guardado = ctx.Sesion.ActaDocxGuardadoEn });
    }

    /// <summary>
    /// Configuración del editor: la Secretaría edita mientras el acta es borrador; los demás (y la Secretaría una vez aprobada)
    /// la ven en lectura.
    /// </summary>
    private static async Task<IResult> Editor(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioOficina oficina, CancellationToken ct)
    {
        if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está configurado.", 409);
        var (ctx, error) = await ActasApi.CargarAsync(sid, false, http, db, acceso, ct);
        if (ctx is null) return error!;
        var s = ctx.Sesion;
        if (s.ActaDocx is null) return Respuestas.Error("El acta no está en Word.", 409);
        var yo = ctx.Ambito.UsuarioId;
        var nombre = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        var edita = ctx.Gestiona && Editable(ctx.EstadoActa);
        var cfg = OficinaApi.Configuracion(oficina, Clave(s), Nombre(ctx.Organo, s),
            $"{oficina.UrlSgdi}/api/oficina/acta/{sid}?t={oficina.Enlace(UsoEnlace.ActaSesion, sid, s.VersionActaDocx)}",
            $"{oficina.UrlSgdi}/api/oficina/retorno-acta/{sid}?t={oficina.Enlace(UsoEnlace.RetornoActa, sid, s.VersionActaDocx, yo)}",
            yo, nombre, edita ? "edit" : "view", editar: edita, revisar: edita, comentar: edita, controlCambios: false);
        return Results.Ok(new { urlPublica = oficina.UrlPublica, modo = edita ? "edicion" : "lectura", configuracion = cfg });
    }

    private static async Task<IResult> Archivo(Guid sid, string? t, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.ActaSesion) is not { } e || e.Id != sid) return Results.StatusCode(403);
        var s = await db.SesionesOrgano.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s?.ActaDocx is null || s.VersionActaDocx != e.Version) return Results.StatusCode(410);
        return Results.File(await almacenamiento.LeerArchivoAsync(s.ActaDocx, ct), DocumentoWord.TipoContenido, $"acta-{s.Numero}.docx");
    }

    /// <summary>Retorno del editor (2 = se cerró con cambios: nueva clave; 6 = guardado forzado: misma clave).</summary>
    private static async Task<IResult> Retorno(Guid sid, string? t, HttpContext http, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, ILogger<ServicioOficina> log, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.RetornoActa) is not { } e || e.Id != sid) return Results.StatusCode(403);
        if (await OficinaApi.AvisoAsync(http, oficina, ct) is not { } aviso) return Results.StatusCode(403);
        var estado = aviso["status"]?.GetValue<int>() ?? 0;
        if (estado is 3 or 7) log.LogWarning("El editor informó un error al guardar el acta de la sesión {Id} (estado {Estado}).", sid, estado);
        if (estado is not (2 or 6)) return Results.Ok(OficinaApi.Listo);
        if (aviso["url"]?.GetValue<string>() is not { } url) return Results.Ok(OficinaApi.Rechazado);
        var clave = aviso["key"]?.GetValue<string>();
        byte[] docx;
        try { docx = await oficina.DescargarAsync(url, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log.LogError(ex, "No se pudo descargar del editor el acta de la sesión {Id}.", sid);
            return Results.Ok(OficinaApi.Rechazado);
        }
        if (docx.Length > OficinaApi.MaximoDocx || !DocumentoWord.EsDocx(docx)) return Results.Ok(OficinaApi.Rechazado);
        var s = await db.SesionesOrgano.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s?.ActaDocx is null || clave != Clave(s)) return Results.Ok(OficinaApi.Rechazado);
        if (!Editable(ReglasActas.EstadoEfectivo(s.EstadoActa, s.ActaAprobada)))
        {
            log.LogWarning("Cambios del editor al acta {Id} cuando ya no es borrador: se descartan.", sid);
            return Results.Ok(OficinaApi.Rechazado);
        }
        await GuardarAsync(s, docx, almacenamiento, reloj, nuevaClave: estado == 2, ct);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acta.word_guardado", UsuarioId: e.Usuario,
            Descripcion: $"Cambios del editor en el acta de la sesión {s.Numero}.", EntidadTipo: "SesionOrgano", EntidadId: sid.ToString()), ct);
        return Results.Ok(OficinaApi.Listo);
    }

    /// <summary>Publica (o vuelve a publicar) el acta aprobada en el portal de transparencia.</summary>
    private static async Task<IResult> Publicar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (await actas.PublicarAsync(ctx.Sesion, ctx.Organo, ctx.Ambito.UsuarioId, ct) is { } motivo) return Respuestas.Error(motivo, 409);
        return Results.Ok(new { ctx.Sesion.ActaPublicadaEn });
    }

    private static async Task<IResult> Retirar(Guid sid, SolicitudRetirar r, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioActas actas, CancellationToken ct)
    {
        var (ctx, error) = await ActasApi.CargarAsync(sid, true, http, db, acceso, ct);
        if (ctx is null) return error!;
        if (string.IsNullOrWhiteSpace(r.Motivo)) return Respuestas.Validacion("motivo", "Indique por qué se retira del portal.");
        await actas.RetirarDelPortalAsync(ctx.Sesion, ctx.Organo, ctx.Ambito.UsuarioId, r.Motivo.Trim(), ct);
        return Results.NoContent();
    }
}
