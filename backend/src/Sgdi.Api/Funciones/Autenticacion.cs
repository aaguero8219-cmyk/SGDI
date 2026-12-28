using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudIngreso([Required, MaxLength(200)] string Usuario, [Required, MaxLength(256)] string Contrasena);
public sealed record SolicitudMfa([Required] string Desafio, [Required, MaxLength(10)] string Codigo);

public sealed record UsuarioSesion(Guid Id, string NombreUsuario, string NombreCompleto, string Correo, string? Cargo, string? Unidad,
    bool MfaActivo, bool DebeCambiarContrasena, bool DebeConfigurarMfa, IReadOnlyList<string> Roles, IReadOnlyList<string> Permisos,
    IReadOnlyList<string>? NombresRoles = null);

/// <param name="Aviso">Mensaje para mostrar tras el ingreso (por ejemplo, la fecha desde la que se exigirá la firma digital).</param>
public sealed record RespuestaIngreso(bool RequiereMfa, string? Desafio, string? Token, DateTimeOffset? ExpiraEn, UsuarioSesion? Usuario, string? Aviso = null);

public sealed record OpcionMenuDto(string Codigo, string Titulo, string Grupo, string Ruta, string Icono, bool EnConstruccion);

public static class Autenticacion
{
    // Un solo mensaje para usuario inexistente, contraseña errada y cuenta bloqueada: no revela cuál de los tres ocurrió.

    private const string MensajeGenerico = "Usuario o contraseña incorrectos. Tras varios intentos fallidos la cuenta se bloquea unos minutos.";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Autenticación").RequireRateLimiting("auth");
        g.MapPost("/ingresar", Ingresar).AllowAnonymous();
        g.MapPost("/mfa", VerificarMfa).AllowAnonymous();
        // Estas dos usan la cookie de renovación: se exige JSON, que un formulario de otro sitio (incluso un subdominio) no puede enviar
        // sin pasar por CORS. Así no se puede forzar la rotación o el cierre de la sesión de otra persona (CSRF).
        g.MapPost("/renovar", Renovar).AllowAnonymous().AddEndpointFilter(SoloJson);
        g.MapPost("/salir", Salir).AllowAnonymous().AddEndpointFilter(SoloJson);
        app.MapGet("/api/auth/yo", Yo).WithTags("Autenticación").RequireAuthorization();
        app.MapGet("/api/auth/menu", Menu).WithTags("Autenticación").RequireAuthorization();
    }

    internal static async ValueTask<object?> SoloJson(EndpointFilterInvocationContext ctx, EndpointFilterDelegate siguiente)
        => ctx.HttpContext.Request.HasJsonContentType() ? await siguiente(ctx) : Respuestas.Error("Solicitud no válida.", 415);

    private static async Task<IResult> Ingresar(SolicitudIngreso s, HttpContext http, SgdiDbContext db, ServicioContrasenas contrasenas,
        IServicioParametros parametros, ServicioTokens tokens, ServicioPermisos permisos, IRegistroBitacora bitacora, IContextoUsuario ctxUsuario,
        TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var clave = s.Usuario.Trim().ToLowerInvariant();
        var u = await db.Usuarios.Include(x => x.Unidad).FirstOrDefaultAsync(x => x.NombreUsuario == clave || x.Correo == clave, ct);

        if (u is null)
        {
            // Mismo costo que una verificación real: no revela si el usuario existe.
            contrasenas.Verificar(new Usuario { NombreUsuario = "-", NombreCompleto = "-", Correo = "-", HashContrasena = HashFicticio }, s.Contrasena, out _);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.fallido", ResultadoEvento.Fallo, SeveridadEvento.Media,
                "Intento de ingreso con un usuario inexistente.", Detalle: new { usuario = Recortar(clave) }, Usuario: Recortar(clave)), ct);
            return Respuestas.Error(MensajeGenerico, 401);
        }

        ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);

        if (u.EstaBloqueado(ahora))
        {
            // Con la cuenta bloqueada no se evalúa la contraseña (mismo costo con el hash ficticio) y la respuesta es la genérica:
            // antes, un 423 solo para la contraseña correcta permitía seguir adivinando durante el bloqueo.
            contrasenas.Verificar(new Usuario { NombreUsuario = "-", NombreCompleto = "-", Correo = "-", HashContrasena = HashFicticio }, s.Contrasena, out _);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.bloqueado", ResultadoEvento.Denegado, SeveridadEvento.Media,
                "Intento de ingreso con la cuenta bloqueada.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error(MensajeGenerico, 401);
        }

        var correcta = contrasenas.Verificar(u, s.Contrasena, out var rehash);

        if (!correcta)
        {
            var limite = await parametros.EnteroAsync(ClavesParametro.IntentosBloqueo, 5, ct);
            u.IntentosFallidos++;
            var bloquear = u.IntentosFallidos >= limite;
            if (bloquear)
            {
                u.BloqueadoHasta = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.MinutosBloqueo, 15, ct));
                u.IntentosFallidos = 0;
            }
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, bloquear ? "cuenta.bloqueada" : "ingreso.fallido",
                ResultadoEvento.Fallo, bloquear ? SeveridadEvento.Alta : SeveridadEvento.Media,
                bloquear ? $"Cuenta bloqueada tras {limite} intentos fallidos." : "Contraseña incorrecta.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error(MensajeGenerico, 401);
        }

        if (!u.Activo)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.inactivo", ResultadoEvento.Denegado, SeveridadEvento.Media,
                "Intento de ingreso con una cuenta desactivada.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error(MensajeGenerico, 401);
        }

        var exigencia = await ExigenciaFirma.EvaluarAsync(db, parametros, u.Id, ahora, ct);
        if (exigencia.Exigida)
        {
            if (!exigencia.Administrador)
            {
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.solo_firma", ResultadoEvento.Denegado, SeveridadEvento.Media,
                    $"Ingreso con contraseña rechazado: se exige firma digital ({exigencia.Motivo}).", "Usuario", u.Id.ToString()), ct);
                return Respuestas.Error("Su cuenta solo puede ingresar con firma digital. Use «Ingresar con firma digital».", 403);
            }
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ingreso.emergencia", ResultadoEvento.Exito, SeveridadEvento.Alta,
                $"Ingreso con contraseña de una cuenta administradora a la que se exige firma digital ({exigencia.Motivo}): acceso de emergencia.", "Usuario", u.Id.ToString()), ct);
        }

        if (rehash) u.HashContrasena = contrasenas.Hash(u, s.Contrasena);
        // Con MFA, el contador de fallos solo vuelve a cero al completar el segundo factor: si no, repetir «contraseña correcta +
        // códigos errados» permitiría adivinar el TOTP sin llegar nunca al bloqueo.
        if (!u.MfaActivo) u.IntentosFallidos = 0;
        await db.SaveChangesAsync(ct);

        if (u.MfaActivo)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.contrasena_valida", Descripcion: "Contraseña válida; se solicita el segundo factor.",
                EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
            return Results.Ok(new RespuestaIngreso(true, tokens.Desafio(u.Id), null, null, null));
        }

        return await CompletarIngresoAsync(u, http, db, tokens, permisos, parametros, bitacora, ahora, "contraseña", ct, exigencia.Aviso);
    }

    private static async Task<IResult> VerificarMfa(SolicitudMfa s, HttpContext http, SgdiDbContext db, ServicioTokens tokens, ServicioMfa mfa,
        ServicioPermisos permisos, IServicioParametros parametros, IRegistroBitacora bitacora, IContextoUsuario ctxUsuario, TimeProvider reloj, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var id = tokens.LeerDesafio(s.Desafio);
        if (id is null) return Respuestas.Error("La verificación venció. Ingrese de nuevo su usuario y contraseña.", 401);
        var u = await db.Usuarios.Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (u is null || !u.Activo || !u.MfaActivo || u.SecretoMfaCifrado is null || u.EstaBloqueado(ahora))
            return Respuestas.Error("No se pudo completar la verificación.", 401);

        ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);
        if (!mfa.VerificarCodigo(mfa.Descifrar(u.SecretoMfaCifrado), s.Codigo, u.Id))
        {
            var limite = await parametros.EnteroAsync(ClavesParametro.IntentosBloqueo, 5, ct);
            u.IntentosFallidos++;
            var bloquear = u.IntentosFallidos >= limite;
            if (bloquear)
            {
                u.BloqueadoHasta = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.MinutosBloqueo, 15, ct));
                u.IntentosFallidos = 0;
            }
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, bloquear ? "cuenta.bloqueada" : "mfa.fallido",
                ResultadoEvento.Fallo, bloquear ? SeveridadEvento.Alta : SeveridadEvento.Media, "Código de verificación incorrecto.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error("El código no es válido o ya venció.", 401);
        }

        u.IntentosFallidos = 0;
        return await CompletarIngresoAsync(u, http, db, tokens, permisos, parametros, bitacora, ahora, "contraseña + TOTP", ct,
            (await ExigenciaFirma.EvaluarAsync(db, parametros, u.Id, ahora, ct)).Aviso);
    }

    internal static async Task<IResult> CompletarIngresoAsync(Usuario u, HttpContext http, SgdiDbContext db, ServicioTokens tokens, ServicioPermisos permisos,
        IServicioParametros parametros, IRegistroBitacora bitacora, DateTimeOffset ahora, string metodo, CancellationToken ct, string? aviso = null)
    {
        u.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        var ip = http.Connection.RemoteIpAddress?.ToString();
        var agente = http.Request.Headers.UserAgent.ToString();
        var emitido = await tokens.AbrirSesionAsync(u, ip, agente.Length > 400 ? agente[..400] : agente, ct);
        ServicioTokens.EscribirCookie(http, emitido.Renovacion, ahora.AddHours(await parametros.EnteroAsync(ClavesParametro.HorasRenovacion, 12, ct)));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.exitoso", Descripcion: $"Ingreso con {metodo}.",
            EntidadTipo: "Sesion", EntidadId: emitido.SesionId.ToString(), Detalle: new { metodo, sesion = emitido.SesionId }), ct);
        var dto = await UsuarioDtoAsync(u, permisos, parametros, ct);
        return Results.Ok(new RespuestaIngreso(false, null, emitido.Token, emitido.ExpiraEn, dto, aviso));
    }

    private static async Task<IResult> Renovar(HttpContext http, ServicioTokens tokens, ServicioPermisos permisos, IServicioParametros parametros,
        IRegistroBitacora bitacora, IContextoUsuario ctxUsuario, CancellationToken ct)
    {
        if (!http.Request.Cookies.TryGetValue(ServicioTokens.Cookie, out var renovacion) || string.IsNullOrEmpty(renovacion))
            return Respuestas.Error("No hay sesión.", 401);
        var (estado, emitido, sesion) = await tokens.RenovarAsync(renovacion, ct);
        if (estado == ServicioTokens.EstadoRenovacion.Reutilizada && sesion is not null)
        {
            ((ContextoUsuarioHttp)ctxUsuario).Fijar(sesion.UsuarioId, sesion.Usuario?.NombreUsuario ?? "?");
            permisos.InvalidarSesion(sesion.Id);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "sesion.token_reutilizado", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                "Se presentó un token de renovación ya usado: la sesión se revocó por posible robo.", "Sesion", sesion.Id.ToString()), ct);
        }
        if (emitido is null || sesion?.Usuario is null)
        {
            ServicioTokens.BorrarCookie(http);
            return Respuestas.Error("La sesión terminó. Ingrese de nuevo.", 401);
        }
        ServicioTokens.EscribirCookie(http, emitido.Renovacion, sesion.ExpiraEn);
        var dto = await UsuarioDtoAsync(sesion.Usuario, permisos, parametros, ct);
        return Results.Ok(new RespuestaIngreso(false, null, emitido.Token, emitido.ExpiraEn, dto));
    }

    private static async Task<IResult> Salir(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora,
        IContextoUsuario ctxUsuario, TimeProvider reloj, CancellationToken ct)
    {
        if (http.Request.Cookies.TryGetValue(ServicioTokens.Cookie, out var renovacion) && !string.IsNullOrEmpty(renovacion))
        {
            var huella = Huellas.Sha256(renovacion);
            var sesion = await db.Sesiones.Include(s => s.Usuario).FirstOrDefaultAsync(s => s.HuellaRenovacion == huella && s.RevocadaEn == null, ct);
            if (sesion is not null)
            {
                ((ContextoUsuarioHttp)ctxUsuario).Fijar(sesion.UsuarioId, sesion.Usuario?.NombreUsuario ?? "?");
                sesion.RevocadaEn = reloj.GetUtcNow();
                sesion.MotivoRevocacion = "Cierre de sesión";
                await db.SaveChangesAsync(ct);
                permisos.InvalidarSesion(sesion.Id);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "sesion.cerrada", Descripcion: "Cierre de sesión voluntario.",
                    EntidadTipo: "Sesion", EntidadId: sesion.Id.ToString()), ct);
            }
        }
        ServicioTokens.BorrarCookie(http);
        return Results.NoContent();
    }

    private static async Task<IResult> Yo(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IServicioParametros parametros, CancellationToken ct)
    {
        var id = http.User.IdObligatorio();
        var u = await db.Usuarios.AsNoTracking().Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Id == id, ct);
        return u is null ? Results.Unauthorized() : Results.Ok(await UsuarioDtoAsync(u, permisos, parametros, ct));
    }

    /// <summary>Menú parametrizado filtrado por los permisos efectivos del usuario.</summary>
    private static async Task<IResult> Menu(HttpContext http, SgdiDbContext db, ServicioPermisos permisos, CancellationToken ct)
    {
        var estado = await permisos.EstadoAsync(http.User.IdObligatorio(), ct);
        var opciones = await db.Menu.AsNoTracking().Where(m => m.Activa).OrderBy(m => m.Orden).ToListAsync(ct);
        // «a|b»: basta con uno de los permisos.
        return Results.Ok(opciones.Where(m => m.Permiso is null || m.Permiso.Split('|').Any(estado.Permisos.Contains))
            .Select(m => new OpcionMenuDto(m.Codigo, m.Titulo, m.Grupo, m.Ruta, m.Icono, m.EnConstruccion)));
    }

    internal static async Task<UsuarioSesion> UsuarioDtoAsync(Usuario u, ServicioPermisos permisos, IServicioParametros parametros, CancellationToken ct)
    {
        var estado = await permisos.EstadoAsync(u.Id, ct);
        var mfaObligatorio = await parametros.BooleanoAsync(ClavesParametro.MfaObligatorio, false, ct);
        var vigencia = await parametros.EnteroAsync(ClavesParametro.VigenciaContrasenaDias, 0, ct);
        var vencida = vigencia > 0 && u.ContrasenaCambiadaEn is { } c && c.AddDays(vigencia) < DateTimeOffset.UtcNow;
        return new UsuarioSesion(u.Id, u.NombreUsuario, u.NombreCompleto, u.Correo, u.Cargo, u.Unidad?.Nombre, u.MfaActivo,
            u.DebeCambiarContrasena || vencida, mfaObligatorio && !u.MfaActivo, estado.Roles, estado.Permisos.Order().ToList(),
            estado.Roles.Select(r => RolesSistema.Buscar(r)?.Nombre ?? r).ToList());
    }

    private static string Recortar(string s) => s.Length > 80 ? s[..80] : s;

    // Hash PBKDF2 de una contraseña aleatoria descartada: solo iguala el tiempo de respuesta.
    private static readonly string HashFicticio = new Microsoft.AspNetCore.Identity.PasswordHasher<Usuario>()
        .HashPassword(new Usuario { NombreUsuario = "-", NombreCompleto = "-", Correo = "-" }, Guid.NewGuid().ToString());
}
