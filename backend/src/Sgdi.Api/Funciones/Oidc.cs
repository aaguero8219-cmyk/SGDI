using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

/// <summary>Un proveedor de identidad OpenID Connect (Entra ID, Google, Keycloak, ADFS, Okta…), en <c>Autenticacion:Oidc:Proveedores:{id}</c>.</summary>
public sealed class ProveedorOidc
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Autoridad { get; set; } = "";
    public string ClienteId { get; set; } = "";
    public string? ClienteSecreto { get; set; }
    public string Alcances { get; set; } = "openid profile email";
    /// <summary>Si la cuenta no existe, crearla con el rol y la unidad por defecto. Si no, solo entran cuentas ya registradas.</summary>
    public bool CrearUsuarios { get; set; }
    public string? RolPorDefecto { get; set; }
    public string? UnidadPorDefecto { get; set; }
    /// <summary>Vincular por correo solo si el proveedor lo declara verificado (email_verified). Desactivar solo en proveedores corporativos de confianza.</summary>
    public bool ExigirCorreoVerificado { get; set; } = true;
    /// <summary>Solo para desarrollo: permite una autoridad http.</summary>
    public bool PermitirHttp { get; set; }
    /// <summary>La cuenta se busca por la identificación (cédula normalizada del claim «cedula» o «sub»), no por el correo.</summary>
    public bool VincularPorCedula { get; set; }
    /// <summary>Ingreso con la tarjeta de firma digital (RÚBRICA): vale como ingreso fuerte y es el único permitido si así se parametriza.</summary>
    public bool FirmaDigital { get; set; }
}

/// <summary>
/// Ingreso con OpenID Connect: flujo de código de autorización con PKCE, state y nonce en una cookie protegida de corta
/// vida, validación del id_token contra las claves publicadas por el proveedor (firma, emisor, audiencia, nonce, vigencia).
/// La cuenta se encuentra por el vínculo (proveedor + sujeto) o por el correo verificado; la sesión es la misma del ingreso local.
/// </summary>
public static class Oidc
{
    private const string CookieEstado = "sgdi_oidc";
    private static readonly ConcurrentDictionary<string, ConfigurationManager<OpenIdConnectConfiguration>> Configuraciones = new();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/publico/oidc", async (IConfiguration config, IServicioParametros parametros, CancellationToken ct)
                => Results.Ok((await DisponiblesAsync(config, parametros, ct)).Select(p => new { p.Id, p.Nombre, p.FirmaDigital })))
            .WithTags("Público").AllowAnonymous();
        var g = app.MapGroup("/api/auth/oidc").WithTags("Autenticación").AllowAnonymous().RequireRateLimiting("auth");
        g.MapGet("/{id}/iniciar", Iniciar);
        g.MapGet("/{id}/retorno", Retorno);
    }

    public const string IdRubrica = "rubrica";

    /// <summary>
    /// Los proveedores configurados en <c>Autenticacion:Oidc:Proveedores</c> y, si tiene aplicación registrada, RÚBRICA
    /// (sección <c>Rubrica</c> de Integraciones: el dominio parametrizado es la autoridad).
    /// </summary>
    public static IReadOnlyList<ProveedorOidc> Proveedores(IConfiguration config)
    {
        var l = config.GetSection("Autenticacion:Oidc:Proveedores").GetChildren().Select(s =>
        {
            var p = new ProveedorOidc { Id = s.Key };
            s.Bind(p);
            p.Id = s.Key;
            if (string.IsNullOrWhiteSpace(p.Nombre)) p.Nombre = s.Key;
            return p;
        }).Where(p => p.Id != IdRubrica && !string.IsNullOrWhiteSpace(p.Autoridad) && !string.IsNullOrWhiteSpace(p.ClienteId)).ToList();
        var r = config.GetSection("Rubrica");
        if (!string.IsNullOrWhiteSpace(r["ClienteId"]))
            l.Add(new ProveedorOidc
            {
                Id = IdRubrica, Nombre = "Firma digital (RÚBRICA)",
                Autoridad = (string.IsNullOrWhiteSpace(r["Url"]) ? ClienteRubrica.UrlPorDefecto : r["Url"]!).Trim().TrimEnd('/') + "/",
                ClienteId = r["ClienteId"]!, ClienteSecreto = r["ClienteSecreto"], Alcances = "openid profile firma_digital",
                VincularPorCedula = true, FirmaDigital = true, ExigirCorreoVerificado = true,
            });
        return l;
    }

    /// <summary>
    /// Los que se ofrecen ahora: RÚBRICA solo si su ingreso está activo; con «ingreso solo con firma digital», solo los de firma.
    /// </summary>
    public static async Task<IReadOnlyList<ProveedorOidc>> DisponiblesAsync(IConfiguration config, IServicioParametros parametros, CancellationToken ct)
    {
        var rubrica = await parametros.BooleanoAsync(ClavesParametro.RubricaIngreso, false, ct);
        var soloFirma = await parametros.BooleanoAsync(ClavesParametro.IngresoSoloFirmaDigital, false, ct);
        return Proveedores(config).Where(p => p.FirmaDigital ? rubrica : !soloFirma).ToList();
    }

    internal static ConfigurationManager<OpenIdConnectConfiguration> Metadatos(ProveedorOidc p, IHttpClientFactory http)
        => Configuraciones.GetOrAdd(p.Id + "|" + p.Autoridad, _ => new ConfigurationManager<OpenIdConnectConfiguration>(
            p.Autoridad.TrimEnd('/') + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
            new HttpDocumentRetriever(http.CreateClient("oidc")) { RequireHttps = !p.PermitirHttp }));

    private static string RetornoUri(HttpContext http, string id) => $"{http.Request.Scheme}://{http.Request.Host}/api/auth/oidc/{Uri.EscapeDataString(id)}/retorno";

    internal static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <param name="Vincular">Cuenta que pidió vincular su firma desde «Mi perfil» (no abre sesión: liga la cédula).</param>
    private sealed record Estado(string Proveedor, string State, string Nonce, string Verificador, string Volver, Guid? Vincular = null, Guid? Confirmar = null, Guid? ConfirmarUsuario = null);

    private static async Task<IResult> Iniciar(string id, HttpContext http, IConfiguration config, IHttpClientFactory fabrica, IDataProtectionProvider proteccion,
        IServicioParametros parametros, CancellationToken ct, string? volver = null, string? vincular = null, string? confirmar = null)
    {
        Guid? cuentaVincular = null;
        (Guid Sesion, Guid Usuario)? confirmacion = null;
        ProveedorOidc? p;
        if (confirmar is not null)
        {
            // Confirmación reforzada con la tarjeta por RÚBRICA (en una ventana aparte): tampoco depende del parámetro de ingreso.
            confirmacion = ConfirmacionRubrica.LeerBoleto(http, proteccion);
            if (confirmacion is null) return ConfirmacionRubrica.Pagina(false, "La solicitud venció. Repita el cambio.");
            p = Proveedores(config).FirstOrDefault(x => x.Id == id && x.FirmaDigital && x.VincularPorCedula);
            if (p is null) return ConfirmacionRubrica.Pagina(false, "La confirmación con RÚBRICA no está configurada.");
        }
        else if (vincular is not null)
        {
            // Vincular la firma no depende de que el ingreso con RÚBRICA esté activo: así se vinculan las cuentas antes de exigirlo.
            cuentaVincular = VinculoFirmaApi.LeerBoleto(http, proteccion);
            if (cuentaVincular is null) return VinculoFirmaApi.AlPerfil("firma-error", "La solicitud venció. Intente de nuevo desde Mi perfil.");
            p = Proveedores(config).FirstOrDefault(x => x.Id == id && x.FirmaDigital && x.VincularPorCedula);
            if (p is null) return VinculoFirmaApi.AlPerfil("firma-error", "El ingreso con firma digital no está configurado.");
        }
        else
        {
            p = (await DisponiblesAsync(config, parametros, ct)).FirstOrDefault(x => x.Id == id);
            if (p is null) return Respuestas.NoEncontrado("El proveedor de identidad");
        }
        OpenIdConnectConfiguration meta;
        try { meta = await Metadatos(p, fabrica).GetConfigurationAsync(ct); }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException)
        {
            if (confirmacion is not null) return ConfirmacionRubrica.Pagina(false, $"No se pudo contactar a {p.Nombre}.");
            return cuentaVincular is null ? Results.Redirect("/acceso#oidc-error=" + Uri.EscapeDataString($"No se pudo contactar a {p.Nombre}."))
                : VinculoFirmaApi.AlPerfil("firma-error", $"No se pudo contactar a {p.Nombre}.");
        }

        var verificador = Base64Url(RandomNumberGenerator.GetBytes(32));
        var estado = new Estado(p.Id, Base64Url(RandomNumberGenerator.GetBytes(24)), Base64Url(RandomNumberGenerator.GetBytes(24)), verificador, VolverSeguro(volver), cuentaVincular,
            confirmacion?.Sesion, confirmacion?.Usuario);
        var protegido = proteccion.CreateProtector("Sgdi.Oidc.v1").ToTimeLimitedDataProtector().Protect(JsonSerializer.Serialize(estado), TimeSpan.FromMinutes(10));
        // Lax: el retorno llega por una navegación de nivel superior desde el proveedor.
        http.Response.Cookies.Append(CookieEstado, protegido, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/api/auth/oidc", MaxAge = TimeSpan.FromMinutes(10), IsEssential = true,
        });
        var reto = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verificador)));
        var url = $"{meta.AuthorizationEndpoint}?response_type=code&client_id={Uri.EscapeDataString(p.ClienteId)}&redirect_uri={Uri.EscapeDataString(RetornoUri(http, p.Id))}" +
                  $"&scope={Uri.EscapeDataString(p.Alcances)}&state={estado.State}&nonce={estado.Nonce}&code_challenge={reto}&code_challenge_method=S256";
        return Results.Redirect(url);
    }

    /// <summary>Solo rutas internas de la interfaz (evita redirecciones abiertas).</summary>
    private static string VolverSeguro(string? v) => v is { Length: > 1 } && v[0] == '/' && v[1] != '/' && v[1] != '\\' ? v : "/inicio";

    private static IResult Fallo(string mensaje, bool vincular = false, bool confirmar = false)
        => confirmar ? ConfirmacionRubrica.Pagina(false, mensaje) : vincular ? VinculoFirmaApi.AlPerfil("firma-error", mensaje) : Results.Redirect("/acceso#oidc-error=" + Uri.EscapeDataString(mensaje));

    private static async Task<IResult> Retorno(string id, HttpContext http, IConfiguration config, IHttpClientFactory fabrica, IDataProtectionProvider proteccion,
        SgdiDbContext db, ServicioTokens tokens, ServicioPermisos permisos, IServicioParametros parametros, IRegistroBitacora bitacora, IContextoUsuario ctxUsuario,
        TimeProvider reloj, ILogger<ProveedorOidc> log, CancellationToken ct, string? code = null, string? state = null, string? error = null, string? error_description = null)
    {
        Estado? estado = null;
        if (http.Request.Cookies.TryGetValue(CookieEstado, out var cookie))
        {
            try { estado = JsonSerializer.Deserialize<Estado>(proteccion.CreateProtector("Sgdi.Oidc.v1").ToTimeLimitedDataProtector().Unprotect(cookie)); }
            catch (CryptographicException) { estado = null; }
        }
        http.Response.Cookies.Delete(CookieEstado, new CookieOptions { Path = "/api/auth/oidc", Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, HttpOnly = true });
        var vincular = estado?.Vincular;
        var confirmar = estado?.Confirmar is not null;
        var p = vincular is null && !confirmar ? (await DisponiblesAsync(config, parametros, ct)).FirstOrDefault(x => x.Id == id)
            : Proveedores(config).FirstOrDefault(x => x.Id == id && x.FirmaDigital && x.VincularPorCedula);
        if (p is null) return Fallo("Ese medio de ingreso no está disponible.", vincular is not null, confirmar);

        async Task<IResult> Rechazar(string motivo, string mensaje)
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion,
                confirmar ? "confirmacion.invalida" : vincular is null ? "ingreso.oidc_fallido" : "usuario.firma_vinculo_fallido",
                ResultadoEvento.Fallo, SeveridadEvento.Media, $"{(confirmar ? "Confirmación con tarjeta" : vincular is null ? "Ingreso" : "Vínculo de firma")} con {p.Nombre} rechazado: {motivo}",
                Detalle: new { proveedor = p.Id, motivo }), ct);
            return Fallo(mensaje, vincular is not null, confirmar);
        }

        if (error is not null) return await Rechazar($"el proveedor respondió «{error}» {error_description}", $"{p.Nombre} no autorizó el ingreso.");
        if (estado is null || estado.Proveedor != p.Id || state is null || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(state), Encoding.ASCII.GetBytes(estado.State)))
            return await Rechazar("state ausente, vencido o distinto (posible CSRF)", "La solicitud de ingreso venció. Intente de nuevo.");
        if (string.IsNullOrEmpty(code)) return await Rechazar("sin código de autorización", "No se recibió la autorización.");

        var gestor = Metadatos(p, fabrica);
        var meta = await gestor.GetConfigurationAsync(ct);
        // Canje del código (con el verificador PKCE).
        var cliente = fabrica.CreateClient("oidc");
        var cuerpo = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RetornoUri(http, p.Id), ["client_id"] = p.ClienteId, ["code_verifier"] = estado.Verificador,
        };
        if (!string.IsNullOrEmpty(p.ClienteSecreto)) cuerpo["client_secret"] = p.ClienteSecreto;
        using var r = await cliente.PostAsync(meta.TokenEndpoint, new FormUrlEncodedContent(cuerpo), ct);
        var json = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) return await Rechazar($"el canje del código falló ({(int)r.StatusCode})", "No se pudo completar el ingreso con el proveedor.");
        var idToken = JsonElement.Parse(json).TryGetProperty("id_token", out var t) ? t.GetString() : null;
        if (idToken is null) return await Rechazar("respuesta sin id_token", "El proveedor no devolvió la identidad.");

        var validacion = new TokenValidationParameters
        {
            ValidIssuer = meta.Issuer, ValidAudience = p.ClienteId, IssuerSigningKeys = meta.SigningKeys, ValidateLifetime = true, ClockSkew = TimeSpan.FromMinutes(2),
            RequireSignedTokens = true,
        };
        var resultado = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, validacion);
        if (!resultado.IsValid && resultado.Exception is SecurityTokenSignatureKeyNotFoundException)
        {
            gestor.RequestRefresh(); // el proveedor pudo rotar sus claves
            validacion.IssuerSigningKeys = (await gestor.GetConfigurationAsync(ct)).SigningKeys;
            resultado = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, validacion);
        }
        if (!resultado.IsValid) return await Rechazar($"id_token inválido: {resultado.Exception?.Message}", "La identidad recibida no es válida.");
        var claims = resultado.Claims;
        string? C(string n) => claims.TryGetValue(n, out var v) ? v?.ToString() : null;
        if (C("nonce") != estado.Nonce) return await Rechazar("nonce distinto (posible repetición)", "La identidad recibida no es válida.");
        var sujeto = C("sub");
        if (string.IsNullOrEmpty(sujeto)) return await Rechazar("id_token sin sub", "La identidad recibida no es válida.");
        var correo = (C("email") ?? C("preferred_username") ?? C("upn"))?.Trim().ToLowerInvariant();
        var verificado = C("email_verified") is { } ev && (ev.Equals("true", StringComparison.OrdinalIgnoreCase));
        if (estado.Confirmar is { } sesionConfirmar && estado.ConfirmarUsuario is { } usuarioConfirmar)
            return await ConfirmacionRubrica.CompletarAsync(sesionConfirmar, usuarioConfirmar, C("cedula") ?? sujeto, C("certificado_serie"), db, bitacora, reloj.GetUtcNow(), ct);
        if (vincular is { } cuenta)
        {
            var nombreCert = C("name") ?? string.Join(' ', new[] { C("given_name"), C("family_name") }.Where(x => !string.IsNullOrWhiteSpace(x)));
            return await VinculoFirmaApi.CompletarAsync(cuenta, p, sujeto, C("cedula"), nombreCert, C("certificado_serie"), db, bitacora, ctxUsuario, reloj.GetUtcNow(), ct);
        }

        var ahora = reloj.GetUtcNow();
        var vinculo = await db.VinculosExternos.Include(v => v.Usuario!).ThenInclude(u => u.Unidad).FirstOrDefaultAsync(v => v.Proveedor == p.Id && v.Sujeto == sujeto, ct);
        var u = vinculo?.Usuario;
        var cedula = p.VincularPorCedula ? Dominio.FirmaDigital.Identificaciones.Normalizar(C("cedula") ?? sujeto) : null;
        // Firma digital: la cuenta es la que tiene esa identificación (y si el vínculo apunta a otra, manda la identificación).
        if (p.VincularPorCedula)
        {
            if (cedula is null) return await Rechazar("identidad sin cédula", "La identidad recibida no trae la cédula.");
            if (u is not null && u.Identificacion != cedula) u = null;
            u ??= await db.Usuarios.Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Identificacion == cedula, ct);
            if (u is null)
            {
                await RegistroIngresoFirma.IntentoSinCuentaAsync(db, cedula, C("name"), C("certificado_serie"), "rubrica", ahora, ct);
                return await Rechazar($"ninguna cuenta tiene la identificación {Dominio.FirmaDigital.Identificaciones.Enmascarar(cedula)}",
                    "Su firma digital es válida, pero ninguna cuenta del sistema tiene su número de identificación. Solicite que lo registren en su cuenta.");
            }
            if (vinculo is null)
            {
                db.VinculosExternos.Add(new VinculoExterno { UsuarioId = u.Id, Proveedor = p.Id, Sujeto = sujeto, Correo = null });
                await db.SaveChangesAsync(ct);
            }
            else if (vinculo.UsuarioId != u.Id)
            {
                vinculo.UsuarioId = u.Id;
                await db.SaveChangesAsync(ct);
            }
        }
        else if (u is null && correo is not null && (verificado || !p.ExigirCorreoVerificado))
        {
            u = await db.Usuarios.Include(x => x.Unidad).FirstOrDefaultAsync(x => x.Correo == correo, ct);
            if (u is null && p.CrearUsuarios)
            {
                var nombre = C("name") ?? correo;
                var usuarioBase = new string(correo.Split('@')[0].Where(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-').ToArray());
                var nombreUsuario = usuarioBase;
                for (var i = 2; await db.Usuarios.AnyAsync(x => x.NombreUsuario == nombreUsuario, ct); i++) nombreUsuario = $"{usuarioBase}{i}";
                u = new Usuario
                {
                    NombreUsuario = nombreUsuario, NombreCompleto = nombre.Length > 160 ? nombre[..160] : nombre, Correo = correo, DebeCambiarContrasena = false,
                    UnidadId = p.UnidadPorDefecto is null ? null : await db.Unidades.Where(x => x.Codigo == p.UnidadPorDefecto).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct),
                };
                if (p.RolPorDefecto is not null && await db.Roles.FirstOrDefaultAsync(x => x.Codigo == p.RolPorDefecto && x.Activo, ct) is { } rol)
                    u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rol.Id, AsignadoEn = ahora });
                db.Usuarios.Add(u);
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.alta_oidc", Severidad: SeveridadEvento.Media,
                    Descripcion: $"Alta automática de {correo} al ingresar con {p.Nombre}.", EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
            }
            if (u is not null)
            {
                db.VinculosExternos.Add(new VinculoExterno { UsuarioId = u.Id, Proveedor = p.Id, Sujeto = sujeto, Correo = correo });
                await db.SaveChangesAsync(ct);
            }
        }
        if (u is null)
            return await Rechazar($"sin cuenta para {(correo ?? "(sin correo)")}{(correo is not null && !verificado && p.ExigirCorreoVerificado ? " (correo no verificado)" : "")}",
                "Su identidad es válida, pero no tiene una cuenta en el sistema. Solicítela al administrador.");

        ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);
        if (!u.Activo || u.EstaBloqueado(ahora)) return await Rechazar("cuenta inactiva o bloqueada", "Su cuenta está desactivada o bloqueada.");
        if (!p.FirmaDigital && await ExigenciaFirma.EvaluarAsync(db, parametros, u.Id, ahora, ct) is { Exigida: true } exigida)
            return await Rechazar($"se exige firma digital ({exigida.Motivo})", "Su cuenta solo puede ingresar con firma digital. Use «Ingresar con firma digital».");
        var v2 = vinculo ?? await db.VinculosExternos.FirstAsync(v => v.Proveedor == p.Id && v.Sujeto == sujeto, ct);
        v2.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);

        // Segundo factor local si la empresa no confía en el del proveedor. La tarjeta de firma digital con PIN ya es un ingreso fuerte.
        if (u.MfaActivo && !p.FirmaDigital && !await parametros.BooleanoAsync(ClavesParametro.OidcOmitirMfaLocal, true, ct))
        {
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.oidc_valido", Descripcion: $"Identidad validada por {p.Nombre}; se pide el segundo factor.",
                EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
            return Results.Redirect("/acceso#oidc-mfa=" + Uri.EscapeDataString(tokens.Desafio(u.Id)));
        }
        u.UltimoIngreso = ahora;
        await db.SaveChangesAsync(ct);
        var agente = http.Request.Headers.UserAgent.ToString();
        var emitido = await tokens.AbrirSesionAsync(u, http.Connection.RemoteIpAddress?.ToString(), agente.Length > 400 ? agente[..400] : agente, ct);
        ServicioTokens.EscribirCookie(http, emitido.Renovacion, ahora.AddHours(await parametros.EnteroAsync(ClavesParametro.HorasRenovacion, 12, ct)));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.exitoso",
            Descripcion: p.FirmaDigital ? $"Ingreso con firma digital por {p.Nombre} (certificado {C("certificado_serie") ?? "?"})." : $"Ingreso con {p.Nombre} (OpenID Connect).",
            EntidadTipo: "Sesion", EntidadId: emitido.SesionId.ToString(),
            Detalle: new { metodo = p.FirmaDigital ? "firma_digital" : "oidc", proveedor = p.Id, sesion = emitido.SesionId, certificado = C("certificado_serie"), emisor = C("certificado_emisor") }), ct);
        if (p.FirmaDigital) await RegistroIngresoFirma.CertificadoAsync(db, bitacora, u.Id, C("certificado_serie"), C("certificado_emisor"), C("name"), "rubrica", ahora, ct);
        log.LogInformation("Ingreso OIDC de {Usuario} con {Proveedor}.", u.NombreUsuario, p.Id);
        // La interfaz obtiene el token de acceso con la cookie de renovación.
        return Results.Redirect("/acceso#oidc-ok=" + Uri.EscapeDataString(estado.Volver));
    }
}
