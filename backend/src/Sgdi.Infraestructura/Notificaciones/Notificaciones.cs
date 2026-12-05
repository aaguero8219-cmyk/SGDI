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
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Notificaciones;

public sealed record MensajeCorreo(string Para, string NombrePara, string Asunto, string Html, string Texto, IReadOnlyList<AdjuntoCorreo>? Adjuntos = null);

public sealed record AdjuntoCorreo(string Nombre, string TipoContenido, byte[] Datos);

/// <summary>Envío de correo. Implementación por defecto: SMTP (Correo:Smtp). Se puede sustituir por Graph, ACS, etc.</summary>
public interface IProveedorCorreo
{
    bool Configurado { get; }
    Task EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct);
}

/// <summary>
/// SMTP con MailKit: <c>Correo:Smtp:Servidor</c>, <c>Puerto</c>, <c>Seguridad</c> (Auto, StartTls, SslOnConnect, Ninguna),
/// <c>Usuario</c>, <c>Contrasena</c> y <c>Remitente</c>.
/// </summary>
public sealed class CorreoSmtp(IConfiguration config) : IProveedorCorreo
{
    private readonly IConfigurationSection _s = config.GetSection("Correo:Smtp");
    public bool Configurado => !string.IsNullOrWhiteSpace(_s["Servidor"]) && !string.IsNullOrWhiteSpace(_s["Remitente"]);

    public async Task EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct)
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
    }
}

public sealed record Aviso(string Tipo, string Titulo, string? Mensaje, string? Enlace);

/// <summary>Crea avisos para personas, unidades o quienes tengan un permiso. Excluye a quien provoca el evento.</summary>
public sealed class ServicioNotificaciones(SgdiDbContext db, IServicioParametros parametros, IProveedorCorreo correo)
{
    public async Task AUsuariosAsync(IEnumerable<Guid> usuarios, Aviso aviso, Guid? excepto, CancellationToken ct)
    {
        var ids = usuarios.Where(u => u != excepto).Distinct().ToArray();
        if (ids.Length == 0) return;
        var conCorreo = await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct);
        var destinos = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Activo).Select(u => new { u.Id, u.NotificarPorCorreo }).ToListAsync(ct);
        foreach (var d in destinos)
            db.Notificaciones.Add(new Notificacion
            {
                UsuarioId = d.Id, Tipo = aviso.Tipo, Titulo = Recortar(aviso.Titulo, 300), Mensaje = aviso.Mensaje is null ? null : Recortar(aviso.Mensaje, 1000), Enlace = aviso.Enlace,
                Correo = conCorreo && d.NotificarPorCorreo ? (correo.Configurado ? EstadoCorreo.Pendiente : EstadoCorreo.Error) : EstadoCorreo.NoAplica,
                ErrorCorreo = conCorreo && d.NotificarPorCorreo && !correo.Configurado ? "El servidor de correo no está configurado." : null,
            });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Aviso de seguridad a una persona (por ejemplo, un ingreso con su firma digital). Va por correo siempre que el envío
    /// esté habilitado, aunque la persona haya desactivado los avisos por correo: es su forma de enterarse si no fue ella.
    /// </summary>
    public async Task SeguridadAsync(Guid usuarioId, Aviso aviso, CancellationToken ct)
    {
        var conCorreo = await parametros.BooleanoAsync(ClavesParametro.CorreoHabilitado, false, ct);
        if (!await db.Usuarios.AsNoTracking().AnyAsync(u => u.Id == usuarioId && u.Activo, ct)) return;
        db.Notificaciones.Add(new Notificacion
        {
            UsuarioId = usuarioId, Tipo = aviso.Tipo, Titulo = Recortar(aviso.Titulo, 300), Mensaje = aviso.Mensaje is null ? null : Recortar(aviso.Mensaje, 1000), Enlace = aviso.Enlace,
            Correo = conCorreo ? (correo.Configurado ? EstadoCorreo.Pendiente : EstadoCorreo.Error) : EstadoCorreo.NoAplica,
            ErrorCorreo = conCorreo && !correo.Configurado ? "El servidor de correo no está configurado." : null,
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>La persona indicada o, si no hay, todos los integrantes activos de la unidad.</summary>
    public async Task ADestinoAsync(Guid unidadId, Guid? usuarioId, Aviso aviso, Guid? excepto, CancellationToken ct)
    {
        var ids = usuarioId is { } u ? [u] : await db.Usuarios.Where(x => x.UnidadId == unidadId && x.Activo).Select(x => x.Id).ToListAsync(ct);
        await AUsuariosAsync(ids, aviso, excepto, ct);
    }

    public async Task APermisoAsync(string permiso, Aviso aviso, Guid? excepto, CancellationToken ct)
    {
        var ahora = DateTimeOffset.UtcNow;
        var ids = await db.Usuarios.Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == permiso)))
            .Select(u => u.Id).ToListAsync(ct);
        await AUsuariosAsync(ids, aviso, excepto, ct);
    }

    private static string Recortar(string t, int n) => t.Length <= n ? t : t[..(n - 1)] + "…";
}

/// <summary>Plantilla HTML sobria de los correos, con los colores y el nombre parametrizados.</summary>
public static class PlantillaCorreo
{
    public static MensajeCorreo Componer(string para, string nombre, string empresa, string sistema, string color, string? urlBase, Notificacion n)
    {
        var enlace = urlBase is null || n.Enlace is null ? null : urlBase.TrimEnd('/') + n.Enlace;
        string E(string? s) => WebUtility.HtmlEncode(s ?? "");
        var html = $"""
            <!doctype html><html lang="es"><body style="margin:0;background:#f4f6fb;font-family:Segoe UI,Arial,sans-serif;color:#1f2937">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0"><tr><td align="center" style="padding:24px 12px">
            <table role="presentation" width="560" cellpadding="0" cellspacing="0" style="max-width:560px;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #e5e7eb">
              <tr><td style="background:{E(color)};padding:16px 24px;color:#fff;font-weight:700">{E(sistema)} · {E(empresa)}</td></tr>
              <tr><td style="padding:24px">
                <p style="margin:0 0 6px;font-size:13px;color:#6b7280">Hola, {E(nombre)}:</p>
                <h1 style="margin:0 0 12px;font-size:18px;line-height:1.35">{E(n.Titulo)}</h1>
                {(string.IsNullOrWhiteSpace(n.Mensaje) ? "" : $"<p style=\"margin:0 0 18px;font-size:14px;line-height:1.55\">{E(n.Mensaje)}</p>")}
                {(enlace is null ? "" : $"<a href=\"{E(enlace)}\" style=\"display:inline-block;background:{E(color)};color:#fff;text-decoration:none;padding:10px 18px;border-radius:8px;font-weight:600;font-size:14px\">Abrir en {E(sistema)}</a>")}
              </td></tr>
              <tr><td style="padding:14px 24px;border-top:1px solid #e5e7eb;font-size:11px;color:#9ca3af">{(n.Tipo.StartsWith("seguridad.", StringComparison.Ordinal) ? "Aviso de seguridad: se envía aunque haya desactivado los correos." : "Aviso automático. Puede desactivar los correos en «Mi perfil».")} No responda a este mensaje.</td></tr>
            </table></td></tr></table></body></html>
            """;
        var texto = $"Hola, {nombre}:\n\n{n.Titulo}\n{n.Mensaje}\n{(enlace is null ? "" : "\n" + enlace)}\n\n— {sistema} · {empresa}";
        return new MensajeCorreo(para, nombre, $"[{sistema}] {n.Titulo}", html, texto);
    }
}

/// <summary>Despacha la cola de correos con reintentos (1, 5, 15, 60 min). Varias instancias no envían dos veces.</summary>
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
                await correo.EnviarAsync(PlantillaCorreo.Componer(n.Usuario!.Correo, n.Usuario.NombreCompleto, empresa, sistema, color, url, n), remitente, ct);
                n.Correo = EstadoCorreo.Enviado; n.CorreoEnviadoEn = DateTimeOffset.UtcNow; n.ErrorCorreo = null; n.ProximoIntento = null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                n.IntentosCorreo++;
                n.ErrorCorreo = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                if (n.IntentosCorreo >= MaximoIntentos) { n.Correo = EstadoCorreo.Error; n.ProximoIntento = null; }
                else n.ProximoIntento = DateTimeOffset.UtcNow.AddMinutes(Esperas[Math.Min(n.IntentosCorreo - 1, Esperas.Length - 1)]);
                log.LogWarning("No se pudo enviar el correo {Id} (intento {N}): {Error}", n.Id, n.IntentosCorreo, n.ErrorCorreo);
            }
        }
        await db.SaveChangesAsync(ct);
        return lote.Count;
    }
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
        if (!forzar && !await parametros.BooleanoAsync(ClavesParametro.CorreoResumenDiario, true, ct)) return 0;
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
        var abiertas = await db.Distribuciones.AsNoTracking()
            .Where(d => (d.Estado == EstadoDistribucion.Pendiente || d.Estado == EstadoDistribucion.Recibida) && d.FechaLimite != null && d.FechaLimite <= hoy.AddDays(2))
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
        var creados = 0;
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
            await servicio.AUsuariosAsync([u.Id], new Aviso("resumen.diario", "Resumen de sus pendientes", string.Join(" · ", partes) + ".", enlace), null, ct);
            creados++;
        }
        return creados;
    }
}
