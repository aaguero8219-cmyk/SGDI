using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Privacidad;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record PublicarAviso([Required, MinLength(200), MaxLength(20000)] string Texto);
public sealed record NuevoIncidente([Required, MinLength(10), MaxLength(4000)] string Descripcion, [Required, MinLength(3), MaxLength(1000)] string DatosAfectados,
    DateTimeOffset? DetectadoEn, [Range(0, 10_000_000)] int? PersonasAfectadas, [MaxLength(4000)] string? Medidas);
public sealed record AvisoIncidente([Required, MaxLength(200_000)] string Correos, [MaxLength(4000)] string? Mensaje);
public sealed record CierreIncidente([Required, MinLength(10), MaxLength(2000)] string Cierre);
public sealed record IncidenteDto(Guid Id, string Codigo, DateTimeOffset DetectadoEn, string Descripcion, string DatosAfectados, int? PersonasAfectadas, string? Medidas,
    EstadoIncidenteDatos Estado, DateOnly AvisarAntes, DateTimeOffset? TitularesAvisadosEn, int TitularesAvisados, DateTimeOffset? AgenciaAvisadaEn,
    DateTimeOffset? CerradoEn, string? Cierre, bool Vencido);

/// <summary>
/// Protección de datos personales (Ley 8968 y su reglamento, Decreto 37554-JP): aviso de privacidad versionado, registro de
/// consentimientos, registro de vulneraciones con aviso a los titulares y exportación de todos los datos de una persona
/// (derecho de acceso, art. 7).
/// </summary>
public static class PrivacidadApi
{
    public const int DiasAvisoBrecha = 5;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/publico/privacidad", Publico).WithTags("Portal de consulta").AllowAnonymous();
        var g = app.MapGroup("/api/privacidad").WithTags("Datos personales").RequierePermiso(Permisos.PrivacidadGestionar);
        g.MapGet("", Resumen);
        g.MapPost("/aviso", Publicar);
        g.MapGet("/consentimientos", Consentimientos);
        g.MapGet("/titular", Titular);
        g.MapPost("/incidentes", Registrar);
        g.MapPost("/incidentes/{id:guid}/avisar", AvisarTitulares);
        g.MapPost("/incidentes/{id:guid}/agencia", AvisarAgencia);
        g.MapPost("/incidentes/{id:guid}/cerrar", Cerrar);
    }

    internal static string AvisoBase(string empresa) =>
        $"{(empresa.Length > 0 ? empresa : "La institución")} es responsable de la base de datos en que se registran los datos personales que usted aporta en este portal " +
        "(nombre, identificación, correo, teléfono y lo que incluya en sus solicitudes y documentos). Se usan únicamente para tramitar y responder sus solicitudes, " +
        "darle acceso a los expedientes autorizados y avisarle del avance de su trámite; no se ceden a terceros salvo obligación legal. Se conservan según la tabla de " +
        "plazos de conservación documental aprobada para la institución. Usted puede acceder a sus datos, pedir que se rectifiquen o se eliminen cuando proceda y " +
        "oponerse a su tratamiento (Ley 8968, arts. 7 y 8), presentando una solicitud de datos personales en este mismo portal; se atiende en un máximo de 5 días hábiles. " +
        "Desde «Mi perfil» puede descargar todos los datos que el portal guarda sobre usted.";

    private static async Task<(int Version, string Texto, DateTimeOffset? PublicadoEn)> VigenteAsync(SgdiDbContext db, IServicioParametros parametros, CancellationToken ct)
    {
        var a = await db.AvisosPrivacidad.AsNoTracking().OrderByDescending(x => x.Version).FirstOrDefaultAsync(ct);
        return a is null ? (0, AvisoBase(await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? ""), null) : (a.Version, a.Texto, a.PublicadoEn);
    }

    private static async Task<IResult> Publico(SgdiDbContext db, IServicioParametros parametros, HttpContext http, CancellationToken ct)
    {
        var (version, texto, publicado) = await VigenteAsync(db, parametros, ct);
        http.Response.Headers.CacheControl = "public, max-age=300";
        return Results.Ok(new { version, texto, publicado });
    }

    internal static async Task RegistrarConsentimientoAsync(SgdiDbContext db, Guid? cuenta, string correo, string finalidad, string? ip, DateTimeOffset ahora, CancellationToken ct)
    {
        var version = await db.AvisosPrivacidad.Select(x => (int?)x.Version).MaxAsync(ct) ?? 0;
        db.Consentimientos.Add(new ConsentimientoDatos { CuentaCiudadanaId = cuenta, Correo = correo, Finalidad = finalidad, VersionAviso = version, OtorgadoEn = ahora, Ip = ip });
        await db.SaveChangesAsync(ct);
    }

    private static async Task<IResult> Resumen(SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var (version, texto, publicado) = await VigenteAsync(db, parametros, ct);
        var hoy = await SolicitudesApi.HoyAsync(parametros, reloj, ct);
        var versiones = await db.AvisosPrivacidad.AsNoTracking().OrderByDescending(x => x.Version)
            .Select(x => new { x.Version, x.PublicadoEn, aceptaciones = db.Consentimientos.Count(c => c.VersionAviso == x.Version) }).ToListAsync(ct);
        var incidentes = (await db.IncidentesDatos.AsNoTracking().OrderByDescending(x => x.DetectadoEn).Take(200).ToListAsync(ct)).Select(x => Dto(x, hoy)).ToList();
        return Results.Ok(new { aviso = new { version, texto, publicado }, versiones, consentimientos = await db.Consentimientos.CountAsync(ct), incidentes });
    }

    private static IncidenteDto Dto(IncidenteDatos x, DateOnly hoy) => new(x.Id, x.Codigo, x.DetectadoEn, x.Descripcion, x.DatosAfectados, x.PersonasAfectadas, x.Medidas, x.Estado,
        x.AvisarAntes, x.TitularesAvisadosEn, x.TitularesAvisados, x.AgenciaAvisadaEn, x.CerradoEn, x.Cierre, x.TitularesAvisadosEn is null && x.Estado == EstadoIncidenteDatos.Abierto && x.AvisarAntes < hoy);

    private static async Task<IResult> Publicar(PublicarAviso s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var version = (await db.AvisosPrivacidad.Select(x => (int?)x.Version).MaxAsync(ct) ?? 0) + 1;
        db.AvisosPrivacidad.Add(new AvisoPrivacidad { Version = version, Texto = s.Texto.Trim(), PublicadoEn = reloj.GetUtcNow(), PublicadoPor = http.User.IdObligatorio() });
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "privacidad.aviso", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se publicó la versión {version} del aviso de privacidad.", EntidadTipo: "AvisoPrivacidad", EntidadId: version.ToString()), ct);
        return Results.Ok(new { version });
    }

    private static async Task<IResult> Consentimientos(string? correo, SgdiDbContext db, CancellationToken ct)
    {
        var q = db.Consentimientos.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(correo)) { var c = correo.Trim().ToLowerInvariant(); q = q.Where(x => x.Correo.Contains(c)); }
        return Results.Ok(await q.OrderByDescending(x => x.OtorgadoEn).Take(500)
            .Select(x => new { x.Id, x.Correo, x.Finalidad, x.VersionAviso, x.OtorgadoEn, x.Ip, x.RevocadoEn }).ToListAsync(ct));
    }

    /// <summary>Todo lo que el sistema guarda de una persona, por su correo (derecho de acceso, Ley 8968 art. 7).</summary>
    private static async Task<IResult> Titular(string correo, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(correo) || !correo.Contains('@')) return Respuestas.Validacion("correo", "Indique el correo de la persona.");
        var c = correo.Trim().ToLowerInvariant();
        var cuenta = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Correo == c).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var datos = await ExportarAsync(db, c, cuenta, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "privacidad.exportacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Exportación de los datos personales de {c}.", EntidadTipo: "CuentaCiudadana", EntidadId: cuenta?.ToString()), ct);
        return Results.Ok(datos);
    }

    internal static async Task<IResult> MisDatosAsync(Guid cuenta, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var correo = await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Id == cuenta).Select(x => x.Correo).FirstAsync(ct);
        var datos = await ExportarAsync(db, correo, cuenta, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "privacidad.exportacion", Descripcion: $"La persona descargó sus datos personales desde el portal ({correo}).",
            EntidadTipo: "CuentaCiudadana", EntidadId: cuenta.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(datos);
    }

    private static async Task<object> ExportarAsync(SgdiDbContext db, string correo, Guid? cuenta, CancellationToken ct)
    {
        var perfil = cuenta is null ? null : await db.CuentasCiudadanas.AsNoTracking().Where(x => x.Id == cuenta)
            .Select(x => new { x.NombreCompleto, x.Correo, x.Identificacion, x.Telefono, x.CanalAvisoMovil, x.CreadoEn, x.CorreoVerificadoEn, x.Activa }).FirstOrDefaultAsync(ct);
        var solicitudes = await db.Solicitudes.AsNoTracking().Where(s => s.SolicitanteCorreo == correo || (cuenta != null && s.CuentaCiudadanaId == cuenta))
            .OrderByDescending(s => s.RecibidaEn)
            .Select(s => new { s.Codigo, tipo = s.Tipo.ToString(), s.Asunto, s.Detalle, s.SolicitanteNombre, s.SolicitanteIdentificacion, s.SolicitanteTelefono, s.MedioNotificacion,
                estado = s.Estado.ToString(), s.RecibidaEn, s.RespondidaEn, s.Respuesta }).ToListAsync(ct);
        var accesos = cuenta is null ? [] : await db.AccesosExpediente.AsNoTracking().Where(a => a.CuentaCiudadanaId == cuenta)
            .Select(a => new { a.Codigo, a.Municipalidad, a.Cargo, a.Motivo, estado = a.Estado.ToString(), a.VenceEl }).ToListAsync(ct);
        var consentimientos = await db.Consentimientos.AsNoTracking().Where(x => x.Correo == correo || (cuenta != null && x.CuentaCiudadanaId == cuenta))
            .Select(x => new { x.Finalidad, x.VersionAviso, x.OtorgadoEn, x.Ip, x.RevocadoEn }).ToListAsync(ct);
        return new
        {
            generado = DateTimeOffset.UtcNow, correo, fundamento = "Ley 8968, art. 7 (derecho de acceso a la información personal)",
            perfil, solicitudes, accesosExpediente = accesos, consentimientos,
        };
    }

    private static async Task<IResult> Registrar(NuevoIncidente s, HttpContext http, SgdiDbContext db, ServicioConsecutivos consecutivos, ServicioNotificaciones avisos,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var detectado = s.DetectadoEn is { } d && d <= ahora ? d : ahora;
        var feriados = await db.Feriados.AsNoTracking().ToListAsync(ct);
        var desde = DateOnly.FromDateTime(detectado.ToOffset(TimeSpan.FromHours(-6)).DateTime);
        var i = new IncidenteDatos
        {
            Codigo = await consecutivos.SiguienteAsync("incidente_datos", ct), DetectadoEn = detectado, Descripcion = s.Descripcion.Trim(), DatosAfectados = s.DatosAfectados.Trim(),
            PersonasAfectadas = s.PersonasAfectadas, Medidas = s.Medidas?.Trim(), AvisarAntes = CalendarioHabil.Sumar(desde, DiasAvisoBrecha, feriados),
            CreadoPor = http.User.IdObligatorio(), CreadoEn = ahora,
        };
        db.IncidentesDatos.Add(i);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "privacidad.incidente", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Vulneración de datos personales {i.Codigo}: {i.DatosAfectados}. Avisar a los titulares antes del {i.AvisarAntes:dd/MM/yyyy}.",
            EntidadTipo: "IncidenteDatos", EntidadId: i.Id.ToString()), ct);
        await avisos.APermisoAsync(Permisos.PrivacidadGestionar, new Aviso("privacidad.incidente", $"Vulneración de datos {i.Codigo}",
            $"Avise a las personas afectadas antes del {i.AvisarAntes:dd/MM/yyyy}.", "/privacidad"), null, ct);
        return Results.Ok(Dto(i, desde));
    }

    private static async Task<IResult> AvisarTitulares(Guid id, AvisoIncidente s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var i = await db.IncidentesDatos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return Results.NotFound();
        if (i.Estado == EstadoIncidenteDatos.Cerrado) return Respuestas.Error("El incidente está cerrado.", 409);
        var correos = s.Correos.Split([',', ';', '\n', '\r', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToLowerInvariant()).Where(c => new EmailAddressAttribute().IsValid(c)).Distinct().Take(20000).ToList();
        if (correos.Count == 0) return Respuestas.Validacion("correos", "Indique al menos un correo válido.");
        var cuerpo = $"Le informamos que el {i.DetectadoEn.ToOffset(TimeSpan.FromHours(-6)):dd/MM/yyyy} se detectó un incidente de seguridad que pudo afectar sus datos personales. " +
            $"Qué ocurrió: {i.Descripcion} Datos comprometidos: {i.DatosAfectados}." + (string.IsNullOrWhiteSpace(i.Medidas) ? "" : $" Medidas adoptadas: {i.Medidas}") +
            (string.IsNullOrWhiteSpace(s.Mensaje) ? "" : $" {s.Mensaje.Trim()}") +
            " Puede ejercer sus derechos de acceso, rectificación y cancelación presentando una solicitud de datos personales (Ley 8968).";
        var enviados = 0;
        foreach (var c in correos)
            if (await PortalCiudadanoApi.EnviarAsync(http.RequestServices, c, c, $"Aviso de seguridad sobre sus datos personales ({i.Codigo})", "Aviso sobre sus datos personales",
                    cuerpo, null, null, ct, "privacidad.incidente")) enviados++;
        i.TitularesAvisadosEn = reloj.GetUtcNow(); i.TitularesAvisados += enviados;
        if (i.Estado == EstadoIncidenteDatos.Abierto) i.Estado = EstadoIncidenteDatos.Notificado;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "privacidad.incidente_aviso", Severidad: SeveridadEvento.Alta,
            Descripcion: $"{i.Codigo}: aviso a {enviados} de {correos.Count} personas afectadas.", EntidadTipo: "IncidenteDatos", EntidadId: i.Id.ToString()), ct);
        return Results.Ok(new { enviados, total = correos.Count });
    }

    private static async Task<IResult> AvisarAgencia(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var i = await db.IncidentesDatos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return Results.NotFound();
        i.AgenciaAvisadaEn ??= reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "privacidad.incidente_prodhab", Descripcion: $"{i.Codigo}: se registró el aviso a la PRODHAB.",
            EntidadTipo: "IncidenteDatos", EntidadId: i.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Cerrar(Guid id, CierreIncidente s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var i = await db.IncidentesDatos.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return Results.NotFound();
        if (i.TitularesAvisadosEn is null && (i.PersonasAfectadas ?? 1) > 0)
            return Respuestas.Error("Antes de cerrar, avise a las personas afectadas (o indique 0 personas afectadas al registrarlo).", 409);
        i.Estado = EstadoIncidenteDatos.Cerrado; i.CerradoEn = reloj.GetUtcNow(); i.Cierre = s.Cierre.Trim();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "privacidad.incidente_cierre", Descripcion: $"{i.Codigo} cerrado: {i.Cierre}",
            EntidadTipo: "IncidenteDatos", EntidadId: i.Id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Avisa una vez al día de las vulneraciones con el plazo de aviso a los titulares vencido. Lo llama la tarea periódica.</summary>
    public static async Task RevisarAsync(IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var hoy = await SolicitudesApi.HoyAsync(sp.GetRequiredService<IServicioParametros>(), sp.GetRequiredService<TimeProvider>(), ct);
        var vencidos = await db.IncidentesDatos.Where(x => x.Estado == EstadoIncidenteDatos.Abierto && x.TitularesAvisadosEn == null && x.AvisarAntes < hoy
            && (x.AlertadoEl == null || x.AlertadoEl < hoy)).Take(50).ToListAsync(ct);
        if (vencidos.Count == 0) return;
        foreach (var x in vencidos) x.AlertadoEl = hoy;
        await db.SaveChangesAsync(ct);
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        foreach (var x in vencidos)
            await avisos.APermisoAsync(Permisos.PrivacidadGestionar, new Aviso("privacidad.incidente_vencido", $"Plazo vencido: {x.Codigo}",
                $"Venció el {x.AvisarAntes:dd/MM/yyyy} el plazo para avisar a las personas afectadas por la vulneración de datos.", "/privacidad"), null, ct);
    }
}
