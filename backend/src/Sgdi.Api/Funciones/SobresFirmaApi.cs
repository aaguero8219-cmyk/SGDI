using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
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

public sealed record FirmanteSobre([MaxLength(200)] string? Nombre, [MaxLength(254)] string? Correo, [MaxLength(30)] string? Identificacion, Guid? UsuarioId);
public sealed record SolicitudSobreFirma([MaxLength(200)] string? Titulo, [MaxLength(1000)] string? Mensaje, bool EnOrden, [Range(1, 30)] int Dias,
    [Range(0, 15)] int RecordatorioDias, IReadOnlyList<FirmanteSobre> Firmantes);
public sealed record FirmanteSobreDto(Guid Id, int Orden, string Nombre, string Correo, bool Interno, string Estado, bool Enviada, DateTimeOffset? EnviadaEn,
    DateTimeOffset? AbiertaEn, DateTimeOffset? ResueltaEn, string? MotivoRechazo, int Recordatorios);
public sealed record SobreFirmaDto(Guid Id, string Titulo, string? Mensaje, int VersionNumero, bool EnOrden, int RecordatorioDias, string Estado,
    DateTimeOffset CreadoEn, DateTimeOffset VenceEn, DateTimeOffset? ResueltoEn, string? CreadoPor, IReadOnlyList<FirmanteSobreDto> Firmantes);

/// <summary>
/// Sobres de firma: un documento que firman varias personas, de la institución o externas, con código de un solo uso por
/// correo; en orden (cada quien recibe su enlace cuando firmó el anterior) o todas a la vez. Se recuerda a quien no ha firmado
/// y al final queda una constancia única con la evidencia de todas las firmas.
/// </summary>
public static class SobresFirmaApi
{
    private const int MaximoFirmantes = 10;
    private static readonly string[] Encabezados = ["#", "Firmante", "Correo verificado", "Fecha y hora", "IP · navegador"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/documentos/{id:guid}/sobres-firma", Crear).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/documentos/{id:guid}/sobres-firma", DelDocumento).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapPost("/api/sobres-firma/{sid:guid}/cancelar", Cancelar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/sobres-firma/{sid:guid}/constancia", Constancia).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosVer);
    }

    private static async Task<(Documento? Doc, IResult? Error)> EditableAsync(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return (null, await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct));
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return (null, await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct));
        return (doc, null);
    }

    private static async Task<IResult> Crear(Guid id, SolicitudSobreFirma s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, VersionesFirmadas versiones, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var (doc, error) = await EditableAsync(id, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (doc!.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se piden firmas sobre documentos vigentes.", 409);
        if (s.Firmantes is null || s.Firmantes.Count < 2) return Respuestas.Validacion("firmantes", "Un sobre lleva al menos dos firmantes (para uno solo, use «Invitar a firmar»).");
        if (s.Firmantes.Count > MaximoFirmantes) return Respuestas.Validacion("firmantes", $"Un sobre admite hasta {MaximoFirmantes} firmantes.");
        var ids = s.Firmantes.Where(f => f.UsuarioId is not null).Select(f => f.UsuarioId!.Value).ToList();
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Activo).ToDictionaryAsync(u => u.Id, ct);
        var lista = new List<(string Nombre, string Correo, string? Cedula, Guid? Usuario)>();
        for (var i = 0; i < s.Firmantes.Count; i++)
        {
            var f = s.Firmantes[i];
            if (f.UsuarioId is { } uid)
            {
                if (!usuarios.TryGetValue(uid, out var u)) return Respuestas.Validacion($"firmantes[{i}]", "La persona no existe o está inactiva.");
                lista.Add((u.NombreCompleto, u.Correo.Trim().ToLowerInvariant(), u.Identificacion, u.Id));
                continue;
            }
            var correo = f.Correo?.Trim().ToLowerInvariant() ?? "";
            if (string.IsNullOrWhiteSpace(f.Nombre) || f.Nombre.Trim().Length < 3) return Respuestas.Validacion($"firmantes[{i}]", "Escriba el nombre de cada firmante.");
            if (!new EmailAddressAttribute().IsValid(correo) || correo.Length == 0) return Respuestas.Validacion($"firmantes[{i}]", $"El correo de {f.Nombre.Trim()} no es válido.");
            lista.Add((f.Nombre.Trim(), correo, Identificaciones.Normalizar(f.Identificacion), null));
        }
        if (lista.Select(x => x.Correo).Distinct().Count() != lista.Count) return Respuestas.Validacion("firmantes", "Hay firmantes repetidos (mismo correo).");
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (v is null) return Respuestas.NoEncontrado("La versión");
        var bytes = await versiones.LeerAsync(v, ct);
        var ahora = reloj.GetUtcNow();
        var yo = http.User.IdObligatorio();
        var sobre = new SobreFirma
        {
            DocumentoId = id, VersionNumero = v.Numero, Titulo = string.IsNullOrWhiteSpace(s.Titulo) ? doc.Titulo : s.Titulo.Trim(), Mensaje = Vacio(s.Mensaje),
            EnOrden = s.EnOrden, RecordatorioDias = s.RecordatorioDias, VenceEn = ahora.AddDays(s.Dias), HuellaDocumento = Convert.ToHexString(SHA256.HashData(bytes)),
            CreadoPorId = yo, CreadoEn = ahora,
        };
        db.SobresFirma.Add(sobre);
        for (var i = 0; i < lista.Count; i++)
        {
            var (nombre, correo, cedula, usuario) = lista[i];
            db.InvitacionesFirma.Add(new InvitacionFirma
            {
                DocumentoId = id, VersionNumero = v.Numero, Nombre = nombre, Correo = correo, Identificacion = cedula, Mensaje = sobre.Mensaje, Metodo = "codigo",
                // Un token que nadie conoce hasta que le toque: al activarse se genera el real.
                TokenHuella = FirmaExternaApi.Huella(FirmaExternaApi.NuevoToken()), VenceEn = sobre.VenceEn, HuellaDocumento = sobre.HuellaDocumento,
                CreadoPorId = yo, CreadoEn = ahora, SobreId = sobre.Id, Orden = s.EnOrden ? i + 1 : 1, UsuarioId = usuario, Enviada = false,
            });
        }
        await db.SaveChangesAsync(ct);
        var enviados = await ActivarAsync(http.RequestServices, db, sobre, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_sobre.creado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Sobre de firma de {doc.Codigo} v{v.Numero} para {lista.Count} firmantes ({(s.EnOrden ? "en orden" : "a la vez")}).",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { sobre = sobre.Id, huella = sobre.HuellaDocumento, firmantes = lista.Select(x => FirmaExternaApi.Enmascarar(x.Correo)) }), ct);
        return Results.Ok(new { sobre.Id, enviados });
    }

    /// <summary>Envía el enlace a quienes les toca ahora (todos, o el turno más bajo pendiente si es en orden).</summary>
    internal static async Task<int> ActivarAsync(IServiceProvider sp, SgdiDbContext db, SobreFirma sobre, CancellationToken ct)
    {
        if (sobre.Estado != EstadoSobreFirma.EnCurso) return 0;
        var todas = await db.InvitacionesFirma.Where(x => x.SobreId == sobre.Id).ToListAsync(ct);
        var pendientes = todas.Where(x => x.Estado == EstadoInvitacionFirma.Pendiente).ToList();
        if (pendientes.Count == 0) return 0;
        var turno = pendientes.Min(x => x.Orden);
        var ahora = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        var nuevas = pendientes.Where(x => x.Orden == turno && !x.Enviada).ToList();
        var tokens = new Dictionary<Guid, string>();
        foreach (var x in nuevas)
        {
            var token = FirmaExternaApi.NuevoToken();
            tokens[x.Id] = token;
            x.TokenHuella = FirmaExternaApi.Huella(token); x.Enviada = true; x.EnviadaEn = ahora;
        }
        await db.SaveChangesAsync(ct);
        if (nuevas.Count == 0) return 0;
        var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == sobre.DocumentoId, ct);
        var solicitante = await db.Usuarios.AsNoTracking().Where(u => u.Id == sobre.CreadoPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        foreach (var x in nuevas) await FirmaExternaApi.EnviarInvitacionAsync(sp, x, doc, tokens[x.Id], solicitante, ct);
        var internos = nuevas.Where(x => x.UsuarioId is not null).Select(x => x.UsuarioId!.Value).ToList();
        if (internos.Count > 0)
            await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync(internos, new Aviso("firma_sobre.turno", $"Documento para firmar: {doc.Codigo}",
                $"{solicitante ?? "Alguien"} le pidió firmar «{doc.Titulo}». El enlace llegó a su correo.", $"/documentos/{doc.Id}"), null, ct);
        return nuevas.Count;
    }

    /// <summary>Tras la firma o el rechazo de un firmante: avanza el turno, o cierra el sobre y avisa a quien lo creó.</summary>
    internal static async Task TrasResolverAsync(IServiceProvider sp, SgdiDbContext db, InvitacionFirma x, CancellationToken ct)
    {
        var sobre = await db.SobresFirma.FirstOrDefaultAsync(s => s.Id == x.SobreId, ct);
        if (sobre is null || sobre.Estado != EstadoSobreFirma.EnCurso) return;
        var ahora = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == sobre.DocumentoId, ct);
        if (x.Estado == EstadoInvitacionFirma.Rechazada)
        {
            sobre.Estado = EstadoSobreFirma.Rechazado; sobre.ResueltoEn = ahora;
            await CerrarPendientesAsync(db, sobre, EstadoInvitacionFirma.Cancelada, ahora, ct);
            await avisos.AUsuariosAsync([sobre.CreadoPorId], new Aviso("firma_externa.rechazada", $"{x.Nombre} no firmó {doc.Codigo}",
                $"El sobre «{sobre.Titulo}» se detuvo. Motivo: {x.MotivoRechazo}", $"/documentos/{doc.Id}"), null, ct);
            return;
        }
        var faltan = await db.InvitacionesFirma.CountAsync(i => i.SobreId == sobre.Id && i.Estado == EstadoInvitacionFirma.Pendiente, ct);
        if (faltan == 0)
        {
            sobre.Estado = EstadoSobreFirma.Completado; sobre.ResueltoEn = ahora;
            await db.SaveChangesAsync(ct);
            await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_sobre.completado", Severidad: SeveridadEvento.Media,
                Descripcion: $"Todas las personas firmaron {doc.Codigo} (sobre «{sobre.Titulo}»).", EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
                Detalle: new { sobre = sobre.Id, huella = sobre.HuellaDocumento }), ct);
            await avisos.AUsuariosAsync([sobre.CreadoPorId], new Aviso("firma_externa.firmada", $"Todos firmaron {doc.Codigo}",
                $"El sobre «{sobre.Titulo}» está completo. La constancia está en la ficha del documento.", $"/documentos/{doc.Id}"), null, ct);
            return;
        }
        await ActivarAsync(sp, db, sobre, ct);
    }

    private static async Task CerrarPendientesAsync(SgdiDbContext db, SobreFirma sobre, EstadoInvitacionFirma estado, DateTimeOffset ahora, CancellationToken ct)
    {
        foreach (var i in await db.InvitacionesFirma.Where(i => i.SobreId == sobre.Id && i.Estado == EstadoInvitacionFirma.Pendiente).ToListAsync(ct))
        { i.Estado = estado; i.ResueltaEn = ahora; i.CodigoHuella = null; }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Revisión periódica: vence los sobres cuyo plazo pasó y recuerda a quien tiene su enlace y no ha firmado. El recordatorio
    /// lleva un enlace nuevo (el del correo anterior deja de servir) para no tener que guardar enlaces en claro.
    /// </summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var ahora = sp.GetRequiredService<TimeProvider>().GetUtcNow();
        foreach (var s in await db.SobresFirma.Where(s => s.Estado == EstadoSobreFirma.EnCurso && s.VenceEn < ahora).ToListAsync(ct))
        {
            s.Estado = EstadoSobreFirma.Vencido; s.ResueltoEn = ahora;
            await CerrarPendientesAsync(db, s, EstadoInvitacionFirma.Vencida, ahora, ct);
            await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([s.CreadoPorId], new Aviso("firma_externa.rechazada",
                $"Venció el sobre «{s.Titulo}»", "No todas las personas firmaron a tiempo.", $"/documentos/{s.DocumentoId}"), null, ct);
        }
        var sobres = await db.SobresFirma.AsNoTracking().Where(s => s.Estado == EstadoSobreFirma.EnCurso && s.RecordatorioDias > 0).ToListAsync(ct);
        foreach (var s in sobres)
        {
            var limite = ahora.AddDays(-s.RecordatorioDias);
            var porRecordar = await db.InvitacionesFirma.Where(i => i.SobreId == s.Id && i.Estado == EstadoInvitacionFirma.Pendiente && i.Enviada
                && (i.UltimoRecordatorio ?? i.EnviadaEn ?? i.CreadoEn) < limite).ToListAsync(ct);
            if (porRecordar.Count == 0) continue;
            var doc = await db.Documentos.AsNoTracking().FirstAsync(d => d.Id == s.DocumentoId, ct);
            var solicitante = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.CreadoPorId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
            foreach (var i in porRecordar)
            {
                var token = FirmaExternaApi.NuevoToken();
                i.TokenHuella = FirmaExternaApi.Huella(token); i.CodigoHuella = null; i.Intentos = 0; i.CodigosEnviados = 0;
                i.UltimoRecordatorio = ahora; i.Recordatorios++;
                await db.SaveChangesAsync(ct);
                await FirmaExternaApi.EnviarInvitacionAsync(sp, i, doc, token, solicitante, ct, recordatorio: true);
            }
        }
    }

    private static async Task<IResult> DelDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(d => d.Id == id, ct))
            return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var sobres = await db.SobresFirma.AsNoTracking().Where(s => s.DocumentoId == id).OrderByDescending(s => s.CreadoEn).Take(30).ToListAsync(ct);
        var ids = sobres.Select(s => s.Id).ToList();
        var firmantes = await db.InvitacionesFirma.AsNoTracking().Where(i => i.SobreId != null && ids.Contains(i.SobreId.Value)).ToListAsync(ct);
        var personas = sobres.Select(s => s.CreadoPorId).Distinct().ToList();
        var nombres = await db.Usuarios.AsNoTracking().Where(u => personas.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(sobres.Select(s => Dto(s, nombres.GetValueOrDefault(s.CreadoPorId), firmantes.Where(f => f.SobreId == s.Id))));
    }

    private static SobreFirmaDto Dto(SobreFirma s, string? creador, IEnumerable<InvitacionFirma> firmantes)
        => new(s.Id, s.Titulo, s.Mensaje, s.VersionNumero, s.EnOrden, s.RecordatorioDias, s.Estado.ToString(), s.CreadoEn, s.VenceEn, s.ResueltoEn, creador,
            firmantes.OrderBy(f => f.Orden).ThenBy(f => f.CreadoEn).Select(f => new FirmanteSobreDto(f.Id, f.Orden, f.Nombre, f.Correo, f.UsuarioId is not null,
                f.Estado.ToString(), f.Enviada, f.EnviadaEn, f.AbiertaEn, f.ResueltaEn, f.MotivoRechazo, f.Recordatorios)).ToList());

    private static async Task<IResult> Cancelar(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await db.SobresFirma.FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s is null) return Respuestas.NoEncontrado("El sobre");
        var (_, error) = await EditableAsync(s.DocumentoId, http, db, acceso, bitacora, ct);
        if (error is not null) return error;
        if (s.Estado != EstadoSobreFirma.EnCurso) return Respuestas.Error("El sobre ya no está en curso.", 409);
        var ahora = reloj.GetUtcNow();
        s.Estado = EstadoSobreFirma.Cancelado; s.ResueltoEn = ahora;
        await CerrarPendientesAsync(db, s, EstadoInvitacionFirma.Cancelada, ahora, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_sobre.cancelado", Descripcion: $"Se canceló el sobre de firma «{s.Titulo}».",
            EntidadTipo: "Documento", EntidadId: s.DocumentoId.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Constancia(Guid sid, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        IServicioParametros parametros, CancellationToken ct)
    {
        var s = await db.SobresFirma.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid, ct);
        if (s is null) return Respuestas.NoEncontrado("El sobre");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).FirstOrDefaultAsync(d => d.Id == s.DocumentoId, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", s.DocumentoId, ct);
        if (s.Estado != EstadoSobreFirma.Completado) return Respuestas.Error("La constancia se emite cuando todas las personas firmaron.", 409);
        var firmantes = await db.InvitacionesFirma.AsNoTracking().Where(i => i.SobreId == sid).OrderBy(i => i.ResueltaEn).ToListAsync(ct);
        var pdf = await ConstanciaAsync(parametros, s, doc, firmantes, ct);
        return Results.File(pdf, "application/pdf", $"constancia-sobre-{doc.Codigo}.pdf");
    }

    internal static async Task<byte[]> ConstanciaAsync(IServicioParametros parametros, SobreFirma s, Documento doc, IReadOnlyList<InvitacionFirma> firmantes, CancellationToken ct)
    {
        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var cr = TimeSpan.FromHours(-6);
        return Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9.5f).FontColor("#1f2937"));
            p.Header().PaddingBottom(10).Column(c =>
            {
                if (empresa.Length > 0) c.Item().Text(empresa).FontSize(13).Bold().FontColor(color);
                c.Item().Text("Constancia de firmas electrónicas").FontSize(16).SemiBold();
                c.Item().PaddingTop(6).LineHorizontal(1.2f).LineColor(color);
            });
            p.Content().Column(c =>
            {
                c.Spacing(9);
                c.Item().Text(t =>
                {
                    t.Line($"{doc.Codigo} · {doc.Titulo}").SemiBold();
                    t.Line($"Versión {s.VersionNumero} · sobre «{s.Titulo}» · {(s.EnOrden ? "firmas en orden" : "firmas a la vez")} · creado el {s.CreadoEn.ToOffset(cr):dd/MM/yyyy HH:mm}");
                    t.Span($"Huella SHA-256 del archivo firmado: {s.HuellaDocumento}").FontSize(8.5f);
                });
                c.Item().Text("Cada persona verificó el acceso a su correo con un código de un solo uso y firmó el mismo archivo (misma huella).");
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(18); cd.RelativeColumn(3); cd.RelativeColumn(3); cd.RelativeColumn(2); cd.RelativeColumn(3); });
                    t.Header(h =>
                    {
                        foreach (var e in Encabezados)
                            h.Cell().BorderBottom(1).BorderColor(color).PaddingVertical(4).Text(e).SemiBold();
                    });
                    var n = 1;
                    foreach (var f in firmantes)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text((n++).ToString());
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Column(c2 =>
                        {
                            c2.Item().Text(f.NombreFirma ?? f.Nombre);
                            if (f.Identificacion is not null) c2.Item().Text($"Cédula {f.Identificacion}").FontSize(8).FontColor("#6b7280");
                            if (f.UsuarioId is not null) c2.Item().Text("Persona de la institución").FontSize(8).FontColor("#6b7280");
                        });
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(f.Correo);
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text(f.ResueltaEn is { } r ? r.ToOffset(cr).ToString("dd/MM/yyyy HH:mm:ss") : "—");
                        t.Cell().BorderBottom(0.5f).BorderColor("#e5e7eb").PaddingVertical(4).Text($"{f.Ip ?? "—"} · {Corto(f.Agente)}").FontSize(8);
                    }
                });
                c.Item().PaddingTop(6).Text("Horas de Costa Rica. Firma electrónica simple: no sustituye la Firma Digital certificada (Ley 8454) cuando la normativa la exige.")
                    .FontSize(8).FontColor("#6b7280");
            });
            p.Footer().AlignCenter().Text(t => { t.Span($"Sobre {s.Id} · página ").FontSize(8).FontColor("#9ca3af"); t.CurrentPageNumber().FontSize(8).FontColor("#9ca3af"); });
        })).GeneratePdf();
    }

    private static string Corto(string? agente) => string.IsNullOrEmpty(agente) ? "—" : agente.Length > 60 ? agente[..60] + "…" : agente;
    private static string? Vacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
