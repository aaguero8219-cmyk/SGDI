using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Privacidad;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record NuevaNotificacionFormal([Required, MaxLength(200)] string Destinatario, [Required, MaxLength(254), EmailAddress] string Correo, [MaxLength(2000)] string? Mensaje);

/// <summary>
/// Notificación formal de actos y resoluciones al medio que señaló la persona (LGAP arts. 239-247; Ley 8687, art. 38): se envía
/// el documento con un enlace personal, queda la constancia de transmisión con la huella del documento, el día hábil siguiente
/// se tiene por notificada y, si abre el enlace, se registra el acuse con fecha, hora e IP.
/// </summary>
public static class NotificacionesFormalesApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/documentos/{id:guid}/notificaciones").WithTags("Documentos").RequierePermiso(Permisos.DocumentosVer);
        g.MapGet("", Listar);
        g.MapPost("", Notificar);
        g.MapGet("/{nid:guid}/constancia", Constancia);
        app.MapGet("/api/publico/notificacion/{token}", Abrir).WithTags("Portal de consulta").AllowAnonymous();
    }

    private static async Task<(IResult? Error, Documento? Doc)> DocumentoAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel == NivelPermiso.Ninguno) return (await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct), null);
        if (nivel < NivelPermiso.Descargar) return (await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct), null);
        return (null, await db.Documentos.Include(d => d.Versiones).FirstAsync(d => d.Id == id, ct));
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (error, _) = await DocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        return Results.Ok(await db.NotificacionesFormales.AsNoTracking().Where(n => n.DocumentoId == id).OrderByDescending(n => n.EnviadaEn)
            .Select(n => new { n.Id, n.Codigo, n.Version, n.Destinatario, n.Correo, n.EnviadaEn, n.Error, n.TenidaPorNotificadaEl, n.AbiertaEn, n.Aperturas }).ToListAsync(ct));
    }

    private static async Task<IResult> Notificar(Guid id, NuevaNotificacionFormal s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        VersionesFirmadas versiones, IProveedorCorreo correo, IServicioParametros parametros, ServicioConsecutivos consecutivos, TimeProvider reloj, CancellationToken ct)
    {
        var (error, doc) = await DocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (doc!.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se notifican documentos registrados (firmes).", 409);
        var v = doc.Versiones.Where(x => x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefault();
        if (v is null) return Respuestas.Error("El documento no tiene contenido vigente.", 409);
        if (!correo.Configurado) return Respuestas.Error("El servicio de correo no está configurado.", 503);
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        if (url is null) return Respuestas.Error("Configure la dirección pública del sistema para poder enviar el enlace de acuse.", 409);

        var ahora = reloj.GetUtcNow();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var n = new NotificacionFormal
        {
            Codigo = await consecutivos.SiguienteAsync("notificacion", ct), DocumentoId = doc.Id, Version = v.Numero, HuellaDocumento = v.HuellaSha256.ToLowerInvariant(),
            Destinatario = s.Destinatario.Trim(), Correo = s.Correo.Trim().ToLowerInvariant(), Mensaje = s.Mensaje?.Trim(), EnviadaEn = ahora,
            HuellaToken = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token))), CreadoPor = http.User.IdObligatorio(),
        };
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var enlace = $"{url}/api/publico/notificacion/{token}";
        string E(string? x) => WebUtility.HtmlEncode(x ?? "");
        var html = $"<p>Estimado(a) {E(n.Destinatario)}:</p><p>Por este medio, señalado para recibir notificaciones, se le notifica el documento <b>{E(doc.Codigo)}</b> «{E(doc.Titulo)}», " +
            "que se adjunta.</p>" + (string.IsNullOrWhiteSpace(n.Mensaje) ? "" : $"<p>{E(n.Mensaje)}</p>") +
            $"<p>También puede descargarlo desde este enlace personal, que deja constancia de su recepción: <a href=\"{E(enlace)}\">{E(enlace)}</a></p>" +
            "<p>Conforme al artículo 38 de la Ley 8687, la notificación se tiene por realizada el día hábil siguiente a su transmisión.</p>" +
            $"<p>Notificación {E(n.Codigo)} · Huella SHA-256 del documento: <span style=\"font-family:monospace\">{E(n.HuellaDocumento)}</span></p><p>{E(empresa)}</p>";
        var texto = $"Estimado(a) {n.Destinatario}:\n\nSe le notifica el documento {doc.Codigo} «{doc.Titulo}», que se adjunta. {n.Mensaje}\n\nEnlace personal (deja constancia de recepción): {enlace}\n\n" +
            $"Conforme al artículo 38 de la Ley 8687, la notificación se tiene por realizada el día hábil siguiente a su transmisión.\n\nNotificación {n.Codigo} · SHA-256 {n.HuellaDocumento}\n{empresa}";
        try
        {
            var contenido = await versiones.LeerAsync(v, ct);
            n.IdExterno = await correo.EnviarAsync(new MensajeCorreo(n.Correo, n.Destinatario, $"Notificación {n.Codigo}: {doc.Codigo}", html, texto,
                [new AdjuntoCorreo(v.NombreArchivo, v.TipoContenido, contenido)], IdExterno: n.Codigo, Etiquetas: ["sgdi", "notificacion.formal"]),
                await parametros.TextoAsync(ClavesParametro.CorreoRemitenteNombre, ct) ?? sistema, ct);
            var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
            n.TenidaPorNotificadaEl = CalendarioHabil.Sumar(DateOnly.FromDateTime(ahora.ToOffset(TimeSpan.FromHours(-6)).DateTime), 1, feriados);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { n.Error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message; }
        db.NotificacionesFormales.Add(n);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.notificacion_formal", n.Error is null ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
            SeveridadEvento.Media, $"Notificación {n.Codigo} de {doc.Codigo} a {n.Destinatario} <{n.Correo}>" + (n.Error is null ? $"; se tiene por notificada el {n.TenidaPorNotificadaEl:dd/MM/yyyy}." : $": {n.Error}"),
            "Documento", doc.Id.ToString(), Detalle: new { n.Codigo, n.Version, n.HuellaDocumento, n.IdExterno }), ct);
        return n.Error is null ? Results.Ok(new { n.Id, n.Codigo, n.TenidaPorNotificadaEl }) : Respuestas.Error($"No se pudo enviar: {n.Error}", 502);
    }

    /// <summary>Enlace personal: entrega el documento notificado y registra el acuse (la primera apertura y el total).</summary>
    private static async Task<IResult> Abrir(string token, HttpContext http, SgdiDbContext db, VersionesFirmadas versiones, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (token.Length is < 20 or > 100) return Results.NotFound();
        var huella = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
        var n = await db.NotificacionesFormales.FirstOrDefaultAsync(x => x.HuellaToken == huella, ct);
        if (n is null) return Results.NotFound();
        var v = await db.Versiones.FirstOrDefaultAsync(x => x.DocumentoId == n.DocumentoId && x.Numero == n.Version && x.DestruidaEn == null, ct);
        if (v is null) return Results.NotFound();
        var primera = n.AbiertaEn is null;
        n.AbiertaEn ??= reloj.GetUtcNow();
        n.AbiertaIp ??= http.Connection.RemoteIpAddress?.ToString();
        n.Aperturas++;
        await db.SaveChangesAsync(ct);
        if (primera)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.notificacion_acuse", Descripcion: $"Acuse de la notificación {n.Codigo}: {n.Destinatario} abrió el documento.",
                EntidadTipo: "Documento", EntidadId: n.DocumentoId.ToString(), Usuario: "notificado:" + n.Correo), ct);
        http.Response.Headers.CacheControl = "no-store";
        return Results.File(await versiones.LeerAsync(v, ct), v.TipoContenido, v.NombreArchivo);
    }

    private static async Task<IResult> Constancia(Guid id, Guid nid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        IServicioParametros parametros, CancellationToken ct)
    {
        var (error, doc) = await DocumentoAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        var n = await db.NotificacionesFormales.AsNoTracking().FirstOrDefaultAsync(x => x.Id == nid && x.DocumentoId == id, ct);
        if (n is null) return Results.NotFound();
        var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == n.CreadoPor).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "—";
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        QuestPDF.Settings.License = LicenseType.Community;
        string H(DateTimeOffset? t) => t is { } x ? x.ToOffset(TimeSpan.FromHours(-6)).ToString("dd/MM/yyyy HH:mm:ss") : "—";
        var pdf = Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f));
            p.Content().Column(c =>
            {
                c.Spacing(9);
                if (empresa.Length > 0) c.Item().Text(empresa).Bold().FontSize(12);
                c.Item().Text($"CONSTANCIA DE NOTIFICACIÓN {n.Codigo}").SemiBold().FontSize(12);
                c.Item().LineHorizontal(1).LineColor("#9ca3af");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(170); cd.RelativeColumn(); });
                    void F(string a, string b) { t.Cell().PaddingVertical(3).Text(a).SemiBold(); t.Cell().PaddingVertical(3).Text(b); }
                    F("Documento notificado", $"{doc!.Codigo} «{doc.Titulo}» (versión {n.Version})");
                    F("Huella SHA-256", n.HuellaDocumento);
                    F("Persona notificada", n.Destinatario);
                    F("Medio señalado", $"Correo electrónico {n.Correo}");
                    F("Transmisión", n.Error is null ? $"{H(n.EnviadaEn)} (identificador {n.IdExterno ?? n.Codigo})" : $"Fallida: {n.Error}");
                    F("Se tiene por notificada el", n.TenidaPorNotificadaEl is { } dia ? $"{dia:dd/MM/yyyy} (día hábil siguiente a la transmisión, Ley 8687 art. 38)" : "—");
                    F("Acuse de recepción", n.AbiertaEn is null ? "La persona no ha abierto el enlace personal." : $"{H(n.AbiertaEn)} desde {n.AbiertaIp} ({n.Aperturas} apertura(s))");
                    F("Notificó", quien);
                });
                c.Item().Text("Constancia emitida por el sistema de gestión documental con base en los registros de transmisión y de la bitácora, conforme a los " +
                    "artículos 239 a 247 de la Ley General de la Administración Pública.").FontSize(9).FontColor("#6b7280");
            });
        })).GenerarAccesible($"Constancia de notificación {n.Codigo}", empresa);
        return Results.File(pdf, "application/pdf", $"constancia-{n.Codigo}.pdf");
    }
}
