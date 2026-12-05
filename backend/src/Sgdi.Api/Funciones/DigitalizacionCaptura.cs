using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Digitalizacion;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record CapturaDto(Guid Id, string Origen, ModoSeparacion Modo, int? CadaN, EstadoCaptura Estado, int Paginas, int PaginasEnBlanco, int Documentos,
    bool UsoIa, bool Ocr, string? Dispositivo, string? Detalle, string? Persona, DateTimeOffset CreadoEn, DateTimeOffset? TerminadaEn);
public sealed record CapturasLote(IReadOnlyList<CapturaDto> Capturas, bool EsperandoEscaneo, bool Ia, bool Ocr);
public sealed record SesionEscaneoCreada(Guid Id, string Enlace, string Codigo, DateTimeOffset VenceEn);
/// <summary>Lo que ve el agente. No incluye el código: la persona lo copia del navegador, así una página ajena no la hace escanear hacia otro lote.</summary>
public sealed record SesionEscaneoAgente(string Lote, string Descripcion, string Destino, string NivelAcceso, string? Persona, DateTimeOffset VenceEn,
    string VersionMinima, bool Ia, int MaxPaginas, int PaginasRecibidas);
public sealed record PaginaEnviada(int Numero, bool EnBlanco, int? Dpi);
public sealed record FinEscaneo(ModoSeparacion Modo, int? CadaN, bool QuitarEnBlanco = true, string? Dispositivo = null, string? VersionAgente = null, string? Codigo = null, int? Total = null);

/// <summary>
/// Captura para digitalizar: el agente del equipo escanea (alimentador, doble cara, cama plana) y envía las páginas, o se sube
/// un PDF con varios documentos. El servidor reconoce el texto, descarta las hojas en blanco y separa los documentos con IA o
/// por regla; cada documento queda como ítem del lote para revisión y control de calidad.
/// </summary>
public static class DigitalizacionCaptura
{
    /// <summary>El agente que sabe escanear.</summary>
    public const string VersionMinimaAgente = "1.1.0";
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const long MaxPagina = 25L * 1024 * 1024;
    private const long MaxMiniatura = 400L * 1024;
    public const string CabeceraCodigo = "X-Codigo-Escaneo";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/lotes/{id:guid}").WithTags("Digitalización");
        g.MapPost("/escaneo", CrearSesion).RequierePermiso(Permisos.DigitalizacionGestionar);
        g.MapGet("/capturas", Listar).RequiereAlgunPermiso(Permisos.DigitalizacionGestionar, Permisos.DigitalizacionControlar);
        g.MapPost("/capturas", SubirPdf).RequierePermiso(Permisos.DigitalizacionGestionar).DisableAntiforgery();

        var a = app.MapGroup("/api/agente/escaneos/{token}").WithTags("Agente de escaneo").AllowAnonymous().RequireRateLimiting("agente");
        a.MapGet("/", SesionAgente);
        a.MapPost("/paginas", RecibirPaginas).DisableAntiforgery();
        a.MapPost("/finalizar", Finalizar);
    }

    private static string Huella(string valor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
    private static string TokenNuevo() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string CodigoNuevo() => string.Create(6, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)]; });

    private static CapturaDto Dto(CapturaDigitalizacion c, string? persona) => new(c.Id, c.Origen, c.Modo, c.CadaN, c.Estado, c.Paginas, c.PaginasEnBlanco, c.Documentos,
        c.UsoIa, c.Ocr, c.Dispositivo, c.Detalle, persona, c.CreadoEn, c.TerminadaEn);

    // ───────────── Desde la aplicación web ─────────────

    /// <summary>Autoriza al agente del equipo a enviar un escaneo a este lote (un solo uso, 30 minutos).</summary>
    private static async Task<IResult> CrearSesion(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, TimeProvider reloj, CancellationToken ct)
    {
        var lote = await db.Lotes.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null) return Respuestas.NoEncontrado("El lote");
        if (await Digitalizacion.EscribeAsync(http, acceso, lote, ct) is { } negado) return negado;
        if (lote.Estado != EstadoLote.Abierto) return Respuestas.Error("Solo se escanea en lotes abiertos.", 409);
        var token = TokenNuevo();
        var s = new SesionEscaneo
        {
            HuellaToken = Huella(token), Codigo = CodigoNuevo(), LoteId = id, UsuarioId = http.User.IdObligatorio(), VenceEn = reloj.GetUtcNow().AddMinutes(30),
        };
        db.SesionesEscaneo.Add(s);
        await db.SaveChangesAsync(ct);
        var origen = $"{http.Request.Scheme}://{http.Request.Host}";
        return Results.Ok(new SesionEscaneoCreada(s.Id, $"sgdi-firma://escanear?servidor={Uri.EscapeDataString(origen)}&token={token}", s.Codigo, s.VenceEn));
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteIa ia, ProcesadorCapturas procesador,
        TimeProvider reloj, CancellationToken ct)
    {
        var lote = await db.Lotes.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null || !await Digitalizacion.VeAsync(http, acceso, lote.NivelAcceso, ct)) return Respuestas.NoEncontrado("El lote");
        var capturas = await db.Capturas.AsNoTracking().Where(c => c.LoteId == id).OrderByDescending(c => c.CreadoEn).Take(30)
            .Select(c => new { c, Persona = db.Usuarios.Where(u => u.Id == c.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefault() }).ToListAsync(ct);
        var yo = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var esperando = await db.SesionesEscaneo.AnyAsync(s => s.LoteId == id && s.UsuarioId == yo && s.UsadaEn == null && s.VenceEn > ahora, ct);
        return Results.Ok(new CapturasLote(capturas.Select(x => Dto(x.c, x.Persona)).ToList(), esperando, ia.Configurado && PoliticaIa.Permitido(lote.NivelAcceso), procesador.Ocr));
    }

    /// <summary>Un PDF con varios documentos (escaneado en otro equipo o recibido así): se separa como un escaneo.</summary>
    private static async Task<IResult> SubirPdf(Guid id, HttpRequest req, SgdiDbContext db, ControlAccesoDocumentos acceso, ProcesadorCapturas procesador,
        IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var lote = await db.Lotes.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (lote is null) return Respuestas.NoEncontrado("El lote");
        if (await Digitalizacion.EscribeAsync(req.HttpContext, acceso, lote, ct) is { } negado) return negado;
        if (lote.Estado != EstadoLote.Abierto) return Respuestas.Error("Solo se cargan archivos en lotes abiertos.", 409);
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el archivo como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        if (form.Files["archivo"] is not { Length: > 0 } archivo) return Respuestas.Validacion("archivo", "Adjunte el PDF.");
        if (!archivo.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Respuestas.Validacion("archivo", "Solo se separan archivos PDF.");
        var maxMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);
        if (archivo.Length > maxMb * 1024L * 1024L) return Respuestas.Validacion("archivo", $"El archivo supera el máximo de {maxMb} MB.");
        if (!Enum.TryParse<ModoSeparacion>(form["modo"].ToString(), true, out var modo) || modo == ModoSeparacion.HojaSeparadora) modo = ModoSeparacion.Ia;
        int? cadaN = int.TryParse(form["cadaN"].ToString(), out var n) && n is > 0 and <= 500 ? n : null;
        if (modo == ModoSeparacion.CadaN && cadaN is null) return Respuestas.Validacion("cadaN", "Indique cada cuántas páginas empieza un documento.");

        var c = new CapturaDigitalizacion { LoteId = id, UsuarioId = req.HttpContext.User.IdObligatorio(), Origen = "pdf", Modo = modo, CadaN = cadaN, Dispositivo = Documentos.NombreSeguro(archivo.FileName) };
        var carpeta = procesador.Carpeta(c.Id);
        Directory.CreateDirectory(carpeta);
        await using (var f = File.Create(Path.Combine(carpeta, ProcesadorCapturas.Original))) await archivo.CopyToAsync(f, ct);
        try { c.Paginas = PdfEscaneo.Paginas(await File.ReadAllBytesAsync(Path.Combine(carpeta, ProcesadorCapturas.Original), ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            ProcesadorCapturas.Borrar(carpeta);
            return Respuestas.Validacion("archivo", "El PDF está dañado o protegido con contraseña.");
        }
        if (c.Paginas > ProcesadorCapturas.MaxPaginas)
        {
            ProcesadorCapturas.Borrar(carpeta);
            return Respuestas.Validacion("archivo", $"El PDF tiene {c.Paginas} páginas; el máximo por captura es {ProcesadorCapturas.MaxPaginas}.");
        }
        db.Capturas.Add(c);
        await db.SaveChangesAsync(ct);
        procesador.Encolar(c.Id);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.captura_pdf",
            Descripcion: $"PDF de {c.Paginas} página(s) enviado a separar en el lote {lote.Codigo} (modo {modo}).", EntidadTipo: "LoteDigitalizacion", EntidadId: id.ToString()), ct);
        return Results.Accepted($"/api/lotes/{id}/capturas", Dto(c, null));
    }

    // ───────────── Desde el agente del equipo ─────────────

    private static async Task<(SesionEscaneo? Sesion, LoteDigitalizacion? Lote, IResult? Error)> SesionValidaAsync(string token, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (token.Length is < 20 or > 100) return (null, null, Respuestas.Error("La solicitud de escaneo no existe.", 404));
        var h = Huella(token);
        var s = await db.SesionesEscaneo.FirstOrDefaultAsync(x => x.HuellaToken == h, ct);
        if (s is null) return (null, null, Respuestas.Error("La solicitud de escaneo no existe.", 404));
        if (s.UsadaEn is not null) return (null, null, Respuestas.Error("Este escaneo ya se envió. Inicie otro desde el lote en el SGDI.", 410));
        if (s.VenceEn < reloj.GetUtcNow()) return (null, null, Respuestas.Error("La solicitud de escaneo venció. Inicie otra desde el lote en el SGDI.", 410));
        var lote = await db.Lotes.Include(l => l.Expediente).FirstOrDefaultAsync(l => l.Id == s.LoteId, ct);
        if (lote is null || lote.Estado != EstadoLote.Abierto) return (null, null, Respuestas.Error("El lote ya no está abierto.", 409));
        return (s, lote, null);
    }

    private static async Task<IResult> SesionAgente(string token, SgdiDbContext db, ClienteIa ia, TimeProvider reloj, CancellationToken ct)
    {
        var (s, lote, error) = await SesionValidaAsync(token, db, reloj, ct);
        if (error is not null) return error;
        var persona = await db.Usuarios.Where(u => u.Id == s!.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        return Results.Ok(new SesionEscaneoAgente(lote!.Codigo, lote.Descripcion, lote.Expediente is { } e ? $"{e.Codigo} · {e.Titulo}" : "Documentos sueltos",
            lote.NivelAcceso, persona, s!.VenceEn, VersionMinimaAgente, ia.Configurado && PoliticaIa.Permitido(lote.NivelAcceso),
            ProcesadorCapturas.MaxPaginas, s.PaginasRecibidas));
    }

    /// <summary>
    /// Recibe una tanda de páginas: «datos» (JSON con número, si está en blanco y resolución) y, por cada una, «pagina-N» (JPEG)
    /// y opcionalmente «miniatura-N» (JPEG pequeño para la IA). Se guardan en una carpeta temporal hasta finalizar.
    /// </summary>
    private static async Task<IResult> RecibirPaginas(string token, HttpRequest req, SgdiDbContext db, ProcesadorCapturas procesador, TimeProvider reloj, CancellationToken ct)
    {
        var (s, _, error) = await SesionValidaAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (!CodigoCorrecto(s!, req.Headers[CabeceraCodigo].ToString())) return Respuestas.Error(MensajeCodigo, 403);
        if (!req.HasFormContentType) return Respuestas.Error("Envíe las páginas como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        List<PaginaEnviada>? datos;
        try { datos = System.Text.Json.JsonSerializer.Deserialize<List<PaginaEnviada>>(form["datos"].ToString(), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)); }
        catch (System.Text.Json.JsonException) { datos = null; }
        if (datos is not { Count: > 0 }) return Respuestas.Validacion("datos", "Faltan los datos de las páginas.");
        var carpeta = procesador.CarpetaSesion(s!.Id);
        Directory.CreateDirectory(carpeta);
        var paginas = await ProcesadorCapturas.LeerManifiestoAsync(carpeta, ct);
        foreach (var p in datos)
        {
            if (p.Numero is < 1 or > ProcesadorCapturas.MaxPaginas) return Respuestas.Validacion("datos", $"Número de página fuera de rango: {p.Numero}.");
            if (form.Files[$"pagina-{p.Numero}"] is not { } img || img.Length is 0 or > MaxPagina) return Respuestas.Validacion("pagina", $"Falta la imagen de la página {p.Numero} o supera 25 MB.");
            if (!await EsJpegAsync(img, ct)) return Respuestas.Validacion("pagina", $"La página {p.Numero} no es una imagen JPEG.");
            var archivo = $"p{p.Numero:0000}.jpg";
            await using (var f = File.Create(Path.Combine(carpeta, archivo))) await img.CopyToAsync(f, ct);
            string? miniatura = null;
            if (form.Files[$"miniatura-{p.Numero}"] is { Length: > 0 and <= MaxMiniatura } m && await EsJpegAsync(m, ct))
            {
                miniatura = $"m{p.Numero:0000}.jpg";
                await using var f = File.Create(Path.Combine(carpeta, miniatura));
                await m.CopyToAsync(f, ct);
            }
            paginas.RemoveAll(x => x.Numero == p.Numero);
            paginas.Add(new PaginaRecibida(p.Numero, archivo, miniatura, p.EnBlanco, p.Dpi is >= 50 and <= 1200 ? p.Dpi : null));
        }
        if (paginas.Count > ProcesadorCapturas.MaxPaginas) return Respuestas.Validacion("datos", $"Máximo {ProcesadorCapturas.MaxPaginas} páginas por escaneo.");
        await ProcesadorCapturas.EscribirManifiestoAsync(carpeta, paginas, ct);
        s.PaginasRecibidas = paginas.Count;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { recibidas = paginas.Count });
    }

    private const string MensajeCodigo = "El código no coincide con el que muestra el SGDI en su navegador.";

    private static bool CodigoCorrecto(SesionEscaneo s, string? codigo)
        => codigo is { Length: 6 } c && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(c.ToUpperInvariant()), Encoding.ASCII.GetBytes(s.Codigo));

    private static async Task<bool> EsJpegAsync(IFormFile f, CancellationToken ct)
    {
        await using var s = f.OpenReadStream();
        var b = new byte[3];
        return await s.ReadAtLeastAsync(b, 3, false, ct) == 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    }

    /// <summary>Cierra el envío: la captura queda en cola para el OCR y la separación; la sesión ya no admite más páginas.</summary>
    private static async Task<IResult> Finalizar(string token, FinEscaneo fin, SgdiDbContext db, ProcesadorCapturas procesador, IRegistroBitacora bitacora, TimeProvider reloj,
        CancellationToken ct)
    {
        var (s, lote, error) = await SesionValidaAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (!CodigoCorrecto(s!, fin.Codigo)) return Respuestas.Error(MensajeCodigo, 403);
        var carpetaSesion = procesador.CarpetaSesion(s!.Id);
        var paginas = Directory.Exists(carpetaSesion) ? await ProcesadorCapturas.LeerManifiestoAsync(carpetaSesion, ct) : [];
        // Si el agente reintentó con menos páginas, lo que sobra del intento anterior no cuenta.
        if (fin.Total is > 0 && paginas.Any(p => p.Numero > fin.Total))
        {
            foreach (var p in paginas.Where(p => p.Numero > fin.Total))
            {
                File.Delete(Path.Combine(carpetaSesion, p.Archivo));
                if (p.Miniatura is not null) File.Delete(Path.Combine(carpetaSesion, p.Miniatura));
            }
            paginas = paginas.Where(p => p.Numero <= fin.Total).ToList();
            await ProcesadorCapturas.EscribirManifiestoAsync(carpetaSesion, paginas, ct);
        }
        if (paginas.Count == 0) return Respuestas.Error("No se recibieron páginas.", 409);
        if (fin.Total is > 0 && paginas.Count != fin.Total) return Respuestas.Error($"Faltan páginas: llegaron {paginas.Count} de {fin.Total}. Vuelva a enviar.", 409);
        if (fin.Modo == ModoSeparacion.CadaN && fin.CadaN is not (> 0 and <= 500)) return Respuestas.Validacion("cadaN", "Indique cada cuántas páginas empieza un documento.");
        var c = new CapturaDigitalizacion
        {
            LoteId = lote!.Id, UsuarioId = s.UsuarioId, Origen = "escaner", Modo = fin.Modo, CadaN = fin.Modo == ModoSeparacion.CadaN ? fin.CadaN : null,
            QuitarEnBlanco = fin.QuitarEnBlanco, Paginas = paginas.Count, PaginasEnBlanco = paginas.Count(p => p.EnBlanco),
            Dispositivo = fin.Dispositivo is { Length: > 0 } d ? (d.Length > 200 ? d[..200] : d) : null,
        };
        Directory.Move(carpetaSesion, procesador.Carpeta(c.Id));
        s.UsadaEn = reloj.GetUtcNow();
        s.CapturaId = c.Id;
        db.Capturas.Add(c);
        await db.SaveChangesAsync(ct);
        procesador.Encolar(c.Id);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "lote.escaneo",
            Descripcion: $"Escaneo de {c.Paginas} página(s) recibido del agente{(c.Dispositivo is null ? "" : $" ({c.Dispositivo})")} para el lote {lote.Codigo}.",
            EntidadTipo: "LoteDigitalizacion", EntidadId: lote.Id.ToString(), Detalle: new { captura = c.Id, fin.Modo, fin.VersionAgente }, UsuarioId: s.UsuarioId), ct);
        return Results.Ok(new { captura = c.Id, paginas = c.Paginas });
    }
}
