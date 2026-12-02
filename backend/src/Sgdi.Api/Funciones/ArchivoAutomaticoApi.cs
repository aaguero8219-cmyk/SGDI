using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Integraciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>Expediente del trámite en la solicitud de archivado.</summary>
public sealed record ExpedienteArchivo([MaxLength(120)] string? Clave, [MaxLength(250)] string? Titulo, [MaxLength(2000)] string? Descripcion, bool Cerrar = false);

/// <summary>
/// Solicitud de archivado de un sistema conectado. Todo va por códigos (no por identificadores internos). Lo que no se envía
/// lo completa el perfil de archivado del sistema; el esquema (GET /api/archivo-automatico/esquema) dice qué es obligatorio.
/// </summary>
public sealed record SolicitudArchivo(
    [MaxLength(120)] string? Referencia, [MaxLength(300)] string? Titulo, [MaxLength(60)] string? TipoDocumental, DateOnly? FechaDocumento,
    [MaxLength(10)] string? NivelAcceso, [MaxLength(60)] string? Serie, [MaxLength(60)] string? AreaProductora, [MaxLength(60)] string? ProcesoProductor,
    [MaxLength(30)] string? Unidad, [MaxLength(2000)] string? Asunto, [MaxLength(250)] string? Remitente, [MaxLength(250)] string? Destinatario,
    [MaxLength(500)] string? PalabrasClave, ExpedienteArchivo? Expediente, Dictionary<string, string?>? Metadatos, [MaxLength(64)] string? Sha256,
    [MaxLength(260)] string? NombreArchivo, string? ArchivoBase64);

public sealed record PerfilArchivadoDto(bool Activo, string? TipoDocumental, string? TiposPermitidos, string NivelAcceso, bool NivelFijo, string? Serie, string? SeriesPermitidas,
    Guid? AreaProductoraId, Guid? ProcesoProductorId, Guid? UnidadId, bool ProductorFijo, ModoExpediente ModoExpediente, Guid? ExpedienteFijoId, string? SerieExpediente,
    bool PermitirCierre, bool PermitirVersiones, IReadOnlyList<CampoMetadato> Metadatos);

/// <summary>
/// Archivado automático: cualquier sistema conectado (con su clave de API) envía un documento con los datos de archivado y
/// SGDI lo registra sin intervención humana: valida contra el perfil del sistema, ubica o abre el expediente del trámite,
/// folia, cifra, indexa, aplica la retención de la serie, deja la bitácora y avisa por webhooks. Es idempotente por
/// referencia: reenviar lo mismo no duplica; un archivo distinto con la misma referencia es una versión nueva.
/// </summary>
public static partial class ArchivoAutomaticoApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Formatos =
        ["multipart/form-data: parte «archivo» (el archivo) y parte «datos» (JSON con los campos)", "application/json: los campos más archivoBase64 y nombreArchivo"];
    private const long MaximoBase64 = 70L * 1024 * 1024;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/archivo-automatico").WithTags("Archivado automático");
        g.MapGet("/esquema", Esquema).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/documentos", Archivar).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaximoBase64 + 1024 * 1024));
        g.MapGet("/documentos/{referencia}", Consultar).RequierePermiso(Permisos.DocumentosVer);

        var a = app.MapGroup("/api/sistemas/{id:guid}").WithTags("Archivado automático");
        a.MapGet("/archivado", ObtenerPerfil).RequierePermiso(Permisos.IntegracionesGestionar);
        a.MapPut("/archivado", GuardarPerfil).RequierePermiso(Permisos.IntegracionesGestionar);
        a.MapGet("/recepciones", Recepciones).RequierePermiso(Permisos.IntegracionesGestionar);
    }

    // ───────────── Para el sistema emisor ─────────────

    private static Guid? Cliente(HttpContext http)
        => Guid.TryParse(http.User.FindFirst(AutenticacionClaveApi.ReclamoCliente)?.Value, out var c) ? c : null;

    private static IReadOnlyList<CampoMetadato> Campos(PerfilArchivado p)
    {
        if (string.IsNullOrWhiteSpace(p.Metadatos)) return [];
        try { return JsonSerializer.Deserialize<List<CampoMetadato>>(p.Metadatos, Json) ?? []; } catch (JsonException) { return []; }
    }

    private static string[] Lista(string? csv) => (csv ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<(PerfilArchivado? Perfil, IResult? Error)> PerfilAsync(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        if (Cliente(http) is not { } c) return (null, Respuestas.Error("El archivado automático es para sistemas conectados: use la clave de API del sistema (X-Api-Key).", 403));
        var p = await db.PerfilesArchivado.AsNoTracking().FirstOrDefaultAsync(x => x.ClienteApiId == c, ct);
        if (p is null || !p.Activo) return (null, Respuestas.Error("Este sistema no tiene un perfil de archivado activo. Pídalo a la persona administradora (Sistemas conectados › Archivado automático).", 409));
        return (p, null);
    }

    /// <summary>
    /// Lo que el sistema debe enviar: cada campo con si es obligatorio, su valor por defecto y los valores admitidos; los
    /// metadatos propios del sistema; cómo se agrupa en expedientes; y los límites del archivo.
    /// </summary>
    private static async Task<IResult> Esquema(HttpContext http, SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var (p, error) = await PerfilAsync(http, db, ct);
        if (error is not null) return error;
        var catalogos = await db.Catalogos.AsNoTracking().Where(c => c.Activo && (c.Catalogo == "tipo_documental" || c.Catalogo == "nivel_acceso"))
            .Select(c => new { c.Catalogo, c.Codigo, c.Nombre }).ToListAsync(ct);
        var tiposPermitidos = Lista(p!.TiposPermitidos);
        var tipos = catalogos.Where(c => c.Catalogo == "tipo_documental" && c.Codigo is not ("IDX" or "VPU") && (tiposPermitidos.Length == 0 || tiposPermitidos.Contains(c.Codigo)))
            .Select(c => new { codigo = c.Codigo, nombre = c.Nombre }).ToList();
        var seriesPermitidas = Lista(p.SeriesPermitidas);
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
            .Select(n => new { codigo = n.Codigo, nombre = n.Nombre }).ToListAsync(ct);
        if (seriesPermitidas.Length > 0) series = series.Where(s => seriesPermitidas.Contains(s.codigo)).ToList();
        var nodos = await db.NodosProductores.AsNoTracking().Where(n => n.Activo).Select(n => new { n.Id, n.Codigo, n.Nombre, n.Dimension }).ToListAsync(ct);
        string? Codigo(Guid? id) => id is { } v ? nodos.FirstOrDefault(n => n.Id == v)?.Codigo : null;
        var modelo = await parametros.TextoAsync(ClavesParametro.ModeloProductor, ct) ?? "Organico";
        var exigeArea = p.AreaProductoraId is null && modelo is "Organico" or "Ambos";
        var exigeProceso = p.ProcesoProductorId is null && modelo is "Procesos" or "Ambos";
        object Campo(string nombre, string tipo, bool obligatorio, string descripcion, object? porDefecto = null, object? valores = null, bool fijo = false)
            => new { nombre, tipo, obligatorio, fijo, porDefecto, descripcion, valores };
        var campos = new List<object>
        {
            Campo("referencia", "texto(120)", true, "Identificador único del documento en su sistema. Reenviar la misma referencia no duplica: devuelve lo ya archivado o guarda una versión nueva."),
            Campo("titulo", "texto(300)", true, "Título del documento."),
            Campo("tipoDocumental", "código", p.TipoDocumental is null, "Tipo documental.", p.TipoDocumental, tipos),
            Campo("fechaDocumento", "fecha (AAAA-MM-DD)", false, "Fecha del documento; desde ella corre el plazo de los documentos sueltos."),
            Campo("nivelAcceso", "código", false, p.NivelFijo ? "Lo fija el perfil." : "Nivel de acceso.", p.NivelAcceso,
                catalogos.Where(c => c.Catalogo == "nivel_acceso").Select(c => new { codigo = c.Codigo, nombre = c.Nombre }), p.NivelFijo),
            Campo("serie", "código", p.ModoExpediente == ModoExpediente.Ninguno && p.Serie is null, "Serie o subserie del cuadro de clasificación (de ella sale la retención).", p.Serie, series),
            Campo("areaProductora", "código", exigeArea, p.ProductorFijo && p.AreaProductoraId is not null ? "Lo fija el perfil." : "Código del área productora (estructura orgánica).",
                Codigo(p.AreaProductoraId), null, p.ProductorFijo && p.AreaProductoraId is not null),
            Campo("procesoProductor", "código", exigeProceso, p.ProductorFijo && p.ProcesoProductorId is not null ? "Lo fija el perfil." : "Código del proceso productor.",
                Codigo(p.ProcesoProductorId), null, p.ProductorFijo && p.ProcesoProductorId is not null),
            Campo("asunto", "texto(2000)", false, "Resumen o asunto."),
            Campo("remitente", "texto(250)", false, "Quién lo emite."),
            Campo("destinatario", "texto(250)", false, "A quién va dirigido."),
            Campo("palabrasClave", "texto(500)", false, "Palabras clave separadas por coma."),
            Campo("sha256", "hex(64)", false, "Huella SHA-256 del archivo: si se envía, se comprueba antes de archivar."),
        };
        var expediente = p.ModoExpediente switch
        {
            ModoExpediente.PorClave => (object)new
            {
                modo = "PorClave",
                descripcion = "Un expediente por trámite: envíe expediente.clave (su número de trámite). Si no existe, se abre con expediente.titulo.",
                campos = new[]
                {
                    Campo("expediente.clave", "texto(120)", true, "Clave del trámite en su sistema."),
                    Campo("expediente.titulo", "texto(250)", true, "Título del expediente (obligatorio la primera vez)."),
                    Campo("expediente.descripcion", "texto(2000)", false, "Descripción del expediente."),
                    Campo("expediente.cerrar", "booleano", false, p.PermitirCierre ? "true cierra el expediente después de archivar (genera el índice sellado)." : "El perfil no permite cerrar."),
                },
                serie = p.SerieExpediente ?? p.Serie,
            },
            ModoExpediente.Fijo => new { modo = "Fijo", descripcion = "Todos los documentos van al mismo expediente configurado en el perfil." },
            _ => new { modo = "Ninguno", descripcion = "Los documentos se archivan sueltos, con su serie." },
        };
        return Results.Ok(new
        {
            sistema = await db.ClientesApi.AsNoTracking().Where(c => c.Id == p.ClienteApiId).Select(c => c.Nombre).FirstAsync(ct),
            envio = new
            {
                url = "/api/archivo-automatico/documentos",
                formatos = Formatos,
            },
            campos, metadatos = Campos(p), expediente,
            archivo = new
            {
                tamanoMaximoMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct),
                extensiones = Lista(await parametros.TextoAsync(ClavesParametro.ExtensionesPermitidas, ct)),
            },
            versiones = p.PermitirVersiones ? "Un archivo distinto con la misma referencia se guarda como versión nueva." : "Un archivo distinto con la misma referencia se rechaza.",
        });
    }

    private sealed record Archivo(byte[] Contenido, string Nombre);

    /// <summary>Recibe el documento (multipart o JSON con base64), lo valida contra el perfil y lo archiva.</summary>
    private static async Task<IResult> Archivar(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor, ServicioIndice indices,
        TimeProvider reloj, ILogger<PerfilArchivado> log, CancellationToken ct)
    {
        var reloj0 = Stopwatch.StartNew();
        var (perfil, errorPerfil) = await PerfilAsync(http, db, ct);
        if (errorPerfil is not null) return errorPerfil;
        var p = perfil!;
        var ip = http.Connection.RemoteIpAddress?.ToString();

        // 1) Leer la solicitud.
        SolicitudArchivo? s = null;
        Archivo? archivo = null;
        var errores = new Dictionary<string, List<string>>();
        void Error(string campo, string mensaje) { if (!errores.TryGetValue(campo, out var l)) errores[campo] = l = []; l.Add(mensaje); }
        try
        {
            if (req.HasFormContentType)
            {
                var form = await req.ReadFormAsync(ct);
                s = JsonSerializer.Deserialize<SolicitudArchivo>(form["datos"].ToString() is { Length: > 0 } d ? d : "{}", Json);
                var f = form.Files["archivo"];
                if (f is { Length: > 0 })
                {
                    using var ms = new MemoryStream();
                    await f.CopyToAsync(ms, ct);
                    archivo = new Archivo(ms.ToArray(), f.FileName);
                }
            }
            else
            {
                s = await JsonSerializer.DeserializeAsync<SolicitudArchivo>(req.Body, Json, ct);
                if (!string.IsNullOrWhiteSpace(s?.ArchivoBase64))
                {
                    if (s.ArchivoBase64.Length > MaximoBase64) Error("archivoBase64", "El archivo es demasiado grande.");
                    else
                    {
                        try { archivo = new Archivo(Convert.FromBase64String(s.ArchivoBase64), s.NombreArchivo ?? ""); }
                        catch (FormatException) { Error("archivoBase64", "No es Base64 válido."); }
                    }
                }
            }
        }
        catch (JsonException ex) { return Respuestas.Validacion("datos", $"El JSON de los datos no es válido: {ex.Message}"); }
        s ??= new SolicitudArchivo(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
        var referencia = s.Referencia?.Trim();

        // 2) Validar todo y reunir todos los errores (el sistema emisor los corrige de una vez).
        var valid = new List<ValidationResult>();
        if (!Validator.TryValidateObject(s, new ValidationContext(s), valid, true))
            foreach (var v in valid) Error(Camel(v.MemberNames.FirstOrDefault() ?? "datos"), v.ErrorMessage ?? "Dato no válido.");
        if (string.IsNullOrWhiteSpace(referencia)) Error("referencia", "Indique la referencia del documento en su sistema.");
        if (string.IsNullOrWhiteSpace(s.Titulo)) Error("titulo", "Indique el título del documento.");
        if (archivo is null) Error("archivo", "Adjunte el archivo (parte «archivo» en multipart, o archivoBase64 y nombreArchivo en JSON).");
        else
        {
            var nombre = Documentos.NombreSeguro(string.IsNullOrWhiteSpace(archivo.Nombre) ? "documento.bin" : archivo.Nombre);
            archivo = archivo with { Nombre = nombre };
            var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
            if (archivo.Contenido.Length == 0) Error("archivo", "El archivo está vacío.");
            if (archivo.Contenido.Length > maxMb * 1024L * 1024L) Error("archivo", $"El archivo supera el máximo de {maxMb} MB.");
            var permitidas = Lista(await parametros.TextoAsync(ClavesParametro.ExtensionesPermitidas, ct));
            var ext = Path.GetExtension(nombre).TrimStart('.').ToLowerInvariant();
            if (permitidas.Length > 0 && !permitidas.Contains(ext, StringComparer.OrdinalIgnoreCase))
                Error(string.IsNullOrWhiteSpace(s.NombreArchivo) && !req.HasFormContentType ? "nombreArchivo" : "archivo", $"El tipo «.{ext}» no está permitido. Permitidos: {string.Join(", ", permitidas)}.");
            if (!string.IsNullOrWhiteSpace(s.Sha256) && !Convert.ToHexString(SHA256.HashData(archivo.Contenido)).Equals(s.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                Error("sha256", "La huella SHA-256 no coincide con el archivo recibido (se alteró o se cortó en el camino).");
        }

        var tipo = s.TipoDocumental?.Trim().ToUpperInvariant() ?? p.TipoDocumental;
        var tiposPermitidos = Lista(p.TiposPermitidos);
        if (tipo is null) Error("tipoDocumental", "Indique el tipo documental.");
        else if (tipo is "IDX" or "VPU" || !await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == tipo && c.Activo, ct)
                 || tiposPermitidos.Length > 0 && !tiposPermitidos.Contains(tipo))
            Error("tipoDocumental", $"El tipo «{tipo}» no está permitido para este sistema.");
        var nivel = p.NivelFijo ? p.NivelAcceso : s.NivelAcceso?.Trim().ToUpperInvariant() ?? p.NivelAcceso;
        if (p.NivelFijo && s.NivelAcceso is { } nv && !nv.Equals(p.NivelAcceso, StringComparison.OrdinalIgnoreCase))
            Error("nivelAcceso", $"El nivel lo fija el perfil del sistema ({p.NivelAcceso}).");
        else if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == nivel && c.Activo, ct)) Error("nivelAcceso", $"El nivel «{nivel}» no existe.");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!ControlAccesoDocumentos.PuedeClasificar(nivel, sol)) Error("nivelAcceso", "La cuenta de servicio del sistema no puede clasificar en ese nivel.");

        // Metadatos propios del sistema.
        var campos = Campos(p);
        var metadatos = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in campos)
        {
            var valor = s.Metadatos is not null && s.Metadatos.TryGetValue(c.Clave, out var v) ? v?.Trim() : null;
            if (string.IsNullOrEmpty(valor)) { if (c.Obligatorio) Error($"metadatos.{c.Clave}", $"Falta «{c.Nombre}»."); continue; }
            var ok = c.Tipo switch
            {
                TipoMetadato.Numero => decimal.TryParse(valor, NumberStyles.Number, CultureInfo.InvariantCulture, out _),
                TipoMetadato.Fecha => DateOnly.TryParseExact(valor, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                TipoMetadato.Lista => Lista(c.Opciones).Contains(valor, StringComparer.OrdinalIgnoreCase),
                _ => true,
            };
            if (!ok) Error($"metadatos.{c.Clave}", c.Tipo switch
            {
                TipoMetadato.Numero => $"«{c.Nombre}» debe ser un número.",
                TipoMetadato.Fecha => $"«{c.Nombre}» debe ser una fecha AAAA-MM-DD.",
                _ => $"«{c.Nombre}» debe ser uno de: {c.Opciones}.",
            });
            else if (c.Patron is { Length: > 0 } && !Regex.IsMatch(valor, c.Patron, RegexOptions.None, TimeSpan.FromMilliseconds(100)))
                Error($"metadatos.{c.Clave}", $"«{c.Nombre}» no tiene el formato esperado.");
            else if (valor.Length > 500) Error($"metadatos.{c.Clave}", $"«{c.Nombre}» es demasiado largo.");
            else metadatos[c.Clave] = valor;
        }
        foreach (var extra in (s.Metadatos?.Keys.ToList() ?? []).Where(k => campos.All(c => !c.Clave.Equals(k, StringComparison.OrdinalIgnoreCase))))
            Error($"metadatos.{extra}", "Metadato no definido en el perfil del sistema.");

        // Productor (por código) y unidad.
        var nodos = await db.NodosProductores.AsNoTracking().Select(n => new { n.Id, n.Codigo, n.Dimension }).ToListAsync(ct);
        Guid? Nodo(string? codigo, DimensionProductor d, string campo)
        {
            if (string.IsNullOrWhiteSpace(codigo)) return null;
            var n = nodos.FirstOrDefault(x => x.Dimension == d && x.Codigo.Equals(codigo.Trim(), StringComparison.OrdinalIgnoreCase));
            if (n is null) Error(campo, $"No hay un nodo «{codigo}» en la estructura.");
            return n?.Id;
        }
        var area = p.ProductorFijo && p.AreaProductoraId is not null ? p.AreaProductoraId : Nodo(s.AreaProductora, DimensionProductor.Organica, "areaProductora") ?? p.AreaProductoraId;
        var proceso = p.ProductorFijo && p.ProcesoProductorId is not null ? p.ProcesoProductorId : Nodo(s.ProcesoProductor, DimensionProductor.Procesos, "procesoProductor") ?? p.ProcesoProductorId;
        Guid? unidad = p.UnidadId ?? sol.UnidadId;
        if (!string.IsNullOrWhiteSpace(s.Unidad))
        {
            unidad = await db.Unidades.Where(u => u.Codigo == s.Unidad.Trim() && u.Activa).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (unidad is null) Error("unidad", $"No hay una unidad activa «{s.Unidad}».");
        }

        // Serie.
        var serie = s.Serie?.Trim().ToUpperInvariant() ?? p.Serie;
        var seriesPermitidas = Lista(p.SeriesPermitidas);
        if (serie is not null && (!await db.Clasificacion.AnyAsync(n => n.Codigo == serie && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct)
                                  || seriesPermitidas.Length > 0 && !seriesPermitidas.Contains(serie)))
            Error("serie", $"La serie «{serie}» no existe o no está permitida para este sistema.");

        // Expediente.
        Expediente? expediente = null;
        var abrirExpediente = false;
        var claveExp = s.Expediente?.Clave?.Trim();
        switch (p.ModoExpediente)
        {
            case ModoExpediente.Fijo:
                expediente = await db.Expedientes.FirstOrDefaultAsync(e => e.Id == p.ExpedienteFijoId, ct);
                if (expediente is null) Error("expediente", "El expediente fijo del perfil no existe.");
                else if (expediente.Estado == EstadoExpediente.Cerrado) Error("expediente", $"El expediente {expediente.Codigo} del perfil está cerrado.");
                break;
            case ModoExpediente.PorClave:
                if (string.IsNullOrWhiteSpace(claveExp)) { Error("expediente.clave", "Indique la clave del trámite (expediente.clave)."); break; }
                expediente = await db.Expedientes.FirstOrDefaultAsync(e => e.SistemaOrigenId == p.ClienteApiId && e.ClaveExterna == claveExp, ct);
                if (expediente is null)
                {
                    abrirExpediente = true;
                    if (string.IsNullOrWhiteSpace(s.Expediente?.Titulo)) Error("expediente.titulo", "El trámite es nuevo: indique el título del expediente.");
                }
                else if (expediente.Estado == EstadoExpediente.Cerrado) Error("expediente.clave", $"El expediente {expediente.Codigo} de ese trámite ya está cerrado.");
                break;
        }
        if (s.Expediente?.Cerrar == true && !p.PermitirCierre) Error("expediente.cerrar", "El perfil de este sistema no permite cerrar expedientes.");
        if (p.ModoExpediente == ModoExpediente.Ninguno && serie is null) Error("serie", "Indique la serie del documento.");

        // Productor según el modelo (se resuelve con el del expediente si ya existe).
        ProductorResuelto? prod = null;
        if (errores.Count == 0)
        {
            prod = await productor.ResolverAsync(area, proceso, abrirExpediente ? null : expediente?.Id, unidad, serie ?? p.SerieExpediente, ct);
            if (!prod.Ok) Error(prod.Campo == "procesoProductorId" ? "procesoProductor" : "areaProductora", prod.Error!);
        }

        // 3) Idempotencia: la misma referencia no se archiva dos veces.
        Documento? previo = null;
        string? huella = archivo is null ? null : Convert.ToHexString(SHA256.HashData(archivo.Contenido)).ToLowerInvariant();
        if (referencia is not null)
            previo = await db.Documentos.Include(d => d.Versiones).Include(d => d.Expediente)
                .FirstOrDefaultAsync(d => d.SistemaOrigenId == p.ClienteApiId && d.ReferenciaExterna == referencia, ct);
        if (previo is not null && errores.Keys.All(k => k is "expediente.titulo" or "expediente.clave"))
        {
            var ultima = previo.Versiones.OrderByDescending(v => v.Numero).First();
            if (ultima.HuellaSha256.Equals(huella, StringComparison.OrdinalIgnoreCase))
            {
                await RegistrarRecepcionAsync(db, p, referencia!, EstadoRecepcion.Duplicado, previo, archivo, huella, null, ip, reloj0, reloj, ct);
                return Results.Ok(Respuesta("Duplicado", previo, ultima.Numero, previo.Expediente, false, "Ya estaba archivado: no se duplicó."));
            }
            if (!p.PermitirVersiones)
            {
                await RegistrarRecepcionAsync(db, p, referencia!, EstadoRecepcion.Rechazado, previo, archivo, huella, "Referencia repetida con otro archivo.", ip, reloj0, reloj, ct);
                return Respuestas.Error($"La referencia «{referencia}» ya está archivada como {previo.Codigo} con otro archivo, y el perfil no admite versiones nuevas.", 409);
            }
            if (previo.Estado != EstadoDocumento.Registrado || previo.Expediente?.Estado == EstadoExpediente.Cerrado || previo.Fase != FaseArchivo.Gestion)
            {
                await RegistrarRecepcionAsync(db, p, referencia!, EstadoRecepcion.Rechazado, previo, archivo, huella, "El documento ya no admite versiones.", ip, reloj0, reloj, ct);
                return Respuestas.Error($"{previo.Codigo} ya no admite versiones nuevas (anulado, cerrado o fuera del archivo de gestión).", 409);
            }
            ArchivoGuardado gv;
            using (var ms = new MemoryStream(archivo!.Contenido)) gv = await almacenamiento.GuardarAsync(ms, previo.NivelAcceso, ct);
            var numero = ultima.Numero + 1;
            db.Versiones.Add(NuevaVersion(previo.Id, numero, archivo, gv, sol.UsuarioId, "Versión recibida por archivado automático"));
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.nueva_version",
                Descripcion: $"Versión {numero} de {previo.Codigo} recibida de un sistema conectado (referencia {referencia}).", EntidadTipo: "Documento", EntidadId: previo.Id.ToString(),
                Detalle: new { referencia, sha256 = huella, archivo = archivo.Nombre }), ct);
            await RegistrarRecepcionAsync(db, p, referencia!, EstadoRecepcion.NuevaVersion, previo, archivo, huella, null, ip, reloj0, reloj, ct);
            return Results.Ok(Respuesta("NuevaVersion", previo, numero, previo.Expediente, false, $"Se guardó como versión {numero}."));
        }

        if (errores.Count > 0)
        {
            var texto = string.Join(" ", errores.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}"));
            await RegistrarRecepcionAsync(db, p, referencia ?? "(sin referencia)", EstadoRecepcion.Rechazado, null, archivo, huella, texto, ip, reloj0, reloj, ct);
            return Results.ValidationProblem(errores.ToDictionary(e => e.Key, e => e.Value.ToArray()), title: "Faltan datos o hay datos por corregir para archivar el documento.",
                extensions: new Dictionary<string, object?> { ["esquema"] = "/api/archivo-automatico/esquema" });
        }

        // 4) Archivar.
        if (abrirExpediente)
        {
            expediente = new Expediente
            {
                Codigo = await consecutivos.SiguienteAsync("expediente", ct), Titulo = s.Expediente!.Titulo!.Trim(), Descripcion = s.Expediente.Descripcion?.Trim(),
                Serie = p.SerieExpediente ?? serie, NivelAcceso = nivel, UnidadId = unidad, CreadoPor = sol.UsuarioId,
                AreaProductoraId = prod!.AreaId, ProcesoProductorId = prod.ProcesoId, SistemaOrigenId = p.ClienteApiId, ClaveExterna = claveExp,
            };
            db.Expedientes.Add(expediente);
        }
        ArchivoGuardado g;
        using (var ms = new MemoryStream(archivo!.Contenido)) g = await almacenamiento.GuardarAsync(ms, nivel, ct);
        var doc = new Documento
        {
            Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = s.Titulo!.Trim(), Asunto = s.Asunto?.Trim(), TipoDocumental = tipo!, NivelAcceso = nivel,
            Soporte = "ELE", CanalRecepcion = await db.Catalogos.AnyAsync(c => c.Catalogo == "canal_recepcion" && c.Codigo == "API", ct) ? "API" : null,
            Remitente = s.Remitente?.Trim(), Destinatario = s.Destinatario?.Trim(), FechaDocumento = s.FechaDocumento, PalabrasClave = s.PalabrasClave?.Trim(),
            ExpedienteId = expediente?.Id, UnidadId = expediente?.UnidadId ?? unidad, CreadoPor = sol.UsuarioId,
            AreaProductoraId = expediente?.AreaProductoraId ?? prod!.AreaId, ProcesoProductorId = expediente?.ProcesoProductorId ?? prod!.ProcesoId,
            Serie = expediente is null ? serie : null, SistemaOrigenId = p.ClienteApiId, ReferenciaExterna = referencia,
        };
        if (expediente is not null)
        {
            // El folio de un expediente recién abierto empieza en 1 (aún no está guardado para el consecutivo de folios).
            if (abrirExpediente) await db.SaveChangesAsync(ct);
            doc.Folio = await consecutivos.SiguienteFolioAsync(expediente.Id, ct);
        }
        doc.Versiones.Add(NuevaVersion(doc.Id, 1, archivo, g, sol.UsuarioId, "Recibido por archivado automático"));
        foreach (var (k, v) in metadatos) doc.Metadatos.Add(new DocumentoMetadato { DocumentoId = doc.Id, Clave = k, Valor = v });
        db.Documentos.Add(doc);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) when (referencia is not null)
        {
            if (!await db.Documentos.AsNoTracking().AnyAsync(d => d.SistemaOrigenId == p.ClienteApiId && d.ReferenciaExterna == referencia, ct)) throw;
            log.LogWarning("Archivado simultáneo de la referencia {Referencia}: el archivo {Ubicacion} quedó sin registro.", referencia, g.Ubicacion);
            return Respuestas.Error($"La referencia «{referencia}» se está archivando en otra solicitud. Reintente para obtener el resultado.", 409);
        }
        if (abrirExpediente)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.apertura",
                Descripcion: $"Apertura automática del expediente {expediente!.Codigo} para el trámite {claveExp} de un sistema conectado.", EntidadTipo: "Expediente", EntidadId: expediente.Id.ToString()), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.registro",
            Descripcion: $"Archivado automático de {doc.Codigo} (referencia {referencia}){(expediente is null ? "" : $" en {expediente.Codigo}, folio {doc.Folio}")}.",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
            Detalle: new { doc.Codigo, referencia, archivo = archivo.Nombre, tamano = archivo.Contenido.Length, sha256 = g.Cifrado.HuellaSha256, metadatos }), ct);

        var cerrado = false;
        if (s.Expediente?.Cerrar == true && expediente is not null)
        {
            expediente.Estado = EstadoExpediente.Cerrado;
            expediente.CerradoEn = reloj.GetUtcNow();
            await db.SaveChangesAsync(ct);
            cerrado = true;
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.cierre",
                Descripcion: $"Cierre automático del expediente {expediente.Codigo} a pedido del sistema conectado.", EntidadTipo: "Expediente", EntidadId: expediente.Id.ToString()), ct);
            try { await indices.GenerarAsync(expediente.Id, sol.UsuarioId, await Redaccion.UrlVerificacionAsync(http, parametros, ct), ip, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "expediente.indice", ResultadoEvento.Fallo, SeveridadEvento.Media,
                    $"No se pudo generar el índice de {expediente.Codigo} al cerrarlo: {ex.Message}", "Expediente", expediente.Id.ToString()), ct);
            }
        }
        await RegistrarRecepcionAsync(db, p, referencia!, EstadoRecepcion.Archivado, doc, archivo, huella, null, ip, reloj0, reloj, ct, expediente?.Codigo);
        return Results.Created($"/api/documentos/{doc.Id}", Respuesta("Archivado", doc, 1, expediente, abrirExpediente,
            cerrado ? "Archivado; el expediente se cerró y se generó su índice." : "Archivado.", cerrado));
    }

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    private static VersionDocumento NuevaVersion(Guid documentoId, int numero, Archivo a, ArchivoGuardado g, Guid usuario, string comentario) => new()
    {
        DocumentoId = documentoId, Numero = numero, NombreArchivo = a.Nombre, TipoContenido = Documentos.TipoSeguro(a.Nombre), Tamano = g.Cifrado.Tamano,
        HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
        Comentario = comentario, CreadoPor = usuario,
    };

    private static object Respuesta(string estado, Documento d, int version, Expediente? e, bool expedienteNuevo, string mensaje, bool expedienteCerrado = false) => new
    {
        estado, mensaje,
        documento = new { d.Id, d.Codigo, version, d.Folio, d.NivelAcceso, referencia = d.ReferenciaExterna, url = $"/api/documentos/{d.Id}" },
        expediente = e is null ? null : new { e.Id, e.Codigo, nuevo = expedienteNuevo, cerrado = expedienteCerrado || e.Estado == EstadoExpediente.Cerrado, clave = e.ClaveExterna },
    };

    private static async Task RegistrarRecepcionAsync(SgdiDbContext db, PerfilArchivado p, string referencia, EstadoRecepcion estado, Documento? d, Archivo? a, string? huella,
        string? errores, string? ip, Stopwatch t, TimeProvider reloj, CancellationToken ct, string? expediente = null)
    {
        db.Recepciones.Add(new RecepcionAutomatica
        {
            ClienteApiId = p.ClienteApiId, Referencia = referencia.Length > 120 ? referencia[..120] : referencia, Estado = estado, DocumentoId = d?.Id, CodigoDocumento = d?.Codigo,
            CodigoExpediente = expediente ?? d?.Expediente?.Codigo, NombreArchivo = a?.Nombre, Tamano = a?.Contenido.Length ?? 0, HuellaSha256 = huella,
            Errores = errores is { Length: > 4000 } ? errores[..4000] : errores, Ip = ip, Milisegundos = (int)t.ElapsedMilliseconds, RecibidoEn = reloj.GetUtcNow(),
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>El sistema consulta qué pasó con una referencia suya: código, versión, expediente y estado de archivo.</summary>
    private static async Task<IResult> Consultar(string referencia, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        if (Cliente(http) is not { } c) return Respuestas.Error("Use la clave de API del sistema.", 403);
        var d = await db.Documentos.AsNoTracking().Include(x => x.Expediente).Include(x => x.Versiones).Include(x => x.Metadatos)
            .FirstOrDefaultAsync(x => x.SistemaOrigenId == c && x.ReferenciaExterna == referencia, ct);
        if (d is null) return Respuestas.NoEncontrado("La referencia");
        return Results.Ok(new
        {
            d.Id, d.Codigo, d.Titulo, referencia = d.ReferenciaExterna, d.Estado, d.Fase, d.NivelAcceso, d.Folio, versiones = d.Versiones.Count,
            ultimaHuella = d.Versiones.OrderByDescending(v => v.Numero).Select(v => v.HuellaSha256).FirstOrDefault(),
            expediente = d.Expediente is null ? null : new { d.Expediente.Id, d.Expediente.Codigo, d.Expediente.Estado, clave = d.Expediente.ClaveExterna },
            metadatos = d.Metadatos.ToDictionary(m => m.Clave, m => m.Valor),
        });
    }

    // ───────────── Administración del perfil ─────────────

    private static PerfilArchivadoDto Dto(PerfilArchivado p) => new(p.Activo, p.TipoDocumental, p.TiposPermitidos, p.NivelAcceso, p.NivelFijo, p.Serie, p.SeriesPermitidas,
        p.AreaProductoraId, p.ProcesoProductorId, p.UnidadId, p.ProductorFijo, p.ModoExpediente, p.ExpedienteFijoId, p.SerieExpediente, p.PermitirCierre, p.PermitirVersiones, Campos(p));

    private static async Task<IResult> ObtenerPerfil(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        if (!await db.ClientesApi.AnyAsync(c => c.Id == id, ct)) return Respuestas.NoEncontrado("El sistema");
        var p = await db.PerfilesArchivado.AsNoTracking().FirstOrDefaultAsync(x => x.ClienteApiId == id, ct);
        var resumen = await db.Recepciones.AsNoTracking().Where(r => r.ClienteApiId == id).GroupBy(r => r.Estado).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        return Results.Ok(new { configurado = p is not null, perfil = p is null ? null : Dto(p), recepciones = resumen.ToDictionary(x => x.Key.ToString(), x => x.N) });
    }

    private static async Task<IResult> GuardarPerfil(Guid id, PerfilArchivadoDto s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var cliente = await db.ClientesApi.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (cliente is null) return Respuestas.NoEncontrado("El sistema");
        if (cliente.Tipo != TipoClienteApi.Api) return Respuestas.Error("El archivado automático es para sistemas de tipo API.", 409);
        var errores = new Dictionary<string, string[]>();
        void E(string c, string m) => errores[c] = [m];
        if (s.TipoDocumental is { } t && !await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == t && c.Activo, ct)) E("tipoDocumental", "Tipo documental no válido.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct)) E("nivelAcceso", "Nivel no válido.");
        foreach (var (campo, serie) in new[] { ("serie", s.Serie), ("serieExpediente", s.SerieExpediente) })
            if (serie is { } se && !await db.Clasificacion.AnyAsync(n => n.Codigo == se && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct)) E(campo, "Serie no válida.");
        if (s.AreaProductoraId is { } a && !await db.NodosProductores.AnyAsync(n => n.Id == a && n.Dimension == DimensionProductor.Organica && n.Activo, ct)) E("areaProductoraId", "Área no válida.");
        if (s.ProcesoProductorId is { } pr && !await db.NodosProductores.AnyAsync(n => n.Id == pr && n.Dimension == DimensionProductor.Procesos && n.Activo, ct)) E("procesoProductorId", "Proceso no válido.");
        if (s.UnidadId is { } u && !await db.Unidades.AnyAsync(x => x.Id == u, ct)) E("unidadId", "Unidad no válida.");
        if (s.ModoExpediente == ModoExpediente.Fijo && (s.ExpedienteFijoId is not { } ef || !await db.Expedientes.AnyAsync(e => e.Id == ef && e.Estado == EstadoExpediente.Abierto, ct)))
            E("expedienteFijoId", "Elija un expediente abierto.");
        if (s.ModoExpediente == ModoExpediente.PorClave && s.SerieExpediente is null && s.Serie is null) E("serieExpediente", "Indique la serie de los expedientes que se abren.");
        var claves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in s.Metadatos ?? [])
        {
            if (!ClaveMetadato().IsMatch(c.Clave ?? "")) { E("metadatos", $"La clave «{c.Clave}» solo admite letras, números y guion bajo (máximo 60)."); break; }
            if (!claves.Add(c.Clave!)) { E("metadatos", $"La clave «{c.Clave}» está repetida."); break; }
            if (string.IsNullOrWhiteSpace(c.Nombre)) { E("metadatos", $"Ponga un nombre al metadato «{c.Clave}»."); break; }
            if (c.Tipo == TipoMetadato.Lista && Lista(c.Opciones).Length == 0) { E("metadatos", $"Indique las opciones de «{c.Nombre}»."); break; }
            if (c.Patron is { Length: > 0 })
                try { _ = new Regex(c.Patron, RegexOptions.None, TimeSpan.FromMilliseconds(100)); } catch (ArgumentException) { E("metadatos", $"El patrón de «{c.Nombre}» no es válido."); break; }
        }
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
        var p = await db.PerfilesArchivado.FirstOrDefaultAsync(x => x.ClienteApiId == id, ct);
        if (p is null) db.PerfilesArchivado.Add(p = new PerfilArchivado { ClienteApiId = id });
        p.Activo = s.Activo; p.TipoDocumental = Vacio(s.TipoDocumental); p.TiposPermitidos = Vacio(s.TiposPermitidos); p.NivelAcceso = s.NivelAcceso; p.NivelFijo = s.NivelFijo;
        p.Serie = Vacio(s.Serie); p.SeriesPermitidas = Vacio(s.SeriesPermitidas); p.AreaProductoraId = s.AreaProductoraId; p.ProcesoProductorId = s.ProcesoProductorId;
        p.UnidadId = s.UnidadId; p.ProductorFijo = s.ProductorFijo; p.ModoExpediente = s.ModoExpediente; p.ExpedienteFijoId = s.ModoExpediente == ModoExpediente.Fijo ? s.ExpedienteFijoId : null;
        p.SerieExpediente = Vacio(s.SerieExpediente); p.PermitirCierre = s.PermitirCierre; p.PermitirVersiones = s.PermitirVersiones;
        p.Metadatos = (s.Metadatos?.Count ?? 0) == 0 ? null : JsonSerializer.Serialize(s.Metadatos!.Select(c => c with { Clave = c.Clave.Trim(), Nombre = c.Nombre.Trim() }), Json);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "sistema.archivado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Perfil de archivado automático de «{cliente.Nombre}» {(s.Activo ? "activo" : "inactivo")}: modo de expediente {s.ModoExpediente}, {s.Metadatos?.Count ?? 0} metadato(s).",
            EntidadTipo: "ClienteApi", EntidadId: id.ToString()), ct);
        return Results.Ok(Dto(p));
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{0,59}$")]
    private static partial Regex ClaveMetadato();

    private static async Task<IResult> Recepciones(Guid id, SgdiDbContext db, CancellationToken ct, EstadoRecepcion? estado = null)
        => Results.Ok(await db.Recepciones.AsNoTracking().Where(r => r.ClienteApiId == id && (estado == null || r.Estado == estado)).OrderByDescending(r => r.RecibidoEn).Take(200)
            .Select(r => new { r.Id, r.Referencia, r.Estado, r.DocumentoId, r.CodigoDocumento, r.CodigoExpediente, r.NombreArchivo, r.Tamano, r.Errores, r.Ip, r.Milisegundos, r.RecibidoEn })
            .ToListAsync(ct));
}
