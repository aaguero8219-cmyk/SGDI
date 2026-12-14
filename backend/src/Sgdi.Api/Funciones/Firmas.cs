using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

public sealed record FirmaDto(Guid Id, int VersionNumero, string NombreFirmante, string? CargoFirmante, string Calidad, string HuellaSha256, string CodigoVerificacion,
    string MetodoAutenticacion, string Algoritmo, string ClaveId, DateTimeOffset FirmadoEn, bool Valida, bool CoincideVersion, string? CertificadoPades);
public sealed record SolicitudFirmar([Required, RegularExpression("^(Firma|VistoBueno)$")] string Calidad, [MaxLength(10)] string? Codigo, [MaxLength(200)] string? Contrasena);
public sealed record VerificacionPublica(bool Valida, bool Integra, string Documento, string? Titulo, string EstadoDocumento, int Version, string Firmante, string? Cargo,
    string Calidad, DateTimeOffset FirmadoEn, string HuellaSha256, string MetodoAutenticacion, string Algoritmo, string ClaveId, string Mensaje, string? CertificadoPades);

/// <summary>Firma de versiones existentes, consulta de firmas y verificación pública por código.</summary>
public static class Firmas
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var d = app.MapGroup("/api/documentos/{id:guid}").WithTags("Firma");
        d.MapGet("/firmas", Listar).RequierePermiso(Permisos.DocumentosVer);
        d.MapPost("/versiones/{numero:int}/firmar", Firmar).RequierePermiso(Permisos.DocumentosFirmar);

        var p = app.MapGroup("/api/publico").WithTags("Público").AllowAnonymous().RequireRateLimiting("publico");
        p.MapGet("/verificar/{codigo}", Verificar);
        // Público y anónimo: tope de 30 MB por archivo para que nadie agote la memoria del servidor.
        p.MapPost("/verificar/{codigo}/archivo", CompararArchivo).DisableAntiforgery()
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(LimitePublico), new Microsoft.AspNetCore.Mvc.RequestFormLimitsAttribute { MultipartBodyLengthLimit = LimitePublico });
        p.MapGet("/firma/claves", (IProveedorSello sello) => Results.Ok(new { algoritmo = sello.Algoritmo, activa = sello.ClaveActiva, claves = sello.ClavesPublicas() }));
    }

    private static async Task<IResult> Listar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioFirma firmas, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(x => x.Id == id).Select(x => new { x.Codigo }).FirstOrDefaultAsync(ct);
        if (doc is null) return Respuestas.NoEncontrado("El documento");
        var huellas = await db.Versiones.AsNoTracking().Where(v => v.DocumentoId == id).ToDictionaryAsync(v => v.Numero, v => v.HuellaSha256, ct);
        var lista = await db.Firmas.AsNoTracking().Where(f => f.DocumentoId == id).OrderBy(f => f.FirmadoEn).ToListAsync(ct);
        return Results.Ok(lista.Select(f => new FirmaDto(f.Id, f.VersionNumero, f.NombreFirmante, f.CargoFirmante, f.Calidad, f.HuellaSha256, f.CodigoVerificacion,
            f.MetodoAutenticacion, f.Algoritmo, f.ClaveId, f.FirmadoEn, firmas.Valida(f, doc.Codigo), huellas.GetValueOrDefault(f.VersionNumero) == f.HuellaSha256, f.CertificadoPades)));
    }

    /// <summary>Firma (o visto bueno) separada de una versión ya registrada: sella su huella sin modificar el archivo.</summary>
    private static async Task<IResult> Firmar(Guid id, int numero, SolicitudFirmar s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioFirma firmas,
        ServicioMfa mfa, ServicioContrasenas contrasenas, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var yo = http.User.IdObligatorio();
        var sol = await acceso.SolicitanteAsync(yo, ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol.SinPrestamos()).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se firman documentos vigentes.", 409);
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == id && x.Numero == numero, ct);
        if (v is null || v.DestruidaEn is not null) return Respuestas.NoEncontrado("La versión");
        if (!firmas.Configurado) return Respuestas.Error("No hay clave de firma configurada en el servidor (Firma:Claves).", 503);
        if (await db.Firmas.AnyAsync(f => f.DocumentoId == id && f.VersionNumero == numero && f.FirmanteId == yo, ct))
            return Respuestas.Error("Usted ya firmó esta versión.", 409);
        var firmante = await db.Usuarios.FirstAsync(u => u.Id == yo, ct);
        var (metodo, error) = await Redaccion.ReautenticarAsync(firmante, new SolicitudReautenticar(s.Codigo, s.Contrasena), mfa, contrasenas, parametros, bitacora, ct);
        if (error is not null) return error;
        var calidad = s.Calidad == "VistoBueno" ? "Visto bueno" : "Firma";
        var f = firmas.Firmar(new SolicitudFirma(doc, numero, v.HuellaSha256, firmante, calidad, metodo!, http.Connection.RemoteIpAddress?.ToString()), await firmas.NuevoCodigoAsync(ct));
        db.Firmas.Add(f);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.firma", Severidad: SeveridadEvento.Media,
            Descripcion: $"{calidad} de {doc.Codigo} versión {numero} ({metodo}).", EntidadTipo: "Documento", EntidadId: id.ToString(),
            Detalle: new { numero, calidad, verificacion = f.CodigoVerificacion, sha256 = v.HuellaSha256 }), ct);
        return Results.Ok(new { codigoVerificacion = f.CodigoVerificacion });
    }

    /// <summary>
    /// Verificación pública (sin sesión): confirma que la firma es auténtica y que la versión sigue íntegra en el sistema.
    /// Solo muestra el título de los documentos públicos.
    /// </summary>
    private static async Task<IResult> Verificar(string codigo, SgdiDbContext db, ServicioFirma firmas, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var c = codigo.Trim().ToUpperInvariant();
        var f = await db.Firmas.AsNoTracking().Include(x => x.Documento).FirstOrDefaultAsync(x => x.CodigoVerificacion == c, ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Auditoria, "firma.verificacion_publica", f is null ? ResultadoEvento.Fallo : ResultadoEvento.Exito,
            Descripcion: $"Verificación pública del código {c}{(f is null ? " (inexistente)" : "")}.", EntidadTipo: f is null ? null : "Documento", EntidadId: f?.DocumentoId.ToString()), ct);
        if (f is null) return Respuestas.NoEncontrado("El código de verificación");
        var d = f.Documento!;
        var v = await db.Versiones.AsNoTracking().FirstOrDefaultAsync(x => x.DocumentoId == d.Id && x.Numero == f.VersionNumero, ct);
        var valida = firmas.Valida(f, d.Codigo);
        var integra = v is not null && v.DestruidaEn is null && v.HuellaSha256 == f.HuellaSha256;
        var mensaje = !valida ? "La firma NO es auténtica: los datos no coinciden con el sello."
            : d.Estado == EstadoDocumento.Anulado ? "Firma auténtica, pero el documento fue ANULADO posteriormente."
            : d.Estado == EstadoDocumento.Eliminado ? "Firma auténtica; el documento fue eliminado por disposición documental."
            : integra ? "Firma auténtica y documento íntegro en el sistema." : "Firma auténtica, pero la versión registrada no coincide.";
        return Results.Ok(new VerificacionPublica(valida, integra, d.Codigo, d.NivelAcceso == NivelesAcceso.Publico ? d.Titulo : null, d.Estado.ToString(), f.VersionNumero,
            f.NombreFirmante, f.CargoFirmante, f.Calidad, f.FirmadoEn, f.HuellaSha256, f.MetodoAutenticacion, f.Algoritmo, f.ClaveId, mensaje, f.CertificadoPades));
    }

    /// <summary>Compara un archivo con la huella firmada. El archivo no se guarda: solo se calcula su SHA-256.</summary>
    internal const long LimitePublico = 30L * 1024 * 1024;

    private static async Task<IResult> CompararArchivo(string codigo, HttpRequest req, SgdiDbContext db, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el archivo como formulario multipart.");
        var form = await req.ReadFormAsync(ct);
        var archivo = form.Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el archivo a comprobar.");
        var c = codigo.Trim().ToUpperInvariant();
        var huella = await db.Firmas.AsNoTracking().Where(x => x.CodigoVerificacion == c).Select(x => x.HuellaSha256).FirstOrDefaultAsync(ct);
        if (huella is null) return Respuestas.NoEncontrado("El código de verificación");
        await using var s = archivo.OpenReadStream();
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        var bytes = ms.ToArray();
        var calculada = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var pades = archivo.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || (bytes.Length > 4 && bytes[0] == '%' && bytes[1] == 'P') ? FirmaPades.Verificar(bytes) : null;
        return Results.Ok(new { coincide = calculada == huella, huellaFirmada = huella, huellaArchivo = calculada, pades });
    }
}
