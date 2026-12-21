using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Redacción con el editor de oficina (ONLYOFFICE Docs autoalojado): borradores y plantillas en Word (.docx) con
/// edición en el navegador, control de cambios para la revisión, descarga y carga desde Word de escritorio.
/// El servidor de documentos descarga y devuelve los archivos por enlaces firmados de un solo propósito.
/// </summary>
public static class OficinaApi
{
    internal const long MaximoDocx = 50L * 1024 * 1024;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var o = app.MapGroup("/api/oficina").WithTags("Redacción");
        o.MapGet("/estado", (ServicioOficina s) => Results.Ok(new { disponible = s.Configurado, urlPublica = s.Configurado ? s.UrlPublica : null })).RequireAuthorization();
        // Las llama el servidor de documentos (sin sesión): las protege el enlace firmado y, en el retorno, su JWT.
        o.MapGet("/archivo/{id:guid}", ArchivoBorrador).AllowAnonymous();
        o.MapGet("/plantilla/{id:guid}", ArchivoPlantilla).AllowAnonymous();
        o.MapGet("/temporal/{id}", Temporal).AllowAnonymous();
        o.MapPost("/retorno/{id:guid}", RetornoBorrador).AllowAnonymous();
        o.MapPost("/retorno-plantilla/{id:guid}", RetornoPlantilla).AllowAnonymous();

        var b = app.MapGroup("/api/borradores/{id:guid}").WithTags("Redacción");
        // Quien firma también: corrige en Word lo que le enviaron antes de emitirlo.
        b.MapGet("/editor", EditorBorrador).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapPost("/word", PasarAWord).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar);
        b.MapGet("/word", DescargarBorrador).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapPut("/word", SubirBorrador).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar).DisableAntiforgery();
        b.MapPost("/word/guardar", GuardarAhora).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);

        var p = app.MapGroup("/api/plantillas/{id:guid}/word").WithTags("Redacción").RequierePermiso(Permisos.PlantillasGestionar);
        p.MapGet("/", DescargarPlantilla);
        p.MapPut("/", SubirPlantilla).DisableAntiforgery();
        p.MapPost("/", CrearWordPlantilla);
        p.MapDelete("/", QuitarWordPlantilla);
        p.MapGet("/editor", EditorPlantilla);
        // Oficio modelo: un oficio real en Word se convierte en plantilla conservando su membrete y su acomodo.
        app.MapPut("/api/plantillas/{id:guid}/modelo", SubirModelo).WithTags("Redacción").RequierePermiso(Permisos.PlantillasGestionar).DisableAntiforgery();
    }

    internal static string ClaveBorrador(Borrador b) => ServicioOficina.ClaveDocumento("b", b.Id, b.VersionDocx);
    internal static string ClavePlantilla(Plantilla p) => ServicioOficina.ClaveDocumento("p", p.Id, p.VersionDocx);

    internal static string NombreArchivo(string titulo)
    {
        var limpio = new string(titulo.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c is '/' or '\\' ? '_' : c).ToArray()).Trim();
        return (limpio.Length == 0 ? "documento" : limpio.Length > 120 ? limpio[..120] : limpio) + ".docx";
    }

    // ---------- Contenido del borrador ----------

    /// <summary>Guarda un nuevo .docx del borrador, borra el anterior y actualiza el texto de búsqueda y validación.</summary>
    internal static async Task GuardarDocxAsync(Borrador b, byte[] docx, ServicioAlmacenamiento almacenamiento, TimeProvider reloj, bool nuevaClave, CancellationToken ct)
    {
        var anterior = b.Docx;
        b.Docx = await almacenamiento.GuardarArchivoAsync(docx, b.NivelAcceso, ct);
        var texto = DocumentoWord.Texto(docx);
        b.Cuerpo = texto.Length > 100000 ? texto[..100000] : texto;
        b.DocxGuardadoEn = reloj.GetUtcNow();
        if (nuevaClave) b.VersionDocx++;
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
    }

    internal static async Task<EncabezadoWord> EncabezadoAsync(SgdiDbContext db, IServicioParametros parametros, string tipoDocumental, CancellationToken ct)
        => new(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.Lema, ct),
            await db.Catalogos.Where(c => c.Catalogo == "tipo_documental" && c.Codigo == tipoDocumental).Select(c => c.Nombre).FirstOrDefaultAsync(ct) ?? tipoDocumental,
            await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8");

    /// <summary>Con fondo (hoja membretada), el texto va dentro de sus márgenes y sin membrete propio; sin fondo, null.</summary>
    internal static MargenesPagina? MargenesFondo(Plantilla p)
        => p.Fondo is null ? null : MargenesPagina.Leer(p.FondoMargenes) ?? MargenesPagina.Predeterminados;

    /// <summary>
    /// .docx inicial de un borrador: la plantilla de Word si la tiene, o uno generado con membrete a partir del cuerpo de
    /// texto. Se completan las variables que ya se conocen; consecutivo, fecha de emisión y firma quedan para la emisión.
    /// </summary>
    internal static async Task<byte[]> DocxInicialAsync(Plantilla? p, string cuerpoTexto, string tipoDocumental, IReadOnlyDictionary<string, string?> variables,
        SgdiDbContext db, IServicioParametros parametros, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var docx = p?.Docx is { } a ? await almacenamiento.LeerArchivoAsync(a, ct)
            : DocumentoWord.DesdeTexto(await EncabezadoAsync(db, parametros, tipoDocumental, ct), cuerpoTexto, p is null ? null : MargenesFondo(p));
        return DocumentoWord.Aplicar(docx, variables);
    }

    /// <summary>
    /// Antes de cambiar de estado (enviar, revisar, emitir), pide al editor abierto que entregue sus cambios y espera a que
    /// lleguen (hasta 20 s). Después cambia la clave: un editor que quedó abierto ya no puede sobrescribir el borrador.
    /// </summary>
    internal static async Task<string?> AsegurarGuardadoAsync(Borrador b, SgdiDbContext db, ServicioOficina oficina, TimeProvider reloj, CancellationToken ct)
    {
        if (b.Docx is null || b.CuerpoHtml is not null || !oficina.Configurado) return null;
        var antes = b.DocxGuardadoEn;
        var r = await oficina.ForzarGuardadoAsync(ClaveBorrador(b), ct);
        if (r == ResultadoGuardado.Pedido)
        {
            var limite = reloj.GetUtcNow().AddSeconds(20);
            while (reloj.GetUtcNow() < limite)
            {
                await Task.Delay(400, ct);
                var actual = await db.Borradores.AsNoTracking().Where(x => x.Id == b.Id).Select(x => x.DocxGuardadoEn).FirstAsync(ct);
                if (actual != antes) { await db.Entry(b).ReloadAsync(ct); return null; }
            }
            return "El editor no entregó los cambios a tiempo. Espere unos segundos y vuelva a intentarlo.";
        }
        return null;
    }

    /// <summary>PDF a partir del .docx (variables ya aplicadas): se publica un enlace temporal y lo convierte el servidor de documentos.</summary>
    internal static async Task<byte[]> PdfDesdeWordAsync(byte[] docx, string titulo, ServicioOficina oficina, CancellationToken ct)
    {
        var url = oficina.PublicarTemporal(docx);
        try { return await oficina.ConvertirAPdfAsync(url, "docx", NombreArchivo(titulo), ct); }
        finally { oficina.QuitarTemporal(url); }
    }

    // ---------- Editor ----------

    internal static JsonObject Configuracion(ServicioOficina oficina, string clave, string titulo, string urlArchivo, string urlRetorno, Guid usuario, string nombre,
        string modo, bool editar, bool revisar, bool comentar, bool controlCambios)
    {
        var cfg = new JsonObject
        {
            ["documentType"] = "word",
            ["document"] = new JsonObject
            {
                ["fileType"] = "docx", ["key"] = clave, ["title"] = NombreArchivo(titulo), ["url"] = urlArchivo,
                ["permissions"] = new JsonObject
                {
                    ["edit"] = editar, ["review"] = revisar, ["comment"] = comentar, ["download"] = true, ["print"] = true, ["chat"] = false,
                    ["fillForms"] = editar, ["modifyContentControl"] = editar, ["modifyFilter"] = editar,
                },
            },
            ["editorConfig"] = new JsonObject
            {
                ["mode"] = modo, ["lang"] = "es", ["region"] = "es-CR", ["callbackUrl"] = urlRetorno,
                ["user"] = new JsonObject { ["id"] = usuario.ToString("N"), ["name"] = nombre },
                ["customization"] = new JsonObject
                {
                    ["autosave"] = true, ["forcesave"] = true, ["compactHeader"] = false, ["toolbarNoTabs"] = false, ["hideRightMenu"] = false,
                    ["uiTheme"] = "theme-light", ["unit"] = "cm", ["zoom"] = 100,
                    ["features"] = new JsonObject { ["spellcheck"] = new JsonObject { ["mode"] = true } },
                    ["review"] = new JsonObject { ["trackChanges"] = controlCambios, ["showReviewChanges"] = false, ["reviewDisplay"] = "markup" },
                },
            },
            ["width"] = "100%", ["height"] = "100%",
        };
        cfg["token"] = oficina.FirmarJwt(cfg.DeepClone());
        return cfg;
    }

    /// <param name="corregir">Quien firma pidió corregirlo: se abre para editar (si no, lo ve en lectura).</param>
    private static async Task<IResult> EditorBorrador(Guid id, HttpContext http, SgdiDbContext db, ServicioOficina oficina, CancellationToken ct, bool corregir = false)
    {
        if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está configurado.", 409);
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null || (b.AutorId != yo && b.RevisorId != yo && !RedaccionFormulario.RemitentesDe(b).Contains(yo))) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoHtml is not null) return Respuestas.Error("Este borrador sale de una plantilla de formulario: el cuerpo se escribe en el asistente y el documento se arma solo.", 409);
        if (b.Docx is null) return Respuestas.Error("Este borrador es de texto simple; páselo a Word primero.", 409);
        var nombre = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        // Autor en redacción, o quien firma cuando corrige lo que le enviaron: edita (puede activar el control de cambios).
        // Revisor en revisión: solo propone cambios (control de cambios obligatorio) y comenta. Los demás: solo lectura.
        var autorEdita = RedaccionRevision.AutorEdita(b, yo) || (corregir && RedaccionRevision.FirmanteCorrige(b, yo));
        var revisa = b.RevisorId == yo && b.Estado == EstadoBorrador.EnRevision;
        var modo = autorEdita || revisa ? "edit" : "view";
        var cfg = Configuracion(oficina, ClaveBorrador(b), b.Titulo,
            $"{oficina.UrlSgdi}/api/oficina/archivo/{id}?t={oficina.Enlace(UsoEnlace.Borrador, id, b.VersionDocx)}",
            $"{oficina.UrlSgdi}/api/oficina/retorno/{id}?t={oficina.Enlace(UsoEnlace.Retorno, id, b.VersionDocx, yo)}",
            yo, nombre, modo, editar: autorEdita, revisar: autorEdita || revisa, comentar: autorEdita || revisa, controlCambios: revisa);
        return Results.Ok(new { urlPublica = oficina.UrlPublica, modo = revisa ? "revision" : modo == "edit" ? "edicion" : "lectura", configuracion = cfg });
    }

    private static async Task<IResult> EditorPlantilla(Guid id, HttpContext http, SgdiDbContext db, ServicioOficina oficina, CancellationToken ct)
    {
        if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está configurado.", 409);
        var p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (p.Docx is null) return Respuestas.Error("La plantilla no tiene documento de Word.", 409);
        var yo = http.User.IdObligatorio();
        var nombre = await db.Usuarios.Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstAsync(ct);
        var cfg = Configuracion(oficina, ClavePlantilla(p), p.Nombre,
            $"{oficina.UrlSgdi}/api/oficina/plantilla/{id}?t={oficina.Enlace(UsoEnlace.Plantilla, id, p.VersionDocx)}",
            $"{oficina.UrlSgdi}/api/oficina/retorno-plantilla/{id}?t={oficina.Enlace(UsoEnlace.RetornoPlantilla, id, p.VersionDocx, yo)}",
            yo, nombre, "edit", editar: true, revisar: true, comentar: true, controlCambios: false);
        return Results.Ok(new { urlPublica = oficina.UrlPublica, modo = "edicion", configuracion = cfg });
    }

    // ---------- Llamadas del servidor de documentos ----------

    private static async Task<IResult> ArchivoBorrador(Guid id, string? t, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.Borrador) is not { } e || e.Id != id) return Results.StatusCode(403);
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b?.Docx is null || b.VersionDocx != e.Version) return Results.StatusCode(410);
        return Results.File(await almacenamiento.LeerArchivoAsync(b.Docx, ct), DocumentoWord.TipoContenido, NombreArchivo(b.Titulo));
    }

    private static async Task<IResult> ArchivoPlantilla(Guid id, string? t, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.Plantilla) is not { } e || e.Id != id) return Results.StatusCode(403);
        var p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p?.Docx is null || p.VersionDocx != e.Version) return Results.StatusCode(410);
        return Results.File(await almacenamiento.LeerArchivoAsync(p.Docx, ct), DocumentoWord.TipoContenido, NombreArchivo(p.Nombre));
    }

    private static IResult Temporal(string id, string? t, ServicioOficina oficina)
    {
        if (!Guid.TryParseExact(id, "N", out var g) || oficina.LeerEnlace(t, UsoEnlace.Temporal) is not { } e || e.Id != g) return Results.StatusCode(403);
        return oficina.LeerTemporal(g) is { } datos ? Results.File(datos, DocumentoWord.TipoContenido, "documento.docx") : Results.StatusCode(410);
    }

    /// <summary>Lee y verifica el aviso del servidor de documentos (JWT en el cuerpo o en la cabecera Authorization).</summary>
    internal static async Task<JsonObject?> AvisoAsync(HttpContext http, ServicioOficina oficina, CancellationToken ct)
    {
        JsonObject? cuerpo;
        try { cuerpo = await JsonNode.ParseAsync(http.Request.Body, cancellationToken: ct) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
        if (cuerpo?["token"]?.GetValue<string>() is { } tk) return oficina.VerificarJwt(tk);
        var cab = http.Request.Headers.Authorization.ToString();
        if (cab.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && oficina.VerificarJwt(cab[7..]) is { } j)
            return j["payload"] as JsonObject ?? j;
        return null;
    }

    internal static readonly object Listo = new { error = 0 };
    internal static readonly object Rechazado = new { error = 1 };

    /// <summary>
    /// Retorno del editor. Estados: 2 = se cerró con cambios (guardar y cambiar la clave), 6 = guardado forzado (guardar y
    /// seguir con la misma sesión), 1 y 4 = en edición o cerrado sin cambios, 3 y 7 = error al guardar.
    /// </summary>
    private static async Task<IResult> RetornoBorrador(Guid id, string? t, HttpContext http, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, ILogger<ServicioOficina> log, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.Retorno) is not { } e || e.Id != id) return Results.StatusCode(403);
        if (await AvisoAsync(http, oficina, ct) is not { } aviso) return Results.StatusCode(403);
        var estado = aviso["status"]?.GetValue<int>() ?? 0;
        if (estado is 3 or 7) log.LogWarning("El editor informó un error al guardar el borrador {Id} (estado {Estado}).", id, estado);
        if (estado is not (2 or 6)) return Results.Ok(Listo);
        var url = aviso["url"]?.GetValue<string>();
        var clave = aviso["key"]?.GetValue<string>();
        if (url is null) return Results.Ok(Rechazado);

        byte[] docx;
        try { docx = await oficina.DescargarAsync(url, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log.LogError(ex, "No se pudo descargar del editor el borrador {Id}.", id);
            return Results.Ok(Rechazado);
        }
        if (docx.Length > MaximoDocx || !DocumentoWord.EsDocx(docx)) return Results.Ok(Rechazado);

        // Hasta 3 intentos si el borrador cambió a la vez (por ejemplo, alguien guardó los datos generales).
        for (var intento = 0; intento < 3; intento++)
        {
            var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (b?.Docx is null) return Results.Ok(Rechazado);
            if (clave != ClaveBorrador(b))
            {
                log.LogWarning("Cambios del editor para una sesión anterior del borrador {Id}: se descartan.", id);
                return Results.Ok(Rechazado);
            }
            // «Aprobado»: pendiente de firma, cuando quien firma lo corrige en el editor.
            var firmanteCorrige = e.Usuario is { } quien && RedaccionRevision.FirmanteCorrige(b, quien);
            if (b.Estado is not (EstadoBorrador.Borrador or EstadoBorrador.Devuelto or EstadoBorrador.EnRevision) && !firmanteCorrige)
                return Results.Ok(Rechazado);
            var version = RedaccionRevision.Instantanea(b);
            await GuardarDocxAsync(b, docx, almacenamiento, reloj, nuevaClave: estado == 2, ct);
            if (firmanteCorrige)
                await RedaccionRevision.RegistrarCorreccionAsync(db, b, e.Usuario!.Value, version, [], reloj, ct, RedaccionRevision.CampoWord);
            try
            {
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.word_guardado", UsuarioId: e.Usuario,
                    Descripcion: $"Cambios del editor en el borrador «{b.Titulo}».", EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
                return Results.Ok(Listo);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
            }
        }
        return Results.Ok(Rechazado);
    }

    private static async Task<IResult> RetornoPlantilla(Guid id, string? t, HttpContext http, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento,
        ILogger<ServicioOficina> log, CancellationToken ct)
    {
        if (oficina.LeerEnlace(t, UsoEnlace.RetornoPlantilla) is not { } e || e.Id != id) return Results.StatusCode(403);
        if (await AvisoAsync(http, oficina, ct) is not { } aviso) return Results.StatusCode(403);
        var estado = aviso["status"]?.GetValue<int>() ?? 0;
        if (estado is not (2 or 6)) return Results.Ok(Listo);
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p?.Docx is null || aviso["key"]?.GetValue<string>() != ClavePlantilla(p) || aviso["url"]?.GetValue<string>() is not { } url) return Results.Ok(Rechazado);
        byte[] docx;
        try { docx = await oficina.DescargarAsync(url, ct); }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException)
        {
            log.LogError(ex, "No se pudo descargar del editor la plantilla {Id}.", id);
            return Results.Ok(Rechazado);
        }
        if (docx.Length > MaximoDocx || !DocumentoWord.EsDocx(docx)) return Results.Ok(Rechazado);
        var anterior = p.Docx;
        p.Docx = await almacenamiento.GuardarArchivoAsync(docx, NivelesAccesoPlantilla, ct);
        if (estado == 2) p.VersionDocx++;
        await db.SaveChangesAsync(ct);
        await almacenamiento.EliminarArchivoAsync(anterior, ct);
        return Results.Ok(Listo);
    }

    /// <summary>Las plantillas no llevan datos de casos concretos: se guardan como uso interno.</summary>
    internal const string NivelesAccesoPlantilla = Dominio.Documentos.NivelesAcceso.Interno;

    // ---------- Acciones del borrador ----------

    /// <summary>El borrador, si esta persona lo puede editar ahora: el autor mientras redacta o quien firma cuando lo corrige.</summary>
    private static async Task<Borrador?> DelAutorEditableAsync(Guid id, Guid yo, SgdiDbContext db, CancellationToken ct)
        => await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct) is { } b && RedaccionRevision.PuedeEditar(b, yo) ? b : null;

    /// <summary>Pasa a Word un borrador de texto simple (con membrete y el cuerpo actual).</summary>
    private static async Task<IResult> PasarAWord(Guid id, HttpContext http, SgdiDbContext db, ServicioOficina oficina, IServicioParametros parametros,
        ServicioAlmacenamiento almacenamiento, TimeProvider reloj, CancellationToken ct)
    {
        if (!oficina.Configurado) return Respuestas.Error("El editor de oficina no está configurado.", 409);
        var b = await DelAutorEditableAsync(id, http.User.IdObligatorio(), db, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoHtml is not null) return Respuestas.Error("Este borrador sale de una plantilla de formulario: el cuerpo se escribe en el asistente y el documento se arma solo.", 409);
        if (b.Docx is not null) return Results.Ok(new { b.Revision });
        var plantilla = b.PlantillaId is { } pid ? await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid, ct) : null;
        var docx = DocumentoWord.DesdeTexto(await EncabezadoAsync(db, parametros, b.TipoDocumental, ct), b.Cuerpo, plantilla is null ? null : MargenesFondo(plantilla));
        await GuardarDocxAsync(b, docx, almacenamiento, reloj, nuevaClave: true, ct);
        b.Revision++;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { b.Revision });
    }

    private static async Task<IResult> DescargarBorrador(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && (x.AutorId == yo || x.RevisorId == yo || x.FirmanteId == yo), ct);
        if (b?.Docx is null) return Respuestas.NoEncontrado("El documento de Word del borrador");
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await almacenamiento.LeerArchivoAsync(b.Docx, ct), DocumentoWord.TipoContenido, NombreArchivo(b.Titulo));
    }

    /// <summary>Reemplaza el .docx con uno trabajado en Word de escritorio. Cambia la clave: un editor abierto ya no guarda encima.</summary>
    private static async Task<IResult> SubirBorrador(Guid id, IFormFile? archivo, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var b = await DelAutorEditableAsync(id, http.User.IdObligatorio(), db, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoHtml is not null) return Respuestas.Error("Este borrador sale de una plantilla de formulario: el cuerpo se escribe en el asistente y el documento se arma solo.", 409);
        if (await LeerDocxAsync(archivo, ct) is not { } docx) return Respuestas.Validacion("archivo", "Elija un documento de Word (.docx) de hasta 50 MB.");
        var yo = http.User.IdObligatorio();
        var version = RedaccionRevision.Instantanea(b);
        await GuardarDocxAsync(b, docx, almacenamiento, reloj, nuevaClave: true, ct);
        if (RedaccionRevision.FirmanteCorrige(b, yo))
            await RedaccionRevision.RegistrarCorreccionAsync(db, b, yo, version, [], reloj, ct, RedaccionRevision.CampoWord);
        b.Revision++;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.word_cargado", Descripcion: $"Carga desde Word del borrador «{b.Titulo}».",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.Ok(new { b.Revision });
    }

    private static async Task<IResult> GuardarAhora(Guid id, HttpContext http, SgdiDbContext db, ServicioOficina oficina, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null || (b.AutorId != yo && b.RevisorId != yo && !RedaccionRevision.FirmanteCorrige(b, yo))) return Respuestas.NoEncontrado("El borrador");
        var antes = b.VersionDocx;
        if (await AsegurarGuardadoAsync(b, db, oficina, reloj, ct) is { } error) return Respuestas.Error(error, 409);
        return Results.Ok(new { b.Revision, guardado = b.DocxGuardadoEn, cambioClave = b.VersionDocx != antes });
    }

    internal static async Task<byte[]?> LeerDocxAsync(IFormFile? archivo, CancellationToken ct)
    {
        if (archivo is null || archivo.Length == 0 || archivo.Length > MaximoDocx) return null;
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var datos = ms.ToArray();
        return DocumentoWord.EsDocx(datos) ? datos : null;
    }

    // ---------- Plantillas en Word ----------

    private static IResult? ValidarVariables(byte[] docx, Plantilla p)
    {
        var propias = RedaccionFormulario.Lista<CampoPlantilla>(p.Campos).Select(c => c.Clave).Append(CuerpoHtml.Variable).ToHashSet();
        var desconocidas = DocumentoWord.Variables(docx)
            .Where(v => v.ToLowerInvariant() != DocumentoWord.VariableFirma && !propias.Contains(v.ToLowerInvariant())
                && VariablesPlantilla.Disponibles.All(d => d.Nombre != v.ToLowerInvariant())).ToList();
        return desconocidas.Count > 0
            ? Respuestas.Validacion("archivo", $"Variables desconocidas en el documento: {string.Join(", ", desconocidas.Select(v => "{{" + v + "}}"))}.")
            : null;
    }

    private static async Task<IResult> SubirPlantilla(Guid id, IFormFile? archivo, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (await LeerDocxAsync(archivo, ct) is not { } docx) return Respuestas.Validacion("archivo", "Elija un documento de Word (.docx) de hasta 50 MB.");
        if (ValidarVariables(docx, p) is { } error) return error;
        var anterior = p.Docx;
        p.Docx = await almacenamiento.GuardarArchivoAsync(docx, NivelesAccesoPlantilla, ct);
        p.VersionDocx++;
        await db.SaveChangesAsync(ct);
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla.word_cargado", Descripcion: $"Documento de Word de la plantilla «{p.Nombre}».",
            EntidadTipo: "Plantilla", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>
    /// Convierte un oficio real (Word) en la plantilla: se conserva todo su diseño (membrete, logotipos, tablas, márgenes,
    /// estilos) y se reconocen número, fecha, De, Para, Asunto, cuerpo y firma. El membrete viene en el propio Word, así
    /// que se quita el fondo aparte si lo tenía. La plantilla queda como formulario.
    /// </summary>
    private static async Task<IResult> SubirModelo(Guid id, IFormFile? archivo, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (await LeerDocxAsync(archivo, ct) is not { } docx) return Respuestas.Validacion("archivo", "Elija el oficio modelo en Word (.docx) de hasta 50 MB.");
        ResultadoModelo r;
        try { r = ModeloOficio.Convertir(docx); }
        catch (Exception ex) when (ex is InvalidDataException or DocumentFormat.OpenXml.Packaging.OpenXmlPackageException or FileFormatException or InvalidOperationException)
        {
            return Respuestas.Validacion("archivo", "No se pudo leer el documento de Word. Ábralo en Word, guárdelo como .docx y súbalo de nuevo.");
        }
        if (!r.TieneCuerpo)
            return Respuestas.Validacion("archivo", "No se encontró dónde va el texto del oficio. El modelo debe tener los datos (Para, Asunto o el saludo), el texto y la despedida (Atentamente, Cordialmente…).");
        if (ValidarVariables(r.Docx, p) is { } error) return error;
        // Los datos propios que el oficio no muestra en ninguna parte ya no se piden (no saldrían en el documento).
        var enDocumento = DocumentoWord.Variables(r.Docx).Select(v => v.ToLowerInvariant()).ToHashSet();
        var campos = RedaccionFormulario.Lista<CampoPlantilla>(p.Campos);
        if (campos.Count > 0) p.Campos = RedaccionFormulario.AJson(campos.Where(c => enDocumento.Contains(c.Clave.ToLowerInvariant())).ToList());
        var anterior = p.Docx;
        var fondo = p.Fondo;
        p.Docx = await almacenamiento.GuardarArchivoAsync(r.Docx, NivelesAccesoPlantilla, ct);
        p.VersionDocx++;
        p.SoloCuerpo = true;
        p.Fondo = null; p.FondoNombre = null; p.FondoMargenes = null;
        var texto = DocumentoWord.Texto(r.Docx);
        p.Cuerpo = texto.Length > 100000 ? texto[..100000] : texto;
        await db.SaveChangesAsync(ct);
        if (anterior is not null) await almacenamiento.EliminarArchivoAsync(anterior, ct);
        if (fondo is not null) await almacenamiento.EliminarArchivoAsync(fondo, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "plantilla.modelo_cargado",
            Descripcion: $"Oficio modelo de la plantilla «{p.Nombre}» ({string.Join(", ", r.Elementos.Where(e => e.Variable.Length > 0).Select(e => e.Elemento))}).",
            EntidadTipo: "Plantilla", EntidadId: id.ToString()), ct);
        return Results.Ok(new { elementos = r.Elementos.Select(e => new { e.Elemento, e.Variable, e.Original }) });
    }

    /// <summary>Crea el documento de Word de la plantilla a partir de su cuerpo de texto (para diseñarla en el editor).</summary>
    private static async Task<IResult> CrearWordPlantilla(Guid id, SgdiDbContext db, IServicioParametros parametros, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (p.Docx is not null) return Results.NoContent();
        var texto = p.SoloCuerpo && !p.Cuerpo.Contains("{{" + CuerpoHtml.Variable) ? RedaccionFormulario.CuerpoBase(RedaccionFormulario.Lista<CampoPlantilla>(p.Campos)) : p.Cuerpo;
        p.Docx = await almacenamiento.GuardarArchivoAsync(DocumentoWord.DesdeTexto(await EncabezadoAsync(db, parametros, p.TipoDocumental, ct), texto, MargenesFondo(p)), NivelesAccesoPlantilla, ct);
        p.VersionDocx++;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> QuitarWordPlantilla(Guid id, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var p = await db.Plantillas.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p is null) return Respuestas.NoEncontrado("La plantilla");
        if (p.Docx is { } a)
        {
            p.Docx = null;
            p.VersionDocx++;
            await db.SaveChangesAsync(ct);
            await almacenamiento.EliminarArchivoAsync(a, ct);
        }
        return Results.NoContent();
    }

    private static async Task<IResult> DescargarPlantilla(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var p = await db.Plantillas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (p?.Docx is null) return Respuestas.NoEncontrado("El documento de Word de la plantilla");
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await almacenamiento.LeerArchivoAsync(p.Docx, ct), DocumentoWord.TipoContenido, NombreArchivo(p.Nombre));
    }
}
