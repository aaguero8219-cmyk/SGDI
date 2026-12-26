using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Integraciones;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record DatosBuzon([Required, MaxLength(120)] string Nombre, [Required, MaxLength(200)] string Servidor, [Range(1, 65535)] int Puerto, bool Ssl,
    [Required, MaxLength(254)] string Usuario, [MaxLength(500)] string? Contrasena, [MaxLength(200)] string? Carpeta, [MaxLength(200)] string? CarpetaCapturados,
    Guid ResponsableId, [Required, MaxLength(10)] string NivelAcceso, [Required, MaxLength(60)] string Serie, [MaxLength(60)] string? TipoDocumental,
    bool ArchivarPorNumero, [MaxLength(1000)] string? Remitentes, bool Activo);

/// <summary>
/// Buzones de captura automática: cada 10 minutos se leen los mensajes nuevos por IMAP y se registran como documentos (el
/// mensaje original con sus adjuntos), en el expediente cuyo número aparece en el asunto o el cuerpo o, si no, sueltos en la
/// serie del buzón. Lo urgente (amparos, notificaciones judiciales, requerimientos con plazo) se marca y se avisa de inmediato.
/// </summary>
public static partial class BuzonesCapturaApi
{
    private const string Proposito = "Sgdi.Buzones.v1";
    private const int PorRevision = 20;

    [GeneratedRegex(@"\b[A-Z]{2,10}-\d{4}-\d{3,8}\b")]
    private static partial Regex NumeroExpediente();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/buzones").WithTags("Integraciones").RequierePermiso(Permisos.IntegracionesGestionar);
        g.MapGet("", Listar);
        g.MapPost("", Crear);
        g.MapPut("/{id:guid}", Editar);
        g.MapDelete("/{id:guid}", Quitar);
        g.MapPost("/{id:guid}/revisar", RevisarAhora);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.BuzonesCaptura.AsNoTracking().OrderBy(b => b.Nombre).Select(b => new
        {
            b.Id, b.Nombre, b.Servidor, b.Puerto, b.Ssl, b.Usuario, b.Carpeta, b.CarpetaCapturados, b.ResponsableId,
            responsable = db.Usuarios.Where(u => u.Id == b.ResponsableId).Select(u => u.NombreCompleto).FirstOrDefault(),
            b.NivelAcceso, b.Serie, b.TipoDocumental, b.ArchivarPorNumero, b.Remitentes, b.Activo, b.UltimaRevision, b.UltimoError, b.Capturados,
        }).ToListAsync(ct));

    private static async Task<string?> ValidarAsync(DatosBuzon s, SgdiDbContext db, CancellationToken ct)
    {
        if (!await db.Usuarios.AnyAsync(u => u.Id == s.ResponsableId && u.Activo, ct)) return "La persona responsable no existe o está inactiva.";
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct)) return "Nivel de acceso no válido.";
        if (!await db.Clasificacion.AnyAsync(n => n.Codigo == s.Serie && n.Activo && n.Tipo != Sgdi.Dominio.Archivo.TipoNodoClasificacion.Seccion, ct)) return "La serie no existe.";
        return null;
    }

    private static async Task<IResult> Crear(DatosBuzon s, SgdiDbContext db, IDataProtectionProvider proteccion, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, ct) is { } e) return Respuestas.Error(e);
        if (string.IsNullOrWhiteSpace(s.Contrasena)) return Respuestas.Validacion("contrasena", "Indique la contraseña (o contraseña de aplicación) del buzón.");
        var b = new BuzonCaptura
        {
            Nombre = s.Nombre.Trim(), Servidor = s.Servidor.Trim(), Usuario = s.Usuario.Trim(), ContrasenaCifrada = proteccion.CreateProtector(Proposito).Protect(s.Contrasena),
            NivelAcceso = s.NivelAcceso, Serie = s.Serie, CreadoEn = reloj.GetUtcNow(),
        };
        Aplicar(b, s);
        db.BuzonesCaptura.Add(b);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "buzon.alta", Severidad: SeveridadEvento.Media,
            Descripcion: $"Alta del buzón de captura «{b.Nombre}» ({b.Usuario}).", EntidadTipo: "BuzonCaptura", EntidadId: b.Id.ToString()), ct);
        return Results.Ok(new { b.Id });
    }

    private static void Aplicar(BuzonCaptura b, DatosBuzon s)
    {
        b.Nombre = s.Nombre.Trim(); b.Servidor = s.Servidor.Trim(); b.Puerto = s.Puerto; b.Ssl = s.Ssl; b.Usuario = s.Usuario.Trim();
        b.Carpeta = string.IsNullOrWhiteSpace(s.Carpeta) ? "INBOX" : s.Carpeta.Trim();
        b.CarpetaCapturados = string.IsNullOrWhiteSpace(s.CarpetaCapturados) ? null : s.CarpetaCapturados.Trim();
        b.ResponsableId = s.ResponsableId; b.NivelAcceso = s.NivelAcceso; b.Serie = s.Serie; b.TipoDocumental = string.IsNullOrWhiteSpace(s.TipoDocumental) ? null : s.TipoDocumental;
        b.ArchivarPorNumero = s.ArchivarPorNumero; b.Remitentes = string.IsNullOrWhiteSpace(s.Remitentes) ? null : s.Remitentes.Trim(); b.Activo = s.Activo;
    }

    private static async Task<IResult> Editar(Guid id, DatosBuzon s, SgdiDbContext db, IDataProtectionProvider proteccion, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var b = await db.BuzonesCaptura.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return Results.NotFound();
        if (await ValidarAsync(s, db, ct) is { } e) return Respuestas.Error(e);
        Aplicar(b, s);
        if (!string.IsNullOrWhiteSpace(s.Contrasena)) b.ContrasenaCifrada = proteccion.CreateProtector(Proposito).Protect(s.Contrasena);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "buzon.cambio", Descripcion: $"Cambio del buzón de captura «{b.Nombre}».",
            EntidadTipo: "BuzonCaptura", EntidadId: b.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Quitar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var b = await db.BuzonesCaptura.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return Results.NotFound();
        db.BuzonesCaptura.Remove(b);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "buzon.baja", Severidad: SeveridadEvento.Media,
            Descripcion: $"Baja del buzón de captura «{b.Nombre}».", EntidadTipo: "BuzonCaptura", EntidadId: b.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RevisarAhora(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var b = await db.BuzonesCaptura.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (b is null) return Results.NotFound();
        var n = await RevisarBuzonAsync(http.RequestServices, b, ct);
        return b.UltimoError is null ? Results.Ok(new { capturados = n }) : Respuestas.Error(b.UltimoError, 502);
    }

    /// <summary>Revisa los buzones activos que no se revisaron en los últimos 5 minutos. Lo llama la tarea periódica.</summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var limite = sp.GetRequiredService<TimeProvider>().GetUtcNow().AddMinutes(-5);
        var buzones = await db.BuzonesCaptura.Where(b => b.Activo && (b.UltimaRevision == null || b.UltimaRevision < limite)).ToListAsync(ct);
        foreach (var b in buzones) await RevisarBuzonAsync(sp, b, ct);
    }

    internal static bool RemitentePermitido(string? lista, string? correo)
    {
        if (string.IsNullOrWhiteSpace(lista)) return true;
        if (string.IsNullOrWhiteSpace(correo)) return false;
        var c = correo.Trim().ToLowerInvariant();
        return lista.Split([',', ';', ' ', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant().TrimStart('@'))
            .Any(x => x.Contains('@') ? c == x : c.EndsWith("@" + x, StringComparison.Ordinal) || c.EndsWith("." + x, StringComparison.Ordinal));
    }

    private static async Task<int> RevisarBuzonAsync(IServiceProvider sp, BuzonCaptura b, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("BuzonesCaptura");
        var acceso = sp.GetRequiredService<ControlAccesoDocumentos>();
        var capturados = new List<string>();
        var urgentes = new List<(Guid Id, string Codigo, string Motivo)>();
        b.UltimaRevision = reloj.GetUtcNow();
        b.UltimoError = null;
        try
        {
            var contrasena = sp.GetRequiredService<IDataProtectionProvider>().CreateProtector(Proposito).Unprotect(b.ContrasenaCifrada);
            using var imap = new ImapClient { Timeout = 60_000 };
            await imap.ConnectAsync(b.Servidor, b.Puerto, b.Ssl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, ct);
            await imap.AuthenticateAsync(b.Usuario, contrasena, ct);
            var carpeta = string.Equals(b.Carpeta, "INBOX", StringComparison.OrdinalIgnoreCase) ? imap.Inbox : await imap.GetFolderAsync(b.Carpeta, ct);
            await carpeta.OpenAsync(FolderAccess.ReadWrite, ct);
            IMailFolder? destino = null;
            if (b.CarpetaCapturados is { } nombreDestino)
            {
                var raiz = imap.GetFolder(imap.PersonalNamespaces[0]);
                try { destino = await raiz.GetSubfolderAsync(nombreDestino, ct); }
                catch (FolderNotFoundException) { destino = await raiz.CreateAsync(nombreDestino, true, ct); }
            }
            var sol = await acceso.SolicitanteAsync(b.ResponsableId, ct);
            foreach (var uid in (await carpeta.SearchAsync(SearchQuery.NotSeen, ct)).Take(PorRevision))
            {
                var msg = await carpeta.GetMessageAsync(uid, ct);
                var de = msg.From.Mailboxes.FirstOrDefault()?.Address;
                string? resultado;
                if (!RemitentePermitido(b.Remitentes, de)) resultado = $"remitente {de} no autorizado";
                else
                {
                    byte[] bytes;
                    using (var ms = new MemoryStream()) { await msg.WriteToAsync(ms, ct); bytes = ms.ToArray(); }
                    Guid? expedienteId = null;
                    if (b.ArchivarPorNumero)
                    {
                        var numeros = NumeroExpediente().Matches($"{msg.Subject}\n{(msg.TextBody is { Length: > 8000 } tb ? tb[..8000] : msg.TextBody)}")
                            .Select(x => x.Value).Distinct().Take(10).ToList();
                        if (numeros.Count > 0)
                            foreach (var cand in await db.Expedientes.AsNoTracking().Where(e => numeros.Contains(e.Codigo) && e.Estado == EstadoExpediente.Abierto).Select(e => e.Id).ToListAsync(ct))
                                if (await acceso.NivelExpedienteAsync(sol.SinPrestamos(), cand, ct) >= NivelPermiso.Editar) { expedienteId = cand; break; }
                    }
                    Documento? creado = null;
                    var datos = new DatosCaptura(expedienteId, expedienteId is null ? b.Serie : null, b.NivelAcceso, b.TipoDocumental);
                    IResult r;
                    try
                    {
                        r = await CapturaCorreoApi.CapturarAsync(bytes, $"correo-{uid.Id}.eml", datos, sol, db, acceso, sp.GetRequiredService<ServicioConsecutivos>(),
                            sp.GetRequiredService<ServicioAlmacenamiento>(), sp.GetRequiredService<IServicioParametros>(), bitacora,
                            sp.GetRequiredService<ServicioProductor>(), d => creado = d, ct);
                    }
                    catch (ArchivoInfectadoException ex) { r = Respuestas.Error(ex.Message, 422); db.ChangeTracker.Clear(); }
                    if (creado is not null)
                    {
                        capturados.Add(creado.Codigo);
                        var (urgente, motivo) = ClasificadorUrgencia.Evaluar(msg.Subject, msg.TextBody);
                        if (urgente)
                        {
                            var doc = await db.Documentos.FirstAsync(x => x.Id == creado.Id, ct);
                            doc.PalabrasClave = string.Join(", ", new[] { doc.PalabrasClave, "urgente" }.Where(x => !string.IsNullOrWhiteSpace(x)));
                            await db.SaveChangesAsync(ct);
                            urgentes.Add((creado.Id, creado.Codigo, motivo!));
                        }
                        resultado = null;
                    }
                    else resultado = r is IStatusCodeHttpResult { StatusCode: 409 } ? null : Mensaje(r);
                }
                await carpeta.AddFlagsAsync(uid, MessageFlags.Seen, true, ct);
                if (destino is not null && resultado is null) await carpeta.MoveToAsync(uid, destino, ct);
                if (resultado is not null)
                {
                    log.LogWarning("Buzón {Buzon}: no se capturó el mensaje {Uid}: {Motivo}", b.Nombre, uid.Id, resultado);
                    await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "buzon.omitido", ResultadoEvento.Fallo,
                        Descripcion: $"Buzón «{b.Nombre}»: no se capturó «{msg.Subject}» de {de}: {resultado}.", EntidadTipo: "BuzonCaptura", EntidadId: b.Id.ToString()), ct);
                }
            }
            await imap.DisconnectAsync(true, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "No se pudo revisar el buzón {Buzon}.", b.Nombre);
            b.UltimoError = (ex is AuthenticationException ? "El servidor rechazó el usuario o la contraseña." : ex.Message) is var m && m.Length > 500 ? m[..500] : m;
        }
        b.Capturados += capturados.Count;
        if (db.Entry(b).State == EntityState.Detached) db.Attach(b).State = EntityState.Modified;
        await db.SaveChangesAsync(ct);
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        foreach (var u in urgentes)
            await avisos.AUsuariosAsync([b.ResponsableId], new Aviso("correo.urgente", $"Correo urgente: {u.Codigo}", $"{u.Motivo}. Llegó al buzón «{b.Nombre}».", $"/documentos/{u.Id}"), null, ct);
        if (capturados.Count > urgentes.Count)
            await avisos.AUsuariosAsync([b.ResponsableId], new Aviso("correo.capturado", $"{capturados.Count} correo(s) capturados de «{b.Nombre}»",
                string.Join(", ", capturados.Take(10)) + (capturados.Count > 10 ? "…" : ""), "/buscar"), null, ct);
        return capturados.Count;
    }

    private static string Mensaje(IResult r)
    {
        var v = (r as IValueHttpResult)?.Value;
        if (v is null) return "no se pudo registrar";
        var json = JsonSerializer.Serialize(v);
        try
        {
            using var d = JsonDocument.Parse(json);
            if (d.RootElement.TryGetProperty("detail", out var det) && det.GetString() is { Length: > 0 } t) return t;
            if (d.RootElement.TryGetProperty("title", out var tit) && tit.GetString() is { Length: > 0 } t2) return t2;
        }
        catch (JsonException) { }
        return json.Length > 300 ? json[..300] : json;
    }
}
