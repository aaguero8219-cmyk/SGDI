using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Cuerpo de un documento de formulario trabajado en Word de escritorio. La pantalla abre Word con un enlace
/// «ms-word:ofe|u|…» a una carpeta WebDAV propia del borrador: Word descarga el cuerpo, lo bloquea mientras está abierto y
/// cada «Guardar» lo devuelve a SGDI. El enlace lleva una firma atada al borrador y a quien redacta (vence a las 12 horas);
/// Word no envía la sesión, así que nunca se pide usuario y contraseña. Si Word no abre el enlace, queda descargar y subir.
/// El documento final se arma siempre con la plantilla del tipo documental (<see cref="CuerpoWord.Insertar"/>).
/// </summary>
public static class CuerpoWordApi
{
    private const long MaximoDocx = 50L * 1024 * 1024;
    private const string Metodos = "OPTIONS, GET, HEAD, PUT, LOCK, UNLOCK, PROPFIND, PROPPATCH";
    private static readonly XNamespace D = "DAV:";
    /// <summary>Bloqueos de Word por borrador (los pide Word al abrir; uno nuevo reemplaza al anterior).</summary>
    private static readonly ConcurrentDictionary<Guid, (string Token, DateTimeOffset Vence)> Bloqueos = new();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var b = app.MapGroup("/api/borradores/{id:guid}/cuerpo-word").WithTags("Redacción");
        // El autor mientras redacta, o quien firma cuando corrige lo que le enviaron.
        b.MapPost("/", Abrir).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar);
        b.MapDelete("/", Dejar).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar);
        b.MapGet("/estado", Estado).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapGet("/archivo", Descargar).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar);
        b.MapPut("/archivo", Subir).RequiereAlgunPermiso(Permisos.DocumentosCrear, Permisos.DocumentosFirmar).DisableAntiforgery();

        // WebDAV para Word (sin sesión: lo protege la firma del enlace).
        string[] verbos = ["OPTIONS", "GET", "HEAD", "PUT", "LOCK", "UNLOCK", "PROPFIND", "PROPPATCH"];
        app.MapMethods("/api/oficina/dav/{t}/{nombre}", verbos, Dav).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();
        // La barra final no cuenta para el enrutamiento: «/dav/{t}» y «/dav/{t}/» llegan aquí.
        app.MapMethods("/api/oficina/dav/{t}", verbos, Carpeta).AllowAnonymous().DisableAntiforgery().ExcludeFromDescription();
        app.MapMethods("/api/oficina/dav", ["OPTIONS"], (HttpContext http) => Opciones(http)).AllowAnonymous().ExcludeFromDescription();
    }

    /// <summary>Nombre del archivo que ve la persona en Word (sin caracteres que estorben en una dirección).</summary>
    internal static string NombreArchivo(string titulo)
    {
        var sb = new StringBuilder();
        foreach (var c in titulo.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : ' ');
        }
        var limpio = string.Join('-', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (limpio.Length > 60) limpio = limpio[..60].TrimEnd('-');
        return (limpio.Length == 0 ? "Cuerpo" : "Cuerpo-" + limpio) + ".docx";
    }

    /// <summary>El borrador, si esta persona lo puede editar ahora: el autor mientras redacta o quien firma cuando lo corrige.</summary>
    private static async Task<Borrador?> DelAutorEditableAsync(Guid id, Guid yo, SgdiDbContext db, CancellationToken ct)
        => await db.Borradores.FirstOrDefaultAsync(x => x.Id == id, ct) is { } b && RedaccionRevision.PuedeEditar(b, yo) ? b : null;

    /// <summary>Lo ve quien lo redactó, lo revisa o lo firma (cualquiera de los remitentes).</summary>
    private static bool Participa(Borrador b, Guid yo) => b.AutorId == yo || b.RevisorId == yo || RedaccionFormulario.RemitentesDe(b).Contains(yo);

    // ---------- Pantalla ----------

    /// <summary>
    /// Pasa el cuerpo a Word (la primera vez se arma con la plantilla y lo que ya estaba escrito) y entrega el enlace para
    /// abrirlo. Se puede llamar de nuevo para obtener un enlace vigente.
    /// </summary>
    private static async Task<IResult> Abrir(Guid id, HttpContext http, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!oficina.Configurado) return Respuestas.Error("La redacción en Word necesita el servidor de documentos, que no está configurado.", 409);
        var yo = http.User.IdObligatorio();
        var b = await DelAutorEditableAsync(id, yo, db, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoHtml is null || b.Docx is null) return Respuestas.Error("Solo el cuerpo de los documentos por tipo documental se trabaja en Word de escritorio.", 409);
        if (!await ActasReunionApi.CuerpoLibreAsync(db, b.Id, yo, reloj.GetUtcNow(), ct)) return Respuestas.Error(ActasReunionApi.SoloJefatura, 409);
        if (b.CuerpoWord is null)
        {
            var docx = CuerpoWord.Base(await almacenamiento.LeerArchivoAsync(b.Docx, ct), b.CuerpoHtml);
            b.CuerpoWord = await almacenamiento.GuardarArchivoAsync(docx, b.NivelAcceso, ct);
            b.CuerpoWordGuardadoEn = reloj.GetUtcNow();
            b.Revision++;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.cuerpo_word", Descripcion: $"El cuerpo del borrador «{b.Titulo}» pasa a Word de escritorio.",
                EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        }
        var t = oficina.Enlace(UsoEnlace.CuerpoWord, id, 0, yo, TimeSpan.FromHours(12));
        return Results.Ok(new { ruta = $"/api/oficina/dav/{t}/{NombreArchivo(b.Titulo)}", guardado = b.CuerpoWordGuardadoEn, b.Revision });
    }

    /// <summary>Vuelve a escribir el cuerpo en el navegador: se descarta lo trabajado en Word y queda el texto anterior.</summary>
    private static async Task<IResult> Dejar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var b = await DelAutorEditableAsync(id, http.User.IdObligatorio(), db, ct);
        if (b is null) return Respuestas.NoEncontrado("El borrador");
        if (b.CuerpoWord is not { } anterior) return Results.Ok(new { b.Revision });
        b.CuerpoWord = null;
        b.CuerpoWordGuardadoEn = null;
        var texto = CuerpoHtml.Texto(b.CuerpoHtml);
        b.Cuerpo = texto.Length > 100000 ? texto[..100000] : texto;
        b.Revision++;
        await db.SaveChangesAsync(ct);
        Bloqueos.TryRemove(id, out _);
        await almacenamiento.EliminarArchivoAsync(anterior, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.cuerpo_navegador", Descripcion: $"El cuerpo del borrador «{b.Titulo}» vuelve al editor del navegador.",
            EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
        return Results.Ok(new { b.Revision });
    }

    private static async Task<IResult> Estado(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null || !Participa(b, yo)) return Respuestas.NoEncontrado("El borrador");
        return Results.Ok(new { enWord = b.CuerpoWord != null, guardado = b.CuerpoWordGuardadoEn, b.Revision, abierto = Bloqueado(id) });
    }

    private static async Task<IResult> Descargar(Guid id, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b?.CuerpoWord is null || !Participa(b, yo)) return Respuestas.NoEncontrado("El cuerpo en Word del borrador");
        return Results.File(await almacenamiento.LeerArchivoAsync(b.CuerpoWord, ct), DocumentoWord.TipoContenido, NombreArchivo(b.Titulo));
    }

    private static async Task<IResult> Subir(Guid id, IFormFile? archivo, HttpContext http, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (archivo is null || archivo.Length == 0 || archivo.Length > MaximoDocx) return Respuestas.Validacion("archivo", "Elija un documento de Word (.docx) de hasta 50 MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        return await GuardarAsync(id, yo, ms.ToArray(), db, almacenamiento, bitacora, reloj, ct) switch
        {
            Guardado.Ok => Results.Ok(new { guardado = reloj.GetUtcNow() }),
            Guardado.NoEsDocx => Respuestas.Validacion("archivo", "Elija un documento de Word (.docx) de hasta 50 MB."),
            Guardado.NoEditable => Respuestas.Error("El borrador ya no se puede modificar o su cuerpo no está en Word.", 409),
            _ => Respuestas.Error("El borrador cambió a la vez en otra pantalla. Vuelva a intentarlo.", 409),
        };
    }

    private enum Guardado { Ok, NoEsDocx, NoEditable, Conflicto }

    /// <summary>Guarda un cuerpo nuevo (de Word o subido): reemplaza el archivo y actualiza el texto de búsqueda.</summary>
    private static async Task<Guardado> GuardarAsync(Guid id, Guid yo, byte[] docx, SgdiDbContext db, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (docx.Length > MaximoDocx || !DocumentoWord.EsDocx(docx)) return Guardado.NoEsDocx;
        for (var intento = 0; intento < 3; intento++)
        {
            var b = await DelAutorEditableAsync(id, yo, db, ct);
            if (b?.CuerpoWord is null) return Guardado.NoEditable;
            if (!await ActasReunionApi.CuerpoLibreAsync(db, b.Id, yo, reloj.GetUtcNow(), ct)) return Guardado.NoEditable;
            var anterior = b.CuerpoWord;
            var version = RedaccionRevision.Instantanea(b);
            var nuevo = await almacenamiento.GuardarArchivoAsync(docx, b.NivelAcceso, ct);
            b.CuerpoWord = nuevo;
            var texto = DocumentoWord.Texto(docx);
            b.Cuerpo = texto.Length > 100000 ? texto[..100000] : texto;
            b.CuerpoWordGuardadoEn = reloj.GetUtcNow();
            // Quien firma corrige el cuerpo desde Word: queda anotado en el historial de la vuelta.
            if (RedaccionRevision.FirmanteCorrige(b, yo))
                await RedaccionRevision.RegistrarCorreccionAsync(db, b, yo, version, [], reloj, ct, RedaccionRevision.CampoWord);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                await almacenamiento.EliminarArchivoAsync(nuevo, ct);
                continue;
            }
            await almacenamiento.EliminarArchivoAsync(anterior, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "borrador.cuerpo_word_guardado", UsuarioId: yo,
                Descripcion: $"Cambios desde Word en el cuerpo del borrador «{b.Titulo}».", EntidadTipo: "Borrador", EntidadId: id.ToString()), ct);
            return Guardado.Ok;
        }
        return Guardado.Conflicto;
    }

    private static bool Bloqueado(Guid id) => Bloqueos.TryGetValue(id, out var l) && l.Vence > DateTimeOffset.UtcNow;

    // ---------- WebDAV ----------

    private static IResult Opciones(HttpContext http)
    {
        var h = http.Response.Headers;
        h["DAV"] = "1, 2";
        h["MS-Author-Via"] = "DAV";
        h.Allow = Metodos;
        return Results.Ok();
    }

    private static async Task<IResult> Carpeta(string t, HttpContext http, ServicioOficina oficina)
    {
        var metodo = http.Request.Method;
        if (metodo == "OPTIONS") return Opciones(http);
        if (oficina.LeerEnlace(t, UsoEnlace.CuerpoWord) is null) return Results.NotFound();
        if (metodo is "HEAD" or "GET") return Results.Ok();
        if (metodo != "PROPFIND") return Results.StatusCode(405);
        await LeerCuerpoAsync(http);
        var ruta = http.Request.PathBase + http.Request.Path;
        var xml = Multiestado(new XElement(D + "response",
            new XElement(D + "href", ruta.ToString().TrimEnd('/') + "/"),
            new XElement(D + "propstat",
                new XElement(D + "prop", new XElement(D + "resourcetype", new XElement(D + "collection")), new XElement(D + "displayname", "SGDI")),
                new XElement(D + "status", "HTTP/1.1 200 OK"))));
        return Xml(xml, 207);
    }

    private static async Task<IResult> Dav(string t, string nombre, HttpContext http, SgdiDbContext db, ServicioOficina oficina, ServicioAlmacenamiento almacenamiento,
        IRegistroBitacora bitacora, TimeProvider reloj, ILogger<ServicioOficina> log, CancellationToken ct)
    {
        var metodo = http.Request.Method;
        if (metodo == "OPTIONS") return Opciones(http);
        // Sin firma válida no hay nada que mostrar (un 401 haría que Word pida usuario y contraseña).
        if (oficina.LeerEnlace(t, UsoEnlace.CuerpoWord) is not { Usuario: { } yo } e) return Results.NotFound();
        var b = await db.Borradores.AsNoTracking().FirstOrDefaultAsync(x => x.Id == e.Id, ct);
        if (b?.CuerpoWord is null || !Participa(b, yo)) return Results.NotFound();
        var editable = RedaccionRevision.PuedeEditar(b, yo);
        var ruta = (http.Request.PathBase + http.Request.Path).ToString();
        var modificado = b.CuerpoWordGuardadoEn ?? b.ModificadoEn ?? b.CreadoEn;
        var etiqueta = $"\"{b.CuerpoWord.HuellaSha256[..Math.Min(32, b.CuerpoWord.HuellaSha256.Length)]}\"";

        switch (metodo)
        {
            case "GET" or "HEAD":
            {
                http.Response.Headers.ETag = etiqueta;
                http.Response.Headers.LastModified = modificado.ToString("R");
                if (metodo == "HEAD")
                {
                    http.Response.ContentType = DocumentoWord.TipoContenido;
                    http.Response.ContentLength = b.CuerpoWord.Tamano;
                    return Results.Empty;
                }
                return Results.File(await almacenamiento.LeerArchivoAsync(b.CuerpoWord, ct), DocumentoWord.TipoContenido);
            }
            case "PROPFIND":
            {
                await LeerCuerpoAsync(http);
                var bloqueo = Bloqueos.TryGetValue(b.Id, out var l) && l.Vence > reloj.GetUtcNow() ? l.Token : null;
                var xml = Multiestado(new XElement(D + "response",
                    new XElement(D + "href", ruta),
                    new XElement(D + "propstat",
                        new XElement(D + "prop",
                            new XElement(D + "displayname", nombre),
                            new XElement(D + "resourcetype"),
                            new XElement(D + "getcontenttype", DocumentoWord.TipoContenido),
                            new XElement(D + "getcontentlength", b.CuerpoWord.Tamano),
                            new XElement(D + "getlastmodified", modificado.ToString("R")),
                            new XElement(D + "creationdate", b.CreadoEn.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")),
                            new XElement(D + "getetag", etiqueta),
                            new XElement(D + "supportedlock", new XElement(D + "lockentry",
                                new XElement(D + "lockscope", new XElement(D + "exclusive")), new XElement(D + "locktype", new XElement(D + "write")))),
                            new XElement(D + "lockdiscovery", bloqueo is null ? null : Activo(bloqueo, ruta, null))),
                        new XElement(D + "status", "HTTP/1.1 200 OK"))));
                return Xml(xml, 207);
            }
            case "PROPPATCH":
            {
                // Word anota propiedades propias del archivo: se aceptan sin guardarlas.
                var pedido = await LeerCuerpoAsync(http);
                var props = pedido?.Descendants(D + "prop").SelectMany(p => p.Elements()).Select(p => new XElement(p.Name)).ToList() ?? [];
                var xml = Multiestado(new XElement(D + "response", new XElement(D + "href", ruta),
                    new XElement(D + "propstat", new XElement(D + "prop", props), new XElement(D + "status", "HTTP/1.1 200 OK"))));
                return Xml(xml, 207);
            }
            case "LOCK":
            {
                if (!editable) return Results.StatusCode(423);
                var pedido = await LeerCuerpoAsync(http);
                var segundos = Math.Clamp(SegundosPedidos(http.Request.Headers["Timeout"].ToString()) ?? 3600, 60, 3600);
                // Sin cuerpo es una renovación: se mantiene el mismo bloqueo.
                var token = pedido is null && Bloqueos.TryGetValue(b.Id, out var actual) ? actual.Token : $"opaquelocktoken:{Guid.NewGuid()}";
                Bloqueos[b.Id] = (token, reloj.GetUtcNow().AddSeconds(segundos));
                http.Response.Headers["Lock-Token"] = $"<{token}>";
                var duenio = pedido?.Descendants(D + "owner").FirstOrDefault();
                return Xml(new XDocument(new XElement(D + "prop", new XAttribute(XNamespace.Xmlns + "D", "DAV:"),
                    new XElement(D + "lockdiscovery", Activo(token, ruta, duenio, segundos)))), 200);
            }
            case "UNLOCK":
                Bloqueos.TryRemove(b.Id, out _);
                return Results.NoContent();
            case "PUT":
            {
                if (!editable) return Results.StatusCode(423);
                if (http.Request.ContentLength > MaximoDocx) return Results.StatusCode(413);
                using var ms = new MemoryStream();
                await http.Request.Body.CopyToAsync(ms, ct);
                if (ms.Length > MaximoDocx) return Results.StatusCode(413);
                var r = await GuardarAsync(b.Id, yo, ms.ToArray(), db, almacenamiento, bitacora, reloj, ct);
                if (r != Guardado.Ok) log.LogWarning("Word no pudo guardar el cuerpo del borrador {Id}: {Resultado}.", b.Id, r);
                return r switch
                {
                    Guardado.Ok => Results.NoContent(),
                    Guardado.NoEsDocx => Results.StatusCode(415),
                    Guardado.NoEditable => Results.StatusCode(423),
                    _ => Results.StatusCode(409),
                };
            }
            default:
                return Results.StatusCode(405);
        }
    }

    private static XElement Activo(string token, string ruta, XElement? duenio, int segundos = 3600)
        => new(D + "activelock",
            new XElement(D + "locktype", new XElement(D + "write")),
            new XElement(D + "lockscope", new XElement(D + "exclusive")),
            new XElement(D + "depth", "0"),
            duenio is null ? null : new XElement(D + "owner", duenio.Nodes()),
            new XElement(D + "timeout", $"Second-{segundos}"),
            new XElement(D + "locktoken", new XElement(D + "href", token)),
            new XElement(D + "lockroot", new XElement(D + "href", ruta)));

    private static int? SegundosPedidos(string cabecera)
    {
        foreach (var parte in cabecera.Split(',', StringSplitOptions.TrimEntries))
            if (parte.StartsWith("Second-", StringComparison.OrdinalIgnoreCase) && int.TryParse(parte[7..], out var s)) return s;
        return null;
    }

    private static XDocument Multiestado(XElement respuesta)
        => new(new XElement(D + "multistatus", new XAttribute(XNamespace.Xmlns + "D", "DAV:"), respuesta));

    private static IResult Xml(XDocument xml, int estado)
        => Results.Content(new XDeclaration("1.0", "utf-8", null) + Environment.NewLine + xml.ToString(SaveOptions.DisableFormatting),
            "application/xml; charset=utf-8", Encoding.UTF8, estado);

    /// <summary>Cuerpo XML del pedido (hasta 64 KB); null si viene vacío o no es XML.</summary>
    private static async Task<XDocument?> LeerCuerpoAsync(HttpContext http)
    {
        if (http.Request.ContentLength is 0) return null;
        using var lector = new StreamReader(http.Request.Body, Encoding.UTF8);
        var buffer = new char[64 * 1024];
        var n = await lector.ReadBlockAsync(buffer, 0, buffer.Length);
        if (n == 0) return null;
        try
        {
            return XDocument.Parse(new string(buffer, 0, n), LoadOptions.None);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}
