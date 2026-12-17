using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudFirmaRubricaDto(string? Calidad);
public sealed record FirmaRubricaDto(Guid Id, Guid DocumentoId, int VersionNumero, string? Codigo, string Estado, string Calidad, int? VersionResultado, string? Detalle,
    DateTimeOffset CreadoEn, DateTimeOffset? ResueltaEn, string? UrlFirma = null);

/// <summary>
/// Firma de documentos con RÚBRICA (firma.crinnovasoft.com o el dominio parametrizado): el SGDI crea el trámite con el PDF,
/// pide un enlace para la cédula de la persona y la manda a firmar con su tarjeta. El PDF firmado vuelve por la entrega
/// (POST con HMAC) o por la consulta; se comprueba su huella, se valida la firma si hay servicio de validación y se
/// guarda como versión nueva. El mensaje del navegador no prueba nada: solo cuenta lo que dice el servidor de RÚBRICA.
/// </summary>
public static class FirmaRubricaApi
{
    private const long MaximoPdf = 25L * 1024 * 1024;
    /// <summary>Un trámite se resuelve una sola vez aunque lleguen a la vez la entrega y la consulta.</summary>
    private static readonly SemaphoreSlim Resolviendo = new(1, 1);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/documentos/{id:guid}/versiones/{numero:int}/firma-rubrica", Iniciar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosFirmar);
        app.MapGet("/api/documentos/{id:guid}/firma-rubrica", DelDocumento).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        var g = app.MapGroup("/api/firma-rubrica").WithTags("Firma digital").RequireAuthorization();
        g.MapGet("/estado", Estado);
        g.MapGet("/{sid:guid}", Consultar);
        g.MapPost("/{sid:guid}/cancelar", Cancelar);
        // Entrega de RÚBRICA: sin sesión; la autentica el HMAC del resumen.
        app.MapPost("/api/integracion/rubrica/entrega", Entrega).WithTags("Integración").AllowAnonymous().DisableAntiforgery().RequireRateLimiting("agente");
    }

    private static async Task<IResult> Estado(ClienteRubrica rubrica, IServicioParametros parametros, CancellationToken ct)
        => Results.Ok(new
        {
            ingreso = rubrica.IngresoConfigurado && await parametros.BooleanoAsync(ClavesParametro.RubricaIngreso, false, ct),
            firma = rubrica.FirmaConfigurada && await parametros.BooleanoAsync(ClavesParametro.RubricaFirma, false, ct),
            url = rubrica.Url,
        });

    private static FirmaRubricaDto Dto(SolicitudFirmaRubrica s, string? url = null)
        => new(s.Id, s.DocumentoId, s.VersionNumero, s.Codigo, s.Estado.ToString(), s.Calidad, s.VersionResultado, s.Detalle, s.CreadoEn, s.ResueltaEn, url);

    private static async Task<IResult> Iniciar(Guid id, int numero, SolicitudFirmaRubricaDto? datos, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ClienteRubrica rubrica, VersionesFirmadas versiones, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!await parametros.BooleanoAsync(ClavesParametro.RubricaFirma, false, ct) || !rubrica.FirmaConfigurada)
            return Respuestas.Error("La firma con RÚBRICA no está habilitada (Parametrización › Firma digital e Integraciones › RÚBRICA).", 409);
        var yo = http.User.IdObligatorio();
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        if (string.IsNullOrEmpty(usuario.Identificacion))
            return Respuestas.Error("Su cuenta no tiene número de identificación: RÚBRICA firma por cédula. Pida que lo registren en su cuenta.", 409);
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Descargar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se firman documentos vigentes.", 409);
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("La versión");
        if (v.Numero != numero) return Respuestas.Error("Solo se firma la versión más reciente: así cada firma se agrega sin romper las anteriores.", 409);
        if (v.TipoContenido != "application/pdf" && !v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return Respuestas.Error("RÚBRICA firma archivos PDF. Convierta el documento a PDF y súbalo como versión nueva.", 409);
        if (v.Tamano > MaximoPdf) return Respuestas.Error("RÚBRICA acepta PDF de hasta 25 MB.", 409);
        if (await FirmasPrevias.ValidarAsync(db, id, yo, usuario.Identificacion, ct) is { } yaFirmo) return yaFirmo;
        if (await RedaccionFormulario.ValidarTurnoAsync(db, id, yo, ct) is { } turno) return turno;

        // Si ya hay un trámite pendiente de esta persona para esta versión, se reutiliza (otro enlace, el mismo trámite).
        var s = await db.FirmasRubrica.FirstOrDefaultAsync(x => x.DocumentoId == id && x.VersionNumero == numero && x.UsuarioId == yo && !x.Externa
            && x.Estado == EstadoFirmaRubrica.Pendiente, ct);
        try
        {
            if (s is null)
            {
                var pdf = await versiones.LeerAsync(v, ct);
                s = new SolicitudFirmaRubrica
                {
                    DocumentoId = id, VersionNumero = numero, UsuarioId = yo, Identificacion = usuario.Identificacion, Calidad = datos?.Calidad == "VistoBueno" ? "Visto bueno" : "Firma",
                    ReferenciaExterna = "", HuellaOriginal = ClienteRubrica.Sha256(pdf), CreadoEn = reloj.GetUtcNow(),
                };
                s.ReferenciaExterna = $"sgdi-{s.Id:N}";
                db.FirmasRubrica.Add(s);
                await db.SaveChangesAsync(ct);
                var retorno = string.IsNullOrWhiteSpace(rubrica.UrlRetorno) ? null : $"{rubrica.UrlRetorno!.TrimEnd('/')}/{id}";
                var paquete = await rubrica.CrearPaqueteAsync($"{s.Calidad} · {doc.Codigo} · {doc.Titulo}", s.ReferenciaExterna, usuario.Identificacion, pdf, v.NombreArchivo, retorno, ct);
                s.Codigo = paquete.Codigo;
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_rubrica_solicitada",
                    Descripcion: $"Se envió {doc.Codigo} v{numero} a RÚBRICA para {s.Calidad.ToLowerInvariant()} digital ({paquete.Codigo}).",
                    EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { codigo = paquete.Codigo, version = numero, huella = s.HuellaOriginal }), ct);
            }
            var enlace = await rubrica.EnlaceAsync(s.Codigo!, s.Identificacion, 2, ct);
            return Results.Ok(Dto(s, enlace.UrlFirma));
        }
        catch (RubricaException ex)
        {
            if (s is not null && s.Codigo is null)
            {
                s.Estado = EstadoFirmaRubrica.Error; s.Detalle = Recortar(ex.Message); s.ResueltaEn = reloj.GetUtcNow();
                await db.SaveChangesAsync(ct);
            }
            return Respuestas.Error(ex.Message, ex.Estado);
        }
    }

    private static async Task<IResult> DelDocumento(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var l = await db.FirmasRubrica.AsNoTracking().Where(s => s.DocumentoId == id && s.UsuarioId == yo && !s.Externa).OrderByDescending(s => s.CreadoEn).Take(10).ToListAsync(ct);
        return Results.Ok(l.Select(s => Dto(s)));
    }

    /// <summary>Estado del trámite. Si sigue pendiente, se le pregunta a RÚBRICA (por si la entrega no llegó o no está configurada).</summary>
    private static async Task<IResult> Consultar(Guid sid, HttpContext http, SgdiDbContext db, ClienteRubrica rubrica, IServiceProvider sp, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var s = await db.FirmasRubrica.FirstOrDefaultAsync(x => x.Id == sid && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud de firma");
        if (s.Estado == EstadoFirmaRubrica.Pendiente && s.Codigo is not null)
        {
            try
            {
                var e = await rubrica.EstadoAsync(s.Codigo, ct);
                if (e.Estado != "EnProceso") await ResolverAsync(s.Id, e, orden => rubrica.DescargarAsync(s.Codigo, orden, ct), sp, "consulta", ct);
            }
            catch (RubricaException ex) { return Results.Ok(Dto(s) with { Detalle = $"No se pudo consultar a RÚBRICA: {ex.Message}" }); }
            await db.Entry(s).ReloadAsync(ct);
        }
        return Results.Ok(Dto(s));
    }

    private static async Task<IResult> Cancelar(Guid sid, HttpContext http, SgdiDbContext db, ClienteRubrica rubrica, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var s = await db.FirmasRubrica.FirstOrDefaultAsync(x => x.Id == sid && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud de firma");
        if (s.Estado != EstadoFirmaRubrica.Pendiente) return Results.Ok(Dto(s));
        try { if (s.Codigo is not null) await rubrica.CancelarAsync(s.Codigo, ct); }
        catch (RubricaException ex) { return Respuestas.Error(ex.Message, ex.Estado); }
        s.Estado = EstadoFirmaRubrica.Cancelada; s.ResueltaEn = reloj.GetUtcNow(); s.Detalle = "Cancelada por la persona.";
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_rubrica_cancelada", Descripcion: $"Se canceló el trámite {s.Codigo} de RÚBRICA.",
            EntidadTipo: "Documento", EntidadId: s.DocumentoId.ToString()), ct);
        return Results.Ok(Dto(s));
    }

    /// <summary>
    /// Entrega de RÚBRICA: multipart con «resumen» (JSON) y «documento-{orden}» (PDF). Se comprueba el HMAC sobre los bytes
    /// crudos del resumen, que el evento de la cabecera sea el de adentro y que no se haya procesado antes. Se contesta 2xx
    /// solo cuando quedó guardado.
    /// </summary>
    private static async Task<IResult> Entrega(HttpRequest req, SgdiDbContext db, ClienteRubrica rubrica, IRegistroBitacora bitacora, IServiceProvider sp, TimeProvider reloj,
        ILogger<ClienteRubrica> log, CancellationToken ct)
    {
        if (!rubrica.AvisosConfigurados) return Results.StatusCode(503);
        if (!MediaTypeHeaderValue.TryParse(req.ContentType, out var tipo) || !tipo.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
            return Results.BadRequest();
        var limite = HeaderUtilities.RemoveQuotes(tipo.Boundary).Value;
        if (string.IsNullOrEmpty(limite)) return Results.BadRequest();
        byte[]? resumen = null;
        var pdfs = new Dictionary<int, byte[]>();
        var lector = new MultipartReader(limite, req.Body) { BodyLengthLimit = 60L * 1024 * 1024 };
        while (await lector.ReadNextSectionAsync(ct) is { } seccion)
        {
            if (!ContentDispositionHeaderValue.TryParse(seccion.ContentDisposition, out var disp)) continue;
            var nombre = HeaderUtilities.RemoveQuotes(disp.Name).Value ?? "";
            using var ms = new MemoryStream();
            await seccion.Body.CopyToAsync(ms, ct);
            if (nombre == "resumen") resumen = ms.ToArray();
            else if (nombre.StartsWith("documento-", StringComparison.Ordinal) && int.TryParse(nombre["documento-".Length..], out var orden)) pdfs[orden] = ms.ToArray();
        }
        if (resumen is null || !rubrica.AvisoAutentico(resumen, req.Headers["X-Rubrica-Firma"].ToString()))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "rubrica.entrega_rechazada", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                "Entrega de RÚBRICA rechazada: la firma HMAC del resumen no es válida.", Detalle: new { ip = req.HttpContext.Connection.RemoteIpAddress?.ToString() }), ct);
            return Results.Unauthorized();
        }
        JsonObject j;
        try { j = JsonNode.Parse(resumen) as JsonObject ?? throw new JsonException(); }
        catch (JsonException) { return Results.BadRequest(); }
        var evento = j["eventoId"]?.ToString();
        if (string.IsNullOrEmpty(evento) || evento != req.Headers["X-Rubrica-Evento"].ToString()) return Results.BadRequest();
        if (await db.AvisosRubrica.AnyAsync(a => a.EventoId == evento, ct)) return Results.Ok(new { repetido = true });

        var estado = ClienteRubrica.LeerEstado(j);
        var s = await db.FirmasRubrica.AsNoTracking().FirstOrDefaultAsync(x => x.Codigo == estado.Codigo || x.ReferenciaExterna == estado.ReferenciaExterna, ct);
        if (s is not null && s.Estado == EstadoFirmaRubrica.Pendiente)
        {
            try
            {
                await ResolverAsync(s.Id, estado, orden => pdfs.TryGetValue(orden, out var b) ? Task.FromResult(b)
                    : throw new RubricaException("La entrega no trae el PDF firmado.", 400), sp, "entrega", ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Sin 2xx RÚBRICA reintenta; la consulta de la persona también lo resuelve.
                log.LogWarning(ex, "No se pudo procesar la entrega {Evento} de RÚBRICA.", evento);
                return Results.StatusCode(500);
            }
        }
        db.AvisosRubrica.Add(new AvisoRubrica { EventoId = evento.Length > 60 ? evento[..60] : evento, Codigo = Recortar(estado.Codigo, 40)!, Estado = Recortar(estado.Estado, 20)!, RecibidoEn = reloj.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { recibido = true });
    }

    /// <summary>Cierra la solicitud según el estado de RÚBRICA. Si se completó, guarda el PDF firmado como versión nueva.</summary>
    internal static async Task ResolverAsync(Guid sid, EstadoPaquete e, Func<int, Task<byte[]>> pdfDe, IServiceProvider sp, string via, CancellationToken ct)
    {
        await Resolviendo.WaitAsync(ct);
        try
        {
            await using var alcance = sp.CreateAsyncScope();
            var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
            var bitacora = alcance.ServiceProvider.GetRequiredService<IRegistroBitacora>();
            var reloj = alcance.ServiceProvider.GetRequiredService<TimeProvider>();
            var s = await db.FirmasRubrica.FirstAsync(x => x.Id == sid, ct);
            if (s.Estado != EstadoFirmaRubrica.Pendiente) return;
            var documento = e.Documentos.OrderBy(d => d.Orden).FirstOrDefault();
            s.ResueltaEn = reloj.GetUtcNow();
            switch (e.Estado)
            {
                case "Rechazado":
                    s.Estado = EstadoFirmaRubrica.Rechazada;
                    s.Detalle = Recortar(documento?.MotivoRechazo is { Length: > 0 } m ? $"Rechazado en RÚBRICA: {m}" : "Rechazado en RÚBRICA.");
                    break;
                case "Cancelado": s.Estado = EstadoFirmaRubrica.Cancelada; s.Detalle = "Cancelado en RÚBRICA."; break;
                case "Vencido": s.Estado = EstadoFirmaRubrica.Vencida; s.Detalle = "El trámite venció sin firmarse."; break;
                case "Completado":
                    await CompletarAsync(s, documento, pdfDe, alcance.ServiceProvider, db, bitacora, via, ct);
                    break;
                default: return;
            }
            await db.SaveChangesAsync(ct);
            if (s.Estado != EstadoFirmaRubrica.Completada)
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_rubrica",
                    s.Estado == EstadoFirmaRubrica.Error ? ResultadoEvento.Fallo : ResultadoEvento.Exito, s.Estado == EstadoFirmaRubrica.Error ? SeveridadEvento.Alta : SeveridadEvento.Info,
                    $"Trámite {s.Codigo} de RÚBRICA: {s.Estado.ToString().ToLowerInvariant()}. {s.Detalle}", "Documento", s.DocumentoId.ToString(), new { via }), ct);
        }
        finally { Resolviendo.Release(); }
    }

    private static async Task CompletarAsync(SolicitudFirmaRubrica s, DocumentoPaquete? d, Func<int, Task<byte[]>> pdfDe, IServiceProvider sp, SgdiDbContext db,
        IRegistroBitacora bitacora, string via, CancellationToken ct)
    {
        void Fallar(string motivo) { s.Estado = EstadoFirmaRubrica.Error; s.Detalle = Recortar(motivo); }
        if (d is null || d.Estado != "Completada") { Fallar("RÚBRICA cerró el trámite sin el documento firmado."); return; }
        var pdf = await pdfDe(d.Orden);
        var huella = ClienteRubrica.Sha256(pdf);
        if (d.Sha256 is { Length: > 0 } esperada && !string.Equals(esperada, huella, StringComparison.OrdinalIgnoreCase))
        { Fallar("El PDF recibido no coincide con la huella que informó RÚBRICA."); return; }
        if (string.Equals(huella, s.HuellaOriginal, StringComparison.OrdinalIgnoreCase)) { Fallar("RÚBRICA devolvió el mismo PDF, sin firma."); return; }
        if (!pdf.AsSpan().StartsWith("%PDF-"u8)) { Fallar("Lo recibido no es un PDF."); return; }

        var doc = await db.Documentos.FirstAsync(x => x.Id == s.DocumentoId, ct);
        var ultima = await db.Versiones.Where(x => x.DocumentoId == doc.Id && x.DestruidaEn == null).MaxAsync(x => x.Numero, ct);
        if (doc.Estado != EstadoDocumento.Registrado || ultima != s.VersionNumero)
        { Fallar("El documento cambió mientras se firmaba (otra versión o firma). Vuelva a firmar la versión más reciente."); return; }
        var v = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == doc.Id && x.Numero == s.VersionNumero, ct);

        // Con servicio de validación: la firma de esta persona tiene que estar y ser válida.
        var validador = sp.GetRequiredService<ClienteFirmaDigital>();
        FirmaValidada? mia = null;
        SelloTiempo? sello = null;
        if (validador.Configurado)
        {
            try
            {
                var r = await validador.ValidarAsync(pdf, ct);
                sello = r.UltimoSello;
                mia = r.Firmas.Where(f => Identificaciones.Normalizar(f.NumeroSerieSujeto) == s.Identificacion).OrderByDescending(f => f.FechaFirma).FirstOrDefault();
                if (mia is null) { Fallar("El PDF firmado no trae la firma de la persona que la pidió."); return; }
                if (mia.Indicacion != "TOTAL_PASSED")
                {
                    var (resultado, explicacion) = FirmaDigitalApi.Traducir(mia.Indicacion, mia.Subindicacion);
                    Fallar($"La firma es {resultado.ToLowerInvariant()}: {explicacion}"); return;
                }
            }
            catch (ServicioFirmaException ex) { Fallar($"No se pudo validar la firma: {ex.Message}"); return; }
        }

        var versiones = sp.GetRequiredService<VersionesFirmadas>();
        var nueva = await versiones.GuardarAsync(doc, pdf, VersionesFirmadas.NombreFirmado(v.NombreArchivo), s.UsuarioId,
            $"{s.Calidad} digital con RÚBRICA ({s.Codigo}){(mia?.NombreComun is { } n ? $" de {n}" : "")}.", ct);
        if (mia is not null)
        {
            db.FirmasCertificadas.Add(new FirmaCertificada
            {
                DocumentoId = doc.Id, VersionFirmada = v.Numero, VersionResultado = nueva.Numero, FirmanteId = s.Externa ? Guid.Empty : s.UsuarioId, Calidad = s.Calidad,
                NombreCertificado = mia.NombreComun ?? mia.FirmadoPor ?? "—", Identificacion = s.Identificacion, SerieCertificado = $"RÚBRICA {s.Codigo}",
                EmisorCertificado = mia.FirmadoPor ?? "—", CertificadoVence = mia.CertificadoVence ?? DateTimeOffset.UtcNow, Nivel = mia.Nivel ?? "?",
                FirmadoEn = mia.FechaFirma ?? DateTimeOffset.UtcNow, Indicacion = mia.Indicacion,
            });
            var inventario = await db.SellosArchivo.FirstOrDefaultAsync(x => x.DocumentoId == doc.Id, ct);
            if (inventario is null) db.SellosArchivo.Add(inventario = new SelloArchivo { DocumentoId = doc.Id });
            inventario.VersionNumero = nueva.Numero;
            inventario.SelloVence = sello?.Vence ?? mia.CertificadoVence ?? DateTimeOffset.UtcNow.AddYears(1);
            inventario.UltimoError = null;
        }
        s.Estado = EstadoFirmaRubrica.Completada;
        s.VersionResultado = nueva.Numero;
        s.Detalle = mia is null ? "Firmado en RÚBRICA (huella comprobada; sin servicio de validación en el SGDI)." : $"Firmado y validado ({mia.Nivel}).";
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_rubrica", Severidad: SeveridadEvento.Media,
            Descripcion: $"{s.Calidad} digital con RÚBRICA de {doc.Codigo}: versión {v.Numero} → {nueva.Numero} ({s.Codigo}, por {via}).",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
            Detalle: new { codigo = s.Codigo, versionFirmada = v.Numero, versionResultado = nueva.Numero, huella, validada = mia is not null, nivel = mia?.Nivel, via }), ct);
        await RedaccionFormulario.TrasFirmaAsync(doc.Id, sp, ct);
    }

    private static string? Recortar(string? t, int n = 500) => t is null ? null : t.Length <= n ? t : t[..n];
}
