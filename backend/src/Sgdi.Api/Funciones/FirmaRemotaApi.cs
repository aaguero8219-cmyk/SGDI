using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Firma remota con un proveedor que implemente la API del Cloud Signature Consortium (CSC v2): la llave de la persona vive
/// en el HSM del proveedor y es el proveedor quien pide su PIN u OTP en su propia página. SGDI calcula lo que se firma
/// (igual que con el agente), pide al proveedor la firma de esas huellas y arma el PAdES/XAdES/CAdES B-LTA.
/// Dos autorizaciones OAuth2: «service» (elegir la credencial) y «credential» (autorizar estas firmas).
/// </summary>
public static class FirmaRemotaApi
{
    private const string Cookie = "sgdi_fr";
    private const string Grupo = "FirmaRemota";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/documentos/{id:guid}/versiones/{numero:int}/firma-remota", Iniciar).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosFirmar);
        app.MapGet("/api/firma-remota/retorno", Retorno).WithTags("Firma digital").AllowAnonymous().RequireRateLimiting("agente");
    }

    private static string Huella(string v) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(v)));
    private static string Aleatorio() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string B64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string RetornoUri(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}/api/firma-remota/retorno";

    private static HttpClient Cliente() => new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

    private static async Task<IResult> Iniciar(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteFirmaDigital cliente,
        IServicioParametros parametros, IConfiguration config, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalRemota, false, ct) || string.IsNullOrEmpty(config[$"{Grupo}:UrlAutorizacion"]))
            return Respuestas.Error("La firma remota no está habilitada o no hay un proveedor configurado.", 409);
        var yo = http.User.IdObligatorio();
        var u = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == yo, ct);
        if (string.IsNullOrEmpty(u.Identificacion)) return Respuestas.Error("Su cuenta no tiene identificación registrada: se compara con la del certificado del proveedor.", 409);
        if (!cliente.Configurado) return Respuestas.Error("El servicio de firma digital no está configurado en el servidor.", 503);
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        if (doc.Estado != Dominio.Documentos.EstadoDocumento.Registrado) return Respuestas.Error("Solo se firman documentos vigentes.", 409);
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstAsync(ct);
        if (v.Numero != numero) return Respuestas.Error("Solo se firma la versión más reciente.", 409);
        if (await FirmasPrevias.ValidarAsync(db, id, yo, u.Identificacion, ct) is { } yaFirmo) return yaFirmo;
        if (await RedaccionFormulario.ValidarTurnoAsync(db, id, yo, ct) is { } turno) return turno;
        var estado = Aleatorio();
        var navegador = Aleatorio();
        var s = new SesionFirmaDigital
        {
            Tipo = TipoSesionFirma.Remota, HuellaToken = Huella(estado), Codigo = "------", Origen = $"{http.Request.Scheme}://{http.Request.Host}", UsuarioId = yo,
            DocumentoId = id, VersionNumero = numero, Calidad = "Firma", HuellaNavegador = Huella(navegador), Ip = http.Connection.RemoteIpAddress?.ToString(),
            Lote = JsonSerializer.Serialize(new List<ItemLoteFirma> { new(id, numero, FormatosFirma.De(v.NombreArchivo, v.TipoContenido)) }),
            VenceEn = reloj.GetUtcNow().AddMinutes(10),
        };
        db.SesionesFirma.Add(s);
        await db.SaveChangesAsync(ct);
        // La cookie ata el regreso del proveedor a ESTE navegador.
        http.Response.Cookies.Append(Cookie, navegador, new CookieOptions { HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/api", Expires = s.VenceEn });
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_digital.solicitud", Descripcion: $"Solicitud de firma remota (CSC) de {doc.Codigo} versión {numero}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { sesion = s.Id }), ct);
        return Results.Ok(new { url = UrlAutorizar(config, RetornoUri(http), estado, "service", null, null) });
    }

    private static string UrlAutorizar(IConfiguration config, string retorno, string estado, string alcance, string? credencial, IReadOnlyList<string>? hashes)
    {
        var q = new Dictionary<string, string?>
        {
            ["response_type"] = "code", ["client_id"] = config[$"{Grupo}:ClienteId"], ["redirect_uri"] = retorno, ["scope"] = alcance, ["state"] = estado,
        };
        if (credencial is not null) { q["credentialID"] = credencial; q["numSignatures"] = hashes!.Count.ToString(System.Globalization.CultureInfo.InvariantCulture); q["hash"] = string.Join(',', hashes.Select(h => B64Url(Convert.FromBase64String(h)))); }
        return config[$"{Grupo}:UrlAutorizacion"] + "?" + string.Join('&', q.Where(x => x.Value is not null).Select(x => $"{x.Key}={Uri.EscapeDataString(x.Value!)}"));
    }

    private static async Task<string> TokenAsync(IConfiguration config, string codigo, string retorno, CancellationToken ct)
    {
        using var c = Cliente();
        var r = await c.PostAsync(config[$"{Grupo}:UrlToken"], new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = codigo, ["redirect_uri"] = retorno,
            ["client_id"] = config[$"{Grupo}:ClienteId"] ?? "", ["client_secret"] = config[$"{Grupo}:ClienteSecreto"] ?? "",
        }), ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El proveedor rechazó la autorización ({(int)r.StatusCode}).");
        return (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("access_token").GetString()!;
    }

    private static async Task<JsonElement> CscAsync(IConfiguration config, string metodo, string token, object cuerpo, CancellationToken ct)
    {
        using var c = Cliente();
        using var m = new HttpRequestMessage(HttpMethod.Post, config[$"{Grupo}:UrlApi"]!.TrimEnd('/') + "/" + metodo) { Content = JsonContent.Create(cuerpo, options: Json) };
        m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var r = await c.SendAsync(m, ct);
        var j = await r.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!r.IsSuccessStatusCode) throw new InvalidOperationException($"El proveedor respondió {(int)r.StatusCode} en {metodo}: {(j.TryGetProperty("error_description", out var d) ? d.GetString() : "")}");
        return j;
    }

    private static IResult Volver(SesionFirmaDigital s, string fragmento)
        => Results.Redirect($"/documentos/{s.DocumentoId}#{fragmento}");

    private static async Task<IResult> Retorno(string? code, string? state, string? error, HttpContext http, SgdiDbContext db, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IConfiguration config, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(state)) return Results.Redirect("/inicio#firma-remota-error=" + Uri.EscapeDataString("Respuesta del proveedor incompleta."));
        var s = await db.SesionesFirma.FirstOrDefaultAsync(x => x.HuellaToken == Huella(state) && x.Tipo == TipoSesionFirma.Remota, ct);
        if (s is null || !http.Request.Cookies.TryGetValue(Cookie, out var nav) || Huella(nav) != s.HuellaNavegador)
            return Results.Redirect("/inicio#firma-remota-error=" + Uri.EscapeDataString("La solicitud no corresponde a este navegador o ya no existe."));
        async Task<IResult> Fallar(string m)
        {
            s.Estado = EstadoSesionFirma.Fallida;
            s.Error = m.Length > 500 ? m[..500] : m;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", ResultadoEvento.Fallo, SeveridadEvento.Media,
                $"Firma remota no completada: {s.Error}", "SesionFirmaDigital", s.Id.ToString()), ct);
            return Volver(s, "firma-remota-error=" + Uri.EscapeDataString(s.Error));
        }
        if (s.VenceEn < reloj.GetUtcNow()) return await Fallar("La solicitud venció.");
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code)) return await Fallar("La persona no autorizó en el proveedor.");
        var retorno = RetornoUri(http);
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == s.UsuarioId, ct);
        var items = JsonSerializer.Deserialize<List<ItemLoteFirma>>(s.Lote!)!;
        try
        {
            if (s.Estado == EstadoSesionFirma.Pendiente)
            {
                // 1) Credencial de la persona: la del certificado de FIRMA con su misma identificación.
                var token = await TokenAsync(config, code, retorno, ct);
                var lista = await CscAsync(config, "credentials/list", token, new { maxResults = 20 }, ct);
                string? credencial = null; List<string>? cadena = null; X509Certificate2? cert = null;
                foreach (var idc in lista.GetProperty("credentialIDs").EnumerateArray().Select(e => e.GetString()!))
                {
                    var info = await CscAsync(config, "credentials/info", token, new { credentialID = idc, certificates = "chain" }, ct);
                    var certs = info.GetProperty("cert").GetProperty("certificates").EnumerateArray().Select(e => e.GetString()!).ToList();
                    var c = FirmaDigitalApi.Certificado(certs[0]);
                    if (c is null) continue;
                    var usos = c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages ?? X509KeyUsageFlags.None;
                    if (usos.HasFlag(X509KeyUsageFlags.NonRepudiation) && Identificaciones.Normalizar(FirmaDigitalApi.NumeroSerieSujeto(c)) == usuario.Identificacion)
                    { credencial = idc; cadena = certs; cert = c; break; }
                    c.Dispose();
                }
                if (credencial is null || cert is null) return await Fallar("El proveedor no tiene un certificado de firma con la identificación de su cuenta.");
                using (cert)
                {
                    var v = await FirmaDigitalApi.RevisarCertificadoPublicoAsync(cliente, cadena![0], cadena.Skip(1).ToList(), ct);
                    if (v is not null) return await Fallar(v);
                    // 2) Lo que se firma, y sus huellas para que la persona las autorice en el proveedor.
                    var fecha = reloj.GetUtcNow().ToUnixTimeMilliseconds();
                    var hashes = new List<string>();
                    foreach (var it in items)
                    {
                        var ver = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == it.DocumentoId && x.Numero == it.Version, ct);
                        var codigo = await db.Documentos.AsNoTracking().Where(x => x.Id == it.DocumentoId).Select(x => x.Codigo).FirstAsync(ct);
                        var datos = await cliente.PrepararAsync(it.Formato, await versiones.LeerAsync(ver, ct), cadena[0], cadena.Skip(1).ToList(), fecha, $"{s.Calidad} · {codigo}", null,
                            cert.GetNameInfo(X509NameType.SimpleName, false), ct);
                        hashes.Add(Convert.ToBase64String(SHA256.HashData(datos)));
                    }
                    s.CertificadoDer = cadena[0];
                    s.Cadena = JsonSerializer.Serialize(cadena.Skip(1).ToList());
                    s.FechaFirmaMs = fecha;
                    s.Desafio = credencial;
                    s.Resultado = JsonSerializer.Serialize(hashes);
                    s.Estado = EstadoSesionFirma.Preparada;
                    await db.SaveChangesAsync(ct);
                    return Results.Redirect(UrlAutorizar(config, retorno, state, "credential", credencial, hashes));
                }
            }
            if (s.Estado == EstadoSesionFirma.Preparada)
            {
                // 3) Firma de las huellas autorizadas (el SAD es de un solo uso) y armado B-LTA de cada documento.
                var token = await TokenAsync(config, code, retorno, ct);
                var hashes = JsonSerializer.Deserialize<List<string>>(s.Resultado!)!;
                var r = await CscAsync(config, "signatures/signHash", token, new
                {
                    credentialID = s.Desafio, hashes, hashAlgorithmOID = "2.16.840.1.101.3.4.2.1", hashAlgo = "2.16.840.1.101.3.4.2.1", signAlgo = "1.2.840.113549.1.1.11",
                }, ct);
                var firmas = r.GetProperty("signatures").EnumerateArray().Select(e => e.GetString()!).ToList();
                if (firmas.Count != items.Count) return await Fallar("El proveedor no devolvió todas las firmas.");
                using var cert = FirmaDigitalApi.Certificado(s.CertificadoDer!)!;
                var cadena = JsonSerializer.Deserialize<List<string>>(s.Cadena ?? "[]") ?? [];
                var resultados = new List<ResultadoItemLote>();
                for (var i = 0; i < items.Count; i++)
                    resultados.Add(await FirmaDigitalApi.FirmarItemAsync(s, items[i], firmas[i], cadena, cert, usuario, db, cliente, versiones, bitacora, ct));
                s.Resultado = JsonSerializer.Serialize(resultados);
                s.VersionResultado = resultados[0].Version;
                s.Estado = resultados.All(x => x.Ok) ? EstadoSesionFirma.Completada : EstadoSesionFirma.Fallida;
                s.Error = resultados.FirstOrDefault(x => !x.Ok)?.Error;
                await db.SaveChangesAsync(ct);
                http.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/api" });
                return s.Estado == EstadoSesionFirma.Completada ? Volver(s, $"firma-remota-ok={resultados[0].Version}") : Volver(s, "firma-remota-error=" + Uri.EscapeDataString(s.Error ?? "Error"));
            }
            return Volver(s, "firma-remota-error=" + Uri.EscapeDataString("La solicitud ya se usó."));
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException or ServicioFirmaException or KeyNotFoundException or JsonException)
        {
            return await Fallar(ex.Message);
        }
    }
}
