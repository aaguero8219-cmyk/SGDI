using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Remitente o destinatario en la API de registro externo. Se indica una sola de tres formas:
/// <c>usuario</c> (correo o nombre de usuario de una persona interna), <c>enteExternoId</c> (un ente del catálogo) o
/// <c>nombre</c> (y opcionalmente contacto, cargo…) de un ente externo: si no existe con ese nombre y contacto, se agrega al catálogo.
/// </summary>
public sealed record CorresponsalRegistro(
    [MaxLength(254)] string? Usuario, Guid? EnteExternoId, [MaxLength(200)] string? Nombre, [MaxLength(30)] string? Siglas, [MaxLength(30)] string? Identificacion,
    [MaxLength(160)] string? Contacto, [MaxLength(120)] string? Cargo, [MaxLength(254), EmailAddress] string? Correo, [MaxLength(40)] string? Telefono);

/// <summary>Destino de la distribución: unidad (código) y, si se indica, la persona de esa unidad (correo o usuario).</summary>
public sealed record DistribucionRegistro([MaxLength(30)] string? Unidad, [MaxLength(254)] string? Usuario, [MaxLength(12)] string? Tipo,
    [MaxLength(1000)] string? Instruccion, DateOnly? FechaLimite);

/// <summary>
/// Solicitud de registro de una aplicación externa: los mismos datos del formulario «Registrar documento» y de la
/// recepción de correspondencia, por códigos en lugar de identificadores internos.
/// </summary>
public sealed record SolicitudRegistroExterno(
    [MaxLength(120)] string? Referencia, [MaxLength(300)] string? Titulo, [MaxLength(2000)] string? Asunto, [MaxLength(60)] string? TipoDocumental,
    [MaxLength(10)] string? NivelAcceso, [MaxLength(10)] string? Soporte, [MaxLength(60)] string? CanalRecepcion,
    CorresponsalRegistro? Remitente, IReadOnlyList<CorresponsalRegistro>? Destinatarios, DateOnly? FechaDocumento, [MaxLength(500)] string? PalabrasClave,
    [MaxLength(30)] string? Expediente, [MaxLength(30)] string? Unidad, [MaxLength(60)] string? Serie, [MaxLength(60)] string? AreaProductora,
    [MaxLength(60)] string? ProcesoProductor, IReadOnlyList<DistribucionRegistro>? Distribuir, [MaxLength(64)] string? Sha256,
    [MaxLength(260)] string? NombreArchivo, string? ArchivoBase64, bool? EsCorrespondencia = null, IReadOnlyList<string>? UnidadesDestino = null);

/// <summary>
/// API de registro externo: otra aplicación registra documentos con los mismos pasos y validaciones que una persona en
/// «Registrar documento» o en «Recepción»: datos y catálogos, remitente y destinatarios (personas internas o entes
/// externos), expediente o serie, productor, archivo cifrado con consecutivo y folio, bitácora, webhooks y distribución a
/// unidades o personas. Autentica con la clave de API del sistema conectado (X-Api-Key) y es idempotente por referencia.
/// </summary>
public static class RegistroExternoApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] Formatos =
        ["multipart/form-data: parte «archivo» (el archivo) y parte «datos» (JSON con los campos)", "application/json: los campos más archivoBase64 y nombreArchivo"];
    private const long MaximoBase64 = 70L * 1024 * 1024;
    public const int MaximoRemitente = 250;
    public const int MaximoDestinatario = 1000;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/registro-externo").WithTags("Registro externo");
        g.MapGet("/esquema", Esquema).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/personas", Personas).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/entes-externos", Entes).RequierePermiso(Permisos.DocumentosCrear);
        g.MapGet("/expedientes", ExpedientesAbiertos).RequierePermiso(Permisos.DocumentosCrear);
        g.MapPost("/documentos", Registrar).RequierePermiso(Permisos.DocumentosCrear).DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(MaximoBase64 + 1024 * 1024));
        g.MapGet("/documentos/{referencia}", Consultar).RequierePermiso(Permisos.DocumentosVer);
    }

    // ───────────── Reglas puras (con pruebas) ─────────────

    /// <summary>«tramite» (por defecto) o «copia».</summary>
    public static TipoDistribucion? TipoDistribucionDe(string? t) => (t ?? "").Trim().ToLowerInvariant() switch
    {
        "" or "tramite" or "trámite" => TipoDistribucion.Tramite,
        "copia" or "informacion" or "información" => TipoDistribucion.Copia,
        _ => null,
    };

    /// <summary>Une los destinatarios como lo hace la pantalla: sin repetidos y separados por «; ».</summary>
    public static string UnirDestinatarios(IEnumerable<string> textos)
        => string.Join("; ", textos.Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>De qué forma se indicó un corresponsal, o null si se indicó de ninguna o de más de una.</summary>
    public static string? FormaDe(CorresponsalRegistro c)
    {
        var formas = new List<string>();
        if (!string.IsNullOrWhiteSpace(c.Usuario)) formas.Add("usuario");
        if (c.EnteExternoId is not null) formas.Add("enteExternoId");
        if (!string.IsNullOrWhiteSpace(c.Nombre)) formas.Add("nombre");
        return formas.Count == 1 ? formas[0] : null;
    }

    // ───────────── Consultas de apoyo ─────────────

    private static Guid? Cliente(HttpContext http)
        => Guid.TryParse(http.User.FindFirst(AutenticacionClaveApi.ReclamoCliente)?.Value, out var c) ? c : null;

    private static IResult SoloSistemas()
        => Respuestas.Error("La API de registro externo es para sistemas conectados: use la clave de API del sistema (encabezado X-Api-Key).", 403);

    private static string Patron(string? t) => $"%{(t ?? "").Trim()}%";

    /// <summary>Qué enviar: campos, valores admitidos de cada catálogo, unidades y límites del archivo.</summary>
    private static async Task<IResult> Esquema(HttpContext http, SgdiDbContext db, IServicioParametros parametros, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (Cliente(http) is null) return SoloSistemas();
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var catalogos = await db.Catalogos.AsNoTracking().Where(c => c.Activo && (c.Catalogo == "tipo_documental" || c.Catalogo == "nivel_acceso" || c.Catalogo == "soporte"
                || c.Catalogo == "canal_recepcion"))
            .OrderBy(c => c.Orden).ThenBy(c => c.Nombre).Select(c => new { c.Catalogo, c.Codigo, c.Nombre }).ToListAsync(ct);
        object Valores(string catalogo, Func<string, bool>? filtro = null) => catalogos.Where(c => c.Catalogo == catalogo && (filtro?.Invoke(c.Codigo) ?? true))
            .Select(c => new { codigo = c.Codigo, nombre = c.Nombre }).ToList();
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
            .Select(n => new { codigo = n.Codigo, nombre = n.Nombre }).ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa).OrderBy(u => u.Nombre).Select(u => new { codigo = u.Codigo, nombre = u.Nombre }).ToListAsync(ct);
        var nodos = await db.NodosProductores.AsNoTracking().Where(n => n.Activo).OrderBy(n => n.Codigo)
            .Select(n => new { n.Codigo, n.Nombre, n.Dimension }).ToListAsync(ct);
        var modelo = await parametros.TextoAsync(ClavesParametro.ModeloProductor, ct) ?? "Organico";
        object Campo(string nombre, string tipo, bool obligatorio, string descripcion, object? porDefecto = null, object? valores = null)
            => new { nombre, tipo, obligatorio, porDefecto, descripcion, valores };
        var corresponsal = new
        {
            descripcion = "Indique una sola forma: «usuario» (persona interna), «enteExternoId» (ente del catálogo) o «nombre» de un ente externo; si no existe con ese nombre y contacto, se agrega al catálogo.",
            campos = new[]
            {
                Campo("usuario", "texto(254)", false, "Correo o nombre de usuario de una persona interna activa (GET /api/registro-externo/personas). Queda como «Nombre, Cargo, Unidad»."),
                Campo("enteExternoId", "uuid", false, "Ente externo del catálogo (GET /api/registro-externo/entes-externos). Queda como «Contacto, Cargo, Institución»."),
                Campo("nombre", "texto(200)", false, "Institución, empresa o persona externa. Con siglas, identificacion, contacto, cargo, correo y telefono opcionales."),
            },
        };
        return Results.Ok(new
        {
            envio = new
            {
                url = "/api/registro-externo/documentos",
                formatos = Formatos,
                autenticacion = "Encabezado X-Api-Key con la clave del sistema conectado (Sistemas conectados).",
                idempotencia = "La misma referencia no se registra dos veces: con el mismo archivo responde 200 «Duplicado»; con otro archivo responde 409.",
            },
            campos = new[]
            {
                Campo("referencia", "texto(120)", true, "Identificador único del documento en su aplicación."),
                Campo("titulo", "texto(300)", true, "Título del documento."),
                Campo("tipoDocumental", "código", true, "Tipo documental.", null, Valores("tipo_documental", c => c is not ("IDX" or "VPU"))),
                Campo("nivelAcceso", "código", false, "Nivel de acceso. Los niveles restringidos piden el permiso correspondiente en el rol del sistema.", NivelesAcceso.Interno,
                    Valores("nivel_acceso", c => ControlAccesoDocumentos.PuedeClasificar(c, sol))),
                Campo("soporte", "código", false, "Soporte del original.", "ELE", Valores("soporte")),
                Campo("canalRecepcion", "código", false, "Canal por el que llegó (correspondencia recibida). Con canal, el remitente es obligatorio.", null, Valores("canal_recepcion")),
                Campo("remitente", "corresponsal", false, "Quién lo envía. Obligatorio si hay canal de recepción o distribución."),
                Campo("destinatarios", "lista de corresponsales", false, "A quién va dirigido; se guardan separados por «; »."),
                Campo("asunto", "texto(2000)", false, "Resumen o asunto."),
                Campo("fechaDocumento", "fecha (AAAA-MM-DD)", false, "Fecha del documento."),
                Campo("palabrasClave", "texto(500)", false, "Palabras clave separadas por coma."),
                Campo("expediente", "código", await parametros.BooleanoAsync(ClavesParametro.ExigirExpediente, false, ct),
                    "Código de un expediente abierto (GET /api/registro-externo/expedientes). El documento toma el productor del expediente y recibe folio."),
                Campo("serie", "código", false, "Serie o subserie del cuadro de clasificación, para documentos sin expediente (de ella sale la retención).", null, series),
                Campo("unidad", "código", false, "Unidad administrativa del documento. Por defecto, la de la cuenta de servicio.", null, unidades),
                Campo("areaProductora", "código", false, "Área productora (estructura orgánica), sin expediente.", null,
                    nodos.Where(n => n.Dimension == DimensionProductor.Organica).Select(n => new { codigo = n.Codigo, nombre = n.Nombre })),
                Campo("procesoProductor", "código", false, "Proceso productor, sin expediente.", null,
                    nodos.Where(n => n.Dimension == DimensionProductor.Procesos).Select(n => new { codigo = n.Codigo, nombre = n.Nombre })),
                Campo("esCorrespondencia", "booleano", false, "Si es correspondencia. Si es true, remitente (De) y destinatarios (Para) son obligatorios. Si no se envía: no es correspondencia."),
                Campo("unidadesDestino", "lista de códigos", false, "Unidades a las que va dirigido. Si no se envían: las de la distribución o, sin ella, la unidad del documento."),
                Campo("distribuir", "lista", false, "Distribución como en Recepción: [{ unidad, usuario?, tipo: tramite|copia, instruccion?, fechaLimite? }]. Requiere canal de recepción."),
                Campo("sha256", "hex(64)", false, "Huella SHA-256 del archivo: si se envía, se comprueba antes de registrar."),
            },
            corresponsal,
            modeloProductor = modelo,
            archivo = new
            {
                tamanoMaximoMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct),
                extensiones = (await parametros.TextoAsync(ClavesParametro.ExtensionesPermitidas, ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            },
        });
    }

    private static async Task<IResult> Personas(HttpContext http, SgdiDbContext db, CancellationToken ct, string? texto = null)
    {
        if (Cliente(http) is null) return SoloSistemas();
        var p = Patron(texto);
        // Las cuentas de servicio de los sistemas conectados no son corresponsales.
        var q = db.Usuarios.AsNoTracking().Where(u => u.Activo && !u.Correo.EndsWith("@sistemas.invalid"));
        if (!string.IsNullOrWhiteSpace(texto))
            q = db.Database.IsNpgsql()
                ? q.Where(u => EF.Functions.ILike(u.NombreCompleto, p) || EF.Functions.ILike(u.Correo, p) || EF.Functions.ILike(u.NombreUsuario, p)
                    || EF.Functions.ILike(u.Cargo ?? "", p) || (u.Unidad != null && EF.Functions.ILike(u.Unidad.Nombre, p)))
                : q.Where(u => u.NombreCompleto.Contains(texto!) || u.Correo.Contains(texto!));
        var l = await q.OrderBy(u => u.NombreCompleto).Take(50)
            .Select(u => new { u.NombreCompleto, u.Cargo, u.Correo, u.NombreUsuario, Unidad = u.Unidad != null ? u.Unidad.Nombre : null, CodigoUnidad = u.Unidad != null ? u.Unidad.Codigo : null })
            .ToListAsync(ct);
        return Results.Ok(l.Select(u => new
        {
            usuario = u.Correo, u.NombreUsuario, nombre = u.NombreCompleto, u.Cargo, unidad = u.CodigoUnidad, nombreUnidad = u.Unidad,
            texto = EntesExternosApi.TextoInterno(u.NombreCompleto, u.Cargo, u.Unidad),
        }));
    }

    private static async Task<IResult> Entes(HttpContext http, SgdiDbContext db, CancellationToken ct, string? texto = null)
    {
        if (Cliente(http) is null) return SoloSistemas();
        var p = Patron(texto);
        var q = db.EntesExternos.AsNoTracking().Where(e => e.Activo);
        if (!string.IsNullOrWhiteSpace(texto))
            q = db.Database.IsNpgsql()
                ? q.Where(e => EF.Functions.ILike(e.Nombre, p) || EF.Functions.ILike(e.Siglas ?? "", p) || EF.Functions.ILike(e.Contacto ?? "", p)
                    || EF.Functions.ILike(e.Identificacion ?? "", p) || EF.Functions.ILike(e.Correo ?? "", p))
                : q.Where(e => e.Nombre.Contains(texto!) || (e.Contacto ?? "").Contains(texto!));
        var l = await q.OrderBy(e => e.Nombre).ThenBy(e => e.Contacto).Take(50).ToListAsync(ct);
        return Results.Ok(l.Select(e => new { e.Id, e.Nombre, e.Siglas, e.Identificacion, e.Contacto, e.Cargo, e.Correo, e.Telefono, texto = e.Texto() }));
    }

    private static async Task<IResult> ExpedientesAbiertos(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct, string? texto = null)
    {
        if (Cliente(http) is null) return SoloSistemas();
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => e.Estado != EstadoExpediente.Cerrado);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var p = Patron(texto);
            q = db.Database.IsNpgsql()
                ? q.Where(e => EF.Functions.ILike(e.Codigo, p) || EF.Functions.ILike(e.Titulo, p))
                : q.Where(e => e.Codigo.Contains(texto) || e.Titulo.Contains(texto));
        }
        return Results.Ok(await q.OrderByDescending(e => e.CreadoEn).Take(50)
            .Select(e => new { e.Codigo, e.Titulo, e.Serie, e.NivelAcceso, estado = e.Estado.ToString() }).ToListAsync(ct));
    }

    /// <summary>Estado de un documento registrado por esta aplicación, con su distribución y las respuestas.</summary>
    private static async Task<IResult> Consultar(string referencia, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        if (Cliente(http) is not { } c) return SoloSistemas();
        var d = await db.Documentos.AsNoTracking().Where(x => x.SistemaOrigenId == c && x.ReferenciaExterna == referencia)
            .Select(x => new
            {
                x.Id, x.Codigo, x.Titulo, estado = x.Estado.ToString(), x.NivelAcceso, x.Remitente, x.Destinatario, x.Folio,
                expediente = x.Expediente != null ? x.Expediente.Codigo : null, versiones = x.Versiones.Count, x.CreadoEn,
                distribuciones = x.Distribuciones.OrderBy(y => y.CreadoEn).Select(y => new
                {
                    unidad = y.UnidadDestino != null ? y.UnidadDestino.Codigo : null, persona = y.UsuarioDestino != null ? y.UsuarioDestino.Correo : null,
                    tipo = y.Tipo.ToString(), estado = y.Estado.ToString(), y.FechaLimite, y.RecibidoEn, y.AtendidoEn, y.Respuesta,
                }).ToList(),
            }).FirstOrDefaultAsync(ct);
        return d is null ? Respuestas.NoEncontrado($"La referencia «{referencia}»") : Results.Ok(d);
    }

    // ───────────── Registro ─────────────

    private sealed record Contenido(byte[] Bytes, string Nombre);

    private static async Task<IResult> Registrar(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioConsecutivos consecutivos,
        ServicioAlmacenamiento almacenamiento, IServicioParametros parametros, IRegistroBitacora bitacora, ServicioProductor productor, Sgdi.Infraestructura.FirmaDigital.ClienteFirmaDigital validadorFirmas, ServicioNotificaciones avisos,
        ILogger<SolicitudRegistroExterno> log, CancellationToken ct)
    {
        if (Cliente(http) is not { } cliente) return SoloSistemas();

        // 1) Leer la solicitud (multipart o JSON con base64).
        SolicitudRegistroExterno? s;
        Contenido? archivo = null;
        var errores = new Dictionary<string, List<string>>();
        void Error(string campo, string mensaje) { if (!errores.TryGetValue(campo, out var l)) errores[campo] = l = []; l.Add(mensaje); }
        try
        {
            if (req.HasFormContentType)
            {
                var form = await req.ReadFormAsync(ct);
                s = JsonSerializer.Deserialize<SolicitudRegistroExterno>(form["datos"].ToString() is { Length: > 0 } d ? d : "{}", Json);
                if (form.Files["archivo"] is { Length: > 0 } f)
                {
                    using var ms = new MemoryStream();
                    await f.CopyToAsync(ms, ct);
                    archivo = new Contenido(ms.ToArray(), f.FileName);
                }
            }
            else
            {
                s = await JsonSerializer.DeserializeAsync<SolicitudRegistroExterno>(req.Body, Json, ct);
                if (!string.IsNullOrWhiteSpace(s?.ArchivoBase64))
                {
                    if (s.ArchivoBase64.Length > MaximoBase64) Error("archivoBase64", "El archivo es demasiado grande.");
                    else
                        try { archivo = new Contenido(Convert.FromBase64String(s.ArchivoBase64), s.NombreArchivo ?? ""); }
                        catch (FormatException) { Error("archivoBase64", "No es Base64 válido."); }
                }
            }
        }
        catch (JsonException ex) { return Respuestas.Validacion("datos", $"El JSON de los datos no es válido: {ex.Message}"); }
        if (s is null) return Respuestas.Validacion("datos", "Faltan los datos del documento.");

        // 2) Validar todo lo propio de la API y reunir los errores (la aplicación los corrige de una vez).
        void Anotaciones(object o, string prefijo)
        {
            var r = new List<ValidationResult>();
            if (!Validator.TryValidateObject(o, new ValidationContext(o), r, true))
                foreach (var v in r) Error(prefijo + Camel(v.MemberNames.FirstOrDefault() ?? "datos"), v.ErrorMessage ?? "Dato no válido.");
        }
        Anotaciones(s, "");
        var referencia = s.Referencia?.Trim();
        if (string.IsNullOrWhiteSpace(referencia)) Error("referencia", "Indique la referencia del documento en su aplicación (evita registrarlo dos veces).");
        if (string.IsNullOrWhiteSpace(s.Titulo)) Error("titulo", "Indique el título del documento.");
        if (string.IsNullOrWhiteSpace(s.TipoDocumental)) Error("tipoDocumental", "Indique el tipo documental.");
        else if (s.TipoDocumental.Trim().ToUpperInvariant() is "IDX" or "VPU") Error("tipoDocumental", "Ese tipo documental lo genera el sistema.");
        if (archivo is null && !errores.ContainsKey("archivoBase64")) Error("archivo", "Adjunte el archivo (parte «archivo» en multipart, o archivoBase64 y nombreArchivo en JSON).");
        string? huella = null;
        if (archivo is not null)
        {
            archivo = archivo with { Nombre = Documentos.NombreSeguro(string.IsNullOrWhiteSpace(archivo.Nombre) ? "documento.bin" : archivo.Nombre) };
            var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
            if (archivo.Bytes.Length == 0) Error("archivo", "El archivo está vacío.");
            if (archivo.Bytes.Length > maxMb * 1024L * 1024L) Error("archivo", $"El archivo supera el máximo de {maxMb} MB.");
            var permitidas = (await parametros.TextoAsync(ClavesParametro.ExtensionesPermitidas, ct) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var ext = Path.GetExtension(archivo.Nombre).TrimStart('.').ToLowerInvariant();
            if (permitidas.Length > 0 && !permitidas.Contains(ext, StringComparer.OrdinalIgnoreCase))
                Error(req.HasFormContentType ? "archivo" : "nombreArchivo", $"El tipo «.{ext}» no está permitido. Permitidos: {string.Join(", ", permitidas)}.");
            huella = Convert.ToHexString(SHA256.HashData(archivo.Bytes)).ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(s.Sha256) && !huella.Equals(s.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                Error("sha256", "La huella SHA-256 no coincide con el archivo recibido (se alteró o se cortó en el camino).");
        }

        // 3) Idempotencia: la misma referencia de la misma aplicación no se registra dos veces.
        if (referencia is { Length: > 0 })
        {
            var previo = await db.Documentos.AsNoTracking().Where(d => d.SistemaOrigenId == cliente && d.ReferenciaExterna == referencia)
                .Select(d => new { d.Id, d.Codigo, d.Folio, d.NivelAcceso, Expediente = d.Expediente != null ? d.Expediente.Codigo : null,
                    Huella = d.Versiones.OrderBy(v => v.Numero).Select(v => v.HuellaSha256).First() })
                .FirstOrDefaultAsync(ct);
            if (previo is not null)
            {
                if (huella is not null && previo.Huella.Equals(huella, StringComparison.OrdinalIgnoreCase))
                    return Results.Ok(new
                    {
                        estado = "Duplicado", mensaje = "Ya estaba registrado: no se duplicó.",
                        documento = new { previo.Id, previo.Codigo, previo.Folio, previo.NivelAcceso, referencia, expediente = previo.Expediente, url = $"/api/documentos/{previo.Id}" },
                    });
                return Respuestas.Error($"La referencia «{referencia}» ya está registrada como {previo.Codigo} con otro archivo. Para una versión nueva use POST /api/documentos/{previo.Id}/versiones.", 409);
            }
        }

        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var entesNuevos = new List<EnteExterno>();

        // Remitente y destinatarios: personas internas o entes externos, como en la pantalla.
        async Task<string?> Corresponsal(CorresponsalRegistro c, string campo)
        {
            Anotaciones(c, campo + ".");
            switch (FormaDe(c))
            {
                case "usuario":
                    var u = c.Usuario!.Trim().ToLowerInvariant();
                    var p = await db.Usuarios.AsNoTracking().Where(x => x.Activo && (x.Correo.ToLower() == u || x.NombreUsuario.ToLower() == u))
                        .Select(x => new { x.NombreCompleto, x.Cargo, Unidad = x.Unidad != null ? x.Unidad.Nombre : null }).FirstOrDefaultAsync(ct);
                    if (p is null) { Error(campo + ".usuario", $"No hay una persona interna activa «{c.Usuario}»."); return null; }
                    return EntesExternosApi.TextoInterno(p.NombreCompleto, p.Cargo, p.Unidad);
                case "enteExternoId":
                    var e = await db.EntesExternos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.EnteExternoId && x.Activo, ct);
                    if (e is null) { Error(campo + ".enteExternoId", "El ente externo no existe o está inactivo."); return null; }
                    return e.Texto();
                case "nombre":
                    var nombre = c.Nombre!.Trim();
                    var contacto = string.IsNullOrWhiteSpace(c.Contacto) ? null : c.Contacto.Trim();
                    var (n, k) = (nombre.ToLower(), (contacto ?? "").ToLower());
                    var existente = entesNuevos.FirstOrDefault(x => x.Nombre.ToLower() == n && (x.Contacto ?? "").ToLower() == k)
                        ?? await db.EntesExternos.FirstOrDefaultAsync(x => x.Nombre.ToLower() == n && (x.Contacto ?? "").ToLower() == k, ct);
                    if (existente is not null)
                    {
                        if (!existente.Activo) { Error(campo + ".nombre", $"El ente externo «{nombre}» está inactivo."); return null; }
                        return existente.Texto();
                    }
                    string? Limpio(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
                    var nuevo = new EnteExterno
                    {
                        Nombre = nombre, Siglas = Limpio(c.Siglas), Identificacion = Limpio(c.Identificacion), Contacto = contacto, Cargo = Limpio(c.Cargo),
                        Correo = Limpio(c.Correo)?.ToLowerInvariant(), Telefono = Limpio(c.Telefono),
                    };
                    entesNuevos.Add(nuevo);
                    return nuevo.Texto();
                default:
                    Error(campo, "Indique una sola forma: «usuario» (persona interna), «enteExternoId» o «nombre» de un ente externo.");
                    return null;
            }
        }
        string? remitente = null;
        if (s.Remitente is not null)
        {
            remitente = await Corresponsal(s.Remitente, "remitente");
            if (remitente is { Length: > MaximoRemitente }) Error("remitente", $"El remitente supera {MaximoRemitente} caracteres.");
        }
        var textosDest = new List<string>();
        for (var i = 0; i < (s.Destinatarios?.Count ?? 0); i++)
            if (await Corresponsal(s.Destinatarios![i], $"destinatarios[{i}]") is { } t) textosDest.Add(t);
        var destinatario = textosDest.Count == 0 ? null : UnirDestinatarios(textosDest);
        if (destinatario is { Length: > MaximoDestinatario }) Error("destinatarios", $"Los destinatarios superan {MaximoDestinatario} caracteres.");

        // Recepción: con canal o distribución, el remitente es obligatorio (como en la pantalla de Recepción).
        var distribuir = s.Distribuir ?? [];
        if (distribuir.Count > 0 && string.IsNullOrWhiteSpace(s.CanalRecepcion)) Error("canalRecepcion", "Para distribuir, indique por qué canal llegó (correspondencia recibida).");
        if ((distribuir.Count > 0 || !string.IsNullOrWhiteSpace(s.CanalRecepcion)) && s.Remitente is null) Error("remitente", "Indique quién lo envía.");
        if (distribuir.Count > 50) Error("distribuir", "Como máximo 50 destinos.");
        var destinos = new List<DestinoDistribucion>();
        for (var i = 0; i < distribuir.Count && i < 50; i++)
        {
            var x = distribuir[i];
            var campo = $"distribuir[{i}]";
            Anotaciones(x, campo + ".");
            var tipo = TipoDistribucionDe(x.Tipo);
            if (tipo is null) Error(campo + ".tipo", "Use «tramite» o «copia».");
            if (string.IsNullOrWhiteSpace(x.Unidad)) { Error(campo + ".unidad", "Indique el código de la unidad destino."); continue; }
            var uni = await db.Unidades.AsNoTracking().Where(u => u.Codigo == x.Unidad.Trim() && u.Activa).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (uni is null) { Error(campo + ".unidad", $"No hay una unidad activa «{x.Unidad}»."); continue; }
            Guid? persona = null;
            if (!string.IsNullOrWhiteSpace(x.Usuario))
            {
                var u = x.Usuario.Trim().ToLowerInvariant();
                var p = await db.Usuarios.AsNoTracking().Where(y => y.Activo && (y.Correo.ToLower() == u || y.NombreUsuario.ToLower() == u))
                    .Select(y => new { y.Id, y.UnidadId }).FirstOrDefaultAsync(ct);
                if (p is null) { Error(campo + ".usuario", $"No hay una persona interna activa «{x.Usuario}»."); continue; }
                if (p.UnidadId != uni) { Error(campo + ".usuario", "La persona no pertenece a la unidad indicada."); continue; }
                persona = p.Id;
            }
            if (tipo == TipoDistribucion.Copia && x.FechaLimite is not null) Error(campo + ".fechaLimite", "La fecha límite es solo para trámite.");
            if (destinos.Any(d => d.UnidadId == uni && d.UsuarioId == persona)) Error(campo, "Destino repetido.");
            destinos.Add(new DestinoDistribucion(uni.Value, persona, tipo ?? TipoDistribucion.Tramite, x.Instruccion?.Trim(), x.FechaLimite));
        }

        // Unidades destino por código; sin ellas, las de la distribución (y si tampoco hay, la del documento al guardar).
        var unidadesDestino = new List<Guid>();
        var codigosDestino = s.UnidadesDestino ?? [];
        if (codigosDestino.Count > 50) Error("unidadesDestino", "Como máximo 50 unidades destino.");
        for (var i = 0; i < codigosDestino.Count && i < 50; i++)
        {
            var cod = codigosDestino[i]?.Trim();
            var uid = string.IsNullOrEmpty(cod) ? null
                : await db.Unidades.AsNoTracking().Where(u => u.Codigo == cod && u.Activa).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (uid is null) Error($"unidadesDestino[{i}]", $"No hay una unidad activa «{codigosDestino[i]}».");
            else if (!unidadesDestino.Contains(uid.Value)) unidadesDestino.Add(uid.Value);
        }
        if (codigosDestino.Count == 0) unidadesDestino.AddRange(destinos.Select(d => d.UnidadId).Distinct());
        if (s.EsCorrespondencia == true)
        {
            if (s.Remitente is null) Error("remitente", "Es correspondencia: indique de quién es (De).");
            if (s.Destinatarios is not { Count: > 0 }) Error("destinatarios", "Es correspondencia: indique para quién es (Para).");
        }

        // Expediente, unidad y productor por código.
        Guid? expedienteId = null;
        if (!string.IsNullOrWhiteSpace(s.Expediente))
        {
            expedienteId = await db.Expedientes.AsNoTracking().Where(e => e.Codigo == s.Expediente.Trim()).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
            if (expedienteId is null) Error("expediente", $"No hay un expediente «{s.Expediente}».");
        }
        Guid? unidad = null;
        if (!string.IsNullOrWhiteSpace(s.Unidad))
        {
            unidad = await db.Unidades.AsNoTracking().Where(u => u.Codigo == s.Unidad.Trim() && u.Activa).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
            if (unidad is null) Error("unidad", $"No hay una unidad activa «{s.Unidad}».");
        }
        async Task<Guid?> Nodo(string? codigo, DimensionProductor d, string campo)
        {
            if (string.IsNullOrWhiteSpace(codigo)) return null;
            var id = await db.NodosProductores.AsNoTracking().Where(n => n.Dimension == d && n.Activo && n.Codigo.ToLower() == codigo.Trim().ToLower())
                .Select(n => (Guid?)n.Id).FirstOrDefaultAsync(ct);
            if (id is null) Error(campo, $"No hay un nodo activo «{codigo}» en la estructura.");
            return id;
        }
        var area = expedienteId is null ? await Nodo(s.AreaProductora, DimensionProductor.Organica, "areaProductora") : null;
        var proceso = expedienteId is null ? await Nodo(s.ProcesoProductor, DimensionProductor.Procesos, "procesoProductor") : null;

        if (errores.Count > 0)
            return Results.ValidationProblem(errores.ToDictionary(e => e.Key, e => e.Value.Distinct().ToArray()), title: "Hay datos por corregir para registrar el documento.",
                extensions: new Dictionary<string, object?> { ["esquema"] = "/api/registro-externo/esquema" });

        // 4) Registrar con el mismo núcleo que la pantalla (catálogos, nivel, expediente, productor, cifrado, folio, bitácora).
        var datos = new DatosDocumento(s.Titulo!.Trim(), s.Asunto, s.TipoDocumental!.Trim().ToUpperInvariant(),
            (s.NivelAcceso ?? NivelesAcceso.Interno).Trim().ToUpperInvariant(), s.Soporte?.Trim().ToUpperInvariant(),
            string.IsNullOrWhiteSpace(s.CanalRecepcion) ? null : s.CanalRecepcion.Trim().ToUpperInvariant(), remitente, destinatario, s.FechaDocumento, s.PalabrasClave,
            expedienteId, unidad, expedienteId is null && !string.IsNullOrWhiteSpace(s.Serie) ? s.Serie.Trim().ToUpperInvariant() : null, area, proceso,
            s.EsCorrespondencia, unidadesDestino);
        db.EntesExternos.AddRange(entesNuevos);
        using var flujo = new MemoryStream(archivo!.Bytes);
        var formFile = new FormFile(flujo, 0, archivo.Bytes.Length, "archivo", archivo.Nombre);
        Documento? doc;
        IResult? error;
        try
        {
            (doc, error) = await Documentos.RegistrarNucleoAsync(datos, formFile, sol, db, acceso, consecutivos, almacenamiento, parametros, bitacora, productor, validadorFirmas, log,
                d => { d.SistemaOrigenId = cliente; d.ReferenciaExterna = referencia; }, ct, estricto: false);
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            if (!await db.Documentos.AsNoTracking().AnyAsync(d => d.SistemaOrigenId == cliente && d.ReferenciaExterna == referencia, CancellationToken.None)) throw;
            return Respuestas.Error($"La referencia «{referencia}» se está registrando en otra solicitud. Reintente para obtener el resultado.", 409);
        }
        if (error is not null) return NombresDeLaApi(error);

        // 5) Distribuir, como en Recepción.
        var distribuidas = 0;
        string? avisoDistribucion = null;
        if (destinos.Count > 0)
        {
            var r = await RecepcionDistribucion.Distribuir(doc!.Id, new SolicitudDistribuir([.. destinos]), http, db, acceso, bitacora, avisos, ct);
            if (r is IStatusCodeHttpResult { StatusCode: 200 }) distribuidas = destinos.Count;
            else avisoDistribucion = "El documento quedó registrado, pero la distribución no se pudo hacer; distribúyalo desde SGDI.";
        }
        string? expediente = expedienteId is null ? null : await db.Expedientes.AsNoTracking().Where(e => e.Id == expedienteId).Select(e => e.Codigo).FirstAsync(ct);
        return Results.Created($"/api/registro-externo/documentos/{Uri.EscapeDataString(referencia!)}", new
        {
            estado = "Registrado",
            mensaje = avisoDistribucion ?? (distribuidas > 0 ? $"Registrado y distribuido a {distribuidas} destino(s)." : "Registrado."),
            documento = new { doc!.Id, doc.Codigo, doc.Folio, doc.NivelAcceso, referencia, expediente, doc.Remitente, doc.Destinatario, url = $"/api/documentos/{doc.Id}" },
            distribuidas,
            entesExternosNuevos = entesNuevos.Select(e => new { e.Id, e.Nombre, e.Contacto }),
        });
    }

    /// <summary>Los errores del núcleo usan los nombres de la pantalla (expedienteId…); aquí se devuelven con los de la API.</summary>
    private static readonly Dictionary<string, string> Campos = new()
    {
        ["expedienteId"] = "expediente", ["unidadId"] = "unidad", ["areaProductoraId"] = "areaProductora", ["procesoProductorId"] = "procesoProductor",
        ["destinatario"] = "destinatarios",
    };

    internal static IResult NombresDeLaApi(IResult r)
    {
        if (r is not Microsoft.AspNetCore.Http.HttpResults.ProblemHttpResult { ProblemDetails: HttpValidationProblemDetails v }) return r;
        var errores = v.Errors.ToDictionary(e => Campos.GetValueOrDefault(e.Key, e.Key), e => e.Value);
        return Results.ValidationProblem(errores, title: v.Title ?? "Hay datos por corregir.",
            extensions: new Dictionary<string, object?> { ["esquema"] = "/api/registro-externo/esquema" });
    }

    private static string Camel(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];
}
