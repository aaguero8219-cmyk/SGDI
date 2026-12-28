using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

/// <summary>
/// SCIM 2.0 (RFC 7643/7644) para aprovisionar cuentas desde el directorio de la empresa (Entra ID, Okta, JumpCloud…).
/// Solo acepta claves de tipo SCIM y solo administra cuentas que él mismo creó o vinculó: no puede tocar a las demás.
/// Las cuentas aprovisionadas no tienen contraseña: ingresan con OpenID Connect o con firma digital.
/// </summary>
public static partial class ScimApi
{
    private const string EsquemaUsuario = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string EsquemaEmpresa = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";
    private const string EsquemaLista = "urn:ietf:params:scim:api:messages:2.0:ListResponse";
    private const string EsquemaError = "urn:ietf:params:scim:api:messages:2.0:Error";
    private const string EsquemaPatch = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string Proveedor = "scim";
    private const string TipoScim = "application/scim+json";

    [GeneratedRegex(@"^\s*(userName|externalId)\s+eq\s+""([^""]{1,200})""\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Filtro();
    [GeneratedRegex("[^a-z0-9._-]+")]
    private static partial Regex NoPermitido();

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/scim/v2").WithTags("SCIM").RequireAuthorization(p => p.RequireClaim(AutenticacionClaveApi.ReclamoTipo, "Scim"));
        g.MapGet("/ServiceProviderConfig", () => Scim(new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:schemas:core:2.0:ServiceProviderConfig"),
            ["patch"] = new JsonObject { ["supported"] = true }, ["bulk"] = new JsonObject { ["supported"] = false, ["maxOperations"] = 0, ["maxPayloadSize"] = 0 },
            ["filter"] = new JsonObject { ["supported"] = true, ["maxResults"] = 200 }, ["changePassword"] = new JsonObject { ["supported"] = false },
            ["sort"] = new JsonObject { ["supported"] = false }, ["etag"] = new JsonObject { ["supported"] = false },
            ["authenticationSchemes"] = new JsonArray(new JsonObject { ["type"] = "oauthbearertoken", ["name"] = "Clave SCIM", ["description"] = "Authorization: Bearer sgdi_…" }),
        }));
        g.MapGet("/Users", Listar);
        g.MapGet("/Users/{id:guid}", Obtener);
        g.MapPost("/Users", Crear);
        g.MapPut("/Users/{id:guid}", Reemplazar);
        g.MapPatch("/Users/{id:guid}", Modificar);
        g.MapDelete("/Users/{id:guid}", Eliminar);
    }

    private static IResult Scim(JsonNode cuerpo, int estado = 200) => Results.Text(cuerpo.ToJsonString(), TipoScim, statusCode: estado);
    private static IResult Error(int estado, string detalle, string? tipo = null)
    {
        var o = new JsonObject { ["schemas"] = new JsonArray(EsquemaError), ["status"] = estado.ToString(System.Globalization.CultureInfo.InvariantCulture), ["detail"] = detalle };
        if (tipo is not null) o["scimType"] = tipo;
        return Scim(o, estado);
    }

    private static JsonObject Recurso(Usuario u, VinculoExterno v, string? unidad, HttpContext http) => new()
    {
        ["schemas"] = new JsonArray(EsquemaUsuario, EsquemaEmpresa),
        ["id"] = u.Id.ToString(),
        ["externalId"] = v.Sujeto,
        ["userName"] = v.Correo,
        ["displayName"] = u.NombreCompleto,
        ["name"] = new JsonObject { ["formatted"] = u.NombreCompleto },
        ["emails"] = new JsonArray(new JsonObject { ["value"] = u.Correo, ["type"] = "work", ["primary"] = true }),
        ["title"] = u.Cargo,
        ["active"] = u.Activo,
        [EsquemaEmpresa] = new JsonObject { ["department"] = unidad },
        ["meta"] = new JsonObject
        {
            ["resourceType"] = "User", ["created"] = u.CreadoEn.ToString("O"), ["lastModified"] = (u.ModificadoEn ?? u.CreadoEn).ToString("O"),
            ["location"] = $"{http.Request.Scheme}://{http.Request.Host}/scim/v2/Users/{u.Id}",
        },
    };

    private static IQueryable<VinculoExterno> Propios(SgdiDbContext db) => db.VinculosExternos.Where(v => v.Proveedor == Proveedor);

    private static async Task<IResult> Listar(HttpContext http, SgdiDbContext db, string? filter, int? startIndex, int? count, CancellationToken ct)
    {
        var q = Propios(db).Include(v => v.Usuario).ThenInclude(u => u!.Unidad).AsNoTracking();
        if (!string.IsNullOrWhiteSpace(filter))
        {
            var m = Filtro().Match(filter);
            if (!m.Success) return Error(400, "Solo se admite el filtro «userName eq» o «externalId eq».", "invalidFilter");
            var valor = m.Groups[2].Value;
            q = m.Groups[1].Value.Equals("userName", StringComparison.OrdinalIgnoreCase) ? q.Where(v => v.Correo == valor.ToLower()) : q.Where(v => v.Sujeto == valor);
        }
        var total = await q.CountAsync(ct);
        var inicio = Math.Max(1, startIndex ?? 1);
        var cantidad = Math.Clamp(count ?? 100, 0, 200);
        var pagina = await q.OrderBy(v => v.CreadoEn).Skip(inicio - 1).Take(cantidad).ToListAsync(ct);
        var recursos = new JsonArray(pagina.Select(v => (JsonNode)Recurso(v.Usuario!, v, v.Usuario!.Unidad?.Nombre, http)).ToArray());
        return Scim(new JsonObject { ["schemas"] = new JsonArray(EsquemaLista), ["totalResults"] = total, ["startIndex"] = inicio, ["itemsPerPage"] = pagina.Count, ["Resources"] = recursos });
    }

    private static async Task<(Usuario? U, VinculoExterno? V)> PropioAsync(SgdiDbContext db, Guid id, CancellationToken ct)
    {
        var v = await Propios(db).Include(x => x.Usuario).ThenInclude(u => u!.Unidad).FirstOrDefaultAsync(x => x.UsuarioId == id, ct);
        return (v?.Usuario, v);
    }

    private static async Task<IResult> Obtener(Guid id, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var (u, v) = await PropioAsync(db, id, ct);
        return u is null ? Error(404, "La cuenta no existe o no la administra este aprovisionamiento.") : Scim(Recurso(u, v!, u.Unidad?.Nombre, http));
    }

    private sealed record Datos(string? UserName, string? ExternalId, string? Nombre, string? Correo, string? Cargo, string? Departamento, bool? Activo, string? Identificacion = null);

    private static Datos Leer(JsonObject o)
    {
        string? Texto(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        bool? Bool(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<bool>(out var b) ? b : v.TryGetValue<string>(out var s) && bool.TryParse(s, out var bs) ? bs : null) : null;
        var nombre = Texto(o["displayName"]) ?? Texto(o["name"]?["formatted"]) ?? string.Join(' ', new[] { Texto(o["name"]?["givenName"]), Texto(o["name"]?["familyName"]) }.Where(x => !string.IsNullOrWhiteSpace(x)));
        var correo = o["emails"] is JsonArray em ? em.OfType<JsonObject>().OrderByDescending(e => Bool(e["primary"]) == true).Select(e => Texto(e["value"])).FirstOrDefault(x => x is not null) : null;
        return new Datos(Texto(o["userName"]), Texto(o["externalId"]), string.IsNullOrWhiteSpace(nombre) ? null : nombre, correo, Texto(o["title"]),
            Texto(o[EsquemaEmpresa]?["department"]), Bool(o["active"]), Texto(o[EsquemaEmpresa]?["employeeNumber"]));
    }

    private static async Task<string?> AplicarAsync(Usuario u, Datos d, SgdiDbContext db, CancellationToken ct, bool tomarCedula = false)
    {
        // La cédula del directorio solo llena un vacío: nunca reemplaza una existente ni toma la de otra cuenta.
        if (tomarCedula && u.Identificacion is null && Dominio.FirmaDigital.Identificaciones.Normalizar(d.Identificacion) is { } ced
            && ced.Length is >= 9 and <= 12 && ced.All(char.IsAsciiDigit) && !await db.Usuarios.AnyAsync(x => x.Identificacion == ced && x.Id != u.Id, ct))
            u.Identificacion = ced;
        if (d.Nombre is not null) u.NombreCompleto = d.Nombre.Length > 160 ? d.Nombre[..160] : d.Nombre;
        if (d.Correo is not null)
        {
            var correo = d.Correo.Trim().ToLowerInvariant();
            if (!System.Net.Mail.MailAddress.TryCreate(correo, out _)) return "Correo no válido.";
            if (await db.Usuarios.AnyAsync(x => x.Correo == correo && x.Id != u.Id, ct)) return "Ese correo ya pertenece a otra cuenta.";
            u.Correo = correo;
        }
        if (d.Cargo is not null) u.Cargo = d.Cargo.Length > 120 ? d.Cargo[..120] : d.Cargo;
        if (d.Departamento is not null)
        {
            var unidad = await db.Unidades.Where(x => x.Activa && (x.Nombre == d.Departamento || x.Codigo == d.Departamento)).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
            if (unidad is not null) u.UnidadId = unidad;
        }
        if (d.Activo is { } activo && activo != u.Activo)
        {
            u.Activo = activo;
            u.SelloSeguridad++; // cierra las sesiones abiertas
        }
        return null;
    }

    private static async Task<JsonObject?> CuerpoAsync(HttpRequest r)
    {
        try { return await JsonNode.ParseAsync(r.Body) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static async Task<IResult> Crear(HttpContext http, SgdiDbContext db, IServicioParametros parametros, ServicioPermisos permisos, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await CuerpoAsync(http.Request) is not { } o) return Error(400, "JSON no válido.", "invalidSyntax");
        var d = Leer(o);
        if (string.IsNullOrWhiteSpace(d.UserName)) return Error(400, "Falta userName.", "invalidValue");
        var userName = d.UserName.Trim().ToLowerInvariant();
        if (await Propios(db).AnyAsync(v => v.Correo == userName || (d.ExternalId != null && v.Sujeto == d.ExternalId), ct)) return Error(409, "La cuenta ya existe.", "uniqueness");
        var correo = (d.Correo ?? (userName.Contains('@') ? userName : null))?.ToLowerInvariant();
        if (correo is null) return Error(400, "Falta un correo.", "invalidValue");
        // Una cuenta creada a mano no se toma: el directorio no administra cuentas que no aprovisionó.
        if (await db.Usuarios.AnyAsync(x => x.Correo == correo, ct)) return Error(409, "Ya existe una cuenta con ese correo que no fue aprovisionada por el directorio. Vincúlela o elimínela antes.", "uniqueness");
        var nombre = NoPermitido().Replace(userName.Replace('@', '.'), ".").Trim('.');
        nombre = nombre.Length > 80 ? nombre[..80] : nombre.Length < 3 ? nombre + "-usr" : nombre;
        if (await db.Usuarios.AnyAsync(x => x.NombreUsuario == nombre, ct)) nombre = $"{(nombre.Length > 74 ? nombre[..74] : nombre)}-{Random.Shared.Next(10000, 99999)}";
        var u = new Usuario { NombreUsuario = nombre, NombreCompleto = d.Nombre ?? userName, Correo = correo, DebeCambiarContrasena = false, HashContrasena = null, Activo = d.Activo ?? true };
        var tomarCedula = await parametros.BooleanoAsync(ClavesParametro.ScimIdentificacion, false, ct);
        if (await AplicarAsync(u, d with { Activo = null }, db, ct, tomarCedula) is { } e) return Error(400, e, "invalidValue");
        var codigoRol = await parametros.TextoAsync(ClavesParametro.ScimRolPorDefecto, ct);
        var rol = string.IsNullOrWhiteSpace(codigoRol) ? null : await db.Roles.FirstOrDefaultAsync(r => r.Codigo == codigoRol && r.Activo, ct);
        if (rol is not null) u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rol.Id, AsignadoEn = reloj.GetUtcNow() });
        db.Usuarios.Add(u);
        var v = new VinculoExterno { UsuarioId = u.Id, Proveedor = Proveedor, Sujeto = string.IsNullOrWhiteSpace(d.ExternalId) ? userName : d.ExternalId.Trim(), Correo = userName };
        db.VinculosExternos.Add(v);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "scim.alta", Severidad: SeveridadEvento.Media,
            Descripcion: $"Aprovisionamiento desde el directorio: alta de {u.NombreUsuario}{(rol is null ? "" : $" con el rol {rol.Nombre}")}{(u.Identificacion is null ? "" : ", con su identificación")}.",
            EntidadTipo: "Usuario", EntidadId: u.Id.ToString(), Detalle: new { identificacion = u.Identificacion is not null }), ct);
        http.Response.Headers.Location = $"/scim/v2/Users/{u.Id}";
        return Scim(Recurso(u, v, null, http), 201);
    }

    private static async Task<IResult> Guardar(Usuario u, VinculoExterno v, Datos d, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, string operacion, CancellationToken ct)
    {
        var antes = u.Activo;
        var cedulaAntes = u.Identificacion;
        var tomarCedula = await http.RequestServices.GetRequiredService<IServicioParametros>().BooleanoAsync(ClavesParametro.ScimIdentificacion, false, ct);
        if (await AplicarAsync(u, d, db, ct, tomarCedula) is { } e) return Error(400, e, "invalidValue");
        if (d.UserName is { } un) v.Correo = un.Trim().ToLowerInvariant();
        if (d.ExternalId is { } ex) v.Sujeto = ex.Trim();
        await db.SaveChangesAsync(ct);
        if (antes != u.Activo) permisos.Invalidar(u.Id);
        if (cedulaAntes is null && u.Identificacion is not null)
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "usuario.identificacion", Severidad: SeveridadEvento.Alta,
                Descripcion: $"Identificación de {u.NombreUsuario} tomada del directorio ({Dominio.FirmaDigital.Identificaciones.Enmascarar(u.Identificacion)}).",
                EntidadTipo: "Usuario", EntidadId: u.Id.ToString(), Detalle: new { origen = "scim" }), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "scim.cambio", Severidad: antes != u.Activo ? SeveridadEvento.Alta : SeveridadEvento.Info,
            Descripcion: $"Aprovisionamiento ({operacion}) de {u.NombreUsuario}{(antes != u.Activo ? (u.Activo ? ": reactivada" : ": desactivada") : "")}.", EntidadTipo: "Usuario", EntidadId: u.Id.ToString()), ct);
        return Scim(Recurso(u, v, u.Unidad?.Nombre, http));
    }

    private static async Task<IResult> Reemplazar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (u, v) = await PropioAsync(db, id, ct);
        if (u is null) return Error(404, "La cuenta no existe o no la administra este aprovisionamiento.");
        if (await CuerpoAsync(http.Request) is not { } o) return Error(400, "JSON no válido.", "invalidSyntax");
        return await Guardar(u, v!, Leer(o), http, db, permisos, bitacora, "reemplazo", ct);
    }

    /// <summary>PATCH con operaciones add/replace/remove (Entra ID envía «Replace» con o sin path).</summary>
    private static async Task<IResult> Modificar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (u, v) = await PropioAsync(db, id, ct);
        if (u is null) return Error(404, "La cuenta no existe o no la administra este aprovisionamiento.");
        if (await CuerpoAsync(http.Request) is not { } o || o["Operations"] is not JsonArray ops) return Error(400, "Se esperaba PatchOp con Operations.", "invalidSyntax");
        var parche = new JsonObject();
        foreach (var op in ops.OfType<JsonObject>())
        {
            var tipo = op["op"]?.GetValue<string>()?.ToLowerInvariant();
            if (tipo is not ("add" or "replace")) continue; // «remove» de atributos opcionales: se ignora
            var ruta = op["path"]?.GetValue<string>();
            var valor = op["value"]?.DeepClone();
            if (ruta is null && valor is JsonObject todo) { foreach (var (k, val) in todo) Poner(parche, k, val?.DeepClone()); continue; }
            if (ruta is not null) Poner(parche, ruta, valor);
        }
        return await Guardar(u, v!, Leer(parche), http, db, permisos, bitacora, "modificación", ct);
    }

    /// <summary>Traduce rutas SCIM simples (active, displayName, name.formatted, emails[type eq "work"].value, title, enterprise:department).</summary>
    private static void Poner(JsonObject o, string ruta, JsonNode? valor)
    {
        if (ruta.StartsWith(EsquemaEmpresa + ":", StringComparison.OrdinalIgnoreCase))
        {
            var campo = ruta[(EsquemaEmpresa.Length + 1)..];
            if (o[EsquemaEmpresa] is not JsonObject emp) o[EsquemaEmpresa] = emp = new JsonObject();
            emp[campo] = valor;
            return;
        }
        if (ruta.StartsWith("emails", StringComparison.OrdinalIgnoreCase))
        {
            o["emails"] = new JsonArray(new JsonObject { ["value"] = valor is JsonArray a ? a.OfType<JsonObject>().FirstOrDefault()?["value"]?.DeepClone() : valor, ["primary"] = true });
            return;
        }
        if (ruta.StartsWith("name.", StringComparison.OrdinalIgnoreCase))
        {
            if (o["name"] is not JsonObject n) o["name"] = n = new JsonObject();
            n[ruta[5..]] = valor;
            return;
        }
        o[ruta] = valor;
    }

    /// <summary>DELETE desactiva (no borra): la cuenta conserva su historial y su bitácora.</summary>
    private static async Task<IResult> Eliminar(Guid id, HttpContext http, SgdiDbContext db, ServicioPermisos permisos, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var (u, v) = await PropioAsync(db, id, ct);
        if (u is null) return Error(404, "La cuenta no existe o no la administra este aprovisionamiento.");
        await Guardar(u, v!, new Datos(null, null, null, null, null, null, false), http, db, permisos, bitacora, "baja", ct);
        return Results.NoContent();
    }
}
