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
    public const string Rubrica = "rubrica";
    public const string RubricaHuella = "rubrica.huella";
    public const string Sgdi = "sgdi";
    public const string SgdiArranque = "sgdi.arranque";
    public static readonly TimeSpan ReinicioSeguido = TimeSpan.FromMinutes(15);

    /// <summary>
    /// Guarda la salud del propio SGDI (lo que mide VigilanciaSgdi) y avisa a quien administra los parámetros cuando aparece
    /// un problema o cambia cuál es, y cuando se normaliza. Devuelve cuántos avisos creó.
    /// </summary>
    public static async Task<int> RegistrarSaludAsync(SgdiDbContext db, ServicioNotificaciones avisos, IReadOnlyList<string> problemas, string resumen,
        DateTimeOffset ahora, CancellationToken ct)
    {
        var antes = await db.ChequeosServicio.AsNoTracking().FirstOrDefaultAsync(x => x.Servicio == Sgdi, ct);
        var ok = problemas.Count == 0;
        var detalle = ok ? resumen : string.Join(" ", problemas);
        await GuardarAsync(db, Sgdi, ok, detalle, ahora, ct);
        Aviso? aviso = null;
        if (!ok && (antes is null || antes.Ok || antes.Detalle != (detalle.Length > 500 ? detalle[..500] : detalle)))
            aviso = new Aviso("sgdi.problema", "SGDI tiene un problema", detalle, "/tablero");
        else if (ok && antes is { Ok: false })
            aviso = new Aviso("sgdi.normal", "SGDI volvió a la normalidad", "La vigilancia ya no encuentra problemas: " + resumen, "/tablero");
        if (aviso is null) return 0;
        var admins = await ConPermisoAsync(db, Permisos.ParametrosGestionar, ahora, ct);
        await avisos.AGrupoAsync(admins, aviso, null, ct);
        return admins.Count;
    }

    /// <summary>
    /// Anota el arranque de SGDI. Si el anterior fue hace menos de 15 minutos, avisa: dos arranques seguidos suelen ser un
    /// reinicio por falla (una publicación reinicia una sola vez). Devuelve cuántos avisos creó.
    /// </summary>
    public static async Task<int> RegistrarArranqueAsync(SgdiDbContext db, ServicioNotificaciones avisos, DateTimeOffset ahora, CancellationToken ct)
    {
        var antes = await db.ChequeosServicio.AsNoTracking().Where(x => x.Servicio == SgdiArranque).Select(x => (DateTimeOffset?)x.RevisadoEn).FirstOrDefaultAsync(ct);
        await GuardarAsync(db, SgdiArranque, true, $"Arrancó el {ahora.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy HH:mm}.", ahora, ct);
        if (antes is not { } previo || ahora - previo > ReinicioSeguido) return 0;
        var admins = await ConPermisoAsync(db, Permisos.ParametrosGestionar, ahora, ct);
        await avisos.AGrupoAsync(admins, new Aviso("sgdi.reinicio", "SGDI se reinició seguido",
            $"SGDI arrancó dos veces en {(int)Math.Ceiling((ahora - previo).TotalMinutes)} minutos. Si nadie lo publicó, revise el registro del contenedor de la API.", "/tablero"), null, ct);
        return admins.Count;
    }

    /// <summary>
    /// Vigilancia de RÚBRICA (firma digital): salud y huella del despliegue. Avisa en la campana a quien administra los
    /// parámetros cuando deja de responder, cuando vuelve, y cuando se volvió a publicar (huella distinta), para que alguien
    /// pruebe una firma antes de que lo descubra una persona al firmar un oficio. Devuelve cuántos avisos creó.
    /// </summary>
    public static async Task<int> VigilarRubricaAsync(SgdiDbContext db, FirmaDigital.ClienteRubrica rubrica, ServicioNotificaciones avisos, DateTimeOffset ahora, CancellationToken ct)
    {
        if (!rubrica.FirmaConfigurada) return 0;
        var (sano, huella, detalle) = await rubrica.DespliegueAsync(ct);
        var antes = await db.ChequeosServicio.AsNoTracking().FirstOrDefaultAsync(x => x.Servicio == Rubrica, ct);
        var huellaAntes = await db.ChequeosServicio.AsNoTracking().Where(x => x.Servicio == RubricaHuella).Select(x => x.Detalle).FirstOrDefaultAsync(ct);
        await GuardarAsync(db, Rubrica, sano, detalle + (huella is null ? "" : $" Versión: {huella}."), ahora, ct);
        if (huella is not null) await GuardarAsync(db, RubricaHuella, true, huella, ahora, ct);

        Aviso? aviso = null;
        if (antes is { Ok: true } && !sano)
            aviso = new Aviso("rubrica.caida", "RÚBRICA no está disponible", $"{detalle} Mientras tanto no se puede firmar con RÚBRICA desde SGDI.", "/tablero");
        else if (antes is { Ok: false } && sano)
            aviso = new Aviso("rubrica.restablecida", "RÚBRICA volvió a estar disponible", "La firma con RÚBRICA responde de nuevo.", "/tablero");
        else if (sano && huella is not null && huellaAntes is not null && huellaAntes != huella)
            aviso = new Aviso("rubrica.actualizada", "RÚBRICA se volvió a publicar",
                $"Cambió de «{huellaAntes}» a «{huella}». Pruebe una firma de un oficio con RÚBRICA para confirmar que sigue funcionando: una publicación anterior perdió un arreglo y salía «No es su turno».", "/tablero");
        if (aviso is null) return 0;
        var admins = await ConPermisoAsync(db, Permisos.ParametrosGestionar, ahora, ct);
        await avisos.AGrupoAsync(admins, aviso, null, ct);
        return admins.Count;
    }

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

    public static Task<List<Guid>> ConPermisoAsync(SgdiDbContext db, string permiso, DateTimeOffset ahora, CancellationToken ct)
        => db.Usuarios.AsNoTracking()
            .Where(u => u.Activo && u.Roles.Any(r => (r.VigenteHasta == null || r.VigenteHasta > ahora) && r.Rol!.Activo && r.Rol.Permisos.Any(p => p.PermisoCodigo == permiso)))
            .Select(u => u.Id).ToListAsync(ct);
}
