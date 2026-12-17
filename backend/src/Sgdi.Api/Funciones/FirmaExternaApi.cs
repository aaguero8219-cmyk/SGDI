using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudInvitacionFirma([Required, MaxLength(200)] string Nombre, [Required, EmailAddress, MaxLength(254)] string Correo,
    [MaxLength(30)] string? Identificacion, [MaxLength(1000)] string? Mensaje, [Required] string Metodo, [Range(1, 30)] int Dias = 7);
public sealed record InvitacionFirmaDto(Guid Id, int VersionNumero, string Nombre, string Correo, string? Identificacion, string Metodo, string Estado,
    DateTimeOffset CreadoEn, DateTimeOffset VenceEn, DateTimeOffset? AbiertaEn, DateTimeOffset? ResueltaEn, string? CreadoPor, string? MotivoRechazo, string? Enlace = null);
public sealed record FirmaExternaPublicaDto(string Empresa, string Documento, string Titulo, int Version, string Archivo, long Tamano, string Huella,
    string Nombre, string Correo, string Metodo, string Estado, DateTimeOffset VenceEn, string? Mensaje, string? Solicitante, DateTimeOffset? ResueltaEn, bool CodigoEnviado);
public sealed record SolicitudFirmarExterna([Required, MaxLength(10)] string Codigo, [Required, MaxLength(200)] string Nombre, bool Acepto);
public sealed record SolicitudRechazarExterna([Required, MinLength(5), MaxLength(500)] string Motivo);

/// <summary>
/// Firma de personas externas (proveedores, ciudadanos, otras instituciones) sin cuenta en SGDI: se les envía un enlace seguro
/// por correo. Con «codigo» firman electrónicamente con un código de un solo uso que llega a ese correo y queda una constancia
/// con la evidencia; con «rubrica» firman con su Firma Digital certificada (tarjeta) y el PDF firmado se guarda como versión nueva.
/// </summary>
public static class FirmaExternaApi
{
    private const int MaximoIntentos = 5;
    private const int MaximoCodigos = 5;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/documentos/{id:guid}/invitaciones-firma", Invitar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/documentos/{id:guid}/invitaciones-firma", DelDocumento).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapPost("/api/invitaciones-firma/{iid:guid}/cancelar", Cancelar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapPost("/api/invitaciones-firma/{iid:guid}/reenviar", Reenviar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/invitaciones-firma/{iid:guid}/constancia", Constancia).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        var p = app.MapGroup("/api/firma-externa").WithTags("Firma de externos").AllowAnonymous().RequireRateLimiting("auth");
        p.MapGet("/{token}", Ver);
        p.MapGet("/{token}/archivo", Archivo);
        p.MapPost("/{token}/codigo", EnviarCodigo);
        p.MapPost("/{token}/firmar", Firmar);
        p.MapPost("/{token}/rechazar", Rechazar);
        p.MapPost("/{token}/rubrica", Rubrica);
    }

    internal static string Huella(string v) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v)));
    internal static string NuevoToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    internal static string HuellaCodigo(Guid id, string codigo) => Huella($"{id:N}:{codigo.Trim()}");

    internal static string Enmascarar(string correo)
    {
        var at = correo.IndexOf('@');
        if (at <= 1) return correo;
        return correo[0] + new string('•', Math.Min(6, at - 1)) + correo[at..];
    }

    private static InvitacionFirmaDto Dto(InvitacionFirma x, string? creador, string? enlace = null)
        => new(x.Id, x.VersionNumero, x.Nombre, x.Correo, x.Identificacion, x.Metodo, x.Estado.ToString(), x.CreadoEn, x.VenceEn, x.AbiertaEn, x.ResueltaEn,
            creador, x.MotivoRechazo, enlace);

    private static async Task<(Documento? Doc, IResult? Error)> DocumentoEditableAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return (null, await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct));
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return (null, await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct));
        return (doc, null);
    }

    /// <summary>Al leer: lo vencido pasa a Vencida y lo de RÚBRICA toma el estado del trámite.</summary>
    private static async Task ActualizarAsync(SgdiDbContext db, InvitacionFirma x, DateTimeOffset ahora, CancellationToken ct)
    {
        if (x.Estado != EstadoInvitacionFirma.Pendiente) return;
        if (x.FirmaRubricaId is { } fr && await db.FirmasRubrica.AsNoTracking().FirstOrDefaultAsync(s => s.Id == fr, ct) is { } s)
        {
            if (s.Estado == EstadoFirmaRubrica.Completada) { x.Estado = EstadoInvitacionFirma.Firmada; x.ResueltaEn = s.ResueltaEn ?? ahora; }
            else if (s.Estado == EstadoFirmaRubrica.Rechazada) { x.Estado = EstadoInvitacionFirma.Rechazada; x.ResueltaEn = s.ResueltaEn ?? ahora; x.MotivoRechazo = "Rechazada en RÚBRICA."; }
        }
        if (x.Estado == EstadoInvitacionFirma.Pendiente && x.VenceEn < ahora) { x.Estado = EstadoInvitacionFirma.Vencida; x.ResueltaEn = x.VenceEn; }
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<bool> EnviarInvitacionAsync(IServiceProvider sp, InvitacionFirma x, Documento doc, string token, string? solicitante, CancellationToken ct,
        bool recordatorio = false)
    {
        var metodo = x.Metodo == "rubrica" ? "con su Firma Digital (tarjeta)" : "con un código que le enviaremos a este correo";
        var cuerpo = (recordatorio ? "Recordatorio: todavía está pendiente su firma. Use este enlace; el del correo anterior ya no sirve. " : "")
            + $"{solicitante ?? "La institución"} le invita a firmar «{doc.Titulo}» ({doc.Codigo}) {metodo}. "
            + (string.IsNullOrWhiteSpace(x.Mensaje) ? "" : $"Mensaje: «{x.Mensaje}». ")
            + $"El enlace vence el {x.VenceEn.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy}. No lo reenvíe: es personal.";
        return await PortalCiudadanoApi.EnviarAsync(sp, x.Correo, x.Nombre, $"{(recordatorio ? "Recordatorio · " : "")}Documento para firmar: {doc.Codigo}", "Tiene un documento para firmar", cuerpo, null,
            $"/firma/{token}", ct, "firma_externa.invitacion", textoBoton: "Revisar y firmar");
    }

    private static async Task<IResult> Invitar(Guid id, SolicitudInvitacionFirma s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, IServicioParametros parametros, ClienteRubrica rubrica, VersionesFirmadas versiones, TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await DocumentoEditableAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (doc!.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se piden firmas sobre documentos vigentes.", 409);
        if (s.Metodo is not ("codigo" or "rubrica")) return Respuestas.Validacion("metodo", "Método de firma no válido.");
        var cedula = Identificaciones.Normalizar(s.Identificacion);
        if (s.Metodo == "rubrica")
        {
            if (!rubrica.FirmaConfigurada || !await parametros.BooleanoAsync(ClavesParametro.RubricaFirma, false, ct))
                return Respuestas.Error("La firma con RÚBRICA no está habilitada: use la firma con código por correo.", 409);
            if (cedula is null) return Respuestas.Validacion("identificacion", "Para firmar con Firma Digital hace falta la cédula de la persona.");
        }
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("La versión");
        if (s.Metodo == "rubrica" && v.TipoContenido != "application/pdf" && !v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return Respuestas.Error("La Firma Digital se hace sobre PDF. Convierta el documento a PDF y súbalo como versión nueva.", 409);
        var correo = s.Correo.Trim().ToLowerInvariant();
        var ahora = reloj.GetUtcNow();
        if (await db.InvitacionesFirma.AnyAsync(x => x.DocumentoId == id && x.Correo == correo && x.Estado == EstadoInvitacionFirma.Pendiente && x.VenceEn > ahora, ct))
            return Respuestas.Error("Esa persona ya tiene una invitación pendiente para este documento. Reenvíela o cancélela.", 409);
        var bytes = await versiones.LeerAsync(v, ct);
        var token = NuevoToken();
        var yo = http.User.IdObligatorio();
        var x = new InvitacionFirma
        {
            DocumentoId = id, VersionNumero = v.Numero, Nombre = s.Nombre.Trim(), Correo = correo, Identificacion = cedula, Mensaje = Vacio(s.Mensaje), Metodo = s.Metodo,
            TokenHuella = Huella(token), VenceEn = ahora.AddDays(s.Dias), HuellaDocumento = Convert.ToHexString(SHA256.HashData(bytes)), CreadoPorId = yo, CreadoEn = ahora,
        };
        db.InvitacionesFirma.Add(x);
        await db.SaveChangesAsync(ct);
        var solicitante = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        var enviado = await EnviarInvitacionAsync(http.RequestServices, x, doc, token, solicitante, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_externa.invitacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Invitación a firmar {doc.Codigo} v{v.Numero} a {x.Nombre} ({Enmascarar(correo)}) por {(x.Metodo == "rubrica" ? "Firma Digital" : "código por correo")}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { invitacion = x.Id, x.Metodo, version = v.Numero, huella = x.HuellaDocumento, correoEnviado = enviado }), ct);
        return Results.Ok(Dto(x, solicitante, await EnlaceAsync(parametros, http, token, ct)));
    }

    /// <summary>Enlace para copiarlo y enviarlo por otro medio (sirve solo a quien recibe el código en su correo o tiene la tarjeta).</summary>
    private static async Task<string> EnlaceAsync(IServicioParametros parametros, HttpContext http, string token, CancellationToken ct)
    {
        var url = (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct))?.TrimEnd('/');
        if (string.IsNullOrEmpty(url)) url = http.Request.Headers.Origin.ToString().TrimEnd('/');
        return $"{url}/firma/{token}";
    }

    private static async Task<IResult> DelDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct))
            return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var lista = await db.InvitacionesFirma.Where(x => x.DocumentoId == id && x.SobreId == null).OrderByDescending(x => x.CreadoEn).Take(50).ToListAsync(ct);
        foreach (var x in lista) await ActualizarAsync(db, x, reloj.GetUtcNow(), ct);
        var personas = lista.Select(x => x.CreadoPorId).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(lista.Select(x => Dto(x, nombres.GetValueOrDefault(x.CreadoPorId))));
    }

    private static async Task<(InvitacionFirma? X, IResult? Error)> PropiaAsync(Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var x = await db.InvitacionesFirma.FirstOrDefaultAsync(v => v.Id == iid, ct);
        if (x is null) return (null, Respuestas.NoEncontrado("La invitación"));
        var (_, error) = await DocumentoEditableAsync(x.DocumentoId, http, db, acceso, bitacora, ct);
        return error is null ? (x, null) : (null, error);
    }

    private static async Task<IResult> Cancelar(Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        ClienteRubrica rubrica, TimeProvider reloj, CancellationToken ct)
    {
        var (x, error) = await PropiaAsync(iid, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (x!.SobreId is not null) return Respuestas.Error("Esta firma es parte de un sobre: cancele el sobre completo.", 409);
        await ActualizarAsync(db, x, reloj.GetUtcNow(), ct);
        if (x.Estado != EstadoInvitacionFirma.Pendiente) return Respuestas.Error("La invitación ya no está pendiente.", 409);
        if (x.FirmaRubricaId is { } fr && await db.FirmasRubrica.FirstOrDefaultAsync(s => s.Id == fr, ct) is { Codigo: { } codigo } s && s.Estado == EstadoFirmaRubrica.Pendiente)
        {
            try { await rubrica.CancelarAsync(codigo, ct); s.Estado = EstadoFirmaRubrica.Cancelada; s.ResueltaEn = reloj.GetUtcNow(); }
            catch (RubricaException) { /* se cancela del lado de SGDI igual: el enlace deja de servir */ }
        }
        x.Estado = EstadoInvitacionFirma.Cancelada; x.ResueltaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_externa.cancelada", Descripcion: $"Se canceló la invitación a firmar de {x.Nombre}.",
            EntidadTipo: "Documento", EntidadId: x.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Reenviar genera un enlace nuevo (el anterior deja de servir) y extiende el plazo si ya casi vencía.</summary>
    private static async Task<IResult> Reenviar(Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var (x, error) = await PropiaAsync(iid, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (x!.SobreId is not null && !x.Enviada) return Respuestas.Error("A esta persona todavía no le toca firmar.", 409);
        await ActualizarAsync(db, x, reloj.GetUtcNow(), ct);
        var ahora = reloj.GetUtcNow();
        if (x.SobreId is not null && x.Estado == EstadoInvitacionFirma.Vencida) return Respuestas.Error("El sobre venció: cree uno nuevo.", 409);
        if (x.Estado == EstadoInvitacionFirma.Vencida || (x.Estado == EstadoInvitacionFirma.Pendiente && x.VenceEn < ahora.AddDays(2)))
        { x.Estado = EstadoInvitacionFirma.Pendiente; x.VenceEn = ahora.AddDays(7); x.ResueltaEn = null; }
        if (x.Estado != EstadoInvitacionFirma.Pendiente) return Respuestas.Error("Solo se reenvían invitaciones pendientes o vencidas.", 409);
        var token = NuevoToken();
        x.TokenHuella = Huella(token); x.CodigoHuella = null; x.CodigoVenceEn = null; x.Intentos = 0; x.CodigosEnviados = 0;
        await db.SaveChangesAsync(ct);
        var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == x.DocumentoId, ct);
        var solicitante = await db.Usuarios.AsNoTracking().Where(u => u.Id == x.CreadoPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        await EnviarInvitacionAsync(http.RequestServices, x, doc, token, solicitante, ct);
        return Results.Ok(Dto(x, solicitante, await EnlaceAsync(parametros, http, token, ct)));
    }

    private static async Task<IResult> Constancia(Guid iid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        IServicioParametros parametros, CancellationToken ct)
    {
        var x = await db.InvitacionesFirma.AsNoTracking().FirstOrDefaultAsync(v => v.Id == iid, ct);
        if (x is null) return Respuestas.NoEncontrado("La invitación");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).FirstOrDefaultAsync(d => d.Id == x.DocumentoId, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", x.DocumentoId, ct);
        if (x.Estado != EstadoInvitacionFirma.Firmada || x.Metodo != "codigo") return Respuestas.Error("La constancia es de las firmas con código ya hechas.", 409);
        var pdf = await ConstanciaAsync(parametros, x, doc, ct);
        return Results.File(pdf, "application/pdf", $"constancia-firma-{doc.Codigo}.pdf");
    }

    internal static async Task<byte[]> ConstanciaAsync(IServicioParametros parametros, InvitacionFirma x, Documento doc, CancellationToken ct)
    {
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var cr = TimeSpan.FromHours(-6);
        var filas = new List<(string, string)>
        {
            ("Documento", $"{doc.Codigo} · {doc.Titulo}"), ("Versión firmada", x.VersionNumero.ToString()), ("Huella SHA-256 del archivo", x.HuellaDocumento),
            ("Firmante", x.NombreFirma ?? x.Nombre), ("Nombre invitado", x.Nombre), ("Correo verificado", x.Correo),
            ("Identificación", x.Identificacion ?? "—"), ("Firmado el", $"{x.ResueltaEn!.Value.ToOffset(cr):dd/MM/yyyy HH:mm:ss} (hora de Costa Rica)"),
            ("Dirección IP", x.Ip ?? "—"), ("Navegador", x.Agente ?? "—"), ("Invitación", $"{x.Id} · enviada el {x.CreadoEn.ToOffset(cr):dd/MM/yyyy HH:mm}"),
        };
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text("Constancia de firma electrónica").FontSize(16).SemiBold();
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(10);
                c.Item().Text("La persona indicada firmó electrónicamente el documento después de verificar el acceso a su correo con un código de un solo uso. "
                    + "Esta constancia reúne la evidencia de la firma; el archivo firmado es el que tiene la huella SHA-256 indicada.");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(150); cd.RelativeColumn(); });
                    foreach (var (et, v) in filas)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(et).FontColor("#6b7280");
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(v);
                    }
                });
                c.Item().PaddingTop(8).Text("Firma electrónica simple: no sustituye la Firma Digital certificada (Ley 8454) cuando la normativa la exige.")
                    .FontSize(8.5f).FontColor("#6b7280");
            });
            p.Footer().AlignCenter().Text(t => { t.Span("Generado por SGDI · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).GeneratePdf();
    }

    // ── Página pública (sin sesión: la autoriza el enlace) ──

    private static async Task<(InvitacionFirma? X, Documento? Doc, IResult? Error)> PorTokenAsync(string token, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 100) return (null, null, Results.NotFound());
        var h = Huella(token);
        var x = await db.InvitacionesFirma.FirstOrDefaultAsync(v => v.TokenHuella == h, ct);
        if (x is null) return (null, null, Respuestas.Error("El enlace no es válido o fue reemplazado por uno nuevo.", 404));
        await ActualizarAsync(db, x, reloj.GetUtcNow(), ct);
        var doc = await db.Documentos.AsNoTracking().FirstOrDefaultAsync(d => d.Id == x.DocumentoId, ct);
        if (doc is null) return (null, null, Results.NotFound());
        return (x, doc, null);
    }

    private static IResult? Pendiente(InvitacionFirma x, Documento doc) => x.Estado switch
    {
        EstadoInvitacionFirma.Pendiente when doc.Estado != EstadoDocumento.Registrado => Respuestas.Error("El documento ya no está vigente: no se puede firmar.", 409),
        EstadoInvitacionFirma.Pendiente => null,
        EstadoInvitacionFirma.Firmada => Respuestas.Error("Este documento ya se firmó con este enlace.", 409),
        EstadoInvitacionFirma.Vencida => Respuestas.Error("La invitación venció. Pida que se la reenvíen.", 409),
        _ => Respuestas.Error("La invitación ya no está disponible.", 409),
    };

    private static async Task<IResult> Ver(string token, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (x!.AbiertaEn is null) { x.AbiertaEn = reloj.GetUtcNow(); await db.SaveChangesAsync(ct); }
        var v = await db.Versiones.AsNoTracking().FirstAsync(y => y.DocumentoId == x.DocumentoId && y.Numero == x.VersionNumero, ct);
        var solicitante = await db.Usuarios.AsNoTracking().Where(u => u.Id == x.CreadoPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        return Results.Ok(new FirmaExternaPublicaDto(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "", doc!.Codigo, doc.Titulo, x.VersionNumero,
            v.NombreArchivo, v.Tamano, x.HuellaDocumento, x.Nombre, Enmascarar(x.Correo), x.Metodo, x.Estado.ToString(), x.VenceEn, x.Mensaje, solicitante, x.ResueltaEn,
            x.CodigoVenceEn > reloj.GetUtcNow()));
    }

    private static async Task<IResult> Archivo(string token, SgdiDbContext db, VersionesFirmadas versiones, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (x!.Estado is not (EstadoInvitacionFirma.Pendiente or EstadoInvitacionFirma.Firmada)) return Pendiente(x, doc!)!;
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(y => y.DocumentoId == x.DocumentoId && y.Numero == x.VersionNumero && y.DestruidaEn == null, ct);
        if (v is null) return Respuestas.Error("La versión ya no está disponible.", 410);
        var bytes = await versiones.LeerAsync(v, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "firma_externa.descarga", Descripcion: $"{x.Nombre} abrió {doc!.Codigo} v{v.Numero} desde su invitación a firmar.",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
        return Results.File(bytes, v.TipoContenido, v.NombreArchivo);
    }

    private static async Task<IResult> EnviarCodigo(string token, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (Pendiente(x!, doc!) is { } p) return p;
        if (x!.Metodo != "codigo") return Respuestas.Error("Esta invitación se firma con Firma Digital.", 409);
        var ahora = reloj.GetUtcNow();
        if (x.CodigosEnviados >= MaximoCodigos) return Respuestas.Error("Se enviaron demasiados códigos. Pida que le reenvíen la invitación.", 429);
        if (x.CodigoVenceEn is { } vence && vence - ahora > TimeSpan.FromMinutes(14)) return Respuestas.Error("Espere un minuto antes de pedir otro código.", 429);
        var codigo = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
        x.CodigoHuella = HuellaCodigo(x.Id, codigo); x.CodigoVenceEn = ahora.AddMinutes(15); x.CodigosEnviados++; x.Intentos = 0;
        await db.SaveChangesAsync(ct);
        await PortalCiudadanoApi.EnviarAsync(http.RequestServices, x.Correo, x.Nombre, $"Código para firmar {doc!.Codigo}", "Su código para firmar",
            $"Use este código para firmar «{doc.Titulo}» ({doc.Codigo}).", codigo, null, ct, "firma_externa.codigo");
        return Results.Ok(new { enviado = true, correo = Enmascarar(x.Correo) });
    }

    private static async Task<IResult> Firmar(string token, SolicitudFirmarExterna s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (Pendiente(x!, doc!) is { } p) return p;
        if (x!.Metodo != "codigo") return Respuestas.Error("Esta invitación se firma con Firma Digital.", 409);
        if (!s.Acepto) return Respuestas.Validacion("acepto", "Confirme que leyó el documento y que lo firma.");
        if (string.IsNullOrWhiteSpace(s.Nombre) || s.Nombre.Trim().Length < 5) return Respuestas.Validacion("nombre", "Escriba su nombre completo.");
        var ahora = reloj.GetUtcNow();
        if (x.CodigoHuella is null || x.CodigoVenceEn < ahora) return Respuestas.Validacion("codigo", "Pida un código nuevo: el anterior venció.");
        if (x.Intentos >= MaximoIntentos) return Respuestas.Error("Demasiados intentos con un código incorrecto. Pida un código nuevo.", 429);
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(HuellaCodigo(x.Id, s.Codigo)), Encoding.ASCII.GetBytes(x.CodigoHuella)))
        {
            x.Intentos++;
            await db.SaveChangesAsync(ct);
            return Respuestas.Validacion("codigo", "El código no es correcto.");
        }
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(y => y.DocumentoId == x.DocumentoId && y.Numero == x.VersionNumero && y.DestruidaEn == null, ct);
        if (v is null) return Respuestas.Error("La versión ya no está disponible.", 410);
        x.Estado = EstadoInvitacionFirma.Firmada; x.ResueltaEn = ahora; x.NombreFirma = s.Nombre.Trim(); x.CodigoHuella = null;
        x.Ip = http.Connection.RemoteIpAddress?.ToString();
        var agente = http.Request.Headers.UserAgent.ToString();
        x.Agente = agente.Length > 300 ? agente[..300] : agente;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_externa.firmada", Severidad: SeveridadEvento.Media,
            Descripcion: $"{x.NombreFirma} firmó electrónicamente {doc!.Codigo} v{x.VersionNumero} (correo verificado {Enmascarar(x.Correo)}).",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString(), Detalle: new { invitacion = x.Id, huella = x.HuellaDocumento, ip = x.Ip }), ct);
        if (x.SobreId is null)
            await avisos.AUsuariosAsync([x.CreadoPorId], new Aviso("firma_externa.firmada", $"{x.Nombre} firmó {doc.Codigo}",
                $"Firmó «{doc.Titulo}» con código por correo. La constancia está en la ficha del documento.", $"/documentos/{doc.Id}"), null, ct);
        else await SobresFirmaApi.TrasResolverAsync(http.RequestServices, db, x, ct);
        return Results.Ok(new { estado = x.Estado.ToString() });
    }

    private static async Task<IResult> Rechazar(string token, SolicitudRechazarExterna s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ServicioNotificaciones avisos,
        TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (Pendiente(x!, doc!) is { } p) return p;
        x!.Estado = EstadoInvitacionFirma.Rechazada; x.ResueltaEn = reloj.GetUtcNow(); x.MotivoRechazo = s.Motivo.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_externa.rechazada", Descripcion: $"{x.Nombre} no firmó {doc!.Codigo}: {x.MotivoRechazo}",
            EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
        if (x.SobreId is null)
            await avisos.AUsuariosAsync([x.CreadoPorId], new Aviso("firma_externa.rechazada", $"{x.Nombre} no firmó {doc.Codigo}", $"Motivo: {x.MotivoRechazo}",
                $"/documentos/{doc.Id}"), null, ct);
        else await SobresFirmaApi.TrasResolverAsync(http.RequestServices, db, x, ct);
        return Results.Ok(new { estado = x.Estado.ToString() });
    }

    /// <summary>Firma Digital con RÚBRICA: se crea el trámite (la primera vez) con la cédula invitada y se devuelve el enlace de firma.</summary>
    private static async Task<IResult> Rubrica(string token, SgdiDbContext db, ClienteRubrica rubrica, VersionesFirmadas versiones, IServicioParametros parametros,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (x, doc, error) = await PorTokenAsync(token, db, reloj, ct);
        if (error is not null) return error;
        if (Pendiente(x!, doc!) is { } p) return p;
        if (x!.Metodo != "rubrica" || x.Identificacion is null) return Respuestas.Error("Esta invitación se firma con código por correo.", 409);
        if (!rubrica.FirmaConfigurada || !await parametros.BooleanoAsync(ClavesParametro.RubricaFirma, false, ct))
            return Respuestas.Error("La Firma Digital no está disponible en este momento. Avise a quien le invitó.", 503);
        var ultima = await db.Versiones.AsNoTracking().Where(y => y.DocumentoId == x.DocumentoId && y.DestruidaEn == null).MaxAsync(y => y.Numero, ct);
        if (ultima != x.VersionNumero) return Respuestas.Error("El documento cambió después de la invitación. Pida que le envíen una nueva.", 409);
        try
        {
            var s = x.FirmaRubricaId is { } fr ? await db.FirmasRubrica.FirstOrDefaultAsync(y => y.Id == fr && y.Estado == EstadoFirmaRubrica.Pendiente, ct) : null;
            if (s is null)
            {
                var v = await db.Versiones.AsNoTracking().FirstAsync(y => y.DocumentoId == x.DocumentoId && y.Numero == x.VersionNumero, ct);
                var pdf = await versiones.LeerAsync(v, ct);
                s = new SolicitudFirmaRubrica
                {
                    DocumentoId = x.DocumentoId, VersionNumero = x.VersionNumero, UsuarioId = x.CreadoPorId, Identificacion = x.Identificacion, Calidad = "Firma",
                    ReferenciaExterna = "", HuellaOriginal = ClienteRubrica.Sha256(pdf), CreadoEn = reloj.GetUtcNow(), Externa = true,
                };
                s.ReferenciaExterna = $"sgdi-{s.Id:N}";
                db.FirmasRubrica.Add(s);
                x.FirmaRubricaId = s.Id;
                await db.SaveChangesAsync(ct);
                var paquete = await rubrica.CrearPaqueteAsync($"Firma · {doc!.Codigo} · {doc.Titulo}", s.ReferenciaExterna, x.Identificacion, pdf, v.NombreArchivo, null, ct);
                s.Codigo = paquete.Codigo;
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_externa.rubrica",
                    Descripcion: $"{x.Nombre} inició la Firma Digital de {doc.Codigo} ({paquete.Codigo}).", EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
            }
            var enlace = await rubrica.EnlaceAsync(s.Codigo!, s.Identificacion, 2, ct);
            return Results.Ok(new { url = enlace.UrlFirma });
        }
        catch (RubricaException ex) { return Respuestas.Error(ex.Message, ex.Estado); }
    }

    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
