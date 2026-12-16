using System.Net;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MimeKit;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>
/// Un correo. <paramref name="IdExterno"/> es la clave de idempotencia: el servicio de envío no duplica un correo que ya recibió
/// con la misma clave (los reintentos son seguros).
/// </summary>
public sealed record MensajeCorreo(string Para, string NombrePara, string Asunto, string Html, string Texto, IReadOnlyList<AdjuntoCorreo>? Adjuntos = null,
    string? IdExterno = null, IReadOnlyList<string>? Etiquetas = null, string? Prioridad = null);

public sealed record AdjuntoCorreo(string Nombre, string TipoContenido, byte[] Datos);

/// <summary>
/// Envío de correo: Correo InnovaSoft (servicio central, recomendado) o SMTP. Lo elige <see cref="SelectorProveedorCorreo"/>.
/// Devuelve el identificador del correo en el proveedor, si lo hay. Lanza <see cref="CorreoRechazadoException"/> ante un rechazo
/// definitivo y <see cref="CorreoLimitadoException"/> si hay que esperar.
/// </summary>
public interface IProveedorCorreo
{
    string Nombre => "SMTP";
    bool Configurado { get; }
    Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct);
}

/// <summary>
/// SMTP con MailKit: <c>Correo:Smtp:Servidor</c>, <c>Puerto</c>, <c>Seguridad</c> (Auto, StartTls, SslOnConnect, Ninguna),
/// <c>Usuario</c>, <c>Contrasena</c> y <c>Remitente</c>.
/// </summary>
public sealed class CorreoSmtp(IConfiguration config) : IProveedorCorreo
{
    private readonly IConfigurationSection _s = config.GetSection("Correo:Smtp");
    public bool Configurado => !string.IsNullOrWhiteSpace(_s["Servidor"]) && !string.IsNullOrWhiteSpace(_s["Remitente"]);

    public async Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(nombreRemitente, _s["Remitente"]!));
        msg.To.Add(new MailboxAddress(m.NombrePara, m.Para));
        msg.Subject = m.Asunto;
        var cuerpo = new BodyBuilder { HtmlBody = m.Html, TextBody = m.Texto };
        foreach (var x in m.Adjuntos ?? []) cuerpo.Attachments.Add(x.Nombre, x.Datos, MimeKit.ContentType.Parse(x.TipoContenido));
        msg.Body = cuerpo.ToMessageBody();
        using var smtp = new SmtpClient { Timeout = 30_000 };
        var seguridad = (_s["Seguridad"] ?? "Auto") switch
        {
            "StartTls" => SecureSocketOptions.StartTls,
            "SslOnConnect" => SecureSocketOptions.SslOnConnect,
            "Ninguna" => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto,
        };
        await smtp.ConnectAsync(_s["Servidor"]!, _s.GetValue("Puerto", 587), seguridad, ct);
        if (!string.IsNullOrWhiteSpace(_s["Usuario"])) await smtp.AuthenticateAsync(_s["Usuario"]!, _s["Contrasena"] ?? "", ct);
        await smtp.SendAsync(FormatOptions.Default, new MailKit.SendRequest(msg), ct);
        await smtp.DisconnectAsync(true, ct);
        return msg.MessageId;
    }
}

/// <param name="ForzarCorreo">Va por correo aunque la persona haya desactivado esa categoría (asignaciones con plazo y sus recordatorios).</param>
/// <param name="Datos">Variables de la plantilla del tipo (ver <see cref="CatalogoPlantillas"/>). Título y mensaje quedan como respaldo y como {titulo} y {mensaje}.</param>
public sealed record Aviso(string Tipo, string Titulo, string? Mensaje, string? Enlace, bool ForzarCorreo = false, IReadOnlyDictionary<string, string?>? Datos = null,
    AdjuntoCorreo? Adjunto = null);

/// <summary>Crea avisos para personas, unidades o quienes tengan un permiso. Excluye a quien provoca el evento.</summary>
public sealed class ServicioNotificaciones(SgdiDbContext db, IServicioParametros parametros, IProveedorCorreo correo)
{
    /// <summary>
    /// Avisa a las personas indicadas (activas). Cada aviso queda en la campana; además va a la cola de correo si el envío está
    /// habilitado y la persona no desactivó el correo o esa categoría (los de seguridad van siempre).
    /// </summary>
    public Task AUsuariosAsync(IEnumerable<Guid> usuarios, Aviso aviso, Guid? excepto, CancellationToken ct)
        => EnviarAsync(usuarios, aviso, excepto, copiarASuplentes: true, ct);

    /// <summary>Aviso a un grupo (los integrantes de un rol): no se copia a los suplentes, porque lo atiende cualquiera del grupo.</summary>
    public Task AGrupoAsync(IEnumerable<Guid> usuarios, Aviso aviso, Guid? excepto, CancellationToken ct)
        => EnviarAsync(usuarios, aviso, excepto, copiarASuplentes: false, ct);

    /// <param name="copiarASuplentes">
    /// Los avisos de la bandeja dirigidos a una persona que está ausente con suplencia vigente también le llegan al suplente, con el
    /// prefijo «Suplencia de …». No aplica a los avisos a toda una unidad (esos llegan a quien suple la jefatura) ni a los de la suplencia misma.
    /// </param>
    /// <summary>Quiénes tienen algún dispositivo suscrito a las notificaciones push.</summary>
    private async Task<HashSet<Guid>> ConPushAsync(IEnumerable<Guid> usuarios, CancellationToken ct)
    {
        var ids = usuarios.ToArray();
        if (ids.Length == 0) return [];
        return (await db.SuscripcionesPush.AsNoTracking().Where(s => ids.Contains(s.UsuarioId)).Select(s => s.UsuarioId).Distinct().ToListAsync(ct)).ToHashSet();
    }

    private async Task EnviarAsync(IEnumerable<Guid> usuarios, Aviso aviso, Guid? excepto, bool copiarASuplentes, CancellationToken ct)
    {
        var ids = usuarios.Where(u => u != excepto).Distinct().ToArray();
        if (ids.Length == 0) return;
        var conCorreo = await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct);
        var destinos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Activo)
            .Select(u => new { u.Id, u.NombreCompleto, u.NotificarPorCorreo, u.CorreoCategoriasDesactivadas }).ToListAsync(ct);
        var plantilla = await PlantillaAsync(aviso.Tipo, ct);
        var conPush = await ConPushAsync(destinos.Select(d => d.Id), ct);
        foreach (var d in destinos)
        {
            var porCorreo = conCorreo && (aviso.ForzarCorreo || CatalogoAvisos.VaPorCorreo(aviso.Tipo, d.NotificarPorCorreo, d.CorreoCategoriasDesactivadas));
            var (titulo, mensaje) = Aplicar(plantilla, aviso, d.NombreCompleto, DateTimeOffset.UtcNow);
            db.Notificaciones.Add(new Notificacion
            {
                UsuarioId = d.Id, Tipo = aviso.Tipo, Titulo = Recortar(titulo, 300), Mensaje = mensaje is null ? null : Recortar(mensaje, 1000), Enlace = aviso.Enlace,
                PushPendiente = conPush.Contains(d.Id),
                Correo = porCorreo ? (correo.Configurado ? EstadoCorreo.Pendiente : EstadoCorreo.Error) : EstadoCorreo.NoAplica,
                ErrorCorreo = porCorreo && !correo.Configurado ? "El servicio de correo no está configurado." : null,
                AdjuntoNombre = porCorreo && correo.Configurado ? aviso.Adjunto?.Nombre : null, AdjuntoTipo = porCorreo && correo.Configurado ? aviso.Adjunto?.TipoContenido : null,
                Adjunto = porCorreo && correo.Configurado ? aviso.Adjunto?.Datos : null,
            });
        }
        // Las tareas de flujo también pasan al suplente.
        if (copiarASuplentes && (CatalogoAvisos.De(aviso.Tipo).Codigo == "bandeja" || aviso.Tipo == "flujo.tarea") && !aviso.Tipo.StartsWith("delegacion.", StringComparison.Ordinal))
        {
            var suplencias = await Seguridad.Suplencias.SuplentesDeAsync(db, destinos.Select(d => d.Id).ToList(), DateTimeOffset.UtcNow, ct);
            var copias = suplencias.SelectMany(kv => kv.Value).Where(x => !ids.Contains(x.Suplente) && x.Suplente != excepto).DistinctBy(x => x.Suplente).ToList();
            if (copias.Count > 0)
            {
                var sup = copias.Select(x => x.Suplente).ToList();
                var datos = await db.Usuarios.AsNoTracking().Where(u => sup.Contains(u.Id) && u.Activo)
                    .Select(u => new { u.Id, u.NombreCompleto, u.NotificarPorCorreo, u.CorreoCategoriasDesactivadas }).ToListAsync(ct);
                var supConPush = await ConPushAsync(datos.Select(d => d.Id), ct);
                foreach (var d in datos)
                {
                    var titular = copias.First(x => x.Suplente == d.Id).Titular;
                    var porCorreo = conCorreo && (aviso.ForzarCorreo || CatalogoAvisos.VaPorCorreo(aviso.Tipo, d.NotificarPorCorreo, d.CorreoCategoriasDesactivadas));
                    var (titulo, mensaje) = Aplicar(plantilla, aviso, d.NombreCompleto, DateTimeOffset.UtcNow);
                    db.Notificaciones.Add(new Notificacion
                    {
                        UsuarioId = d.Id, Tipo = aviso.Tipo, Titulo = Recortar($"Suplencia de {titular}: {titulo}", 300), Mensaje = mensaje is null ? null : Recortar(mensaje, 1000),
                        Enlace = aviso.Enlace, PushPendiente = supConPush.Contains(d.Id),
                        Correo = porCorreo ? (correo.Configurado ? EstadoCorreo.Pendiente : EstadoCorreo.Error) : EstadoCorreo.NoAplica,
                        ErrorCorreo = porCorreo && !correo.Configurado ? "El servicio de correo no está configurado." : null,
                    });
                }
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Aviso de seguridad a una persona (ingreso con firma digital, cambio de contraseña, bloqueo…). Va por correo siempre que el
    /// envío esté habilitado, aunque la persona haya desactivado los avisos por correo: es su forma de enterarse si no fue ella.
    /// </summary>
    public Task SeguridadAsync(Guid usuarioId, Aviso aviso, CancellationToken ct)
    {
        if (!aviso.Tipo.StartsWith(CatalogoAvisos.Seguridad + ".", StringComparison.Ordinal)) aviso = aviso with { Tipo = CatalogoAvisos.Seguridad + "." + aviso.Tipo };
        return AUsuariosAsync([usuarioId], aviso, null, ct);
    }

    /// <summary>La persona indicada o, si no hay, todos los integrantes activos de la unidad.</summary>
    public async Task ADestinoAsync(Guid unidadId, Guid? usuarioId, Aviso aviso, Guid? excepto, CancellationToken ct)
    {
        if (usuarioId is { } u) { await AUsuariosAsync([u], aviso, excepto, ct); return; }
        var ids = await db.Usuarios.Where(x => x.UnidadId == unidadId && x.Activo).Select(x => x.Id).ToListAsync(ct);
        // Quien suple la jefatura de la unidad también recibe lo que llega a ella.
        var hoy = Seguridad.Suplencias.Dia(DateTimeOffset.UtcNow);
        ids.AddRange(await db.Delegaciones.AsNoTracking().Where(d => d.Jefatura && d.Titular!.UnidadId == unidadId && d.RevocadaEn == null && d.Desde <= hoy && d.Hasta >= hoy)
            .Select(d => d.SuplenteId).ToListAsync(ct));
        await EnviarAsync(ids, aviso, excepto, copiarASuplentes: false, ct);
    }

    public async Task APermisoAsync(string permiso, Aviso aviso, Guid? excepto, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var ids = await db.Usuarios.Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == permiso)))
            .Select(u => u.Id).ToListAsync(ct);
        await AUsuariosAsync(ids, aviso, excepto, ct);
    }

    /// <summary>La plantilla personalizada del tipo o, si no hay, la del catálogo (null si el tipo no tiene plantilla).</summary>
    private async Task<(string Titulo, string? Mensaje)?> PlantillaAsync(string tipo, CancellationToken ct)
    {
        var propia = await db.PlantillasNotificacion.AsNoTracking().Where(p => p.Tipo == tipo).Select(p => new { p.Titulo, p.Mensaje }).FirstOrDefaultAsync(ct);
        if (propia is not null) return (propia.Titulo, propia.Mensaje);
        return CatalogoPlantillas.De(tipo) is { } d ? (d.Titulo, d.Mensaje) : null;
    }

    /// <summary>
    /// Aplica la plantilla con las variables del aviso, el nombre de quien lo recibe y la fecha. Si el texto usa una variable que el
    /// aviso no trae, o queda vacío, se usa el texto que armó el sistema: el aviso nunca sale a medias.
    /// </summary>
    public static (string Titulo, string? Mensaje) Aplicar((string Titulo, string? Mensaje)? plantilla, Aviso aviso, string destinatario, DateTimeOffset cuando)
    {
        if (plantilla is not { } p) return (aviso.Titulo, aviso.Mensaje);
        var valores = new Dictionary<string, string?>(aviso.Datos ?? new Dictionary<string, string?>())
        {
            ["titulo"] = aviso.Titulo, ["mensaje"] = aviso.Mensaje, ["destinatario"] = destinatario, ["fecha"] = cuando.ToString("dd/MM/yyyy"),
        };
        var titulo = CatalogoPlantillas.RenderizarCompleto(p.Titulo, valores);
        var mensaje = string.IsNullOrWhiteSpace(p.Mensaje) ? null : CatalogoPlantillas.RenderizarCompleto(p.Mensaje, valores);
        return (string.IsNullOrWhiteSpace(titulo) ? aviso.Titulo : titulo, string.IsNullOrWhiteSpace(mensaje) ? (string.IsNullOrWhiteSpace(p.Mensaje) ? null : aviso.Mensaje) : mensaje);
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..(n - 1)] + "…";
}

/// <summary>
/// Plantilla HTML de los avisos: compatible con los clientes de correo (tablas y estilos en línea), con texto de vista previa,
/// la categoría del aviso, botón al sistema y pie con la forma de administrar los avisos. El contenido de los documentos nunca viaja:
/// solo el aviso y el enlace.
/// </summary>
public static class PlantillaCorreo
{
    public static MensajeCorreo Componer(string para, string nombre, string empresa, string sistema, string color, string? urlBase, Notificacion n)
    {
        var base_ = string.IsNullOrWhiteSpace(urlBase) ? null : urlBase.TrimEnd('/');
        var enlace = base_ is null || n.Enlace is null ? null : base_ + n.Enlace;
        var categoria = CatalogoAvisos.De(n.Tipo);
        var seguridad = categoria.Obligatoria;
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var vista = string.IsNullOrWhiteSpace(n.Mensaje) ? n.Titulo : n.Mensaje;
        var pie = seguridad
            ? "Aviso de seguridad: se envía aunque haya desactivado los correos. Si no reconoce esta actividad, cambie su contraseña y avise a soporte."
            : $"Recibe este correo porque tiene activados los avisos de «{categoria.Nombre}».";
        var preferencias = base_ is null || seguridad ? "" :
            $" <a href=\"{E(base_ + "/perfil")}\" style=\"color:#64748b;text-decoration:underline\">Elegir qué avisos recibo por correo</a>.";
        var boton = enlace is null ? "" : $"""
            <tr><td style="padding:4px 30px 26px">
              <table role="presentation" cellpadding="0" cellspacing="0"><tr><td style="border-radius:9px;background:{E(color)}">
                <a href="{E(enlace)}" style="display:inline-block;padding:12px 22px;color:#ffffff;text-decoration:none;font-weight:600;font-size:14px;border-radius:9px">Abrir en {E(sistema)}</a>
              </td></tr></table>
              <p style="margin:14px 0 0;font-size:12px;color:#94a3b8;word-break:break-all">O copie este enlace: {E(enlace)}</p>
            </td></tr>
            """;
        var html = $"""
            <!doctype html>
            <html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
            <meta name="color-scheme" content="light"><title>{E(n.Titulo)}</title></head>
            <body style="margin:0;padding:0;background:#eef2f9;font-family:'Segoe UI',Roboto,Arial,sans-serif;color:#1f2937;-webkit-text-size-adjust:100%">
            <div style="display:none;max-height:0;overflow:hidden;opacity:0;color:transparent">{E(vista)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#eef2f9"><tr><td align="center" style="padding:28px 12px">
              <table role="presentation" width="600" cellpadding="0" cellspacing="0" style="width:100%;max-width:600px">
                <tr><td style="padding:0 4px 12px;font-size:13px;color:#475569">
                  <span style="display:inline-block;width:10px;height:10px;border-radius:3px;background:{E(color)};vertical-align:middle"></span>
                  <strong style="color:#0f172a;vertical-align:middle">&nbsp;{E(sistema)}</strong><span style="vertical-align:middle"> · {E(empresa)}</span>
                </td></tr>
                <tr><td style="background:#ffffff;border:1px solid #dfe5f0;border-radius:14px;overflow:hidden">
                  <table role="presentation" width="100%" cellpadding="0" cellspacing="0">
                    <tr><td style="height:4px;background:{E(categoria.Color)};font-size:0;line-height:0">&nbsp;</td></tr>
                    <tr><td style="padding:26px 30px 8px">
                      <span style="display:inline-block;padding:3px 10px;border-radius:999px;background:#f1f5f9;color:{E(categoria.Color)};font-size:11px;font-weight:700;letter-spacing:.04em;text-transform:uppercase">{E(categoria.Nombre)}</span>
                      <p style="margin:16px 0 6px;font-size:14px;color:#64748b">Hola, {E(nombre)}:</p>
                      <h1 style="margin:0 0 12px;font-size:21px;line-height:1.35;color:#0f172a;font-weight:700">{E(n.Titulo)}</h1>
                      {(string.IsNullOrWhiteSpace(n.Mensaje) ? "" : $"<p style=\"margin:0 0 20px;font-size:15px;line-height:1.6;color:#334155\">{E(n.Mensaje)}</p>")}
                    </td></tr>
                    {boton}
                  </table>
                </td></tr>
                <tr><td style="padding:16px 8px 0;font-size:11.5px;line-height:1.55;color:#64748b">
                  {E(pie)}{preferencias}<br>Este es un mensaje automático de {E(sistema)}; por favor no lo responda.
                </td></tr>
              </table>
            </td></tr></table>
            </body></html>
            """;
        var texto = $"Hola, {nombre}:\n\n{n.Titulo}\n{(string.IsNullOrWhiteSpace(n.Mensaje) ? "" : n.Mensaje + "\n")}{(enlace is null ? "" : "\nAbrir en " + sistema + ": " + enlace + "\n")}" +
                    $"\n—\n{pie}{(base_ is null || seguridad ? "" : " Preferencias: " + base_ + "/perfil")}\n{sistema} · {empresa}. Mensaje automático, no lo responda.";
        return new MensajeCorreo(para, nombre, $"[{sistema}] {n.Titulo}", html, texto,
            IdExterno: $"sgdi-aviso-{n.Id:N}", Etiquetas: ["sgdi", categoria.Codigo, n.Tipo],
            Prioridad: seguridad ? "alta" : categoria.Codigo == "resumen" ? "baja" : null);
    }
}

/// <summary>
/// Despacha la cola de correos con reintentos (1, 5, 15, 60 min). Varias instancias no envían dos veces: el lote se reserva y
/// cada correo viaja con su clave de idempotencia. Un rechazo definitivo no se reintenta y una cuota excedida solo pospone.
/// </summary>
public sealed class EnviadorCorreos(IServiceScopeFactory fabrica, IProveedorCorreo correo, ILogger<EnviadorCorreos> log) : BackgroundService
{
    private static readonly int[] Esperas = [1, 5, 15, 60];
    public const int MaximoIntentos = 5;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var enviados = 0;
            try { enviados = await LoteAsync(ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al despachar correos."); }
            await Task.Delay(enviados > 0 ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(10), ct);
        }
    }

    public async Task<int> LoteAsync(CancellationToken ct)
    {
        if (!correo.Configurado) return 0;
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var parametros = alcance.ServiceProvider.GetRequiredService<IServicioParametros>();
        var ahora = DateTimeOffset.UtcNow;
        var lote = await db.Notificaciones.Include(n => n.Usuario)
            .Where(n => n.Correo == EstadoCorreo.Pendiente && (n.ProximoIntento == null || n.ProximoIntento <= ahora))
            .OrderBy(n => n.CreadoEn).Take(20).ToListAsync(ct);
        if (lote.Count == 0) return 0;
        // Se reserva el lote antes de enviar: otra instancia no lo toma mientras tanto.
        foreach (var n in lote) n.ProximoIntento = ahora.AddMinutes(10);
        await db.SaveChangesAsync(ct);

        var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        var sistema = await parametros.TextoAsync(ClavesParametro.NombreSistema, ct) ?? "SGDI";
        var color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        var url = await parametros.TextoAsync(ClavesParametro.UrlPublica, ct);
        var remitente = await parametros.TextoAsync(ClavesParametro.CorreoRemitenteNombre, ct) ?? sistema;
        foreach (var n in lote)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(n.Usuario!.Correo)) throw new CorreoRechazadoException("La persona no tiene correo registrado.");
                n.CorreoDestino = n.Usuario.Correo;
                var mensaje = PlantillaCorreo.Componer(n.Usuario.Correo, n.Usuario.NombreCompleto, empresa, sistema, color, url, n);
                if (n.Adjunto is { Length: > 0 } adj)
                    mensaje = mensaje with { Adjuntos = [new AdjuntoCorreo(n.AdjuntoNombre ?? "adjunto.pdf", n.AdjuntoTipo ?? "application/pdf", adj)] };
                n.IdCorreoExterno = await correo.EnviarAsync(mensaje, remitente, ct);
                n.Correo = EstadoCorreo.Enviado; n.CorreoEnviadoEn = DateTimeOffset.UtcNow; n.ErrorCorreo = null; n.ProximoIntento = null;
                n.Adjunto = null;
            }
            catch (CorreoLimitadoException ex)
            {
                // Cuota del servicio: se espera lo que pide, sin gastar intentos, y se deja el resto del lote para después.
                n.ErrorCorreo = Recortar(ex.Message);
                foreach (var resto in lote.Where(x => x.Correo == EstadoCorreo.Pendiente)) resto.ProximoIntento = DateTimeOffset.UtcNow.Add(ex.Espera);
                log.LogInformation("El servicio de correo pidió esperar {Segundos} s.", ex.Espera.TotalSeconds);
                break;
            }
            catch (CorreoRechazadoException ex)
            {
                n.IntentosCorreo++;
                n.Correo = EstadoCorreo.Error; n.ProximoIntento = null; n.ErrorCorreo = Recortar(ex.Message); n.Adjunto = null;
                log.LogWarning("Correo {Id} rechazado: {Error}", n.Id, n.ErrorCorreo);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                n.IntentosCorreo++;
                n.ErrorCorreo = Recortar(ex.Message);
                if (n.IntentosCorreo >= MaximoIntentos) { n.Correo = EstadoCorreo.Error; n.ProximoIntento = null; n.Adjunto = null; }
                else n.ProximoIntento = DateTimeOffset.UtcNow.AddMinutes(Esperas[Math.Min(n.IntentosCorreo - 1, Esperas.Length - 1)]);
                log.LogWarning("No se pudo enviar el correo {Id} (intento {N}): {Error}", n.Id, n.IntentosCorreo, n.ErrorCorreo);
            }
        }
        await db.SaveChangesAsync(ct);
        return lote.Count;
    }

    private static string Recortar(string m) => m.Length > 500 ? m[..500] : m;
}

/// <summary>
/// Resumen diario por persona (a la hora parametrizada, en la zona horaria de la empresa): trámites vencidos o por vencer
/// en su bandeja, préstamos vencidos y borradores esperando su revisión o firma. Se registra en tareas_programadas.
/// </summary>
public sealed class ResumenDiario(IServiceScopeFactory fabrica, ILogger<ResumenDiario> log) : BackgroundService
{
    public const string Codigo = "resumen_diario";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(false, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al generar el resumen diario."); }
            await Task.Delay(TimeSpan.FromMinutes(5), ct);
        }
    }

    /// <summary>Genera el resumen si ya es la hora y no se hizo hoy (o siempre, si <paramref name="forzar"/>). Devuelve cuántos avisos creó.</summary>
    public async Task<int> RevisarAsync(bool forzar, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var parametros = alcance.ServiceProvider.GetRequiredService<IServicioParametros>();
        // Los recordatorios de asignaciones salen siempre; el resumen, si está habilitado.
        var conResumen = forzar || await parametros.BooleanoAsync(ClavesParametro.CorreoResumenDiario, true, ct);
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        var ahora = DateTimeOffset.UtcNow;
        var local = TimeZoneInfo.ConvertTime(ahora, zona);
        var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
        if (!forzar)
        {
            if (local.Hour < await parametros.EnteroAsync(ClavesParametro.CorreoHoraResumen, 7, ct)) return 0;
            if (tarea is not null && TimeZoneInfo.ConvertTime(tarea.UltimaEjecucion, zona).Date == local.Date) return 0;
        }
        if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
        tarea.UltimaEjecucion = ahora;
        await db.SaveChangesAsync(ct);

        var hoy = DateOnly.FromDateTime(local.DateTime);
        var feriados = await CalendarioHabil.DeLaBandejaAsync(db, parametros, ct);
        var creados = await RecordarAsignacionesAsync(db, alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), hoy, ct, feriados);
        creados += await EscalarVencidosAsync(db, alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(),
            alcance.ServiceProvider.GetRequiredService<ServicioPermisos>(), await parametros.EnteroAsync(ClavesParametro.EscalamientoDias, 3, ct), hoy, ct, feriados);
        creados += await InformeJefaturas.EnviarSiTocaAsync(db, alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(),
            alcance.ServiceProvider.GetRequiredService<ServicioPermisos>(), parametros, hoy, feriados, forzar, ct);
        creados += await FeriadosCostaRica.RecordarProximoAnioAsync(db, alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), hoy, ct);
        await DevolucionSuplencia.RevisarAsync(db, alcance.ServiceProvider.GetRequiredService<IRegistroBitacora>(),
            alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), hoy, ahora, ct);
        await PurgaAdjuntosPortal.PurgarAsync(db, alcance.ServiceProvider.GetRequiredService<Almacenamiento.ServicioAlmacenamiento>(),
            alcance.ServiceProvider.GetRequiredService<IRegistroBitacora>(), parametros, ahora, ct);
        creados += await EstadoServicios.RevisarDiariaAsync(db, alcance.ServiceProvider.GetRequiredService<IProveedorCorreo>(),
            alcance.ServiceProvider.GetRequiredService<Antivirus.IAnalizadorAntivirus>(), parametros,
            alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>(), ahora, ct);
        if (!conResumen) return creados;
        var limite = CalendarioHabil.Mas(hoy, 2, feriados);
        var abiertas = await db.Distribuciones.AsNoTracking()
            .Where(d => (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida) && d.FechaLimite != null && d.FechaLimite <= limite
                && !(d.UsuarioDestinoId == null && db.Distribuciones.Any(a => a.OrigenId == d.Id && a.Estado != EstadoDistribucion.Devuelta)))
            .Select(d => new { d.UnidadDestinoId, d.UsuarioDestinoId, Vencida = d.FechaLimite < hoy }).ToListAsync(ct);
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo).Select(u => new { u.Id, u.UnidadId }).ToListAsync(ct);
        var prestamos = await db.Prestamos.AsNoTracking()
            .Where(p => (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital)) && p.VenceEn < ahora)
            .GroupBy(p => p.SolicitanteId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var revisar = await db.Borradores.AsNoTracking().Where(b => b.Estado == EstadoBorrador.EnRevision && b.RevisorId != null)
            .GroupBy(b => b.RevisorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var firmar = await db.Borradores.AsNoTracking().Where(b => b.Estado == EstadoBorrador.Aprobado)
            .GroupBy(b => b.FirmanteId ?? b.AutorId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);

        var servicio = alcance.ServiceProvider.GetRequiredService<ServicioNotificaciones>();
        foreach (var u in usuarios)
        {
            var mias = abiertas.Where(d => d.UsuarioDestinoId == u.Id || (d.UsuarioDestinoId == null && u.UnidadId != null && d.UnidadDestinoId == u.UnidadId)).ToList();
            var partes = new List<string>();
            if (mias.Count(d => d.Vencida) is > 0 and var v) partes.Add($"{v} trámite(s) vencido(s) en su bandeja");
            if (mias.Count(d => !d.Vencida) is > 0 and var pv) partes.Add($"{pv} trámite(s) que vencen en los próximos 2 días");
            if (prestamos.GetValueOrDefault(u.Id) is > 0 and var p) partes.Add($"{p} préstamo(s) vencido(s) por devolver");
            if (revisar.GetValueOrDefault(u.Id) is > 0 and var r) partes.Add($"{r} borrador(es) esperando su revisión");
            if (firmar.GetValueOrDefault(u.Id) is > 0 and var f) partes.Add($"{f} documento(s) aprobado(s) esperando su firma");
            if (partes.Count == 0) continue;
            var enlace = mias.Count > 0 ? "/bandeja" : revisar.ContainsKey(u.Id) ? "/redactar?bandeja=revisar" : firmar.ContainsKey(u.Id) ? "/redactar?bandeja=firmar" : "/prestamos";
            await servicio.AUsuariosAsync([u.Id], new Aviso("resumen.diario", "Resumen de sus pendientes", string.Join(" · ", partes) + ".", enlace,
                Datos: new Dictionary<string, string?> { ["pendientes"] = string.Join(" · ", partes) }), null, ct);
            creados++;
        }

        // Resumen institucional para el canal de Teams (cifras por unidad; sin nombres de personas ni de documentos).
        if (alcance.ServiceProvider.GetService<AvisosTeams>() is { } teams)
        {
            var nombres = await db.Unidades.AsNoTracking().Select(u => new { u.Id, u.Nombre }).ToDictionaryAsync(u => u.Id, u => u.Nombre, ct);
            var porUnidad = abiertas.GroupBy(d => d.UnidadDestinoId)
                .Select(g => (nombres.GetValueOrDefault(g.Key) ?? "Sin unidad", g.Count(d => d.Vencida), g.Count(d => !d.Vencida))).ToList();
            if (ResumenTeams.Construir(porUnidad, prestamos.Values.Sum()) is { } aviso) await teams.EncolarAsync(aviso, ct);
        }
        return creados;
    }

    /// <summary>
    /// Escalamiento de lo vencido: a los N días de atraso (los de la unidad destino o <paramref name="diasGeneral"/>) se avisa a la
    /// jefatura de la unidad; a los 2N, a la jefatura de la unidad superior. Cada nivel se avisa una sola vez y nunca a quien lo tiene.
    /// Lo enviado a una unidad que ya se asignó lo escala la asignación. Con suplencia, el aviso le llega también al suplente.
    /// </summary>
    public static async Task<int> EscalarVencidosAsync(SgdiDbContext db, ServicioNotificaciones servicio, ServicioPermisos permisos, int diasGeneral, DateOnly hoy,
        CancellationToken ct, IReadOnlyCollection<Feriado>? feriados = null)
    {
        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Id, u => new { u.Nombre, u.UnidadPadreId, u.DiasEscalamiento }, ct);
        var lista = await db.Distribuciones.Include(d => d.Documento).Include(d => d.UsuarioDestino)
            .Where(d => d.Escalamiento < 2 && d.FechaLimite != null && d.FechaLimite < hoy
                && (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida)
                && !(d.UsuarioDestinoId == null && db.Distribuciones.Any(a => a.OrigenId == d.Id && a.Estado != EstadoDistribucion.Devuelta)))
            .ToListAsync(ct);
        var jefaturas = new Dictionary<Guid, List<Guid>>();
        async Task<List<Guid>> JefaturasAsync(Guid? unidad)
        {
            if (unidad is not { } u) return [];
            if (jefaturas.TryGetValue(u, out var ya)) return ya;
            var lista = new List<Guid>();
            foreach (var id in await db.Usuarios.AsNoTracking().Where(x => x.Activo && x.UnidadId == u).Select(x => x.Id).ToListAsync(ct))
                if ((await permisos.EstadoAsync(id, ct)).Permisos.Contains(Permisos.DocumentosUnidad)) lista.Add(id);
            return jefaturas[u] = lista;
        }
        var creados = 0;
        foreach (var d in lista)
        {
            var unidad = unidades.GetValueOrDefault(d.UnidadDestinoId);
            var n = unidad?.DiasEscalamiento ?? diasGeneral;
            if (n <= 0) continue;
            // Atraso en días hábiles si la organización cuenta así (los fines de semana y feriados no suman).
            var atraso = -CalendarioHabil.Dias(hoy, d.FechaLimite!.Value, feriados);
            var meta = atraso >= 2 * n ? 2 : atraso >= n ? 1 : 0;
            if (meta <= d.Escalamiento) continue;
            var responsable = d.UsuarioDestino?.NombreCompleto ?? $"la unidad {unidad?.Nombre}";
            var avisados = new HashSet<Guid>();
            if (d.UsuarioDestinoId is { } titular) avisados.Add(titular);
            for (var nivel = d.Escalamiento + 1; nivel <= meta; nivel++)
            {
                var destino = nivel == 1 ? d.UnidadDestinoId : unidad?.UnidadPadreId;
                var para = (await JefaturasAsync(destino)).Where(avisados.Add).ToList();
                if (para.Count == 0) continue;
                await servicio.AUsuariosAsync(para, AvisosBandeja.Escalada(d.Documento!.Codigo, responsable, atraso, d.FechaLimite.Value, nivel == 2,
                    $"/documentos/{d.DocumentoId}"), null, ct);
                creados += para.Count;
            }
            d.Escalamiento = meta;
        }
        await db.SaveChangesAsync(ct);
        return creados;
    }

    /// <summary>¿Toca recordar una asignación que vence en <paramref name="dias"/> días? Dos días antes, el día, y vencida al 1.º, 3.º y cada 7 días.</summary>
    public static bool TocaRecordatorio(int dias) => dias is 2 or 0 || (dias < 0 && (-dias is 1 or 3 || -dias % 7 == 0));

    /// <summary>
    /// Recordatorios (con correo) de las asignaciones abiertas a funcionarios. Al vencer, también se avisa a quien asignó.
    /// Cada asignación recibe a lo sumo un recordatorio por día.
    /// </summary>
    public static async Task<int> RecordarAsignacionesAsync(SgdiDbContext db, ServicioNotificaciones servicio, DateOnly hoy, CancellationToken ct,
        IReadOnlyCollection<Feriado>? feriados = null)
    {
        // En días hábiles no se recuerda en un día inhábil: el conteo no avanza y se repetiría el del día hábil anterior.
        if (feriados is not null && !CalendarioHabil.EsHabil(hoy, feriados)) return 0;
        var lista = await db.Distribuciones.Include(d => d.Documento).Include(d => d.UsuarioDestino)
            .Where(d => d.Asignacion && d.UsuarioDestinoId != null && d.FechaLimite != null
                && (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida)
                && (d.UltimoRecordatorio == null || d.UltimoRecordatorio < hoy))
            .ToListAsync(ct);
        var creados = 0;
        foreach (var d in lista)
        {
            var dias = CalendarioHabil.Dias(hoy, d.FechaLimite!.Value, feriados);
            if (!TocaRecordatorio(dias)) continue;
            var doc = d.Documento!;
            var etiqueta = doc.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido ? doc.Codigo : $"{doc.Codigo} «{doc.Titulo}»";
            await servicio.AUsuariosAsync([d.UsuarioDestinoId!.Value], AvisosBandeja.Recordatorio(etiqueta, dias, d.FechaLimite.Value, d.Instruccion), null, ct);
            if (dias == -1)
                await servicio.AUsuariosAsync([d.EnviadoPor], AvisosBandeja.Vencida(doc.Codigo, d.UsuarioDestino?.NombreCompleto, d.FechaLimite.Value, $"/documentos/{d.DocumentoId}"), d.UsuarioDestinoId, ct);
            d.UltimoRecordatorio = hoy;
            creados++;
        }
        await db.SaveChangesAsync(ct);
        return creados;
    }
}
