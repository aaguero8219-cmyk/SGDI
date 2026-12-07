using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.FirmaDigital;

public sealed record SelloTiempo(string? Tipo, DateTimeOffset? Fecha, string? Tsa, DateTimeOffset? Vence);
public sealed record FirmaValidada(string Id, string Indicacion, string? Subindicacion, string? FirmadoPor, DateTimeOffset? FechaFirma, DateTimeOffset? FechaDeclarada,
    string? Nivel, IReadOnlyList<string> Errores, IReadOnlyList<string> Advertencias, string? NombreComun, string? NumeroSerieSujeto, DateTimeOffset? CertificadoVence,
    IReadOnlyList<string>? Usos, IReadOnlyList<SelloTiempo> Sellos);
public sealed record InfoPdfA(string? Perfil, bool Conforme, IReadOnlyList<string> Errores);
public sealed record ResultadoValidacion(IReadOnlyList<FirmaValidada> Firmas, SelloTiempo? UltimoSello, InfoPdfA? Pdfa = null);
public sealed record CertificadoValidado(string Indicacion, string? Subindicacion, IReadOnlyList<string> Usos, string Sujeto, string Emisor, string Serie,
    DateTimeOffset Vence, DateTimeOffset Inicio, string? NombreComun, string? NumeroSerieSujeto, string? Nombres, string? Apellidos, bool Confiable,
    string? Revocacion, IReadOnlyList<string> Errores);
public sealed record EstadoServicioFirma(IReadOnlyList<string> Anclas, string? Tsa, bool PuedeFirmar);

public sealed class ServicioFirmaException(string mensaje, int estado) : Exception(mensaje)
{
    public int Estado { get; } = estado;
}

/// <summary>
/// Cliente del servicio interno de firma (DSS). Solo envía documentos, certificados públicos y valores de firma;
/// nunca PIN ni llaves privadas.
/// </summary>
public sealed class ClienteFirmaDigital(HttpClient http, IConfiguration config)
{
    public const string NombreCliente = "firma-digital";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public bool Configurado => !string.IsNullOrWhiteSpace(config["FirmaDigital:Servicio"]) && !string.IsNullOrWhiteSpace(config["FirmaDigital:Clave"]);

    private async Task<T> PostAsync<T>(string ruta, object cuerpo, CancellationToken ct)
    {
        if (!Configurado) throw new ServicioFirmaException("El servicio de firma digital no está configurado (FirmaDigital:Servicio y FirmaDigital:Clave).", 503);
        HttpResponseMessage r;
        // La URL y la clave se leen en cada solicitud: se pueden cambiar desde la pantalla de integraciones.
        using var m = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(config["FirmaDigital:Servicio"]!), ruta)) { Content = JsonContent.Create(cuerpo, options: Json) };
        m.Headers.Add("X-Clave-Servicio", config["FirmaDigital:Clave"]);
        try { r = await http.SendAsync(m, ct); }
        catch (HttpRequestException ex) { throw new ServicioFirmaException($"El servicio de firma digital no responde ({ex.Message}).", 503); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new ServicioFirmaException("El servicio de firma digital tardó demasiado en responder.", 504); }
        if (!r.IsSuccessStatusCode)
        {
            string mensaje;
            try { mensaje = (await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("error").GetString() ?? r.ReasonPhrase ?? "Error"; }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { mensaje = r.ReasonPhrase ?? "Error"; }
            throw new ServicioFirmaException(mensaje, (int)r.StatusCode);
        }
        return (await r.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    public Task<EstadoServicioFirma> EstadoAsync(CancellationToken ct) => PostAsync<EstadoServicioFirma>("/estado", new { }, ct);

    private sealed record RespuestaPreparar(string DatosAFirmar, string Algoritmo);
    private sealed record RespuestaDocumento(string Documento);

    public async Task<byte[]> PrepararAsync(string formato, byte[] pdf, string certificado, IReadOnlyList<string> cadena, long fechaMs, string? motivo, string? lugar, string? nombre, CancellationToken ct)
        => Convert.FromBase64String((await PostAsync<RespuestaPreparar>("/firma/preparar", new
        {
            formato, documento = Convert.ToBase64String(pdf), certificado, cadena, fechaFirma = fechaMs, motivo, lugar, nombre,
        }, ct)).DatosAFirmar);

    public async Task<byte[]> CompletarAsync(string formato, byte[] pdf, string certificado, IReadOnlyList<string> cadena, long fechaMs, string? motivo, string? lugar, string? nombre,
        string valorFirma, CancellationToken ct)
        => Convert.FromBase64String((await PostAsync<RespuestaDocumento>("/firma/completar", new
        {
            formato, documento = Convert.ToBase64String(pdf), certificado, cadena, fechaFirma = fechaMs, motivo, lugar, nombre, valorFirma,
        }, ct)).Documento);

    public async Task<byte[]> ExtenderAsync(string formato, byte[] pdf, CancellationToken ct)
        => Convert.FromBase64String((await PostAsync<RespuestaDocumento>("/firma/extender", new { formato, documento = Convert.ToBase64String(pdf) }, ct)).Documento);

    /// <param name="completa">false hace la validación rápida: sin PDF/A ni comparación visual de páginas (lo más lento), que no
    /// cambian la validez de las firmas. La usa la revisión al subir un archivo.</param>
    public Task<ResultadoValidacion> ValidarAsync(byte[] pdf, CancellationToken ct, bool completa = true)
        => PostAsync<ResultadoValidacion>("/validar", new { documento = Convert.ToBase64String(pdf), completa }, ct);

    public Task<CertificadoValidado> ValidarCertificadoAsync(string certificado, IReadOnlyList<string> cadena, CancellationToken ct)
        => PostAsync<CertificadoValidado>("/certificado/validar", new { certificado, cadena }, ct);
}

/// <summary>Lee y guarda versiones de documentos para la firma certificada (descifra en memoria y vuelve a cifrar).</summary>
public sealed class VersionesFirmadas(SgdiDbContext db, ServicioAlmacenamiento almacenamiento)
{
    public async Task<byte[]> LeerAsync(VersionDocumento v, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) throw new InvalidOperationException($"La versión {v.Numero} no pasó la verificación de integridad: no se firma.");
        return ms.ToArray();
    }

    public async Task<VersionDocumento> GuardarAsync(Documento doc, byte[] pdf, string nombreArchivo, Guid usuario, string comentario, CancellationToken ct, string tipoContenido = "application/pdf")
    {
        ArchivoGuardado g;
        using (var ms = new MemoryStream(pdf, writable: false)) g = await almacenamiento.GuardarAsync(ms, doc.NivelAcceso, ct);
        var numero = (await db.Versiones.Where(x => x.DocumentoId == doc.Id).MaxAsync(x => (int?)x.Numero, ct) ?? 0) + 1;
        var v = new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = numero, NombreArchivo = nombreArchivo, TipoContenido = tipoContenido, Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta,
            KekId = g.Cifrado.KekId, Comentario = comentario.Length > 500 ? comentario[..500] : comentario, CreadoPor = usuario,
        };
        db.Versiones.Add(v);
        return v;
    }

    /// <summary>Nombre de la versión firmada: el original con el sufijo «-firmado» (una sola vez).</summary>
    public static string NombreFirmado(string original)
    {
        var baseNombre = Path.GetFileNameWithoutExtension(original);
        if (!baseNombre.EndsWith("-firmado", StringComparison.OrdinalIgnoreCase)) baseNombre += "-firmado";
        return baseNombre + ".pdf";
    }
}

/// <summary>
/// Preservación a largo plazo: cada día revisa el inventario y vuelve a sellar (B-LTA) los documentos cuyo último sello vence
/// dentro del margen parametrizado. El resultado se guarda como versión nueva; la anterior se conserva.
/// </summary>
public sealed class ReselladoArchivo(IServiceScopeFactory fabrica, ILogger<ReselladoArchivo> log) : BackgroundService
{
    public const string Codigo = "resellado_archivo";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), ct);
        while (!ct.IsCancellationRequested)
        {
            try { await RevisarAsync(false, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { log.LogWarning(ex, "Fallo al revisar el inventario de sellos."); }
            await Task.Delay(TimeSpan.FromHours(1), ct);
        }
    }

    public async Task<(int Resellados, int Fallidos)> RevisarAsync(bool forzar, CancellationToken ct)
    {
        await using var alcance = fabrica.CreateAsyncScope();
        var sp = alcance.ServiceProvider;
        var db = sp.GetRequiredService<SgdiDbContext>();
        var parametros = sp.GetRequiredService<IServicioParametros>();
        var cliente = sp.GetRequiredService<ClienteFirmaDigital>();
        if (!cliente.Configurado || !await parametros.BooleanoAsync(ClavesParametro.FirmaDigitalHabilitada, false, ct)) return (0, 0);
        var ahora = DateTimeOffset.UtcNow;
        var tarea = await db.Tareas.FirstOrDefaultAsync(t => t.Codigo == Codigo, ct);
        if (!forzar && tarea is not null && ahora - tarea.UltimaEjecucion < TimeSpan.FromHours(20)) return (0, 0);
        if (tarea is null) db.Tareas.Add(tarea = new TareaProgramada { Codigo = Codigo });
        tarea.UltimaEjecucion = ahora;
        await db.SaveChangesAsync(ct);

        var limite = ahora.AddDays(await parametros.EnteroAsync(ClavesParametro.FirmaDigitalDiasResellado, 180, ct));
        var pendientes = await db.SellosArchivo.Where(s => s.SelloVence <= limite).OrderBy(s => s.SelloVence).Take(200).ToListAsync(ct);
        var bitacora = sp.GetRequiredService<IRegistroBitacora>();
        var versiones = sp.GetRequiredService<VersionesFirmadas>();
        int ok = 0, fallos = 0;
        foreach (var s in pendientes)
        {
            try
            {
                var doc = await db.Documentos.FirstAsync(d => d.Id == s.DocumentoId, ct);
                if (doc.Estado != EstadoDocumento.Registrado) { db.SellosArchivo.Remove(s); await db.SaveChangesAsync(ct); continue; }
                var v = await db.Versiones.FirstAsync(x => x.DocumentoId == s.DocumentoId && x.Numero == s.VersionNumero, ct);
                var formato = FormatosFirma.De(v.NombreArchivo, v.TipoContenido);
                var extendido = await cliente.ExtenderAsync(formato, await versiones.LeerAsync(v, ct), ct);
                var validacion = await cliente.ValidarAsync(extendido, ct);
                var nueva = await versiones.GuardarAsync(doc, extendido, v.NombreArchivo, v.CreadoPor, $"Re-sellado de archivo de la versión {v.Numero} (B-LTA).", ct, v.TipoContenido);
                s.VersionNumero = nueva.Numero;
                s.SelloVence = validacion.UltimoSello?.Vence ?? s.SelloVence;
                s.UltimoResellado = ahora;
                s.UltimoError = null;
                s.Intentos = 0;
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "firma_digital.resellado", Severidad: SeveridadEvento.Media,
                    Descripcion: $"Re-sellado de {doc.Codigo}: versión {v.Numero} → {nueva.Numero}; el nuevo sello vence {s.SelloVence:yyyy-MM-dd}.",
                    EntidadTipo: "Documento", EntidadId: doc.Id.ToString()), ct);
                ok++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                s.UltimoError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                s.Intentos++;
                await db.SaveChangesAsync(ct);
                await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Sistema, "firma_digital.resellado", ResultadoEvento.Fallo, SeveridadEvento.Alta,
                    $"No se pudo volver a sellar el documento {s.DocumentoId}: {s.UltimoError}", "Documento", s.DocumentoId.ToString()), ct);
                fallos++;
            }
        }
        return (ok, fallos);
    }
}
