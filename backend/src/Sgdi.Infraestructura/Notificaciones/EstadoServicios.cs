using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Notificaciones;

/// <summary>
/// Pruebas de los servicios de los que depende la entrega a las personas: el correo (un envío real a un buzón de prueba)
/// y el antivirus. El resultado queda en <see cref="ChequeoServicio"/> para el tablero; si el correo falla, se avisa en la
/// campana a quienes administran los parámetros.
/// </summary>
public static class EstadoServicios
{
    public const string Correo = "correo";
    public const string Antivirus = "antivirus";

    public static async Task<ChequeoServicio> ProbarCorreoAsync(SgdiDbContext db, IProveedorCorreo correo, IServicioParametros parametros, string destino,
        DateTimeOffset ahora, CancellationToken ct)
    {
        bool ok; string detalle;
        if (!correo.Configurado) (ok, detalle) = (false, "El envío de correo no está configurado.");
        else
        {
            var empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "SGDI";
            var hora = ahora.ToString("yyyy-MM-dd HH:mm 'UTC'", System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                var id = await correo.EnviarAsync(new MensajeCorreo(destino, "Prueba del correo", $"Prueba del correo de {empresa} ({hora})",
                    $"<p>Este es el correo de prueba automático de <b>{System.Net.WebUtility.HtmlEncode(empresa)}</b>, enviado el {hora}.</p><p>Si lo recibe, el envío de avisos funciona. No hace falta responder.</p>",
                    $"Correo de prueba automático de {empresa}, enviado el {hora}. Si lo recibe, el envío de avisos funciona.", Etiquetas: ["prueba"]), empresa, ct);
                (ok, detalle) = (true, id is null ? $"Aceptado por el servidor de correo para {destino}." : $"Aceptado para {destino} (id {id}).");
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                (ok, detalle) = (false, ex.Message.Length > 400 ? ex.Message[..400] : ex.Message);
            }
        }
        return await GuardarAsync(db, Correo, ok, detalle, ahora, ct);
    }

    public static async Task<ChequeoServicio> ProbarAntivirusAsync(SgdiDbContext db, IAnalizadorAntivirus antivirus, DateTimeOffset ahora, CancellationToken ct)
    {
        if (!antivirus.Configurado) return await GuardarAsync(db, Antivirus, false, "Antivirus no configurado.", ahora, ct);
        var version = await antivirus.VersionAsync(ct);
        return await GuardarAsync(db, Antivirus, version is not null, version ?? "El antivirus no respondió.", ahora, ct);
    }

    private static async Task<ChequeoServicio> GuardarAsync(SgdiDbContext db, string servicio, bool ok, string detalle, DateTimeOffset ahora, CancellationToken ct)
    {
        var c = await db.ChequeosServicio.FirstOrDefaultAsync(x => x.Servicio == servicio, ct);
        if (c is null) db.ChequeosServicio.Add(c = new ChequeoServicio { Servicio = servicio });
        c.Ok = ok;
        c.Detalle = detalle.Length > 500 ? detalle[..500] : detalle;
        c.RevisadoEn = ahora;
        if (ok) c.UltimoOk = ahora;
        await db.SaveChangesAsync(ct);
        return c;
    }

    /// <summary>Prueba diaria: correo (si hay buzón de prueba) y antivirus (si está configurado). Devuelve cuántos avisos creó.</summary>
    public static async Task<int> RevisarDiariaAsync(SgdiDbContext db, IProveedorCorreo correo, IAnalizadorAntivirus antivirus, IServicioParametros parametros,
        ServicioNotificaciones avisos, DateTimeOffset ahora, CancellationToken ct)
    {
        var avisados = 0;
        if (antivirus.Configurado) await ProbarAntivirusAsync(db, antivirus, ahora, ct);
        var destino = (await parametros.TextoAsync(ClavesParametro.CorreoPruebaDestino, ct))?.Trim();
        if (string.IsNullOrEmpty(destino)) return 0;
        var r = await ProbarCorreoAsync(db, correo, parametros, destino, ahora, ct);
        if (r.Ok) return 0;
        var admins = await ConPermisoAsync(db, Permisos.ParametrosGestionar, ahora, ct);
        // Va en la campana (y por correo, que justamente puede no llegar): la campana es la que avisa de verdad.
        await avisos.AGrupoAsync(admins, new Aviso("correo.prueba_fallida", "El correo de prueba no salió",
            $"La prueba diaria del correo falló: {r.Detalle} Las personas podrían no estar recibiendo sus avisos.", "/tablero"), null, ct);
        avisados += admins.Count;
        return avisados;
    }

    internal static Task<List<Guid>> ConPermisoAsync(SgdiDbContext db, string permiso, DateTimeOffset ahora, CancellationToken ct)
        => db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == permiso)))
            .Select(u => u.Id).ToListAsync(ct);
}
