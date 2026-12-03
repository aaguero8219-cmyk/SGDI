using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Interfaz CMIS 1.1 (OASIS), Browser Binding en JSON, de solo lectura: un cliente CMIS (Apache Chemistry Workbench,
/// conectores de ECM, Alfresco, Nuxeo…) navega el cuadro de clasificación como carpetas, con los expedientes y sus
/// documentos dentro, consulta con CMIS SQL básico y descarga el contenido. Respeta los permisos y los niveles de acceso
/// de la cuenta (persona o sistema conectado), deja cada descarga en la bitácora y aplica la marca de agua.
/// Identificadores: «root», «n-{código del cuadro}», «e-{id del expediente}», «d-{id del documento}».
/// </summary>
public static partial class CmisApi
{
    private const string Repo = "sgdi";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/cmis/browser", Repositorios).WithTags("CMIS").RequireAuthorization().RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/cmis/browser/" + Repo, Repositorio).WithTags("CMIS").RequireAuthorization().RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/cmis/browser/" + Repo + "/root/{**ruta}", Raiz).WithTags("CMIS").RequireAuthorization().RequierePermiso(Permisos.DocumentosVer);
    }

    private static IResult Error(string excepcion, string mensaje, int estado) => Results.Json(new { exception = excepcion, message = mensaje }, statusCode: estado);

    private static string Base(HttpContext h) => $"{h.Request.Scheme}://{h.Request.Host}{h.Request.PathBase}/cmis/browser";

    private static object Info(HttpContext h, string empresa) => new
    {
        repositoryId = Repo, repositoryName = $"SGDI · {empresa}", repositoryDescription = "Sistema de gestión documental: cuadro de clasificación, expedientes y documentos.",
        vendorName = "SGDI", productName = "SGDI", productVersion = "1.0", rootFolderId = "root", latestChangeLogToken = (string?)null, cmisVersionSupported = "1.1",
        thinClientURI = $"{h.Request.Scheme}://{h.Request.Host}/", changesIncomplete = true, changesOnType = Array.Empty<string>(),
        principalIdAnonymous = "anonymous", principalIdAnyone = "anyone", repositoryUrl = $"{Base(h)}/{Repo}", rootFolderUrl = $"{Base(h)}/{Repo}/root",
        capabilities = new
        {
            capabilityContentStreamUpdatability = "none", capabilityChanges = "none", capabilityRenditions = "none", capabilityGetDescendants = false,
            capabilityGetFolderTree = false, capabilityMultifiling = false, capabilityUnfiling = false, capabilityVersionSpecificFiling = false,
            capabilityPWCSearchable = false, capabilityPWCUpdatable = false, capabilityAllVersionsSearchable = false, capabilityOrderBy = "none",
            capabilityQuery = "bothcombined", capabilityJoin = "none", capabilityACL = "none",
            capabilityCreatablePropertyTypes = new { canCreate = Array.Empty<string>() }, capabilityNewTypeSettableAttributes = new { },
        },
    };

    private static async Task<IResult> Repositorios(HttpContext h, IServicioParametros p, CancellationToken ct)
        => Results.Json(new Dictionary<string, object> { [Repo] = Info(h, await p.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa") });

    // ───────────── Tipos ─────────────

    private static object Prop(string id, string tipo, string nombre, bool consultable = true) => new
    {
        id, localName = id.Split(':')[1], localNamespace = id.StartsWith("cmis:", StringComparison.Ordinal) ? "http://docs.oasis-open.org/ns/cmis/core/200908/" : "urn:sgdi",
        displayName = nombre, queryName = id, description = nombre, propertyType = tipo, cardinality = "single", updatability = "readonly", inherited = false,
        required = false, queryable = consultable, orderable = false, openChoice = false,
    };

    private static readonly string[] Comunes = ["cmis:objectId", "cmis:baseTypeId", "cmis:objectTypeId", "cmis:name", "cmis:createdBy", "cmis:creationDate", "cmis:lastModifiedBy", "cmis:lastModificationDate", "cmis:description"];

    private static object Tipo(string id) => id switch
    {
        "cmis:document" => new
        {
            id, localName = "document", localNamespace = "http://docs.oasis-open.org/ns/cmis/core/200908/", displayName = "Documento", queryName = id, description = "Documento",
            baseId = id, parentId = (string?)null, creatable = false, fileable = true, queryable = true, fulltextIndexed = true, includedInSupertypeQuery = true,
            controllablePolicy = false, controllableACL = false, versionable = false, contentStreamAllowed = "required",
            propertyDefinitions = Definiciones(true),
        },
        _ => new
        {
            id = "cmis:folder", localName = "folder", localNamespace = "http://docs.oasis-open.org/ns/cmis/core/200908/", displayName = "Carpeta", queryName = "cmis:folder",
            description = "Carpeta (sección, serie, subserie o expediente)", baseId = "cmis:folder", parentId = (string?)null, creatable = false, fileable = true, queryable = true,
            fulltextIndexed = false, includedInSupertypeQuery = true, controllablePolicy = false, controllableACL = false,
            propertyDefinitions = Definiciones(false),
        },
    };

    private static Dictionary<string, object> Definiciones(bool documento)
    {
        var d = new Dictionary<string, object>
        {
            ["cmis:objectId"] = Prop("cmis:objectId", "id", "Id"), ["cmis:baseTypeId"] = Prop("cmis:baseTypeId", "id", "Tipo base"),
            ["cmis:objectTypeId"] = Prop("cmis:objectTypeId", "id", "Tipo"), ["cmis:name"] = Prop("cmis:name", "string", "Nombre"),
            ["cmis:description"] = Prop("cmis:description", "string", "Descripción"), ["cmis:createdBy"] = Prop("cmis:createdBy", "string", "Creado por"),
            ["cmis:creationDate"] = Prop("cmis:creationDate", "datetime", "Fecha de creación"), ["cmis:lastModifiedBy"] = Prop("cmis:lastModifiedBy", "string", "Modificado por"),
            ["cmis:lastModificationDate"] = Prop("cmis:lastModificationDate", "datetime", "Última modificación"),
            ["sgdi:codigo"] = Prop("sgdi:codigo", "string", "Código"), ["sgdi:nivelAcceso"] = Prop("sgdi:nivelAcceso", "string", "Nivel de acceso"),
        };
        if (documento)
            foreach (var (id, t, n) in new[] { ("cmis:contentStreamLength", "integer", "Tamaño"), ("cmis:contentStreamMimeType", "string", "Tipo MIME"),
                ("cmis:contentStreamFileName", "string", "Archivo"), ("cmis:contentStreamId", "id", "Id del contenido"), ("cmis:versionLabel", "string", "Versión"),
                ("cmis:versionSeriesId", "id", "Serie de versiones"), ("cmis:isLatestVersion", "boolean", "Última versión"), ("cmis:isMajorVersion", "boolean", "Versión mayor"),
                ("cmis:isLatestMajorVersion", "boolean", "Última versión mayor"), ("cmis:isImmutable", "boolean", "Inmutable"), ("cmis:isPrivateWorkingCopy", "boolean", "Copia de trabajo"),
                ("cmis:isVersionSeriesCheckedOut", "boolean", "Extraído"), ("cmis:checkinComment", "string", "Comentario"), ("sgdi:tipoDocumental", "string", "Tipo documental"),
                ("sgdi:expediente", "string", "Expediente"), ("sgdi:folio", "integer", "Folio") })
                d[id] = Prop(id, t, n);
        else
            foreach (var (id, t, n) in new[] { ("cmis:parentId", "id", "Carpeta superior"), ("cmis:path", "string", "Ruta"), ("cmis:allowedChildObjectTypeIds", "id", "Tipos admitidos") })
                d[id] = Prop(id, t, n);
        return d;
    }

    // ───────────── Objetos ─────────────

    private sealed record Objeto(string Id, bool Documento, string Nombre, string? Descripcion, string? Padre, string? Ruta, DateTimeOffset Creado, string? CreadoPor,
        string? Codigo, string? Nivel, VersionDocumento? Version = null, string? TipoDocumental = null, string? Expediente = null, int? Folio = null);

    private static long Ms(DateTimeOffset f) => f.ToUnixTimeMilliseconds();

    private static object Json(Objeto o, bool sucinto)
    {
        var p = new Dictionary<string, (string Tipo, object? Valor)>
        {
            ["cmis:objectId"] = ("id", o.Id), ["cmis:baseTypeId"] = ("id", o.Documento ? "cmis:document" : "cmis:folder"),
            ["cmis:objectTypeId"] = ("id", o.Documento ? "cmis:document" : "cmis:folder"), ["cmis:name"] = ("string", o.Nombre), ["cmis:description"] = ("string", o.Descripcion),
            ["cmis:createdBy"] = ("string", o.CreadoPor), ["cmis:creationDate"] = ("datetime", Ms(o.Creado)), ["cmis:lastModifiedBy"] = ("string", o.CreadoPor),
            ["cmis:lastModificationDate"] = ("datetime", Ms(o.Version?.CreadoEn ?? o.Creado)), ["sgdi:codigo"] = ("string", o.Codigo), ["sgdi:nivelAcceso"] = ("string", o.Nivel),
        };
        if (o.Documento && o.Version is { } v)
        {
            p["cmis:contentStreamLength"] = ("integer", v.Tamano); p["cmis:contentStreamMimeType"] = ("string", v.TipoContenido);
            p["cmis:contentStreamFileName"] = ("string", v.NombreArchivo); p["cmis:contentStreamId"] = ("id", $"{o.Id}-v{v.Numero}");
            p["cmis:versionLabel"] = ("string", v.Numero.ToString(System.Globalization.CultureInfo.InvariantCulture)); p["cmis:versionSeriesId"] = ("id", o.Id);
            p["cmis:isLatestVersion"] = ("boolean", true); p["cmis:isMajorVersion"] = ("boolean", true); p["cmis:isLatestMajorVersion"] = ("boolean", true);
            p["cmis:isImmutable"] = ("boolean", true); p["cmis:isPrivateWorkingCopy"] = ("boolean", false); p["cmis:isVersionSeriesCheckedOut"] = ("boolean", false);
            p["cmis:checkinComment"] = ("string", v.Comentario); p["sgdi:tipoDocumental"] = ("string", o.TipoDocumental); p["sgdi:expediente"] = ("string", o.Expediente);
            p["sgdi:folio"] = ("integer", o.Folio);
        }
        else if (!o.Documento)
        {
            p["cmis:parentId"] = ("id", o.Padre); p["cmis:path"] = ("string", o.Ruta); p["cmis:allowedChildObjectTypeIds"] = ("id", null);
        }
        var acciones = new
        {
            canGetProperties = true, canGetObjectParents = true, canGetFolderParent = !o.Documento && o.Padre is not null, canGetChildren = !o.Documento,
            canGetContentStream = o.Documento, canDeleteObject = false, canUpdateProperties = false, canCreateDocument = false, canCreateFolder = false,
        };
        return sucinto
            ? new { succinctProperties = p.ToDictionary(x => x.Key, x => x.Value.Valor), allowableActions = acciones }
            : new
            {
                properties = p.ToDictionary(x => x.Key, x => (object)new
                {
                    id = x.Key, localName = x.Key.Split(':')[1], displayName = x.Key, queryName = x.Key, type = x.Value.Tipo, cardinality = "single",
                    value = x.Value.Valor,
                }),
                allowableActions = acciones,
            };
    }

    private sealed record Contexto(SgdiDbContext Db, Solicitante Sol, Dictionary<string, NodoClasificacion> Nodos);

    private static async Task<Contexto> ContextoAsync(HttpContext h, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
        => new(db, await acceso.SolicitanteAsync(h.User.IdObligatorio(), ct), await db.Clasificacion.AsNoTracking().ToDictionaryAsync(n => n.Codigo, ct));

    private static string RutaNodo(Contexto c, NodoClasificacion n)
    {
        var partes = new List<string>();
        for (var x = n; x is not null; x = x.PadreId is { } p ? c.Nodos.Values.FirstOrDefault(y => y.Id == p) : null) partes.Insert(0, $"{x.Codigo} {x.Nombre}");
        return "/" + string.Join("/", partes);
    }

    private static Objeto Carpeta(Contexto c, NodoClasificacion n)
    {
        var padre = n.PadreId is { } p ? c.Nodos.Values.FirstOrDefault(y => y.Id == p) : null;
        return new Objeto($"n-{n.Codigo}", false, $"{n.Codigo} {n.Nombre}", n.Descripcion, padre is null ? "root" : $"n-{padre.Codigo}", RutaNodo(c, n), n.CreadoEn, null, n.Codigo, n.NivelAccesoSugerido);
    }

    private static Objeto Carpeta(Contexto c, Expediente e)
    {
        var padre = e.Serie is { } s && c.Nodos.TryGetValue(s, out var n) ? n : null;
        return new Objeto($"e-{e.Id}", false, $"{e.Codigo} {e.Titulo}", e.Descripcion, padre is null ? "root" : $"n-{padre.Codigo}",
            (padre is null ? "" : RutaNodo(c, padre)) + $"/{e.Codigo} {e.Titulo}", e.CreadoEn, null, e.Codigo, e.NivelAcceso);
    }

    private static async Task<Objeto?> DocumentoAsync(Contexto c, Guid id, CancellationToken ct)
    {
        var d = await ControlAccesoDocumentos.Filtrar(c.Db.Documentos.AsNoTracking(), c.Sol).Include(x => x.Versiones).Include(x => x.Expediente).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return null;
        var v = d.Versiones.Where(x => x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefault();
        var nombre = v is null ? d.Titulo : $"{d.Codigo} {Path.GetFileName(v.NombreArchivo)}";
        return new Objeto($"d-{d.Id}", true, nombre, d.Titulo, d.ExpedienteId is { } eid ? $"e-{eid}" : d.Serie is { } s ? $"n-{s}" : "root", null, d.CreadoEn, null,
            d.Codigo, d.NivelAcceso, v, d.TipoDocumental, d.Expediente?.Codigo, d.Folio);
    }

    private static async Task<Objeto?> ObjetoAsync(Contexto c, string id, CancellationToken ct)
    {
        if (id == "root") return new Objeto("root", false, "SGDI", "Cuadro de clasificación", null, "/", DateTimeOffset.UnixEpoch, null, null, null);
        if (id.StartsWith("n-", StringComparison.Ordinal)) return c.Nodos.TryGetValue(id[2..], out var n) ? Carpeta(c, n) : null;
        if (id.StartsWith("e-", StringComparison.Ordinal) && Guid.TryParse(id[2..], out var eid))
            return await ControlAccesoDocumentos.Filtrar(c.Db.Expedientes.AsNoTracking(), c.Sol).FirstOrDefaultAsync(e => e.Id == eid, ct) is { } e ? Carpeta(c, e) : null;
        if (id.StartsWith("d-", StringComparison.Ordinal) && Guid.TryParse(id[2..], out var did)) return await DocumentoAsync(c, did, ct);
        return null;
    }

    private static async Task<List<Objeto>> HijosAsync(Contexto c, string id, CancellationToken ct)
    {
        var r = new List<Objeto>();
        if (id == "root")
        {
            r.AddRange(c.Nodos.Values.Where(n => n.PadreId is null && n.Activo).OrderBy(n => n.Codigo).Select(n => Carpeta(c, n)));
            return r;
        }
        if (id.StartsWith("n-", StringComparison.Ordinal) && c.Nodos.TryGetValue(id[2..], out var nodo))
        {
            r.AddRange(c.Nodos.Values.Where(n => n.PadreId == nodo.Id && n.Activo).OrderBy(n => n.Codigo).Select(n => Carpeta(c, n)));
            var exps = await ControlAccesoDocumentos.Filtrar(c.Db.Expedientes.AsNoTracking(), c.Sol).Where(e => e.Serie == nodo.Codigo && e.Fase != FaseArchivo.Eliminado)
                .OrderBy(e => e.Codigo).Take(2000).ToListAsync(ct);
            r.AddRange(exps.Select(e => Carpeta(c, e)));
            var sueltos = await ControlAccesoDocumentos.Filtrar(c.Db.Documentos.AsNoTracking(), c.Sol).Where(d => d.ExpedienteId == null && d.Serie == nodo.Codigo && d.Estado == EstadoDocumento.Registrado)
                .OrderBy(d => d.Codigo).Select(d => d.Id).Take(2000).ToListAsync(ct);
            foreach (var d in sueltos) if (await DocumentoAsync(c, d, ct) is { } o) r.Add(o);
            return r;
        }
        if (id.StartsWith("e-", StringComparison.Ordinal) && Guid.TryParse(id[2..], out var eid))
        {
            var docs = await ControlAccesoDocumentos.Filtrar(c.Db.Documentos.AsNoTracking(), c.Sol).Where(d => d.ExpedienteId == eid && d.Estado == EstadoDocumento.Registrado)
                .OrderBy(d => d.Folio).Select(d => d.Id).ToListAsync(ct);
            foreach (var d in docs) if (await DocumentoAsync(c, d, ct) is { } o) r.Add(o);
        }
        return r;
    }

    private static bool Sucinto(HttpRequest r) => string.Equals(r.Query["succinct"], "true", StringComparison.OrdinalIgnoreCase);

    private static IResult Pagina(List<Objeto> l, HttpRequest req, string clave, bool envolver)
    {
        var max = int.TryParse(req.Query["maxItems"], out var m) && m > 0 ? Math.Min(m, 1000) : 100;
        var salto = int.TryParse(req.Query["skipCount"], out var s) && s > 0 ? s : 0;
        var pagina = l.Skip(salto).Take(max).Select(o => envolver ? (object)new { @object = Json(o, Sucinto(req)) } : Json(o, Sucinto(req))).ToList();
        return Results.Json(new Dictionary<string, object> { [clave] = pagina, ["hasMoreItems"] = salto + max < l.Count, ["numItems"] = l.Count });
    }

    private static async Task<IResult> Repositorio(HttpContext h, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros p, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sel = h.Request.Query["cmisselector"].ToString();
        switch (sel)
        {
            case "" or "repositoryInfo":
                return Results.Json(new Dictionary<string, object> { [Repo] = Info(h, await p.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa") });
            case "typeChildren":
                var padre = h.Request.Query["typeId"].ToString();
                var tipos = string.IsNullOrEmpty(padre) ? new[] { Tipo("cmis:document"), Tipo("cmis:folder") } : [];
                return Results.Json(new { types = tipos, hasMoreItems = false, numItems = tipos.Length });
            case "typeDefinition":
                var t = h.Request.Query["typeId"].ToString();
                return t is "cmis:document" or "cmis:folder" ? Results.Json(Tipo(t)) : Error("objectNotFound", $"No existe el tipo {t}.", 404);
            case "typeDescendants":
                return Results.Json(new[] { new { type = Tipo("cmis:document"), children = Array.Empty<object>() }, new { type = Tipo("cmis:folder"), children = Array.Empty<object>() } });
            case "query":
                return await ConsultarAsync(h, db, acceso, bitacora, ct);
            case "object" or "properties" or "allowableActions" or "content" or "children" or "parent" or "parents" or "folderTree" or "descendants":
                return await Raiz(h, "", db, acceso, p, bitacora, h.RequestServices.GetRequiredService<ServicioAlmacenamiento>(), ct);
            default:
                return Error("notSupported", $"Operación {sel} no admitida (repositorio de solo lectura).", 405);
        }
    }

    private static async Task<IResult> Raiz(HttpContext h, string? ruta, SgdiDbContext db, ControlAccesoDocumentos acceso, IServicioParametros p, IRegistroBitacora bitacora,
        ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var c = await ContextoAsync(h, db, acceso, ct);
        var id = h.Request.Query["objectId"].ToString();
        if (string.IsNullOrEmpty(id)) id = "root";
        var o = await ObjetoAsync(c, id, ct);
        if (o is null) return Error("objectNotFound", "El objeto no existe o no tiene acceso.", 404);
        var sel = h.Request.Query["cmisselector"].ToString();
        if (sel == "") sel = o.Documento ? "content" : "children";
        switch (sel)
        {
            case "object" or "properties":
                var j = Json(o, Sucinto(h.Request));
                return Results.Json(sel == "properties" ? (Sucinto(h.Request) ? ((dynamic)j).succinctProperties : ((dynamic)j).properties) : j);
            case "allowableActions":
                return Results.Json(((dynamic)Json(o, true)).allowableActions);
            case "children":
                if (o.Documento) return Error("invalidArgument", "Un documento no tiene hijos.", 400);
                return Pagina(await HijosAsync(c, o.Id, ct), h.Request, "objects", true);
            case "parent":
                return o.Padre is null ? Error("invalidArgument", "La raíz no tiene carpeta superior.", 400) : Results.Json(Json((await ObjetoAsync(c, o.Padre, ct))!, Sucinto(h.Request)));
            case "parents":
                return o.Padre is null ? Results.Json(Array.Empty<object>())
                    : Results.Json(new[] { new { @object = Json((await ObjetoAsync(c, o.Padre, ct))!, Sucinto(h.Request)), relativePathSegment = o.Nombre } });
            case "content":
                return await ContenidoAsync(h, c, o, p, bitacora, almacenamiento, ct);
            default:
                return Error("notSupported", $"Operación {sel} no admitida.", 405);
        }
    }

    /// <summary>Contenido del documento (última versión): requiere nivel Descargar; queda en la bitácora y lleva marca de agua según la política.</summary>
    private static async Task<IResult> ContenidoAsync(HttpContext h, Contexto c, Objeto o, IServicioParametros p, IRegistroBitacora bitacora, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        if (!o.Documento || o.Version is not { } v) return Error("constraint", "El objeto no tiene contenido.", 409);
        var acceso = h.RequestServices.GetRequiredService<ControlAccesoDocumentos>();
        var docId = Guid.Parse(o.Id[2..]);
        if (await acceso.NivelDocumentoAsync(c.Sol, docId, ct) < NivelPermiso.Descargar || !c.Sol.Permisos.Contains(Permisos.DocumentosDescargar))
            return Error("permissionDenied", "Su acceso no le permite descargar este documento.", 403);
        using var ms = new MemoryStream();
        if (await almacenamiento.LeerAsync(v, ms, ct) != v.HuellaSha256) return Error("runtime", "El archivo no pasó la verificación de integridad.", 500);
        var bytes = ms.ToArray();
        var politica = await p.TextoAsync(ClavesParametro.MarcaAgua, ct) ?? PoliticaMarcaAgua.Ninguna;
        if (v.TipoContenido == "application/pdf" && (politica == PoliticaMarcaAgua.Todas || politica == PoliticaMarcaAgua.Confidenciales && o.Nivel is NivelesAcceso.Confidencial or NivelesAcceso.Restringido))
        {
            var cuenta = h.User.Identity?.Name ?? "cuenta";
            bytes = MarcaAgua.Aplicar(bytes, $"COPIA CONTROLADA · {cuenta}", $"{o.Codigo} v{v.Numero} · descargado por CMIS por {cuenta} el {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm} UTC") ?? bytes;
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "documento.descarga", Descripcion: $"Descarga de {o.Codigo} versión {v.Numero} por CMIS.",
            EntidadTipo: "Documento", EntidadId: docId.ToString()), ct);
        return Results.File(bytes, v.TipoContenido, Path.GetFileName(v.NombreArchivo));
    }

    // ───────────── Consulta (CMIS SQL básico) ─────────────

    [GeneratedRegex(@"^\s*SELECT\s+.+?\s+FROM\s+(cmis:document|cmis:folder)\s*(?:WHERE\s+(?<w>.+?))?\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Consulta();
    [GeneratedRegex(@"(cmis:name|cmis:description|sgdi:codigo)\s+(LIKE|=)\s+'((?:[^']|'')*)'", RegexOptions.IgnoreCase)]
    private static partial Regex Comparacion();
    [GeneratedRegex(@"CONTAINS\s*\(\s*'((?:[^']|'')*)'\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Contiene();
    [GeneratedRegex(@"IN_FOLDER\s*\(\s*'([^']+)'\s*\)", RegexOptions.IgnoreCase)]
    private static partial Regex EnCarpeta();

    /// <summary>
    /// Admite: SELECT * FROM cmis:document|cmis:folder [WHERE cond AND cond…] con cmis:name / cmis:description /
    /// sgdi:codigo LIKE o =, CONTAINS('texto') (texto completo de documentos) e IN_FOLDER('id').
    /// </summary>
    private static async Task<IResult> ConsultarAsync(HttpContext h, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var q = h.Request.Query["q"].ToString();
        var m = Consulta().Match(q);
        if (!m.Success) return Error("invalidArgument", "Consulta no admitida. Use SELECT * FROM cmis:document WHERE cmis:name LIKE '…' AND CONTAINS('…').", 400);
        var documentos = m.Groups[1].Value.Equals("cmis:document", StringComparison.OrdinalIgnoreCase);
        var donde = m.Groups["w"].Value;
        var resto = EnCarpeta().Replace(Contiene().Replace(Comparacion().Replace(donde, ""), ""), "");
        if (Regex.Replace(resto, @"\b(AND)\b|\s|\(|\)", "", RegexOptions.IgnoreCase, TimeSpan.FromMilliseconds(100)).Length > 0)
            return Error("invalidArgument", "Condición no admitida: use cmis:name, cmis:description o sgdi:codigo con LIKE o =, CONTAINS() e IN_FOLDER(), unidas con AND.", 400);
        var c = await ContextoAsync(h, db, acceso, ct);
        static string Patron(string valor, string op) => op == "=" ? valor.Replace("''", "'") : valor.Replace("''", "'");
        var resultados = new List<Objeto>();
        if (documentos)
        {
            var d = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), c.Sol).Where(x => x.Estado == EstadoDocumento.Registrado);
            foreach (Match x in Comparacion().Matches(donde))
            {
                var valor = Patron(x.Groups[3].Value, x.Groups[2].Value);
                var exacto = x.Groups[2].Value == "=";
                d = x.Groups[1].Value.ToLowerInvariant() switch
                {
                    "sgdi:codigo" => exacto ? d.Where(y => y.Codigo == valor) : d.Where(y => EF.Functions.Like(y.Codigo, valor)),
                    "cmis:description" => exacto ? d.Where(y => y.Titulo == valor) : d.Where(y => EF.Functions.Like(y.Titulo, valor)),
                    _ => exacto ? d.Where(y => y.Titulo == valor || y.Codigo == valor) : d.Where(y => EF.Functions.Like(y.Titulo, valor) || EF.Functions.Like(y.Codigo, valor)),
                };
            }
            foreach (Match x in Contiene().Matches(donde))
            {
                var texto = x.Groups[1].Value.Replace("''", "'");
                d = db.Database.IsNpgsql()
                    ? d.Where(y => db.Contenidos.Any(k => k.DocumentoId == y.Id && k.Estado == Sgdi.Infraestructura.Busqueda.EstadoExtraccion.Extraido
                        && k.Vector!.Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, texto))))
                    : d.Where(y => db.Contenidos.Any(k => k.DocumentoId == y.Id && k.Texto != null && k.Texto.Contains(texto)));
            }
            foreach (Match x in EnCarpeta().Matches(donde))
            {
                var f = x.Groups[1].Value;
                if (f.StartsWith("e-", StringComparison.Ordinal) && Guid.TryParse(f[2..], out var eid)) d = d.Where(y => y.ExpedienteId == eid);
                else if (f.StartsWith("n-", StringComparison.Ordinal)) { var s = f[2..]; d = d.Where(y => y.ExpedienteId == null && y.Serie == s); }
                else return Error("invalidArgument", $"IN_FOLDER: carpeta {f} no válida.", 400);
            }
            foreach (var id in await d.OrderByDescending(y => y.CreadoEn).Select(y => y.Id).Take(500).ToListAsync(ct))
                if (await DocumentoAsync(c, id, ct) is { } o) resultados.Add(o);
        }
        else
        {
            var e = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), c.Sol).Where(x => x.Fase != FaseArchivo.Eliminado);
            foreach (Match x in Comparacion().Matches(donde))
            {
                var valor = Patron(x.Groups[3].Value, x.Groups[2].Value);
                e = x.Groups[2].Value == "=" ? e.Where(y => y.Titulo == valor || y.Codigo == valor) : e.Where(y => EF.Functions.Like(y.Titulo, valor) || EF.Functions.Like(y.Codigo, valor));
            }
            foreach (Match x in EnCarpeta().Matches(donde))
                if (x.Groups[1].Value.StartsWith("n-", StringComparison.Ordinal)) { var s = x.Groups[1].Value[2..]; e = e.Where(y => y.Serie == s); }
            resultados.AddRange((await e.OrderBy(y => y.Codigo).Take(500).ToListAsync(ct)).Select(x => Carpeta(c, x)));
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "cmis.consulta", Descripcion: $"Consulta CMIS: {(q.Length > 200 ? q[..200] : q)} ({resultados.Count} resultado(s))."), ct);
        return Pagina(resultados, h.Request, "results", false);
    }
}
