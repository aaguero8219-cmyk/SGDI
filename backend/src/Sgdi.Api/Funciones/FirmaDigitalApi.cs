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
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudFirmaDigital([MaxLength(20)] string? Calidad);
public sealed record SesionFirmaCreada(Guid Id, string Codigo, string Enlace, DateTimeOffset VenceEn);
public sealed record EstadoSesionDto(string Estado, string? Error, int? VersionResultado, DateTimeOffset VenceEn);
public sealed record SesionAgenteDto(string Tipo, string Sitio, string Descripcion, string? Persona, string UsoRequerido, DateTimeOffset VenceEn, string VersionMinima);
public sealed record SolicitudCertificadoAgente([Required, MaxLength(12)] string Codigo, [Required, MaxLength(20000)] string Certificado,
    IReadOnlyList<string>? Cadena, [MaxLength(20)] string? VersionAgente);
public sealed record SolicitudValorFirma([Required, MaxLength(4000)] string ValorFirma);
public sealed record FirmaCertificadaDto(Guid Id, int VersionFirmada, int VersionResultado, string Calidad, string NombreCertificado, string Identificacion,
    string EmisorCertificado, DateTimeOffset CertificadoVence, string Nivel, DateTimeOffset FirmadoEn, string Indicacion, string? Firmante);
public sealed record FirmaVerificadaDto(string Resultado, string Explicacion, string? Firmante, string? Identificacion, DateTimeOffset? FechaFirma, string? Nivel,
    string? NivelExplicado, DateTimeOffset? CertificadoVence, IReadOnlyList<string> Detalles, IReadOnlyList<SelloTiempo> Sellos, bool UsoFirmaCorrecto);
public sealed record VerificacionPdfDto(int Firmas, string ResultadoGeneral, IReadOnlyList<FirmaVerificadaDto> Detalle, SelloTiempo? UltimoSello, string Aviso);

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
        app.MapPost("/api/publico/firma-digital/verificar", VerificarPublico).WithTags("Público").AllowAnonymous().RequireRateLimiting("auth").DisableAntiforgery();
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

    private static VerificacionPdfDto Resumen(ResultadoValidacion r, bool mostrarId)
    {
        var detalle = r.Firmas.Select(f => Verificada(f, mostrarId)).ToList();
        var general = detalle.Count == 0 ? "Sin firmas" : detalle.Any(x => x.Resultado == "No válida") ? "No válida"
            : detalle.All(x => x.Resultado == "Válida") ? "Válida" : "Indeterminada";
        return new VerificacionPdfDto(detalle.Count, general, detalle, r.UltimoSello, AvisoLegal);
    }

    // ───────────── firma de documentos (navegador) ─────────────

    private static async Task<IResult> IniciarFirma(Guid id, int numero, SolicitudFirmaDigital s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ClienteFirmaDigital cliente, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (!await HabilitadaAsync(parametros, ClavesParametro.FirmaDigitalHabilitada, ct)) return Respuestas.Error("La firma digital certificada no está habilitada.", 409);
        if (!cliente.Configurado) return Respuestas.Error("El servicio de firma digital no está configurado en el servidor.", 503);
        var yo = http.User.IdObligatorio();
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Descargar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Descargar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se firman documentos vigentes.", 409);
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == id && x.Numero == numero, ct);
        if (v is null || v.DestruidaEn is not null) return Respuestas.NoEncontrado("La versión");
        if (v.TipoContenido != "application/pdf" && !v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            return Respuestas.Error("La firma digital certificada de SGDI se aplica a PDF (PAdES). Convierta el documento a PDF y súbalo como versión nueva.", 409);
        var ultima = await db.Versiones.Where(x => x.DocumentoId == id && x.DestruidaEn == null).MaxAsync(x => x.Numero, ct);
        if (numero != ultima) return Respuestas.Error("Solo se firma la versión más reciente: así cada firma se agrega sin romper las anteriores.", 409);
        var yoUsuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == yo, ct);
        if (string.IsNullOrEmpty(yoUsuario.Identificacion))
            return Respuestas.Error("Su cuenta no tiene número de identificación registrado. Pídale a la persona administradora que lo agregue: se compara con el de su certificado.", 409);

        var ahora = reloj.GetUtcNow();
        var token = TokenNuevo();
        var sesion = new SesionFirmaDigital
        {
            Tipo = TipoSesionFirma.Firma, HuellaToken = Huella(token), Codigo = CodigoNuevo(), Origen = Origen(http), UsuarioId = yo, DocumentoId = id,
            VersionNumero = numero, Calidad = s.Calidad == "VistoBueno" ? "Visto bueno" : "Firma", Ip = http.Connection.RemoteIpAddress?.ToString(),
            VenceEn = ahora.AddMinutes(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalMinutosSesion, 5, ct)),
        };
        db.SesionesFirma.Add(sesion);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "firma_digital.solicitud", Descripcion: $"Solicitud de firma digital certificada de {doc.Codigo} versión {numero}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { sesion = sesion.Id, numero }), ct);
        return Results.Ok(new SesionFirmaCreada(sesion.Id, sesion.Codigo, Enlace("firmar", sesion.Origen, token), sesion.VenceEn));
    }

    private static async Task<IResult> EstadoSesion(Guid sid, HttpContext http, SgdiDbContext db, TimeProvider reloj, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var s = await db.SesionesFirma.FirstOrDefaultAsync(x => x.Id == sid && x.UsuarioId == yo, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        var estado = s.Estado is EstadoSesionFirma.Pendiente or EstadoSesionFirma.Preparada && s.VenceEn < reloj.GetUtcNow() ? "Vencida" : s.Estado.ToString();
        return Results.Ok(new EstadoSesionDto(estado, s.Error, s.VersionResultado, s.VenceEn));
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
        if (!v.NombreArchivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && v.TipoContenido != "application/pdf") return Respuestas.Error("Solo se validan firmas PAdES en PDF.", 409);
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
        if (s.Tipo == TipoSesionFirma.Ingreso)
            return Results.Ok(new SesionAgenteDto("ingreso", s.Origen, "Ingresar al sistema de gestión documental con su certificado de AUTENTICACIÓN.", null, "digitalSignature", s.VenceEn, minima));
        var d = await db.Documentos.AsNoTracking().Where(x => x.Id == s.DocumentoId).Select(x => new { x.Codigo, x.Titulo }).FirstAsync(ct);
        var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == s.DocumentoId && x.Numero == s.VersionNumero).Select(x => x.NombreArchivo).FirstAsync(ct);
        var persona = await db.Usuarios.AsNoTracking().Where(u => u.Id == s.UsuarioId).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct);
        return Results.Ok(new SesionAgenteDto("firma", s.Origen, $"{s.Calidad} digital certificada de {d.Codigo} «{d.Titulo}», versión {s.VersionNumero} ({v}).",
            persona, "nonRepudiation", s.VenceEn, minima));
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

        if (s.Tipo == TipoSesionFirma.Ingreso)
        {
            if (!usos.HasFlag(X509KeyUsageFlags.DigitalSignature)) return Respuestas.Error("Para ingresar use el certificado de AUTENTICACIÓN de su tarjeta (no el de firma).", 422);
            s.CertificadoDer = req.Certificado;
            s.Cadena = JsonSerializer.Serialize(cadena);
            s.Estado = EstadoSesionFirma.Preparada;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { datosAFirmar = Convert.ToBase64String(Encoding.UTF8.GetBytes(TextoIngreso(s))), algoritmo = "RSA_SHA256" });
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
            var v = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == s.DocumentoId && x.Numero == s.VersionNumero, ct);
            var codigo = await db.Documentos.AsNoTracking().Where(x => x.Id == s.DocumentoId).Select(x => x.Codigo).FirstAsync(ct);
            var fecha = ahora.ToUnixTimeMilliseconds();
            var datos = await cliente.PrepararAsync(await versiones.LeerAsync(v, ct), req.Certificado, cadena, fecha, $"{s.Calidad} · {codigo}", null, cert.GetNameInfo(X509NameType.SimpleName, false), ct);
            s.CertificadoDer = req.Certificado;
            s.Cadena = JsonSerializer.Serialize(cadena);
            s.FechaFirmaMs = fecha;
            s.Estado = EstadoSesionFirma.Preparada;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { datosAFirmar = Convert.ToBase64String(datos), algoritmo = "RSA_SHA256" });
        }
        catch (ServicioFirmaException ex)
        {
            await FallarAsync(db, s, ex.Message, ct);
            return Respuestas.Error($"No se puede firmar con este certificado: {ex.Message}", ex.Estado >= 500 ? 503 : 422);
        }
    }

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

    private static string TextoIngreso(SesionFirmaDigital s) => $"SGDI-INGRESO|v1|{s.Origen}|{s.Id}|{s.Desafio}";

    private static async Task<IResult> FirmaDelAgente(string token, SolicitudValorFirma req, HttpContext http, SgdiDbContext db, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var s = await SesionPorTokenAsync(db, token, ct);
        if (s is null) return Respuestas.NoEncontrado("La solicitud");
        if (Vigente(s, reloj.GetUtcNow()) is { } err) return err;
        if (s.Estado != EstadoSesionFirma.Preparada || s.CertificadoDer is null) return Respuestas.Error("Primero envíe el certificado.", 409);
        byte[] valor;
        try { valor = Convert.FromBase64String(req.ValorFirma); } catch (FormatException) { return Respuestas.Validacion("valorFirma", "Valor de firma inválido."); }
        var cadena = JsonSerializer.Deserialize<List<string>>(s.Cadena ?? "[]") ?? [];
        return s.Tipo == TipoSesionFirma.Ingreso
            ? await CompletarIngresoAgenteAsync(s, valor, cadena, db, cliente, bitacora, ct)
            : await CompletarFirmaAsync(s, req.ValorFirma, cadena, db, cliente, versiones, bitacora, ct);
    }

    private static async Task<IResult> CompletarFirmaAsync(SesionFirmaDigital s, string valorFirma, List<string> cadena, SgdiDbContext db, ClienteFirmaDigital cliente,
        VersionesFirmadas versiones, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var doc = await db.Documentos.FirstAsync(x => x.Id == s.DocumentoId, ct);
        var ultima = await db.Versiones.Where(x => x.DocumentoId == doc.Id && x.DestruidaEn == null).MaxAsync(x => x.Numero, ct);
        if (ultima != s.VersionNumero || doc.Estado != EstadoDocumento.Registrado)
        {
            await FallarAsync(db, s, "El documento cambió mientras se firmaba (otra firma o versión). Vuelva a firmar la versión más reciente.", ct);
            return Respuestas.Error(s.Error!, 409);
        }
        using var cert = Certificado(s.CertificadoDer!)!;
        var usuario = await db.Usuarios.AsNoTracking().FirstAsync(u => u.Id == s.UsuarioId, ct);
        try
        {
            var v = await db.Versiones.AsNoTracking().FirstAsync(x => x.DocumentoId == doc.Id && x.Numero == s.VersionNumero, ct);
            var firmado = await cliente.CompletarAsync(await versiones.LeerAsync(v, ct), s.CertificadoDer!, cadena, s.FechaFirmaMs!.Value, $"{s.Calidad} · {doc.Codigo}", null,
                cert.GetNameInfo(X509NameType.SimpleName, false), valorFirma, ct);
            // Antes de entregarlo se valida con la misma política del verificador.
            var validacion = await cliente.ValidarAsync(firmado, ct);
            var mia = validacion.Firmas.Where(f => Identificaciones.Normalizar(f.NumeroSerieSujeto) == usuario.Identificacion)
                .OrderByDescending(f => f.FechaFirma).FirstOrDefault();
            if (mia is null || mia.Indicacion != "TOTAL_PASSED")
            {
                var (resultado, explicacion) = mia is null ? ("No válida", "No se encontró la firma en el resultado.") : Traducir(mia.Indicacion, mia.Subindicacion);
                await FallarAsync(db, s, $"La firma resultante es {resultado.ToLowerInvariant()}: {explicacion}", ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                    $"Firma certificada de {doc.Codigo} rechazada: {s.Error}", "Documento", doc.Id.ToString()), ct);
                return Respuestas.Error(s.Error!, 422);
            }
            var nueva = await versiones.GuardarAsync(doc, firmado, VersionesFirmadas.NombreFirmado(v.NombreArchivo), usuario.Id,
                $"{s.Calidad} digital certificada de {mia.NombreComun} ({ExplicarNivel(mia.Nivel)?.Split(':')[0]}).", ct);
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
            s.Estado = EstadoSesionFirma.Completada;
            await db.SaveChangesAsync(ct);
            s.VersionResultado = nueva.Numero;
            await db.SaveChangesAsync(ct);
            await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma_certificada", Severidad: SeveridadEvento.Media,
                Descripcion: $"{s.Calidad} digital certificada de {doc.Codigo} por {mia.NombreComun}: versión {v.Numero} → {nueva.Numero} ({mia.Nivel}).",
                EntidadTipo: "Documento", EntidadId: doc.Id.ToString(),
                Detalle: new { versionFirmada = v.Numero, versionResultado = nueva.Numero, nivel = mia.Nivel, serie = cert.SerialNumber, emisor = cert.Issuer, sello = mia.FechaFirma }), ct);
            return Results.Ok(new { resultado = "Válida", version = nueva.Numero, nivel = mia.Nivel });
        }
        catch (ServicioFirmaException ex)
        {
            await FallarAsync(db, s, ex.Message, ct);
            return Respuestas.Error($"No se pudo completar la firma: {ex.Message}", ex.Estado >= 500 ? 503 : 422);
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
        IRegistroBitacora bitacora, CancellationToken ct)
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
        if (rsa is null || !rsa.VerifyData(Encoding.UTF8.GetBytes(TextoIngreso(s)), valor, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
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
        var id = Identificaciones.Normalizar(c.NumeroSerieSujeto);
        if (id is null) return await Negar("certificado sin identificación", "El certificado no trae número de identificación.");
        var cuentas = await db.Usuarios.Where(u => u.Identificacion == id && u.Activo).Select(u => u.Id).Take(2).ToListAsync(ct);
        if (cuentas.Count != 1) return await Negar(cuentas.Count == 0 ? "sin cuenta activa con esa identificación" : "más de una cuenta",
            "Su certificado es válido, pero no hay una cuenta activa asociada a su identificación. Solicítela a la persona administradora.");
        s.UsuarioResultanteId = cuentas[0];
        s.Estado = EstadoSesionFirma.Completada;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Autenticacion, "ingreso.firma_digital", Descripcion: "Identidad validada con firma digital; el navegador recibe la sesión.",
            EntidadTipo: "Usuario", EntidadId: cuentas[0].ToString(), Detalle: new { serie = cert.SerialNumber, emisor = cert.Issuer }), ct);
        return Results.Ok(new { resultado = "Listo. Vuelva al navegador." });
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
        if (bytes.Length < 5 || Encoding.ASCII.GetString(bytes, 0, 5) != "%PDF-") return Respuestas.Validacion("archivo", "El archivo no es un PDF.");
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
