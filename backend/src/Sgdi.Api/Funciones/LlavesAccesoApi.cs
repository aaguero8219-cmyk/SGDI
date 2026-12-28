using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record LlaveAccesoDto(Guid Id, string Nombre, DateTimeOffset CreadaEn, DateTimeOffset? UltimoUso);
public sealed record OpcionesLlave(string Desafio, JsonElement Opciones);
public sealed record RegistroLlave([Required] string Desafio, [Required, MaxLength(100)] string Nombre, [Required] JsonElement Respuesta);
public sealed record IngresoLlave([Required] string Desafio, [Required] JsonElement Respuesta);

/// <summary>
/// Ingreso con llave de acceso (passkey / WebAuthn). La llave exige verificar a la persona en el dispositivo (huella, rostro o PIN),
/// así que vale como contraseña y segundo factor a la vez. Solo funciona en un sitio con HTTPS (o en localhost) y desde las
/// direcciones autorizadas: la URL pública de SGDI y las de <c>LlavesAcceso:Origenes</c>.
/// </summary>
public static class LlavesAcceso
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(5);
    private const int Maximo = 10;

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var p = app.MapGroup("/api/perfil/llaves").WithTags("Mi perfil").RequireAuthorization();
        p.MapGet("", Listar);
        p.MapPost("/opciones", OpcionesRegistro).RequireRateLimiting("auth");
        p.MapPost("", Registrar).RequireRateLimiting("auth");
        p.MapDelete("/{id:guid}", Quitar);

        var a = app.MapGroup("/api/auth/llave").WithTags("Autenticación").RequireRateLimiting("auth").AllowAnonymous();
        a.MapPost("/opciones", OpcionesIngreso);
        a.MapPost("", Ingresar);
    }

    /// <summary>Origen (esquema://host[:puerto]) desde el que llama el navegador, si está autorizado; si no, null.</summary>
    internal static async Task<string?> OrigenAutorizadoAsync(HttpContext http, IServicioParametros parametros, IConfiguration config, IHostEnvironment entorno, CancellationToken ct)
    {
        var origen = http.Request.Headers.Origin.ToString().TrimEnd('/');
        if (!Uri.TryCreate(origen, UriKind.Absolute, out var uri)) return null;
        var permitidos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in (config["LlavesAcceso:Origenes"] ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)) permitidos.Add(o.TrimEnd('/'));
        if (await parametros.TextoAsync(ClavesParametro.UrlPublica, ct) is { Length: > 0 } url && Uri.TryCreate(url, UriKind.Absolute, out var pub))
            permitidos.Add(pub.GetLeftPart(UriPartial.Authority));
        // WebAuthn solo funciona en un contexto seguro: HTTPS, o localhost durante el desarrollo.
        var seguro = uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback;
        if (!seguro) return null;
        if (permitidos.Contains(uri.GetLeftPart(UriPartial.Authority))) return uri.GetLeftPart(UriPartial.Authority);
        return entorno.IsDevelopment() && uri.IsLoopback ? uri.GetLeftPart(UriPartial.Authority) : null;
    }

    internal static Fido2 Fido(string origen, string empresa) => new(new Fido2Configuration
    {
        RPID = new Uri(origen).Host,
        RPName = string.IsNullOrWhiteSpace(empresa) ? "SGDI" : "SGDI · " + empresa,
        Origins = new HashSet<string> { origen },
    });

    private static string Clave(string tipo, string desafio) => $"llave:{tipo}:{desafio}";

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        return Results.Ok(await db.LlavesAcceso.AsNoTracking().Where(l => l.UsuarioId == yo).OrderBy(l => l.CreadaEn)
            .Select(l => new LlaveAccesoDto(l.Id, l.Nombre, l.CreadaEn, l.UltimoUso)).ToListAsync(ct));
    }

    private static async Task<IResult> OpcionesRegistro(HttpContext http, SgdiDbContext db, IServicioParametros parametros, IConfiguration config,
        IHostEnvironment entorno, IMemoryCache cache, CancellationToken ct)
    {
        var origen = await OrigenAutorizadoAsync(http, parametros, config, entorno, ct);
        if (origen is null) return Respuestas.Error("Las llaves de acceso solo se pueden usar desde la dirección segura (HTTPS) de SGDI.", 400);
        var yo = http.User.IdObligatorio();
        var u = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == yo, ct);
        var existentes = await db.LlavesAcceso.AsNoTracking().Where(l => l.UsuarioId == yo).Select(l => l.CredencialId).ToListAsync(ct);
        if (existentes.Count >= Maximo) return Respuestas.Error($"Ya tiene {Maximo} llaves de acceso. Quite alguna antes de agregar otra.", 400);
        var opciones = Fido(origen, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "").RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User { Id = yo.ToByteArray(), Name = u.NombreUsuario, DisplayName = u.NombreCompleto },
            ExcludeCredentials = existentes.Select(c => new PublicKeyCredentialDescriptor(c)).ToList(),
            AuthenticatorSelection = new AuthenticatorSelection
            {
                ResidentKey = ResidentKeyRequirement.Required,
                UserVerification = UserVerificationRequirement.Required,
            },
            AttestationPreference = AttestationConveyancePreference.None,
        });
        var desafio = Guid.NewGuid().ToString("N");
        cache.Set(Clave("registro", desafio), (yo, origen, opciones.ToJson()), Vigencia);
        return Results.Ok(new OpcionesLlave(desafio, JsonElement.Parse(opciones.ToJson())));
    }

    private static async Task<IResult> Registrar(RegistroLlave s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IMemoryCache cache,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (!cache.TryGetValue(Clave("registro", s.Desafio), out (Guid Usuario, string Origen, string Opciones) pendiente) || pendiente.Usuario != yo)
            return Respuestas.Error("La solicitud venció. Intente de nuevo.", 400);
        cache.Remove(Clave("registro", s.Desafio));
        var nombre = s.Nombre.Trim();
        if (nombre.Length == 0) return Respuestas.Error("Póngale un nombre a la llave (por ejemplo, «Mi teléfono»).", 400);
        RegisteredPublicKeyCredential credencial;
        try
        {
            var respuesta = s.Respuesta.Deserialize<AuthenticatorAttestationRawResponse>() ?? throw new Fido2VerificationException("Respuesta vacía.");
            credencial = await Fido(pendiente.Origen, await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "").MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = respuesta,
                OriginalOptions = CredentialCreateOptions.FromJson(pendiente.Opciones),
                IsCredentialIdUniqueToUserCallback = async (a, c) => !await db.LlavesAcceso.AnyAsync(l => l.CredencialId == a.CredentialId, c),
            }, ct);
        }
        catch (Exception ex) when (ex is Fido2VerificationException or JsonException or FormatException or ArgumentException)
        {
            return Respuestas.Error("No se pudo verificar la llave de acceso. Intente de nuevo.", 400);
        }
        var llave = new LlaveAcceso
        {
            UsuarioId = yo, CredencialId = credencial.Id, ClavePublica = credencial.PublicKey, Contador = credencial.SignCount,
            Nombre = nombre.Length > 100 ? nombre[..100] : nombre, Aaguid = credencial.AaGuid, CreadaEn = reloj.GetUtcNow(),
            Transportes = credencial.Transports is { Length: > 0 } t ? string.Join(',', t.Select(x => x.ToString())) : null,
        };
        db.LlavesAcceso.Add(llave);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "llave_acceso.registrada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Registró la llave de acceso «{llave.Nombre}».", EntidadTipo: "Usuario", EntidadId: yo.ToString()), ct);
        return Results.Ok(new LlaveAccesoDto(llave.Id, llave.Nombre, llave.CreadaEn, null));
    }

    private static async Task<IResult> Quitar(Guid id, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var llave = await db.LlavesAcceso.FirstOrDefaultAsync(l => l.Id == id && l.UsuarioId == yo, ct);
        if (llave is null) return Results.NotFound();
        db.LlavesAcceso.Remove(llave);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "llave_acceso.quitada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Quitó la llave de acceso «{llave.Nombre}».", EntidadTipo: "Usuario", EntidadId: yo.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> OpcionesIngreso(HttpContext http, IServicioParametros parametros, IConfiguration config, IHostEnvironment entorno,
        IMemoryCache cache, CancellationToken ct)
    {
        var origen = await OrigenAutorizadoAsync(http, parametros, config, entorno, ct);
        if (origen is null) return Respuestas.Error("Las llaves de acceso solo se pueden usar desde la dirección segura (HTTPS) de SGDI.", 400);
        // Sin lista de llaves: el navegador ofrece las que la persona tiene para este sitio (no se revela quién tiene llave).
        var opciones = Fido(origen, "").GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Required,
        });
        var desafio = Guid.NewGuid().ToString("N");
        cache.Set(Clave("ingreso", desafio), (origen, opciones.ToJson()), Vigencia);
        return Results.Ok(new OpcionesLlave(desafio, JsonElement.Parse(opciones.ToJson())));
    }

    private static async Task<IResult> Ingresar(IngresoLlave s, HttpContext http, SgdiDbContext db, IServicioParametros parametros, IMemoryCache cache,
        ServicioTokens tokens, ServicioPermisos permisos, IRegistroBitacora bitacora, IContextoUsuario ctxUsuario, TimeProvider reloj, CancellationToken ct)
    {
        const string generico = "No se pudo ingresar con la llave de acceso.";
        if (!cache.TryGetValue(Clave("ingreso", s.Desafio), out (string Origen, string Opciones) pendiente))
            return Respuestas.Error("La solicitud venció. Intente de nuevo.", 401);
        cache.Remove(Clave("ingreso", s.Desafio));
        AuthenticatorAssertionRawResponse? respuesta;
        try { respuesta = s.Respuesta.Deserialize<AuthenticatorAssertionRawResponse>(); }
        catch (JsonException) { respuesta = null; }
        if (respuesta is null) return Respuestas.Error(generico, 401);

        var idCredencial = respuesta.RawId;
        var llave = await db.LlavesAcceso.Include(l => l.Usuario).ThenInclude(u => u!.Unidad).FirstOrDefaultAsync(l => l.CredencialId == idCredencial, ct);
        if (llave?.Usuario is not { } u)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.llave_desconocida", ResultadoEvento.Fallo, SeveridadEvento.Media,
                "Intento de ingreso con una llave de acceso que no está registrada."), ct);
            return Respuestas.Error(generico, 401);
        }
        ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);
        var ahora = reloj.GetUtcNow();
        VerifyAssertionResult resultado;
        try
        {
            resultado = await Fido(pendiente.Origen, "").MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = respuesta,
                OriginalOptions = AssertionOptions.FromJson(pendiente.Opciones),
                StoredPublicKey = llave.ClavePublica,
                StoredSignatureCounter = (uint)llave.Contador,
                IsUserHandleOwnerOfCredentialIdCallback = (a, _) => Task.FromResult(a.UserHandle.AsSpan().SequenceEqual(u.Id.ToByteArray())),
            }, ct);
        }
        catch (Exception ex) when (ex is Fido2VerificationException or FormatException or ArgumentException)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.llave_fallida", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                $"La llave de acceso «{llave.Nombre}» no superó la verificación.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error(generico, 401);
        }
        if (!u.Activo || u.EstaBloqueado(ahora))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.inactivo", ResultadoEvento.Denegado, SeveridadEvento.Media,
                "Ingreso con llave de acceso de una cuenta desactivada o bloqueada.", "Usuario", u.Id.ToString()), ct);
            return Respuestas.Error(generico, 401);
        }
        var exigencia = await ExigenciaFirma.EvaluarAsync(db, parametros, u.Id, ahora, ct);
        if (exigencia.Exigida)
            return Respuestas.Error("Su cuenta solo puede ingresar con firma digital. Use «Ingresar con firma digital».", 403);

        llave.Contador = resultado.SignCount;
        llave.UltimoUso = ahora;
        u.IntentosFallidos = 0;
        return await Autenticacion.CompletarIngresoAsync(u, http, db, tokens, permisos, parametros, bitacora, ahora, "llave de acceso", ct, exigencia.Aviso);
    }
}
