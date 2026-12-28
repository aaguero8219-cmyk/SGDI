using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudInvitarVinculo(bool SoloExigidas);
public sealed record SolicitudAsignarIntento(Guid UsuarioId);

/// <summary>
/// Gestión del paso a la firma digital: invitar por correo a quien no tiene la cédula, atender los intentos de ingreso con
/// tarjetas sin cuenta y ver los certificados con que entró cada persona.
/// </summary>
public static class IngresoFirmaGestion
{
    public const string AccionInvitacion = "ingreso_firma.invitacion";
    public const string AccionRecordatorio = "ingreso_firma.recordatorio";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/ingreso-firma").WithTags("Ingreso con firma digital");
        g.MapPost("/invitar", Invitar).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapGet("/intentos", Intentos).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPost("/intentos/{id:guid}/asignar", Asignar).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapPost("/intentos/{id:guid}/descartar", Descartar).RequierePermiso(Permisos.UsuariosGestionar);
        g.MapGet("/certificados/{usuarioId:guid}", Certificados).RequierePermiso(Permisos.UsuariosVer);
    }

    /// <summary>El aviso que invita a vincular la firma; va por correo siempre (aviso de seguridad).</summary>
    public static Aviso AvisoInvitacion(DateOnly? desde) => new("seguridad.invitacion_firma", "Vincule su firma digital",
        (desde is { } d ? $"A partir del {d:dd/MM/yyyy} su cuenta solo podrá ingresar con firma digital. " : "Ya puede ingresar al sistema con su tarjeta de firma digital, sin contraseña. ") +
        "Entre a Mi perfil › Firma digital y pulse «Vincular mi firma digital»: pasará por RÚBRICA con su tarjeta y su PIN. Toma un minuto.", "/perfil#firma-digital");

    /// <summary>Cuentas activas sin identificación (todas, o solo aquellas a las que se exige o exigirá la firma).</summary>
    internal static async Task<List<Guid>> DestinatariosAsync(SgdiDbContext db, IServicioParametros parametros, bool soloExigidas, DateTimeOffset ahora, CancellationToken ct)
    {
        var q = db.Usuarios.Where(u => u.Activo && u.Identificacion == null);
        if (soloExigidas)
        {
            var solo = await parametros.BooleanoAsync(ClavesParametro.IngresoSoloFirmaDigital, false, ct);
            var roles = ExigenciaFirma.Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaRoles, ct));
            var unidades = ExigenciaFirma.Lista(await parametros.TextoAsync(ClavesParametro.IngresoFirmaUnidades, ct));
            if (!solo && roles.Count == 0 && unidades.Count == 0) return [];
            q = IngresoFirmaApi.Exigidas(db, roles, unidades, solo, ahora).Where(u => u.Identificacion == null);
        }
        return await q.Select(u => u.Id).ToListAsync(ct);
    }

    private static async Task<IResult> Invitar(SolicitudInvitarVinculo s, SgdiDbContext db, IConfiguration config, IServicioParametros parametros, ServicioNotificaciones avisos,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!Oidc.Proveedores(config).Any(p => p.Id == Oidc.IdRubrica))
            return Respuestas.Error("Primero registre el SGDI en RÚBRICA: sin eso, las personas no pueden vincular su firma.", 409);
        var ahora = reloj.GetUtcNow();
        var ids = await DestinatariosAsync(db, parametros, s.SoloExigidas, ahora, ct);
        if (ids.Count == 0) return Results.Ok(new { enviadas = 0 });
        var desde = ExigenciaFirma.Fecha(await parametros.TextoAsync(ClavesParametro.IngresoFirmaDesde, ct));
        var aviso = AvisoInvitacion(desde is { } d && d >= await ExigenciaFirma.HoyAsync(parametros, ahora, ct) ? d : null);
        foreach (var id in ids) await avisos.SeguridadAsync(id, aviso, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, AccionInvitacion, Severidad: SeveridadEvento.Info,
            Descripcion: $"Invitación a vincular la firma digital enviada a {ids.Count} cuenta(s) sin identificación{(s.SoloExigidas ? " a las que se exige la firma" : "")}.",
            Detalle: new { enviadas = ids.Count, s.SoloExigidas }), ct);
        return Results.Ok(new { enviadas = ids.Count });
    }

    private static async Task<IResult> Intentos(SgdiDbContext db, CancellationToken ct)
    {
        var l = await db.IntentosFirmaSinCuenta.AsNoTracking().Where(i => i.Estado == EstadoIntentoFirma.Pendiente).OrderByDescending(i => i.UltimoEn).Take(200)
            .Select(i => new { i.Id, i.Identificacion, i.NombreCertificado, i.Medio, i.Veces, i.CreadoEn, i.UltimoEn }).ToListAsync(ct);
        return Results.Ok(l.Select(i => new { i.Id, Identificacion = Identificaciones.Enmascarar(i.Identificacion), i.NombreCertificado, i.Medio, i.Veces, PrimeroEn = i.CreadoEn, i.UltimoEn }));
    }

    private static async Task<IResult> Asignar(Guid id, SolicitudAsignarIntento s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ConfirmacionReforzada confirmacion,
        TimeProvider reloj, CancellationToken ct)
    {
        var i = await db.IntentosFirmaSinCuenta.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return Respuestas.NoEncontrado("El intento");
        if (i.Estado != EstadoIntentoFirma.Pendiente) return Respuestas.Error("El intento ya fue atendido.", 409);
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == s.UsuarioId, ct);
        if (u is null || !u.Activo) return Respuestas.Validacion("usuarioId", "Elija una cuenta activa.");
        var yo = http.User.IdObligatorio();
        if (u.Id == yo) return Respuestas.Error("No puede asignarse una identificación a sí mismo. Pídalo a otra persona administradora.", 403);
        if (u.Identificacion is not null) return Respuestas.Validacion("usuarioId", "Esa cuenta ya tiene identificación: corríjala en su ficha si corresponde.");
        if (await db.Usuarios.AnyAsync(x => x.Identificacion == i.Identificacion, ct)) return Respuestas.Error("Esa cédula ya pertenece a otra cuenta.", 409);
        if (await confirmacion.RequerirAsync(http, "intento_firma.asignar", new { id, s.UsuarioId }, $"asignar la cédula del certificado de {i.NombreCertificado} a {u.NombreUsuario}", ct) is { } pendiente)
            return pendiente;
        var ahora = reloj.GetUtcNow();
        u.Identificacion = i.Identificacion;
        i.Estado = EstadoIntentoFirma.Asignado;
        i.UsuarioAsignadoId = u.Id;
        i.ResueltoPorId = yo;
        i.ResueltoEn = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.identificacion", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Identificación de {u.NombreUsuario} registrada desde un intento de ingreso con firma ({Identificaciones.Enmascarar(i.Identificacion)}, certificado de «{i.NombreCertificado}»).",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString(), Detalle: new { intento = i.Id }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Descartar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var i = await db.IntentosFirmaSinCuenta.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (i is null) return Respuestas.NoEncontrado("El intento");
        if (i.Estado != EstadoIntentoFirma.Pendiente) return Respuestas.Error("El intento ya fue atendido.", 409);
        i.Estado = EstadoIntentoFirma.Descartado;
        i.ResueltoPorId = http.User.IdObligatorio();
        i.ResueltoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ingreso_firma.intento_descartado", Severidad: SeveridadEvento.Info,
            Descripcion: $"Se descartó el intento de ingreso con la firma de «{i.NombreCertificado}» ({Identificaciones.Enmascarar(i.Identificacion)}).", EntidadTipo: "IntentoFirmaSinCuenta", EntidadId: i.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Certificados(Guid usuarioId, SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.CertificadosIngreso.AsNoTracking().Where(c => c.UsuarioId == usuarioId).OrderByDescending(c => c.UltimoEn)
            .Select(c => new { c.Serie, c.Emisor, c.NombreCertificado, c.Medio, c.Veces, PrimeroEn = c.CreadoEn, c.UltimoEn }).ToListAsync(ct));
}

/// <summary>
/// Recordatorio automático: 7 días y 1 día antes de la fecha desde la que se exige la firma por rol o unidad, avisa por
/// correo a las cuentas alcanzadas que aún no tienen la cédula. Cada recordatorio se envía una sola vez (queda en la bitácora).
/// </summary>
public sealed class RecordatoriosFirma(IServiceScopeFactory alcances, TimeProvider reloj, ILogger<RecordatoriosFirma> log) : BackgroundService
{
    public static readonly int[] DiasAntes = [7, 1];

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(3), ct);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var a = alcances.CreateAsyncScope();
                await RevisarAsync(a.ServiceProvider, reloj.GetUtcNow(), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo el recordatorio de la firma digital."); }
            await Task.Delay(TimeSpan.FromHours(1), ct);
        }
    }

    /// <summary>Devuelve cuántas personas recibieron el recordatorio en esta vuelta (0 si no tocaba).</summary>
    public static async Task<int> RevisarAsync(IServiceProvider sp, DateTimeOffset ahora, CancellationToken ct)
    {
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var desde = ExigenciaFirma.Fecha(await parametros.TextoAsync(ClavesParametro.IngresoFirmaDesde, ct));
        if (desde is not { } d) return 0;
        var dias = d.DayNumber - (await ExigenciaFirma.HoyAsync(parametros, ahora, ct)).DayNumber;
        if (!DiasAntes.Contains(dias)) return 0;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var clave = $"{d:yyyy-MM-dd}|{dias}";
        if (await db.Bitacora.AnyAsync(e => e.Accion == IngresoFirmaGestion.AccionRecordatorio && e.EntidadId == clave, ct)) return 0;
        var ids = await IngresoFirmaGestion.DestinatariosAsync(db, parametros, true, ahora, ct);
        var avisos = sp.GetRequiredService<ServicioNotificaciones>();
        var aviso = IngresoFirmaGestion.AvisoInvitacion(d) with { Titulo = dias == 1 ? "Mañana solo podrá ingresar con firma digital" : $"En {dias} días solo podrá ingresar con firma digital" };
        foreach (var id in ids) await avisos.SeguridadAsync(id, aviso, ct);
        await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, IngresoFirmaGestion.AccionRecordatorio,
            Severidad: SeveridadEvento.Info, Descripcion: $"Recordatorio de la firma digital ({dias} día(s) antes del {d:dd/MM/yyyy}) a {ids.Count} cuenta(s) sin identificación.",
            EntidadTipo: "RecordatorioFirma", EntidadId: clave, Detalle: new { enviadas = ids.Count, dias }), ct);
        return ids.Count;
    }
}
