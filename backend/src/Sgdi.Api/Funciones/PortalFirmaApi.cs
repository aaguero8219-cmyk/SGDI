using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.ComponentModel.DataAnnotations;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record CiudadanoFirmaTicket([Required, MaxLength(4000)] string Ticket);
public sealed record CiudadanoFirmaVincular([Required, MaxLength(4000)] string Ticket, [Required, MaxLength(254)] string Correo, [Required, MaxLength(200)] string Contrasena);
/// <summary>Identidad comprobada por RÚBRICA mientras la persona termina de vincularla a una cuenta.</summary>
public sealed record IdentidadFirma(string Cedula, string Nombre, string? Certificado);

/// <summary>
/// Ingreso al portal ciudadano con la tarjeta de Firma Digital, por RÚBRICA (OpenID Connect, código con PKCE). Usa la
/// misma aplicación registrada para el ingreso de funcionarios (sección <c>Rubrica</c>), con su propia dirección de
/// retorno. La cuenta se encuentra por la cédula comprobada con la tarjeta (<see cref="CuentaCiudadana.CedulaFirma"/>);
/// la primera vez la persona la vincula a su cuenta (correo y contraseña) o crea una. RÚBRICA no entrega correo, por eso
/// la cuenta sigue necesitando uno verificado.
/// </summary>
public static class PortalFirmaApi
{
    private const string CookieEstado = "sgdi_portal_firma";
    private const string RutaCookie = "/api/ciudadano/firma";
    private const string PropositoEstado = "Sgdi.PortalFirma.Estado.v1";
    private const string PropositoVinculo = "Sgdi.PortalFirma.Vinculo.v1";
    private const string PropositoIngreso = "Sgdi.PortalFirma.Ingreso.v1";
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> Usados = new();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup(RutaCookie).WithTags("Portal ciudadano").AllowAnonymous().RequireRateLimiting("auth");
        g.MapGet("/disponible", async (IConfiguration config, IServicioParametros parametros, CancellationToken ct) => Results.Ok(new { disponible = await ProveedorAsync(config, parametros, ct) is not null }));
        g.MapGet("/iniciar", Iniciar);
        g.MapGet("/retorno", Retorno);
        g.MapPost("/canjear", Canjear);
        g.MapPost("/vincular", Vincular);
    }

    private static async Task<ProveedorOidc?> ProveedorAsync(IConfiguration config, IServicioParametros parametros, CancellationToken ct)
        => await parametros.BooleanoAsync(ClavesParametro.RubricaPortal, false, ct) ? Oidc.Proveedores(config).FirstOrDefault(p => p.Id == Oidc.IdRubrica) : null;

    private static string RetornoUri(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}{RutaCookie}/retorno";

    private sealed record Estado(string State, string Nonce, string Verificador, string Volver);

    /// <summary>Solo rutas del portal (evita redirecciones abiertas).</summary>
    internal static string VolverSeguro(string? v) => v is { Length: > 7 } && v.StartsWith("/portal", StringComparison.Ordinal) && !v.Contains("//") && !v.Contains('\\') ? v : "/portal/solicitudes";

    private static IResult Fallo(string mensaje) => Results.Redirect("/portal/ingresar#firma-error=" + Uri.EscapeDataString(mensaje));

    private static async Task<IResult> Iniciar(HttpContext http, IConfiguration config, IHttpClientFactory fabrica, IDataProtectionProvider proteccion, IServicioParametros parametros,
        CancellationToken ct, string? volver = null)
    {
        var p = await ProveedorAsync(config, parametros, ct);
        if (p is null) return Fallo("El ingreso con Firma Digital no está disponible.");
        Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration meta;
        try { meta = await Oidc.Metadatos(p, fabrica).GetConfigurationAsync(ct); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException) { return Fallo("No se pudo contactar a RÚBRICA. Intente más tarde."); }
        var verificador = Oidc.Base64Url(RandomNumberGenerator.GetBytes(32));
        var estado = new Estado(Oidc.Base64Url(RandomNumberGenerator.GetBytes(24)), Oidc.Base64Url(RandomNumberGenerator.GetBytes(24)), verificador, VolverSeguro(volver));
        http.Response.Cookies.Append(CookieEstado, proteccion.CreateProtector(PropositoEstado).ToTimeLimitedDataProtector().Protect(JsonSerializer.Serialize(estado), TimeSpan.FromMinutes(10)),
            new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = RutaCookie, MaxAge = TimeSpan.FromMinutes(10), IsEssential = true });
        var reto = Oidc.Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
        return Results.Redirect($"{meta.AuthorizationEndpoint}?response_type=code&client_id={Uri.EscapeDataString(p.ClienteId)}&redirect_uri={Uri.EscapeDataString(RetornoUri(http))}" +
            $"&scope={Uri.EscapeDataString(p.Alcances)}&state={estado.State}&nonce={estado.Nonce}&code_challenge={reto}&code_challenge_method=S256");
    }

    private static async Task<IResult> Retorno(HttpContext http, IConfiguration config, IHttpClientFactory fabrica, IDataProtectionProvider proteccion, SgdiDbContext db,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct,
        string? code = null, string? state = null, string? error = null, string? error_description = null)
    {
        var p = await ProveedorAsync(config, parametros, ct);
        if (p is null) return Fallo("El ingreso con Firma Digital no está disponible.");
        Estado? estado = null;
        if (http.Request.Cookies.TryGetValue(CookieEstado, out var cookie))
        {
            try { estado = JsonSerializer.Deserialize<Estado>(proteccion.CreateProtector(PropositoEstado).ToTimeLimitedDataProtector().Unprotect(cookie)); }
            catch (CryptographicException) { estado = null; }
        }
        http.Response.Cookies.Delete(CookieEstado, new CookieOptions { Path = RutaCookie, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, HttpOnly = true });

        async Task<IResult> Rechazar(string motivo, string mensaje)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.firma_fallida", ResultadoEvento.Fallo, SeveridadEvento.Media,
                $"Ingreso al portal con Firma Digital rechazado: {motivo}", Usuario: "ciudadano:firma"), ct);
            return Fallo(mensaje);
        }

        // RÚBRICA manda el motivo en palabras (sin tildes) cuando la persona cancela o la tarjeta no sirve: se muestra tal cual.
        if (error is not null) return await Rechazar($"RÚBRICA respondió «{error}»", error == "access_denied" && !string.IsNullOrWhiteSpace(error_description) ? error_description : "No se completó la identificación con la tarjeta.");
        if (estado is null || state is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(state), Encoding.ASCII.GetBytes(estado.State)))
            return await Rechazar("state ausente, vencido o distinto", "La solicitud de ingreso venció. Intente de nuevo.");
        if (string.IsNullOrEmpty(code)) return await Rechazar("sin código", "No se recibió la autorización.");

        var gestor = Oidc.Metadatos(p, fabrica);
        var meta = await gestor.GetConfigurationAsync(ct);
        var cuerpo = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RetornoUri(http), ["client_id"] = p.ClienteId, ["code_verifier"] = estado.Verificador,
        };
        if (!string.IsNullOrEmpty(p.ClienteSecreto)) cuerpo["client_secret"] = p.ClienteSecreto;
        using var r = await fabrica.CreateClient("oidc").PostAsync(meta.TokenEndpoint, new FormUrlEncodedContent(cuerpo), ct);
        var json = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) return await Rechazar($"el canje del código falló ({(int)r.StatusCode})", "No se pudo completar el ingreso con RÚBRICA.");
        var idToken = JsonElement.Parse(json).TryGetProperty("id_token", out var t) ? t.GetString() : null;
        if (idToken is null) return await Rechazar("respuesta sin id_token", "RÚBRICA no devolvió la identidad.");
        var validacion = new TokenValidationParameters
        {
            ValidIssuer = meta.Issuer, ValidAudience = p.ClienteId, IssuerSigningKeys = meta.SigningKeys, ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(2), RequireSignedTokens = true,
        };
        var resultado = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, validacion);
        if (!resultado.IsValid && resultado.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            gestor.RequestRefresh();
            validacion.IssuerSigningKeys = (await gestor.GetConfigurationAsync(ct)).SigningKeys;
            resultado = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, validacion);
        }
        if (!resultado.IsValid) return await Rechazar($"id_token inválido: {resultado.Exception?.Message}", "La identidad recibida no es válida.");
        string? C(string n) => resultado.Claims.TryGetValue(n, out var v) ? v?.ToString() : null;
        if (C("nonce") != estado.Nonce) return await Rechazar("nonce distinto", "La identidad recibida no es válida.");
        var cedula = Identificaciones.Normalizar(C("cedula") ?? C("sub"));
        if (cedula is null) return await Rechazar("identidad sin cédula", "La identidad recibida no trae la cédula.");
        var nombre = (C("name") ?? string.Join(' ', new[] { C("given_name"), C("family_name") }.Where(x => !string.IsNullOrWhiteSpace(x)))).Trim();
        var ahora = reloj.GetUtcNow();

        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.CedulaFirma == cedula, ct);
        if (c is { CorreoVerificadoEn: not null })
        {
            if (!c.Activa) return await Rechazar($"cuenta inactiva ({Identificaciones.Enmascarar(cedula)})", "Su cuenta del portal está desactivada.");
            c.UltimoIngreso = ahora; c.IntentosFallidos = 0; c.BloqueadaHasta = null;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.ingreso_firma",
                Descripcion: $"Ingreso al portal ciudadano con Firma Digital: {c.Correo} (certificado {C("certificado_serie") ?? "?"}).",
                EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + c.Correo), ct);
            var boleto = proteccion.CreateProtector(PropositoIngreso).ToTimeLimitedDataProtector().Protect(c.Id + "|" + c.Sello + "|" + Oidc.Base64Url(RandomNumberGenerator.GetBytes(16)), TimeSpan.FromMinutes(2));
            return Results.Redirect("/portal/ingresar#firma-ok=" + Uri.EscapeDataString(boleto) + "&volver=" + Uri.EscapeDataString(estado.Volver));
        }
        if (c is not null)
            return Fallo($"Su firma está vinculada a una cuenta que aún no confirmó el correo ({Enmascarar(c.Correo)}). Use el código que le enviamos.");
        // Sin cuenta vinculada: la persona elige vincular la suya o crear una (en el portal), con este comprobante de 15 minutos.
        var ticket = Ticket(proteccion, new IdentidadFirma(cedula, nombre.Length > 200 ? nombre[..200] : nombre, C("certificado_serie")));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.firma_valida",
            Descripcion: $"Firma Digital válida en el portal ({Identificaciones.Enmascarar(cedula)}), sin cuenta vinculada: se ofrece vincular o crear una.", Usuario: "ciudadano:firma"), ct);
        return Results.Redirect("/portal/ingresar#firma-vincular=" + Uri.EscapeDataString(ticket) + "&nombre=" + Uri.EscapeDataString(nombre) +
            "&cedula=" + Uri.EscapeDataString(Identificaciones.Enmascarar(cedula)) + "&volver=" + Uri.EscapeDataString(estado.Volver));
    }

    internal static string Enmascarar(string correo)
    {
        var i = correo.IndexOf('@');
        return i <= 1 ? correo : correo[0] + new string('•', Math.Min(6, i - 1)) + correo[i..];
    }

    internal static string Ticket(IDataProtectionProvider proteccion, IdentidadFirma id)
        => proteccion.CreateProtector(PropositoVinculo).ToTimeLimitedDataProtector().Protect(JsonSerializer.Serialize(id), TimeSpan.FromMinutes(15));

    /// <summary>La identidad del comprobante, o null si es falso o venció.</summary>
    internal static IdentidadFirma? LeerTicket(IDataProtectionProvider proteccion, string? ticket)
    {
        if (string.IsNullOrWhiteSpace(ticket)) return null;
        try { return JsonSerializer.Deserialize<IdentidadFirma>(proteccion.CreateProtector(PropositoVinculo).ToTimeLimitedDataProtector().Unprotect(ticket)); }
        catch (CryptographicException) { return null; }
        catch (JsonException) { return null; }
    }

    /// <summary>Cambia el boleto de un solo uso (2 minutos) por la sesión: así el token de sesión nunca viaja en la dirección.</summary>
    private static async Task<IResult> Canjear(CiudadanoFirmaTicket s, SgdiDbContext db, IDataProtectionProvider proteccion, OpcionesJwt jwt, TimeProvider reloj, CancellationToken ct)
    {
        string texto;
        try { texto = proteccion.CreateProtector(PropositoIngreso).ToTimeLimitedDataProtector().Unprotect(s.Ticket); }
        catch (CryptographicException) { return Respuestas.Error("El ingreso venció. Vuelva a ingresar con la tarjeta.", 401); }
        var partes = texto.Split('|');
        if (partes.Length != 3 || !Guid.TryParse(partes[0], out var id) || !int.TryParse(partes[1], out var sello)) return Respuestas.Error("El ingreso no es válido.", 401);
        var ahora = reloj.GetUtcNow();
        // Un solo uso: el boleto se anota (vence a los 2 minutos, así que basta recordarlo ese rato).
        if (Usados.Count > 10_000) foreach (var k in Usados.Where(x => x.Value < ahora).Select(x => x.Key).ToList()) Usados.TryRemove(k, out _);
        if (!Usados.TryAdd(partes[2], ahora.AddMinutes(3))) return Respuestas.Error("Ese ingreso ya se usó. Vuelva a ingresar con la tarjeta.", 401);
        var c = await db.CuentasCiudadanas.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        // Si cambió la contraseña entre tanto (sello distinto) o la firma se desvinculó, el boleto ya no vale.
        if (c is null || !c.Activa || c.CorreoVerificadoEn is null || c.CedulaFirma is null || c.Sello != sello) return Respuestas.Error("El ingreso no es válido.", 401);
        return Results.Ok(PortalCiudadanoApi.Emitir(c, jwt, ahora));
    }

    /// <summary>Vincula la firma a una cuenta existente: prueba que la cuenta es suya con el correo y la contraseña.</summary>
    private static async Task<IResult> Vincular(CiudadanoFirmaVincular s, SgdiDbContext db, IDataProtectionProvider proteccion, OpcionesJwt jwt, IRegistroBitacora bitacora,
        TimeProvider reloj, CancellationToken ct)
    {
        var id = LeerTicket(proteccion, s.Ticket);
        if (id is null) return Respuestas.Validacion("ticket", "La identificación con la tarjeta venció. Vuelva a ingresar con Firma Digital.");
        var correo = s.Correo.Trim().ToLowerInvariant();
        var ahora = reloj.GetUtcNow();
        const string Mal = "Correo o contraseña incorrectos. Tras varios intentos fallidos la cuenta se bloquea unos minutos.";
        var c = await db.CuentasCiudadanas.FirstOrDefaultAsync(x => x.Correo == correo, ct);
        var ficticia = new CuentaCiudadana { Correo = "-", NombreCompleto = "-", HashContrasena = PortalCiudadanoApi.HashFicticio };
        if (c is null || c.BloqueadaHasta is { } b && b > ahora)
        {
            PortalCiudadanoApi.Hasher.VerifyHashedPassword(ficticia, PortalCiudadanoApi.HashFicticio, s.Contrasena);
            return Respuestas.Error(Mal, 401);
        }
        if (PortalCiudadanoApi.Hasher.VerifyHashedPassword(c, c.HashContrasena, s.Contrasena) == PasswordVerificationResult.Failed || !c.Activa)
        {
            c.IntentosFallidos++;
            if (c.IntentosFallidos >= 5) { c.BloqueadaHasta = ahora.AddMinutes(15); c.IntentosFallidos = 0; }
            await db.SaveChangesAsync(ct);
            return Respuestas.Error(Mal, 401);
        }
        if (c.CorreoVerificadoEn is null) return Respuestas.Error("Primero confirme su correo con el código que le enviamos.", 403);
        if (c.CedulaFirma is { } otra && otra != id.Cedula) return Respuestas.Validacion("correo", "Esa cuenta ya está vinculada a otra Firma Digital.");
        // Una cédula, una cuenta: si quedó en una cuenta sin confirmar, se le quita.
        foreach (var vieja in await db.CuentasCiudadanas.Where(x => x.CedulaFirma == id.Cedula && x.Id != c.Id).ToListAsync(ct))
        {
            if (vieja.CorreoVerificadoEn is not null) return Respuestas.Validacion("correo", $"Su Firma Digital ya está vinculada a otra cuenta ({Enmascarar(vieja.Correo)}).");
            vieja.CedulaFirma = null; vieja.FirmaVinculadaEn = null;
        }
        c.CedulaFirma = id.Cedula; c.FirmaVinculadaEn = ahora; c.Identificacion = id.Cedula;
        c.IntentosFallidos = 0; c.BloqueadaHasta = null; c.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ciudadano.firma_vinculada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Firma Digital ({Identificaciones.Enmascarar(id.Cedula)}, certificado {id.Certificado ?? "?"}) vinculada a la cuenta del portal {correo}.",
            EntidadTipo: "CuentaCiudadana", EntidadId: c.Id.ToString(), Usuario: "ciudadano:" + correo), ct);
        return Results.Ok(PortalCiudadanoApi.Emitir(c, jwt, ahora));
    }
}
