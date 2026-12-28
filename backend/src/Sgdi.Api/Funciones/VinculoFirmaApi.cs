using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudRechazoVinculo([MaxLength(500)] string? Motivo);

/// <summary>
/// «Vincular mi firma digital»: la persona, ya dentro con su contraseña, pasa por RÚBRICA y su cuenta queda con la cédula del
/// certificado. Si el nombre del certificado coincide con el de la cuenta se aplica sola; si no, la administración la aprueba.
/// </summary>
public static class VinculoFirmaApi
{
    internal const string CookieVincular = "sgdi_oidc_vincular";
    private const string Proposito = "Sgdi.Oidc.Vincular.v1";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/perfil/firma-digital").WithTags("Perfil").RequireAuthorization();
        p.MapGet("/", MiEstado);
        p.MapPost("/vincular", Preparar).AddEndpointFilter(Autenticacion.SoloJson);

        var a = app.MapGroup("/api/ingreso-firma/vinculos").WithTags("Ingreso con firma digital");
        a.MapGet("/", Listar).RequierePermiso(Permisos.UsuariosGestionar);
        a.MapPost("/{id:guid}/aprobar", Aprobar).RequierePermiso(Permisos.UsuariosGestionar);
        a.MapPost("/{id:guid}/rechazar", Rechazar).RequierePermiso(Permisos.UsuariosGestionar);
    }

    private static bool RubricaConfigurada(IConfiguration config) => Oidc.Proveedores(config).Any(x => x.Id == Oidc.IdRubrica);

    private static async Task<IResult> MiEstado(HttpContext http, SgdiDbContext db, IConfiguration config, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo).Select(x => new { x.Identificacion }).FirstAsync(ct);
        var vinculada = await db.VinculosExternos.AnyAsync(v => v.UsuarioId == yo && v.Proveedor == Oidc.IdRubrica, ct);
        var ultima = await db.SolicitudesVinculoFirma.AsNoTracking().Where(s => s.UsuarioId == yo).OrderByDescending(s => s.CreadoEn)
            .Select(s => new { s.Estado, s.NombreCertificado, s.Motivo, s.CreadoEn, s.ResueltaEn, s.Automatica }).FirstOrDefaultAsync(ct);
        return Results.Ok(new
        {
            disponible = RubricaConfigurada(config),
            identificacion = u.Identificacion is null ? null : Identificaciones.Enmascarar(u.Identificacion),
            vinculada,
            ultima = ultima is null ? null : new { estado = ultima.Estado.ToString(), ultima.NombreCertificado, ultima.Motivo, ultima.CreadoEn, ultima.ResueltaEn, ultima.Automatica },
        });
    }

    /// <summary>
    /// Deja en una cookie (solo la ve el inicio del ingreso con RÚBRICA) quién pide el vínculo, por 2 minutos. La interfaz
    /// navega luego a <c>/api/auth/oidc/rubrica/iniciar?vincular=1</c>; así el identificador nunca viaja en la dirección.
    /// </summary>
    private static async Task<IResult> Preparar(HttpContext http, SgdiDbContext db, IConfiguration config, IDataProtectionProvider proteccion, CancellationToken ct)
    {
        if (!RubricaConfigurada(config)) return Respuestas.Error("El ingreso con RÚBRICA no está configurado. Avise a la administración.", 409);
        var yo = http.User.IdObligatorio();
        var u = await db.Usuarios.AsNoTracking().Where(x => x.Id == yo).Select(x => new { x.Identificacion }).FirstAsync(ct);
        if (u.Identificacion is not null && await db.VinculosExternos.AnyAsync(v => v.UsuarioId == yo && v.Proveedor == Oidc.IdRubrica, ct))
            return Respuestas.Error("Su firma digital ya está vinculada a su cuenta.", 409);
        var boleto = proteccion.CreateProtector(Proposito).ToTimeLimitedDataProtector().Protect(yo.ToString(), TimeSpan.FromMinutes(2));
        http.Response.Cookies.Append(CookieVincular, boleto, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth/oidc", MaxAge = TimeSpan.FromMinutes(2), IsEssential = true,
        });
        return Results.Ok(new { url = $"/api/auth/oidc/{Oidc.IdRubrica}/iniciar?vincular=1" });
    }

    /// <summary>Lee y borra la cookie del vínculo: la cuenta que lo pidió, o nulo si venció o fue alterada.</summary>
    internal static Guid? LeerBoleto(HttpContext http, IDataProtectionProvider proteccion)
    {
        if (!http.Request.Cookies.TryGetValue(CookieVincular, out var v) || string.IsNullOrEmpty(v)) return null;
        http.Response.Cookies.Delete(CookieVincular, new CookieOptions { Path = "/api/auth/oidc", Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, HttpOnly = true });
        try { return Guid.TryParse(proteccion.CreateProtector(Proposito).ToTimeLimitedDataProtector().Unprotect(v), out var id) ? id : null; }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
    }

    internal static IResult AlPerfil(string clave, string valor) => Results.Redirect($"/perfil#{clave}={Uri.EscapeDataString(valor)}");

    /// <summary>
    /// Cada palabra del nombre de la cuenta (sin tildes ni mayúsculas, de dos letras o más) aparece en el nombre del certificado,
    /// y coinciden al menos dos. «José Chaves» coincide con «JOSE ANTONIO CHAVES ROJAS (FIRMA)».
    /// </summary>
    public static bool NombresCoinciden(string? cuenta, string? certificado)
    {
        static HashSet<string> Palabras(string? s)
        {
            var sinTildes = new string((s ?? "").Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
            return sinTildes.ToUpperInvariant().Split(sinTildes.Where(c => !char.IsLetter(c)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.Length >= 2).ToHashSet();
        }
        var a = Palabras(cuenta);
        var b = Palabras(certificado);
        if (a.Count < 2) return false;
        return a.All(b.Contains);
    }

    /// <summary>Paso final del vínculo, llamado desde el retorno de RÚBRICA con la identidad ya validada.</summary>
    internal static async Task<IResult> CompletarAsync(Guid usuarioId, ProveedorOidc p, string sujeto, string? cedulaClaim, string? nombre, string? serie,
        SgdiDbContext db, IRegistroBitacora bitacora, IContextoUsuario ctxUsuario, DateTimeOffset ahora, CancellationToken ct)
    {
        var u = await db.Usuarios.FirstOrDefaultAsync(x => x.Id == usuarioId, ct);
        if (u is null || !u.Activo) return AlPerfil("firma-error", "Su cuenta no está activa.");
        ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);
        var cedula = Identificaciones.Normalizar(cedulaClaim ?? sujeto);
        nombre = (nombre ?? "").Trim();
        if (nombre.Length > 200) nombre = nombre[..200];

        async Task<IResult> Negar(string motivo, string mensaje)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculo_rechazado", ResultadoEvento.Denegado, SeveridadEvento.Media,
                $"Vínculo de firma digital rechazado: {motivo}", "Usuario", u.Id.ToString()), ct);
            return AlPerfil("firma-error", mensaje);
        }

        if (cedula is null) return await Negar("la identidad no trae la cédula", "La identidad recibida no trae la cédula.");
        if (u.Identificacion is not null && u.Identificacion != cedula)
            return await Negar($"la cuenta ya tiene otra identificación ({Identificaciones.Enmascarar(u.Identificacion)})",
                "Su cuenta ya tiene registrada otra identificación. Pida a la administración que la revise.");
        if (await db.Usuarios.AnyAsync(x => x.Identificacion == cedula && x.Id != u.Id, ct))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculo_duplicado", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Se intentó vincular a {u.NombreUsuario} una firma cuya cédula ({Identificaciones.Enmascarar(cedula)}) ya es de otra cuenta.", "Usuario", u.Id.ToString()), ct);
            return AlPerfil("firma-error", "Esa cédula ya pertenece a otra cuenta del sistema. Avise a la administración.");
        }

        await AsegurarVinculoExternoAsync(db, u.Id, p.Id, sujeto, ahora, ct);
        if (u.Identificacion == cedula)
        {
            await db.SaveChangesAsync(ct);
            return AlPerfil("firma-vinculada", "ya");
        }

        // Una sola solicitud viva por persona: la nueva reemplaza la pendiente anterior.
        foreach (var vieja in await db.SolicitudesVinculoFirma.Where(s => s.UsuarioId == u.Id && s.Estado == EstadoVinculoFirma.Pendiente).ToListAsync(ct))
        {
            vieja.Estado = EstadoVinculoFirma.Rechazada;
            vieja.Motivo = "Reemplazada por una solicitud nueva.";
            vieja.ResueltaEn = ahora;
        }
        var automatica = NombresCoinciden(u.NombreCompleto, nombre);
        var s = new SolicitudVinculoFirma
        {
            UsuarioId = u.Id, Identificacion = cedula, NombreCertificado = nombre.Length == 0 ? "(sin nombre)" : nombre, SerieCertificado = serie,
            Estado = automatica ? EstadoVinculoFirma.Aprobada : EstadoVinculoFirma.Pendiente, Automatica = automatica, ResueltaEn = automatica ? ahora : null, CreadoEn = ahora,
        };
        db.SolicitudesVinculoFirma.Add(s);
        if (automatica) u.Identificacion = cedula;
        await db.SaveChangesAsync(ct);

        if (automatica)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculada", Severidad: SeveridadEvento.Alta,
                Descripcion: $"{u.NombreUsuario} vinculó su firma digital ({Identificaciones.Enmascarar(cedula)}, certificado de «{s.NombreCertificado}»): el nombre coincide con el de la cuenta.",
                EntidadTipo: "Usuario", EntidadId: u.Id.ToString(), Detalle: new { serie, automatica = true }), ct);
            return AlPerfil("firma-vinculada", "1");
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculo_solicitado", Severidad: SeveridadEvento.Media,
            Descripcion: $"{u.NombreUsuario} pidió vincular la firma de «{s.NombreCertificado}» ({Identificaciones.Enmascarar(cedula)}): el nombre no coincide con el de la cuenta, queda para aprobación.",
            EntidadTipo: "SolicitudVinculoFirma", EntidadId: s.Id.ToString(), Detalle: new { serie }), ct);
        return AlPerfil("firma-pendiente", "1");
    }

    private static async Task AsegurarVinculoExternoAsync(SgdiDbContext db, Guid usuarioId, string proveedor, string sujeto, DateTimeOffset ahora, CancellationToken ct)
    {
        var v = await db.VinculosExternos.FirstOrDefaultAsync(x => x.Proveedor == proveedor && x.Sujeto == sujeto, ct);
        if (v is null) db.VinculosExternos.Add(new VinculoExterno { UsuarioId = usuarioId, Proveedor = proveedor, Sujeto = sujeto, Correo = null });
        else if (v.UsuarioId != usuarioId) v.UsuarioId = usuarioId;
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, string? estado = "Pendiente")
    {
        var q = db.SolicitudesVinculoFirma.AsNoTracking();
        if (Enum.TryParse<EstadoVinculoFirma>(estado, true, out var e)) q = q.Where(s => s.Estado == e);
        var l = await q.OrderByDescending(s => s.CreadoEn).Take(200).Select(s => new
        {
            s.Id, s.UsuarioId, Usuario = s.Usuario!.NombreUsuario, NombreCuenta = s.Usuario.NombreCompleto, Unidad = s.Usuario.Unidad == null ? null : s.Usuario.Unidad.Nombre,
            s.NombreCertificado, s.Identificacion, s.SerieCertificado, Estado = s.Estado.ToString(), s.Automatica, s.Motivo, s.CreadoEn, s.ResueltaEn,
        }).ToListAsync(ct);
        return Results.Ok(l.Select(s => new
        {
            s.Id, s.UsuarioId, s.Usuario, s.NombreCuenta, s.Unidad, s.NombreCertificado, Identificacion = Identificaciones.Enmascarar(s.Identificacion), s.SerieCertificado,
            s.Estado, s.Automatica, s.Motivo, s.CreadoEn, s.ResueltaEn,
        }));
    }

    private static async Task<IResult> Aprobar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, ConfirmacionReforzada confirmacion,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await db.SolicitudesVinculoFirma.Include(x => x.Usuario).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s?.Usuario is null) return Respuestas.NoEncontrado("La solicitud");
        if (s.Estado != EstadoVinculoFirma.Pendiente) return Respuestas.Error("La solicitud ya fue resuelta.", 409);
        var yo = http.User.IdObligatorio();
        if (s.UsuarioId == yo) return Respuestas.Error("No puede aprobar el vínculo de su propia firma. Pídalo a otra persona administradora.", 403);
        var u = s.Usuario;
        if (u.Identificacion is not null && u.Identificacion != s.Identificacion)
            return Respuestas.Error("La cuenta ya tiene otra identificación. Corríjala en Usuarios si corresponde.", 409);
        if (await db.Usuarios.AnyAsync(x => x.Identificacion == s.Identificacion && x.Id != u.Id, ct))
            return Respuestas.Error("Esa cédula ya pertenece a otra cuenta.", 409);
        if (await confirmacion.RequerirAsync(http, "vinculo_firma.aprobar", new { id }, $"vincular la firma digital de {u.NombreUsuario}", ct) is { } pendiente) return pendiente;
        var ahora = reloj.GetUtcNow();
        u.Identificacion = s.Identificacion;
        s.Estado = EstadoVinculoFirma.Aprobada;
        s.ResueltaPorId = yo;
        s.ResueltaEn = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculada", Severidad: SeveridadEvento.Alta,
            Descripcion: $"Se aprobó el vínculo de la firma de «{s.NombreCertificado}» ({Identificaciones.Enmascarar(s.Identificacion)}) a la cuenta {u.NombreUsuario}.",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString(), Detalle: new { solicitud = s.Id, automatica = false }), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Rechazar(Guid id, SolicitudRechazoVinculo r, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var s = await db.SolicitudesVinculoFirma.Include(x => x.Usuario).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s?.Usuario is null) return Respuestas.NoEncontrado("La solicitud");
        if (s.Estado != EstadoVinculoFirma.Pendiente) return Respuestas.Error("La solicitud ya fue resuelta.", 409);
        s.Estado = EstadoVinculoFirma.Rechazada;
        s.Motivo = string.IsNullOrWhiteSpace(r.Motivo) ? "Rechazada por la administración." : r.Motivo.Trim();
        s.ResueltaPorId = http.User.IdObligatorio();
        s.ResueltaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.firma_vinculo_no_aprobado", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se rechazó el vínculo de la firma de «{s.NombreCertificado}» a {s.Usuario.NombreUsuario}: {s.Motivo}", EntidadTipo: "Usuario", EntidadId: s.UsuarioId.ToString()), ct);
        return Results.NoContent();
    }
}
