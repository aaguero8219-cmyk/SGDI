using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudFirmaDigital([MaxLength(20)] string? Calidad);
public sealed record SesionFirmaCreada(Guid Id, string Codigo, string Enlace, DateTimeOffset VenceEn);
public sealed record ResultadoItemLote(Guid DocumentoId, string Codigo, bool Ok, int? Version, string? Nivel, string? Error);
public sealed record EstadoSesionDto(string Estado, string? Error, int? VersionResultado, DateTimeOffset VenceEn, IReadOnlyList<ResultadoItemLote>? Resultados = null);
public sealed record SolicitudLoteFirma([Required] IReadOnlyList<Guid> Documentos, [MaxLength(20)] string? Calidad);
public sealed record ItemLoteFirma(Guid DocumentoId, int Version, string Formato);
public sealed record DatoLote(int Indice, string Documento, string DatosAFirmar);
public sealed record SesionAgenteDto(string Tipo, string Sitio, string Descripcion, string? Persona, string UsoRequerido, DateTimeOffset VenceEn, string VersionMinima, int Cantidad = 1);
public sealed record SolicitudCertificadoAgente([Required, MaxLength(12)] string Codigo, [Required, MaxLength(20000)] string Certificado,
    IReadOnlyList<string>? Cadena, [MaxLength(20)] string? VersionAgente);
public sealed record SolicitudValorFirma([MaxLength(4000)] string? ValorFirma, IReadOnlyList<string>? Valores = null);
public sealed record FirmaCertificadaDto(Guid Id, int VersionFirmada, int VersionResultado, string Calidad, string NombreCertificado, string Identificacion,
    string EmisorCertificado, DateTimeOffset CertificadoVence, string Nivel, DateTimeOffset FirmadoEn, string Indicacion, string? Firmante);
public sealed record FirmaVerificadaDto(string Resultado, string Explicacion, string? Firmante, string? Identificacion, DateTimeOffset? FechaFirma, string? Nivel,
    string? NivelExplicado, DateTimeOffset? CertificadoVence, IReadOnlyList<string> Detalles, IReadOnlyList<SelloTiempo> Sellos, bool UsoFirmaCorrecto);
public sealed record VerificacionPdfDto(int Firmas, string ResultadoGeneral, IReadOnlyList<FirmaVerificadaDto> Detalle, SelloTiempo? UltimoSello, string Aviso, InfoPdfA? Pdfa = null);

/// <summary>
/// Firma digital certificada (Ley 8454): firma de PDF en PAdES B-LTA con el certificado de FIRMA de la persona, mediante el
/// agente de escritorio; verificación (válida, no válida, indeterminada) e ingreso con el certificado de AUTENTICACIÓN.
/// El navegador nunca toca la tarjeta y el sistema nunca ve el PIN: lo pide el controlador del certificado.
/// </summary>
public static class FirmaDigitalApi
{
    private const string CookieNavegador = "sgdi_fd";
    private const string Alfabeto = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const string OidNumeroSerie = "2.5.4.5";
    private const string AvisoLegal = "La imagen o el texto de una firma no dan validez por sí solos: vale la firma digital incrustada. Una impresión no es el original electrónico.";

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/documentos/{id:guid}").WithTags("Firma digital");
        d.MapPost("/versiones/{numero:int}/firma-digital", IniciarFirma).RequierePermiso(Permisos.DocumentosFirmar);
        app.MapPost("/api/firma-digital/lote", IniciarLote).WithTags("Firma digital").RequierePermiso(Permisos.DocumentosFirmar);
        d.MapGet("/firmas-certificadas", Listar).RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/versiones/{numero:int}/validar-firmas", ValidarVersion).RequierePermiso(Permisos.DocumentosDescargar);

        var s = app.MapGroup("/api/firma-digital").WithTags("Firma digital");
        s.MapGet("/sesiones/{sid:guid}", EstadoSesion).RequireAuthorization();
        s.MapPost("/sesiones/{sid:guid}/cancelar", Cancelar).RequireAuthorization();
        s.MapGet("/estado", EstadoServicio).RequierePermiso(Permisos.FirmaDigitalAdministrar);
        s.MapPost("/resellar", Resellar).RequierePermiso(Permisos.FirmaDigitalAdministrar);

        // Protocolo del agente: el token del enlace es la credencial (un solo uso, vida corta) y el código corto evita el relevo.
        var a = app.MapGroup("/api/agente/sesiones/{token}").WithTags("Agente de firma").AllowAnonymous().RequireRateLimiting("agente");
        a.MapGet("/", SesionParaAgente);
        a.MapPost("/certificado", CertificadoDelAgente);
        a.MapPost("/firma", FirmaDelAgente);

        app.MapPost("/api/auth/firma-digital/iniciar", IniciarIngreso).WithTags("Autenticación").AllowAnonymous().RequireRateLimiting("auth");
        app.MapPost("/api/auth/firma-digital/estado", EstadoIngreso).WithTags("Autenticación").AllowAnonymous().RequireRateLimiting("agente");
        // Versión vigente del agente (para la actualización verificada): solo datos públicos.
        app.MapGet("/api/publico/agente", (IConfiguration config) => Results.Ok(new { version = config["Agente:Version"], url = config["Agente:Url"], sha256 = config["Agente:Sha256"] }))
            .WithTags("Público").AllowAnonymous();
        app.MapPost("/api/publico/firma-digital/verificar", VerificarPublico).WithTags("Público").AllowAnonymous().RequireRateLimiting("auth").DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(Firmas.LimitePublico), new Microsoft.AspNetCore.Mvc.RequestFormLimitsAttribute { MultipartBodyLengthLimit = Firmas.LimitePublico });
    }

    // ───────────── utilidades ─────────────

    private static string Origen(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}";
    private static string Huella(string valor) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(valor)));
    private static string TokenNuevo() => Base64Url(RandomNumberGenerator.GetBytes(32));
    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    private static string CodigoNuevo() => string.Create(6, 0, (span, _) => { for (var i = 0; i < span.Length; i++) span[i] = Alfabeto[RandomNumberGenerator.GetInt32(Alfabeto.Length)]; });
    private static string Enlace(string accion, string origen, string token) => $"sgdi-firma://{accion}?servidor={Uri.EscapeDataString(origen)}&token={token}";

    private static async Task<bool> HabilitadaAsync(IServicioParametros p, string clave, CancellationToken ct) => await p.BooleanoAsync(clave, false, ct);

    internal static X509Certificate2? Certificado(string base64)
    {
        try { return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(base64)); }
        catch (Exception ex) when (ex is FormatException or CryptographicException) { return null; }
    }

    internal static string? NumeroSerieSujeto(X509Certificate2 c)
    {
        foreach (var rdn in c.SubjectName.EnumerateRelativeDistinguishedNames())
            if (rdn.GetSingleElementType().Value == OidNumeroSerie) return rdn.GetSingleElementValue();
        return null;
    }

    private static X509KeyUsageFlags Usos(X509Certificate2 c) => c.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault()?.KeyUsages ?? X509KeyUsageFlags.None;

    private static bool VersionSuficiente(string? del, string? minima)
        => Version.TryParse(minima, out var min) is false || (Version.TryParse(del, out var v) && v >= min);

    private static async Task<SesionFirmaDigital?> SesionPorTokenAsync(SgdiDbContext db, string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var h = Huella(token);
        return await db.SesionesFirma.FirstOrDefaultAsync(x => x.HuellaToken == h, ct);
    }

    private static IResult? Vigente(SesionFirmaDigital s, DateTimeOffset ahora)
    {
        if (s.VenceEn < ahora) return Respuestas.Error("La solicitud venció. Vuelva a iniciarla desde el navegador.", 410);
        return s.Estado is EstadoSesionFirma.Pendiente or EstadoSesionFirma.Preparada ? null : Respuestas.Error("La solicitud ya no está disponible.", 410);
    }

    private static async Task FallarAsync(SgdiDbContext db, SesionFirmaDigital s, string error, CancellationToken ct)
    {
        s.Estado = EstadoSesionFirma.Fallida;
        s.Error = error.Length > 500 ? error[..500] : error;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Explica en palabras simples el resultado de DSS. Indeterminada nunca se presenta como válida.</summary>
    internal static (string Resultado, string Explicacion) Traducir(string indicacion, string? sub) => indicacion switch
    {
        "TOTAL_PASSED" or "PASSED" => ("Válida", "Se comprobó la integridad, la firma, la cadena hasta la raíz de confianza, la vigencia y la revocación a la fecha del sello de tiempo."),
        "TOTAL_FAILED" or "FAILED" => ("No válida", sub switch
        {
            "HASH_FAILURE" => "El documento cambió después de firmarse.",
            "SIG_CRYPTO_FAILURE" => "La firma no corresponde al certificado.",
            "REVOKED" => "El certificado estaba revocado cuando se firmó.",
            "NOT_YET_VALID" => "El certificado no estaba vigente todavía.",
            "FORMAT_FAILURE" => "La firma o el PDF tienen un formato no admitido o modificaciones no permitidas.",
            _ => "Falló una comprobación obligatoria de la firma.",
        }),
        _ => ("Indeterminada", sub switch
        {
            "NO_CERTIFICATE_CHAIN_FOUND" or "NO_CERTIFICATE_CHAIN_FOUND_NO_POE" => "No se pudo llegar a una raíz de confianza (la cadena no corresponde a la jerarquía configurada).",
            "TRY_LATER" or "REVOCATION_OUT_OF_BOUNDS_NO_POE" => "No se pudo confirmar el estado de revocación del certificado. Intente más tarde.",
            "OUT_OF_BOUNDS_NO_POE" or "OUT_OF_BOUNDS_NOT_REVOKED" => "El certificado ya venció y no hay un sello de tiempo que pruebe que se firmó cuando estaba vigente.",
            "NO_POE" => "Falta una prueba de existencia (sello de tiempo) suficiente.",
            "CRYPTO_CONSTRAINTS_FAILURE_NO_POE" => "Un algoritmo usado ya no se considera seguro y no hay un sello de archivo que lo respalde.",
            _ => "No se pudo comprobar todo lo necesario; no debe tenerse por válida.",
        }),
    };

    private static string? ExplicarNivel(string? nivel) => nivel switch
    {
        "PAdES_BASELINE_LTA" => "B-LTA: con sello de tiempo, validación incrustada y sello de archivo (conservación a largo plazo).",
        "PAdES_BASELINE_LT" => "B-LT: con sello de tiempo y validación incrustada; falta el sello de archivo.",
        "PAdES_BASELINE_T" => "B-T: con sello de tiempo, sin validación incrustada.",
        "PAdES_BASELINE_B" => "B-B: firma básica, sin sello de tiempo.",
        "XAdES_BASELINE_LTA" or "CAdES_BASELINE_LTA" or "JAdES_BASELINE_LTA" => $"{nivel[..5]} B-LTA: con sello de tiempo, validación incrustada y sello de archivo (conservación a largo plazo).",
        "XAdES_BASELINE_LT" or "CAdES_BASELINE_LT" or "JAdES_BASELINE_LT" => $"{nivel[..5]} B-LT: con sello de tiempo y validación incrustada; falta el sello de archivo.",
        "XAdES_BASELINE_T" or "CAdES_BASELINE_T" or "JAdES_BASELINE_T" => $"{nivel[..5]} B-T: con sello de tiempo, sin validación incrustada.",
        "XAdES_BASELINE_B" or "CAdES_BASELINE_B" or "JAdES_BASELINE_B" => $"{nivel[..5]} B-B: firma básica, sin sello de tiempo.",
        null => null,
        _ => nivel.Replace('_', ' '),
    };

    private static FirmaVerificadaDto Verificada(FirmaValidada f, bool mostrarId)
    {
        var (resultado, explicacion) = Traducir(f.Indicacion, f.Subindicacion);
        var id = Identificaciones.Normalizar(f.NumeroSerieSujeto);
        var detalles = f.Errores.Concat(f.Advertencias).Distinct().Take(12).ToList();
        var usoFirma = f.Usos?.Contains("NON_REPUDIATION") ?? false;
        if (!usoFirma) detalles.Insert(0, "El certificado no tiene el uso «no repudio»: no es un certificado de firma.");
        return new FirmaVerificadaDto(usoFirma ? resultado : resultado == "Válida" ? "Indeterminada" : resultado, explicacion, f.NombreComun ?? f.FirmadoPor,
            mostrarId ? id : Identificaciones.Enmascarar(id), f.FechaFirma, f.Nivel, ExplicarNivel(f.Nivel), f.CertificadoVence, detalles, f.Sellos, usoFirma);
    }

    internal static VerificacionPdfDto Resumen(ResultadoValidacion r, bool mostrarId)
    {
        var detalle = r.Firmas.Select(f => Verificada(f, mostrarId)).ToList();
        var general = detalle.Count == 0 ? "Sin firmas" : detalle.Any(x => x.Resultado == "No válida") ? "No válida"
            : detalle.All(x => x.Resultado == "Válida") ? "Válida" : "Indeterminada";
        return new VerificacionPdfDto(detalle.Count, general, detalle, r.UltimoSello, AvisoLegal, r.Pdfa);
    }

    // ───────────── firma de documentos (navegador) ─────────────

    /// <summary>Comprueba que la persona pueda firmar la versión más reciente del documento. Devuelve el error o los datos.</summary>
    private static async Task<(IResult? Error, Documento? Doc, VersionDocumento? Version)> ValidarFirmableAsync(Guid id, int? numero, Guid yo, Solicitante sol,
        SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return (await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct), null, null);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Descargar) return (await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct), null, null);
        if (doc.Estado != EstadoDocumento.Registrado) return (Respuestas.Error($"{doc.Codigo}: solo se firman documentos vigentes.", 409), null, null);
        var ultima = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == id && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefaultAsync(ct);
        if (ultima is null) return (Respuestas.NoEncontrado("La versión"), null, null);
        if (numero is { } n && n != ultima.Numero) return (Respuestas.Error("Solo se firma la versión más reciente: así cada firma se agrega sin romper las anteriores.", 409), null, null);
        var identificacion = await db.Usuarios.AsNoTracking().Where(u => u.Id == yo).Select(u => u.Identificacion).FirstOrDefaultAsync(ct);
        if (await FirmasPrevias.YaFirmoAsync(db, id, yo, identificacion, ct))
            return (Respuestas.Error($"{doc.Codigo}: {FirmasPrevias.Mensaje.Replace("este documento", "el documento")}", 409), null, null);
        if (await RedaccionFormulario.ValidarTurnoAsync(db, id, yo, ct) is { } turno) return (turno, null, null);
        return (null, doc, ultima);
    }

    private static async Task<IResult?> ValidarFirmanteAsync(Guid yo, SgdiDbContext db, ClienteFirmaDigital cliente, IServicioParametros parametros, CancellationToken ct)
    {
        if (!await HabilitadaAsync(parametros, ClavesParametro.FirmaDigitalHabilitada, ct)) return Respuestas.Error("La firma digital certificada no está habilitada.", 409);
        if (!cliente.Configurado) return Respuestas.Error("El servicio de firma digital no está configurado en el servidor.", 503);
        var u = await db.Usuarios.AsNoTracking().FirstAsync(x => x.Id == yo, ct);
        return string.IsNullOrEmpty(u.Identificacion)
            ? Respuestas.Error("Su cuenta no tiene número de identificación registrado. Pídale a la persona administradora que lo agregue: se compara con el de su certificado.", 409)
            : null;
    }

    private static async Task<SesionFirmaCreada> CrearSesionFirmaAsync(HttpContext http, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, Guid yo,
        string? calidad, Guid? documento, int? version, IReadOnlyList<ItemLoteFirma>? lote, CancellationToken ct)
    {
        var token = TokenNuevo();
        var sesion = new SesionFirmaDigital
        {
            Tipo = TipoSesionFirma.Firma, HuellaToken = Huella(token), Codigo = CodigoNuevo(), Origen = Origen(http), UsuarioId = yo, DocumentoId = documento,
            VersionNumero = version, Calidad = calidad == "VistoBueno" ? "Visto bueno" : "Firma", Ip = http.Connection.RemoteIpAddress?.ToString(),
            Lote = lote is null ? null : JsonSerializer.Serialize(lote),
            VenceEn = reloj.GetUtcNow().AddMinutes(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalMinutosSesion, 5, ct)),
        };
        db.SesionesFirma.Add(sesion);
        await db.SaveChangesAsync(ct);
        return new SesionFirmaCreada(sesion.Id, sesion.Codigo, Enlace("firmar", sesion.Origen, token), sesion.VenceEn);
    }

    /// <summary>Documentos de la sesión: el lote, o el documento único.</summary>
    private static List<ItemLoteFirma> Items(SesionFirmaDigital s, string? formatoUnico = null) => s.Lote is { } l
        ? JsonSerializer.Deserialize<List<ItemLoteFirma>>(l) ?? []
        : [new ItemLoteFirma(s.DocumentoId!.Value, s.VersionNumero!.Value, formatoUnico ?? FormatosFirma.Pades)];

    private static async Task<IResult> IniciarFirma(Guid id, int numero, SolicitudFirmaDigital s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ClienteFirmaDigital cliente, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        if (await ValidarFirmanteAsync(yo, db, cliente, parametros, ct) is { } e1) return e1;
        var (e2, doc, v) = await ValidarFirmableAsync(id, numero, yo, await acceso.SolicitanteAsync(yo, ct), db, acceso, bitacora, ct);
        if (e2 is not null) return e2;
        var formato = FormatosFirma.De(v!.NombreArchivo, v.TipoContenido);
        var creada = await CrearSesionFirmaAsync(http, db, parametros, reloj, yo, s.Calidad, null, null, [new ItemLoteFirma(id, numero, formato)], ct);
        await db.SesionesFirma.Where(x => x.Id == creada.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentoId, id).SetProperty(x => x.VersionNumero, numero), ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_digital.solicitud", Descripcion: $"Solicitud de firma digital certificada ({formato}) de {doc!.Codigo} versión {numero}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { sesion = creada.Id, numero, formato }), ct);
        return Results.Ok(creada);
    }

    /// <summary>Firma por lote: varios documentos con una sola autorización de la tarjeta; cada uno recibe su propia firma, sello y validación.</summary>
    private static async Task<IResult> IniciarLote(SolicitudLoteFirma s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteFirmaDigital cliente,
        IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var ids = s.Documentos.Distinct().ToList();
        if (ids.Count is 0 or > 50) return Respuestas.Validacion("documentos", "Elija entre 1 y 50 documentos.");
        var yo = http.User.IdObligatorio();
        if (await ValidarFirmanteAsync(yo, db, cliente, parametros, ct) is { } e1) return e1;
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var items = new List<ItemLoteFirma>();
        var codigos = new List<string>();
        foreach (var id in ids)
        {
            var (e, doc, v) = await ValidarFirmableAsync(id, null, yo, sol, db, acceso, bitacora, ct);
            if (e is not null) return e;
            items.Add(new ItemLoteFirma(id, v!.Numero, FormatosFirma.De(v.NombreArchivo, v.TipoContenido)));
            codigos.Add(doc!.Codigo);
        }
        var creada = await CrearSesionFirmaAsync(http, db, parametros, reloj, yo, s.Calidad, null, null, items, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_digital.solicitud", Descripcion: $"Solicitud de firma digital certificada por lote de {items.Count} documentos: {string.Join(", ", codigos)}.",
            Detalle: new { sesion = creada.Id, documentos = ids }), ct);
        return Results.Ok(creada);
    }

    private static async Task<IResult> EstadoSesion(Guid sid, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var s = await db.SesionesFirma.FirstOrDefaultAsync(x => x.Id == sid && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        var estado = s.Estado is EstadoSesionFirma.Pendiente or EstadoSesionFirma.Preparada && s.VenceEn < reloj.GetUtcNow() ? "Vencida" : s.Estado.ToString();
        var resultados = s.Resultado is { } res ? JsonSerializer.Deserialize<List<ResultadoItemLote>>(res) : null;
        return Results.Ok(new EstadoSesionDto(estado, s.Error, s.VersionResultado, s.VenceEn, resultados));
    }

    private static async Task<IResult> Cancelar(Guid sid, HttpContext http, SgdiDbContext db, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var s = await db.SesionesFirma.FirstOrDefaultAsync(x => x.Id == sid && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        if (s.Estado is EstadoSesionFirma.Pendiente or EstadoSesionFirma.Preparada) { s.Estado = EstadoSesionFirma.Cancelada; await db.SaveChangesAsync(ct); }
        return Results.NoContent();
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(x => x.Id == id, ct)) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var l = await db.FirmasCertificadas.AsNoTracking().Where(f => f.DocumentoId == id).OrderBy(f => f.FirmadoEn)
            .Select(f => new FirmaCertificadaDto(f.Id, f.VersionFirmada, f.VersionResultado, f.Calidad, f.NombreCertificado, f.Identificacion, f.EmisorCertificado,
                f.CertificadoVence, f.Nivel, f.FirmadoEn, f.Indicacion, db.Usuarios.Where(u => u.Id == f.FirmanteId).Select(u => u.NombreCompleto).FirstOrDefault()))
            .ToListAsync(ct);
        return Results.Ok(l.Select(f => f with { Identificacion = Identificaciones.Enmascarar(f.Identificacion) }));
    }

    private static async Task<IResult> ValidarVersion(Guid id, int numero, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        if (!await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).AnyAsync(x => x.Id == id, ct)) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        if (nivel < NivelPermiso.Descargar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct);
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == id && x.Numero == numero && x.DestruidaEn == null, ct);
        if (v is null) return Respuestas.NoEncontrado("La versión");
        try
        {
            var r = await cliente.ValidarAsync(await versiones.LeerAsync(v, ct), ct);
            var resumen = Resumen(r, true);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "firma_digital.validacion", Descripcion: $"Validación de firmas de la versión {numero}: {resumen.ResultadoGeneral}.",
                EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
            return Results.Ok(resumen);
        }
        catch (ServicioFirmaException ex) { return Respuestas.Error(ex.Message, ex.Estado >= 500 ? 503 : 422); }
    }

    // ───────────── protocolo del agente ─────────────

    private static async Task<IResult> SesionParaAgente(string token, SgdiDbContext db, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        var s = await SesionPorTokenAsync(db, token, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        if (Vigente(s, reloj.GetUtcNow()) is { } err) return err;
        var minima = await parametros.TextoAsync(ClavesParametro.FirmaDigitalVersionAgente, ct) ?? "1.0.0";
        if (s.Tipo == TipoSesionFirma.Confirmacion)
        {
            var quien = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
            return Results.Ok(new SesionAgenteDto("confirmacion", s.Origen, $"Confirmar con su certificado de AUTENTICACIÓN: {s.Descripcion}", quien, "digitalSignature", s.VenceEn, minima));
        }
        if (s.Tipo == TipoSesionFirma.Ingreso)
            return Results.Ok(new SesionAgenteDto("ingreso", s.Origen, "Ingresar al sistema de gestión documental con su certificado de AUTENTICACIÓN.", null, "digitalSignature", s.VenceEn, minima));
        var items = Items(s);
        var persona = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        var ids = items.Select(i => i.DocumentoId).ToList();
        var docs = await db.Documentos.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new { x.Id, x.Codigo, x.Titulo }).ToListAsync(ct);
        string descripcion;
        if (items.Count == 1)
        {
            var d = docs.Single();
            var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == d.Id && x.Numero == items[0].Version).Select(x => x.NombreArchivo).FirstAsync(ct);
            descripcion = $"{s.Calidad} digital certificada de {d.Codigo} «{d.Titulo}», versión {items[0].Version} ({v}).";
        }
        else descripcion = $"{s.Calidad} digital certificada de {items.Count} documentos: {string.Join(", ", docs.Select(d => d.Codigo))}. Cada uno recibe su propia firma.";
        return Results.Ok(new SesionAgenteDto("firma", s.Origen, descripcion, persona, "nonRepudiation", s.VenceEn, minima, items.Count));
    }

    private static async Task<IResult> CertificadoDelAgente(string token, SolicitudCertificadoAgente req, HttpContext http, SgdiDbContext db, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var s = await SesionPorTokenAsync(db, token, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        var ahora = reloj.GetUtcNow();
        if (Vigente(s, ahora) is { } err) return err;
        if (s.Estado != EstadoSesionFirma.Pendiente) return Respuestas.Error("La solicitud ya recibió un certificado.", 409);
        if (!VersionSuficiente(req.VersionAgente, await parametros.TextoAsync(ClavesParametro.FirmaDigitalVersionAgente, ct)))
            return Respuestas.Error("Su agente de firma está desactualizado. Instale la versión más reciente.", 426);
        // Anti-relevo: la persona digita en el agente el código que ve en SU navegador. Tres intentos.
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(req.Codigo.Trim().ToUpperInvariant()), Encoding.ASCII.GetBytes(s.Codigo)))
        {
            s.IntentosCodigo++;
            if (s.IntentosCodigo >= 3) await FallarAsync(db, s, "Se digitó un código incorrecto tres veces.", ct); else await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "firma_digital.codigo_incorrecto", ResultadoEvento.Denegado, SeveridadEvento.Media,
                "Código de confirmación incorrecto en el agente de firma.", "SesionFirmaDigital", s.Id.ToString()), ct);
            return Respuestas.Error("El código no coincide con el que muestra el navegador.", 403);
        }
        using var cert = Certificado(req.Certificado);
        if (cert is null) return Respuestas.Validacion("certificado", "El certificado no es válido.");
        var usos = Usos(cert);
        var cadena = req.Cadena?.Where(c => !string.IsNullOrWhiteSpace(c)).Take(10).ToList() ?? [];

        if (s.Tipo is TipoSesionFirma.Ingreso or TipoSesionFirma.Confirmacion)
        {
            // Anti-relevo del ingreso: el agente debe estar en el mismo equipo (misma IP vista por el servidor) que el
            // navegador que inició el ingreso. Evita que alguien inicie el ingreso en SU navegador y engañe a otra
            // persona para que lo complete con su tarjeta (el código de 6 caracteres solo no lo impide).
            var ipAgente = http.Connection.RemoteIpAddress?.ToString();
            if (s.Tipo == TipoSesionFirma.Ingreso && s.Ip is not null && ipAgente != s.Ip)
            {
                await FallarAsync(db, s, "El ingreso debe completarse en el mismo equipo donde se inició.", ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "ingreso.firma_digital.relevo", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                    "Ingreso con firma digital completado desde otro equipo (posible relevo o suplantación).", "SesionFirmaDigital", s.Id.ToString(),
                    new { navegador = s.Ip, agente = ipAgente }), ct);
                return Respuestas.Error("El ingreso debe completarse en el mismo equipo donde se inició. Si no fue usted quien lo inició, ignore la solicitud.", 403);
            }
            if (!usos.HasFlag(X509KeyUsageFlags.DigitalSignature)) return Respuestas.Error("Use el certificado de AUTENTICACIÓN de su tarjeta (no el de firma).", 422);
            s.CertificadoDer = req.Certificado;
            s.Cadena = JsonSerializer.Serialize(cadena);
            s.Estado = EstadoSesionFirma.Preparada;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { datosAFirmar = Convert.ToBase64String(Encoding.UTF8.GetBytes(TextoReto(s))), algoritmo = "RSA_SHA256" });
        }

        // Firma de documento: certificado de FIRMA (no repudio) de la misma persona que la pidió.
        if (!usos.HasFlag(X509KeyUsageFlags.NonRepudiation)) return Respuestas.Error("Para firmar use el certificado de FIRMA de su tarjeta (no el de autenticación).", 422);
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == s.UsuarioId, ct);
        var idCert = Identificaciones.Normalizar(NumeroSerieSujeto(cert));
        if (idCert is null || idCert != usuario.Identificacion)
        {
            await FallarAsync(db, s, "El certificado no corresponde a la persona que pidió la firma.", ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "firma_digital.certificado_ajeno", ResultadoEvento.Denegado, SeveridadEvento.Alta,
                $"Se presentó un certificado de otra persona para firmar en nombre de {usuario.NombreUsuario}.", "SesionFirmaDigital", s.Id.ToString()), ct);
            return Respuestas.Error("El certificado no corresponde a la persona que pidió la firma.", 403);
        }
        try
        {
            // Antes de que la persona digite su PIN: el certificado debe estar vigente, confiable y no revocado AHORA.
            if (await RevisarCertificadoAsync(cliente, req.Certificado, cadena, ct) is { } motivo)
            {
                await FallarAsync(db, s, motivo, ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "firma_digital.certificado_rechazado", ResultadoEvento.Denegado, SeveridadEvento.Media,
                    $"Certificado rechazado antes de firmar: {motivo}", "SesionFirmaDigital", s.Id.ToString(), Detalle: new { serie = cert.SerialNumber, emisor = cert.Issuer }), ct);
                return Respuestas.Error(motivo, 422);
            }
            var fecha = ahora.ToUnixTimeMilliseconds();
            var lote = new List<DatoLote>();
            var indice = 0;
            foreach (var item in Items(s))
            {
                var v = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == item.DocumentoId && x.Numero == item.Version, ct);
                var codigo = await db.Documentos.AsNoTracking().Where(x => x.Id == item.DocumentoId).Select(x => x.Codigo).FirstAsync(ct);
                var datos = await cliente.PrepararAsync(item.Formato, await versiones.LeerAsync(v, ct), req.Certificado, cadena, fecha, $"{s.Calidad} · {codigo}", null,
                    cert.GetNameInfo(X509NameType.SimpleName, false), ct);
                lote.Add(new DatoLote(indice++, codigo, Convert.ToBase64String(datos)));
            }
            s.CertificadoDer = req.Certificado;
            s.Cadena = JsonSerializer.Serialize(cadena);
            s.FechaFirmaMs = fecha;
            s.Estado = EstadoSesionFirma.Preparada;
            await db.SaveChangesAsync(ct);
            // Compatibilidad: con un solo documento también se devuelve «datosAFirmar» directo.
            return Results.Ok(new { datosAFirmar = lote.Count == 1 ? lote[0].DatosAFirmar : null, lote, algoritmo = "RSA_SHA256" });
        }
        catch (ServicioFirmaException ex)
        {
            await FallarAsync(db, s, ex.Message, ct);
            return Respuestas.Error($"No se puede firmar con este certificado: {ex.Message}", ex.Estado >= 500 ? 503 : 422);
        }
    }

    internal static Task<string?> RevisarCertificadoPublicoAsync(ClienteFirmaDigital cliente, string certificado, List<string> cadena, CancellationToken ct)
        => RevisarCertificadoAsync(cliente, certificado, cadena, ct);

    /// <summary>Devuelve el motivo para no aceptar el certificado, o null si está vigente, es confiable y no está revocado.</summary>
    private static async Task<string?> RevisarCertificadoAsync(ClienteFirmaDigital cliente, string certificado, List<string> cadena, CancellationToken ct)
    {
        var c = await cliente.ValidarCertificadoAsync(certificado, cadena, ct);
        if (!c.Confiable) return "El certificado no pertenece a la jerarquía de confianza configurada.";
        if (c.Revocacion == "REVOCADO") return "El certificado está revocado.";
        if (c.Revocacion != "VIGENTE") return "No se pudo confirmar con el certificador que el certificado esté vigente. Intente en unos minutos.";
        if (c.Indicacion != "PASSED") return "El certificado no pasó la validación (vigencia o cadena).";
        return null;
    }

    private static string TextoReto(SesionFirmaDigital s) => s.Tipo == TipoSesionFirma.Confirmacion
        ? $"SGDI-CONFIRMACION|v1|{s.Origen}|{s.Id}|{s.Desafio}|{s.HuellaCambio}"
        : $"SGDI-INGRESO|v1|{s.Origen}|{s.Id}|{s.Desafio}";

    private static async Task<IResult> FirmaDelAgente(string token, SolicitudValorFirma req, HttpContext http, SgdiDbContext db, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IRegistroBitacora bitacora, IServicioParametros parametros, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        var s = await SesionPorTokenAsync(db, token, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        if (Vigente(s, reloj.GetUtcNow()) is { } err) return err;
        if (s.Estado != EstadoSesionFirma.Preparada || s.CertificadoDer is null) return Respuestas.Error("Primero envíe el certificado.", 409);
        var valores = req.Valores is { Count: > 0 } vs ? vs : req.ValorFirma is { } uno ? [uno] : [];
        var cadena = JsonSerializer.Deserialize<List<string>>(s.Cadena ?? "[]") ?? [];
        if (s.Tipo is TipoSesionFirma.Ingreso or TipoSesionFirma.Confirmacion)
        {
            byte[] valor;
            try { valor = Convert.FromBase64String(valores.FirstOrDefault() ?? ""); } catch (FormatException) { return Respuestas.Validacion("valorFirma", "Valor de firma inválido."); }
            return await CompletarIngresoAgenteAsync(s, valor, cadena, db, cliente, bitacora, parametros, avisos, reloj, ct);
        }
        var items = Items(s);
        if (valores.Count != items.Count) return Respuestas.Validacion("valores", $"Se esperaban {items.Count} valores de firma.");
        using var cert = Certificado(s.CertificadoDer!)!;
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == s.UsuarioId, ct);
        var resultados = new List<ResultadoItemLote>();
        for (var i = 0; i < items.Count; i++) resultados.Add(await FirmarItemAsync(s, items[i], valores[i], cadena, cert, usuario, db, cliente, versiones, bitacora, ct));
        var ok = resultados.Count(r => r.Ok);
        s.Resultado = JsonSerializer.Serialize(resultados);
        s.VersionResultado = items.Count == 1 ? resultados[0].Version : null;
        s.Estado = ok == items.Count ? EstadoSesionFirma.Completada : EstadoSesionFirma.Fallida;
        if (ok != items.Count) s.Error = items.Count == 1 ? resultados[0].Error : $"Se firmaron {ok} de {items.Count} documentos.";
        await db.SaveChangesAsync(ct);
        // Lo que salió de Redactar con envío pendiente sale ahora hacia sus destinos.
        foreach (var r in resultados.Where(r => r.Ok)) await RedaccionFormulario.TrasFirmaAsync(r.DocumentoId, http.RequestServices, ct);
        if (items.Count == 1)
            return resultados[0].Ok ? Results.Ok(new { resultado = "Válida", version = resultados[0].Version, nivel = resultados[0].Nivel }) : Respuestas.Error(resultados[0].Error!, 422);
        return Results.Ok(new { resultado = ok == items.Count ? "Válida" : $"{ok} de {items.Count} firmados", documentos = resultados });
    }

    private static async Task<bool> ExigeSelloAsync(SgdiDbContext db, CancellationToken ct)
        => await db.Parametros.AsNoTracking().Where(p => p.Clave == ClavesParametro.FirmaDigitalExigirSello).Select(p => p.Valor).FirstOrDefaultAsync(ct) is not "false";

    /// <summary>Arma la firma de un documento, la valida con la política del verificador y solo entonces guarda la versión nueva.</summary>
    internal static async Task<ResultadoItemLote> FirmarItemAsync(SesionFirmaDigital s, ItemLoteFirma item, string valorFirma, List<string> cadena, X509Certificate2 cert,
        Usuario usuario, SgdiDbContext db, ClienteFirmaDigital cliente, VersionesFirmadas versiones, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var doc = await db.Documentos.FirstAsync(x => x.Id == item.DocumentoId, ct);
        ResultadoItemLote Mal(string e) => new(doc.Id, doc.Codigo, false, null, null, e);
        var ultima = await db.Versiones.Where(x => x.DocumentoId == doc.Id && x.DestruidaEn == null).MaxAsync(x => x.Numero, ct);
        if (ultima != item.Version || doc.Estado != EstadoDocumento.Registrado)
            return Mal("El documento cambió mientras se firmaba (otra firma o versión). Vuelva a firmar la versión más reciente.");
        try
        {
            var v = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == doc.Id && x.Numero == item.Version, ct);
            var firmado = await cliente.CompletarAsync(item.Formato, await versiones.LeerAsync(v, ct), s.CertificadoDer!, cadena, s.FechaFirmaMs!.Value, $"{s.Calidad} · {doc.Codigo}", null,
                cert.GetNameInfo(X509NameType.SimpleName, false), valorFirma, ct);
            // Antes de entregarlo se valida con la misma política del verificador.
            var validacion = await cliente.ValidarAsync(firmado, ct);
            var mia = validacion.Firmas.Where(f => Identificaciones.Normalizar(f.NumeroSerieSujeto) == usuario.Identificacion)
                .OrderByDescending(f => f.FechaFirma).FirstOrDefault();
            if (mia is null || mia.Indicacion != "TOTAL_PASSED")
            {
                var (resultado, explicacion) = mia is null ? ("No válida", "No se encontró la firma en el resultado.") : Traducir(mia.Indicacion, mia.Subindicacion);
                var error = $"La firma resultante es {resultado.ToLowerInvariant()}: {explicacion}";
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                    $"Firma certificada de {doc.Codigo} rechazada: {error}", "Documento", doc.Id.ToString()), ct);
                return Mal(error);
            }
            // Política de Formatos del MICITT: la firma lleva sello de tiempo de una TSA. Sin sello no se acepta (salvo que se desactive).
            if ((mia.Sellos.Count == 0 || (mia.Nivel ?? "").EndsWith("_B", StringComparison.Ordinal)) && await ExigeSelloAsync(db, ct))
            {
                const string error = "La firma no trae sello de tiempo. La Política de Formatos Oficiales exige firmas con sello de una TSA (en Costa Rica, la del BCCR): revise la configuración de la TSA del servicio de firma.";
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                    $"Firma certificada de {doc.Codigo} rechazada: sin sello de tiempo.", "Documento", doc.Id.ToString()), ct);
                return Mal(error);
            }
            var nueva = await versiones.GuardarAsync(doc, firmado, FormatosFirma.NombreFirmado(v.NombreArchivo, item.Formato), usuario.Id,
                $"{s.Calidad} digital certificada de {mia.NombreComun} ({ExplicarNivel(mia.Nivel)?.Split(':')[0]}).", ct, FormatosFirma.TipoContenido(item.Formato, v.TipoContenido));
            db.FirmasCertificadas.Add(new FirmaCertificada
            {
                DocumentoId = doc.Id, VersionFirmada = v.Numero, VersionResultado = nueva.Numero, FirmanteId = usuario.Id, Calidad = s.Calidad ?? "Firma",
                NombreCertificado = mia.NombreComun ?? cert.Subject, Identificacion = usuario.Identificacion!, SerieCertificado = cert.SerialNumber,
                EmisorCertificado = cert.Issuer, CertificadoVence = cert.NotAfter.ToUniversalTime(), Nivel = mia.Nivel ?? "?",
                FirmadoEn = mia.FechaFirma ?? DateTimeOffset.UtcNow, Indicacion = mia.Indicacion,
            });
            var sello = await db.SellosArchivo.FirstOrDefaultAsync(x => x.DocumentoId == doc.Id, ct);
            if (sello is null) db.SellosArchivo.Add(sello = new SelloArchivo { DocumentoId = doc.Id });
            sello.VersionNumero = nueva.Numero;
            sello.SelloVence = validacion.UltimoSello?.Vence ?? cert.NotAfter.ToUniversalTime();
            sello.UltimoError = null;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", Severidad: SeveridadEvento.Media,
                Descripcion: $"{s.Calidad} digital certificada de {doc.Codigo} por {mia.NombreComun}: versión {v.Numero} → {nueva.Numero} ({mia.Nivel}).",
                EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
                Detalle: new { versionFirmada = v.Numero, versionResultado = nueva.Numero, nivel = mia.Nivel, formato = item.Formato, serie = cert.SerialNumber, emisor = cert.Issuer, sello = mia.FechaFirma }), ct);
            return new ResultadoItemLote(doc.Id, doc.Codigo, true, nueva.Numero, mia.Nivel, null);
        }
        catch (ServicioFirmaException ex)
        {
            return Mal($"No se pudo completar la firma: {ex.Message}");
        }
    }

    // ───────────── ingreso con firma digital ─────────────

    private static async Task<IResult> IniciarIngreso(HttpContext http, SgdiDbContext db, IServicioParametros parametros, ClienteFirmaDigital cliente, TimeProvider reloj, CancellationToken ct)
    {
        if (!await HabilitadaAsync(parametros, ClavesParametro.FirmaDigitalIngreso, ct) || !cliente.Configurado)
            return Respuestas.Error("El ingreso con firma digital no está habilitado.", 409);
        var ahora = reloj.GetUtcNow();
        var token = TokenNuevo();
        var navegador = TokenNuevo();
        var s = new SesionFirmaDigital
        {
            Tipo = TipoSesionFirma.Ingreso, HuellaToken = Huella(token), Codigo = CodigoNuevo(), Origen = Origen(http), Desafio = Base64Url(RandomNumberGenerator.GetBytes(32)),
            HuellaNavegador = Huella(navegador), Ip = http.Connection.RemoteIpAddress?.ToString(),
            VenceEn = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalMinutosSesion, 5, ct)),
        };
        db.SesionesFirma.Add(s);
        await db.SaveChangesAsync(ct);
        // El reto queda atado a ESTE navegador: solo quien tiene la cookie recibe la sesión cuando el agente firma.
        http.Response.Cookies.Append(CookieNavegador, navegador, new CookieOptions
        {
            HttpOnly = true, Secure = http.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth/firma-digital", Expires = s.VenceEn,
        });
        return Results.Ok(new SesionFirmaCreada(s.Id, s.Codigo, Enlace("ingresar", s.Origen, token), s.VenceEn));
    }

    private static async Task<IResult> CompletarIngresoAgenteAsync(SesionFirmaDigital s, byte[] valor, List<string> cadena, SgdiDbContext db, ClienteFirmaDigital cliente,
        IRegistroBitacora bitacora, IServicioParametros parametros, ServicioNotificaciones avisos, TimeProvider reloj, CancellationToken ct)
    {
        using var cert = Certificado(s.CertificadoDer!)!;
        using var rsa = cert.GetRSAPublicKey();
        async Task<IResult> Negar(string motivo, string publico)
        {
            await FallarAsync(db, s, publico, ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.firma_digital", ResultadoEvento.Denegado, SeveridadEvento.Media,
                $"Ingreso con firma digital rechazado: {motivo}.", "SesionFirmaDigital", s.Id.ToString(), Detalle: new { serie = cert.SerialNumber, emisor = cert.Issuer }), ct);
            return Respuestas.Error(publico, 403);
        }
        if (rsa is null || !rsa.VerifyData(Encoding.UTF8.GetBytes(TextoReto(s)), valor, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            return await Negar("la firma del reto no corresponde al certificado", "La firma del reto no corresponde al certificado.");
        CertificadoValidado c;
        try { c = await cliente.ValidarCertificadoAsync(s.CertificadoDer!, cadena, ct); }
        catch (ServicioFirmaException ex) { return await Negar("servicio de validación no disponible", $"No se pudo validar el certificado ({ex.Message}). Intente en unos minutos."); }
        if (!c.Confiable) return await Negar("cadena no confiable", "El certificado no pertenece a la jerarquía de confianza configurada.");
        // Ante la duda se niega: revocación desconocida = sin ingreso.
        if (c.Revocacion == "REVOCADO") return await Negar("certificado revocado", "El certificado está revocado.");
        if (c.Revocacion != "VIGENTE") return await Negar("revocación desconocida", "No se pudo confirmar con el certificador que el certificado esté vigente. Intente en unos minutos.");
        if (c.Indicacion != "PASSED") return await Negar($"validación {c.Indicacion} {c.Subindicacion}", "El certificado no pasó la validación (vigencia o cadena).");
        if (!c.Usos.Contains("digitalSignature")) return await Negar("uso de llave incorrecto", "Use el certificado de AUTENTICACIÓN.");
        // La identidad se toma del certificado que firmó el reto, no de la respuesta del servicio de validación; si no
        // coinciden, algo anda mal (servicio suplantado o alterado) y se niega.
        var id = Identificaciones.Normalizar(NumeroSerieSujeto(cert));
        if (id is null) return await Negar("certificado sin identificación", "El certificado no trae número de identificación.");
        if (Identificaciones.Normalizar(c.NumeroSerieSujeto) != id) return await Negar("la validación no corresponde al certificado", "No se pudo validar el certificado.");
        if (s.Tipo == TipoSesionFirma.Confirmacion)
        {
            // La cédula del certificado debe ser la de la cuenta que hace el cambio.
            var propia = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.UsuarioId).Select(u => u.Identificacion).FirstOrDefaultAsync(ct);
            if (propia is null || propia != id) return await Negar("la tarjeta no es de quien hace el cambio", "La tarjeta no corresponde a la persona que solicitó el cambio.");
            s.Estado = EstadoSesionFirma.Completada;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Seguridad, "confirmacion.tarjeta", Severidad: SeveridadEvento.Media,
                Descripcion: $"Cambio confirmado con tarjeta: {s.Descripcion}", EntidadTipo: "SesionFirmaDigital", EntidadId: s.Id.ToString(), Detalle: new { s.Accion, serie = cert.SerialNumber }), ct);
            return Results.Ok(new { resultado = "Confirmado. Vuelva al navegador." });
        }
        var cuentas = await db.Usuarios.Where(u => u.Identificacion == id && u.Activo).Select(u => u.Id).Take(2).ToListAsync(ct);
        if (cuentas.Count == 0)
            await RegistroIngresoFirma.IntentoSinCuentaAsync(db, id, cert.GetNameInfo(X509NameType.SimpleName, false), cert.SerialNumber, "agente", reloj.GetUtcNow(), ct);
        if (cuentas.Count != 1) return await Negar(cuentas.Count == 0 ? "sin cuenta activa con esa identificación" : "más de una cuenta",
            "Su certificado es válido, pero no hay una cuenta activa asociada a su identificación. Solicítela a la persona administradora.");
        s.UsuarioResultanteId = cuentas[0];
        s.Estado = EstadoSesionFirma.Completada;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.firma_digital", Descripcion: "Identidad validada con firma digital; el navegador recibe la sesión.",
            EntidadTipo: "Usuario", EntidadId: cuentas[0].ToString(), Detalle: new { serie = cert.SerialNumber, emisor = cert.Issuer }), ct);
        await RegistroIngresoFirma.CertificadoAsync(db, bitacora, cuentas[0], cert.SerialNumber, cert.Issuer, cert.GetNameInfo(X509NameType.SimpleName, false), "agente", reloj.GetUtcNow(), ct);
        // La defensa contra relevo se basa en la IP: detrás de una misma red (NAT) no distingue equipos. Por eso cada
        // ingreso con firma se avisa a la persona, para que reaccione si no fue ella.
        if (await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalAvisoIngreso, true, ct))
            await avisos.SeguridadAsync(cuentas[0], await AvisoIngresoAsync(s, parametros, reloj.GetUtcNow(), ct), ct);
        return Results.Ok(new { resultado = "Listo. Vuelva al navegador." });
    }

    internal static async Task<Aviso> AvisoIngresoAsync(SesionFirmaDigital s, IServicioParametros parametros, DateTimeOffset cuando, CancellationToken ct)
    {
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        var local = TimeZoneInfo.ConvertTime(cuando, zona);
        var ip = string.IsNullOrWhiteSpace(s.Ip) ? "desconocida" : s.Ip;
        return new Aviso("seguridad.ingreso_firma", "Ingreso con su firma digital",
            $"Se ingresó a su cuenta con su certificado de firma digital el {local:dd/MM/yyyy} a las {local:HH:mm} ({zona.Id}), desde la dirección IP {ip}. " +
            "Si no fue usted, retire la tarjeta del lector, cambie su PIN y avise de inmediato a la persona administradora.", "/perfil");
    }

    private static async Task<IResult> EstadoIngreso(HttpContext http, SgdiDbContext db, ServicioTokens tokens, ServicioPermisos permisos, IServicioParametros parametros,
        IRegistroBitacora bitacora, IContextoUsuario ctxUsuario, TimeProvider reloj, CancellationToken ct)
    {
        if (!http.Request.Cookies.TryGetValue(CookieNavegador, out var navegador) || string.IsNullOrEmpty(navegador)) return Respuestas.Error("No hay un ingreso con firma en curso.", 404);
        var h = Huella(navegador);
        var s = await db.SesionesFirma.Where(x => x.HuellaNavegador == h && x.Tipo == TipoSesionFirma.Ingreso).OrderByDescending(x => x.CreadoEn).FirstOrDefaultAsync(ct);
        if (s is null) return Respuestas.Error("No hay un ingreso con firma en curso.", 404);
        var ahora = reloj.GetUtcNow();
        if (s.Estado == EstadoSesionFirma.Completada && s.UsuarioResultanteId is { } uid)
        {
            // Un solo uso: la sesión se entrega una vez.
            var filas = await db.SesionesFirma.Where(x => x.Id == s.Id && x.Estado == EstadoSesionFirma.Completada)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoSesionFirma.Consumida), ct);
            if (filas == 0) return Respuestas.Error("Este ingreso ya se usó.", 409);
            http.Response.Cookies.Delete(CookieNavegador, new CookieOptions { Path = "/api/auth/firma-digital" });
            var u = await db.Usuarios.FirstAsync(x => x.Id == uid, ct);
            ((ContextoUsuarioHttp)ctxUsuario).Fijar(u.Id, u.NombreUsuario);
            if (!u.Activo || u.EstaBloqueado(ahora)) return Respuestas.Error("Su cuenta está desactivada o bloqueada.", 403);
            return await Autenticacion.CompletarIngresoAsync(u, http, db, tokens, permisos, parametros, bitacora, ahora, "firma digital certificada", ct);
        }
        var estado = s.Estado is EstadoSesionFirma.Pendiente or EstadoSesionFirma.Preparada && s.VenceEn < ahora ? "Vencida" : s.Estado.ToString();
        return Results.Ok(new { estado, error = s.Error });
    }

    // ───────────── verificación pública y administración ─────────────

    private static async Task<IResult> VerificarPublico(HttpRequest req, ClienteFirmaDigital cliente, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Adjunte el PDF.");
        var form = await req.ReadFormAsync(ct);
        var archivo = form.Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el PDF firmado.");
        if (archivo.Length > 30 * 1024 * 1024) return Respuestas.Validacion("archivo", "El archivo supera 30 MB.");
        using var ms = new MemoryStream();
        await archivo.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        var esPdf = bytes.Length > 5 && Encoding.ASCII.GetString(bytes, 0, 5) == "%PDF-";
        var esXml = bytes.Length > 1 && (bytes[0] == (byte)'<' || bytes.Length > 3 && bytes[0] == 0xEF && bytes[3] == (byte)'<');
        var esCms = bytes.Length > 1 && bytes[0] == 0x30;
        if (!esPdf && !esXml && !esCms) return Respuestas.Validacion("archivo", "Adjunte un PDF, un XML firmado o un archivo .p7m.");
        try
        {
            var r = await cliente.ValidarAsync(bytes, ct);
            var resumen = Resumen(r, await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalMostrarIdentificacion, false, ct));
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "firma_digital.verificacion_publica",
                Descripcion: $"Verificación pública de un PDF: {resumen.Firmas} firma(s), resultado {resumen.ResultadoGeneral}.",
                Detalle: new { sha256 = Convert.ToHexString(SHA256.HashData(bytes)), resumen.ResultadoGeneral }), ct);
            return Results.Ok(resumen);
        }
        catch (ServicioFirmaException ex) { return Respuestas.Error(ex.Message, ex.Estado >= 500 ? 503 : 422); }
    }

    private static async Task<IResult> EstadoServicio(SgdiDbContext db, ClienteFirmaDigital cliente, IServicioParametros parametros, TimeProvider reloj, CancellationToken ct)
    {
        EstadoServicioFirma? estado = null;
        string? error = null;
        if (!cliente.Configurado) error = "Falta configurar FirmaDigital:Servicio y FirmaDigital:Clave.";
        else
        {
            try { estado = await cliente.EstadoAsync(ct); }
            catch (ServicioFirmaException ex) { error = ex.Message; }
        }
        var limite = reloj.GetUtcNow().AddDays(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalDiasResellado, 180, ct));
        var inventario = await db.SellosArchivo.AsNoTracking().CountAsync(ct);
        var porVencer = await db.SellosArchivo.AsNoTracking().Where(x => x.SelloVence <= limite)
            .OrderBy(x => x.SelloVence).Take(50)
            .Select(x => new { x.DocumentoId, Codigo = db.Documentos.Where(d => d.Id == x.DocumentoId).Select(d => d.Codigo).FirstOrDefault(), x.VersionNumero, x.SelloVence, x.UltimoError, x.Intentos })
            .ToListAsync(ct);
        var firmas = await db.FirmasCertificadas.AsNoTracking().CountAsync(ct);
        return Results.Ok(new { servicio = estado, error, inventario, porVencer, firmas, sinIdentificacion = await db.Usuarios.CountAsync(u => u.Activo && u.Identificacion == null, ct) });
    }

    private static async Task<IResult> Resellar(ReselladoArchivo resellado, CancellationToken ct)
    {
        var (ok, fallos) = await resellado.RevisarAsync(true, ct);
        return Results.Ok(new { resellados = ok, fallidos = fallos });
    }
}
