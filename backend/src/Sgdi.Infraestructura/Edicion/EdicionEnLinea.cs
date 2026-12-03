using System.Net.Http.Headers;
using System.Text.Json;
using Azure.Core;
using Azure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Infraestructura.Edicion;

public enum EstadoEdicion { Abierta, Guardada, Descartada }

/// <summary>Una edición en curso de un documento en Office para la web: la copia de trabajo vive en SharePoint.</summary>
public sealed class SesionEdicion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid DocumentoId { get; set; }
    public int VersionBase { get; set; }
    public required string ItemId { get; set; }
    public required string UrlEdicion { get; set; }
    public required string NombreArchivo { get; set; }
    public EstadoEdicion Estado { get; set; } = EstadoEdicion.Abierta;
    public Guid IniciadaPor { get; set; }
    public DateTimeOffset IniciadaEn { get; set; }
    public Guid? CerradaPor { get; set; }
    public DateTimeOffset? CerradaEn { get; set; }
    public int? VersionResultado { get; set; }
}

public sealed record ArchivoRemoto(string ItemId, string UrlEdicion);

/// <summary>Dónde vive la copia de trabajo mientras se edita (Microsoft 365 o, en pruebas, una imitación).</summary>
public interface IProveedorEdicion
{
    bool Configurado { get; }
    Task<ArchivoRemoto> SubirAsync(string nombre, byte[] contenido, CancellationToken ct);
    Task<byte[]> DescargarAsync(string itemId, CancellationToken ct);
    Task BorrarAsync(string itemId, CancellationToken ct);
}

/// <summary>
/// Copia de trabajo en una biblioteca de SharePoint por Microsoft Graph (aplicación de Entra ID con Sites.Selected y
/// acceso de escritura al sitio). La persona la abre con su cuenta de Microsoft 365 en Word, Excel o PowerPoint para la web.
/// </summary>
public sealed class EdicionMicrosoft365(IHttpClientFactory fabrica, IConfiguration config) : IProveedorEdicion
{
    private const string S = "Office:Microsoft365";
    private string? V(string k) => config[$"{S}:{k}"];
    private const string Graph = "https://graph.microsoft.com/v1.0";

    public bool Configurado => !string.IsNullOrWhiteSpace(V("InquilinoId")) && !string.IsNullOrWhiteSpace(V("ClienteId")) && !string.IsNullOrWhiteSpace(V("ClienteSecreto"))
        && !string.IsNullOrWhiteSpace(V("SitioId")) && !string.IsNullOrWhiteSpace(V("BibliotecaId"));

    private string Carpeta => (V("Carpeta") is { Length: > 0 } c ? c : "SGDI-edicion").Trim('/');

    private async Task<HttpClient> ClienteAsync(CancellationToken ct)
    {
        if (!Configurado) throw new InvalidOperationException("La edición en línea no está configurada (Integraciones › Microsoft 365).");
        var token = await new ClientSecretCredential(V("InquilinoId"), V("ClienteId"), V("ClienteSecreto"))
            .GetTokenAsync(new TokenRequestContext(["https://graph.microsoft.com/.default"]), ct);
        var c = fabrica.CreateClient("graph");
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
        return c;
    }

    private string Drive => $"{Graph}/sites/{Uri.EscapeDataString(V("SitioId")!)}/drives/{Uri.EscapeDataString(V("BibliotecaId")!)}";

    private static async Task Verificar(HttpResponseMessage r, string que, CancellationToken ct)
    {
        if (r.IsSuccessStatusCode) return;
        var t = await r.Content.ReadAsStringAsync(ct);
        throw new InvalidOperationException($"Microsoft Graph respondió {(int)r.StatusCode} al {que}: {(t.Length > 200 ? t[..200] : t)}");
    }

    public async Task<ArchivoRemoto> SubirAsync(string nombre, byte[] contenido, CancellationToken ct)
    {
        using var c = await ClienteAsync(ct);
        var ruta = $"{Carpeta}/{nombre}";
        JsonElement item;
        if (contenido.Length <= 4 * 1024 * 1024)
        {
            using var r = await c.PutAsync($"{Drive}/root:/{Uri.EscapeDataString(ruta).Replace("%2F", "/")}:/content?@microsoft.graph.conflictBehavior=replace",
                new ByteArrayContent(contenido), ct);
            await Verificar(r, "subir la copia", ct);
            item = JsonElement.Parse(await r.Content.ReadAsStringAsync(ct));
        }
        else
        {
            // Archivos grandes: sesión de carga por partes de 5 MiB (múltiplo de 320 KiB).
            using var s = await c.PostAsync($"{Drive}/root:/{Uri.EscapeDataString(ruta).Replace("%2F", "/")}:/createUploadSession",
                new StringContent("{\"item\":{\"@microsoft.graph.conflictBehavior\":\"replace\"}}", System.Text.Encoding.UTF8, "application/json"), ct);
            await Verificar(s, "iniciar la carga", ct);
            var url = JsonElement.Parse(await s.Content.ReadAsStringAsync(ct)).GetProperty("uploadUrl").GetString()!;
            using var carga = fabrica.CreateClient("graph");
            HttpResponseMessage? ultima = null;
            for (var o = 0; o < contenido.Length; o += 5 * 1024 * 1024)
            {
                var n = Math.Min(5 * 1024 * 1024, contenido.Length - o);
                var parte = new ByteArrayContent(contenido, o, n);
                parte.Headers.ContentRange = new ContentRangeHeaderValue(o, o + n - 1, contenido.Length);
                ultima?.Dispose();
                ultima = await carga.PutAsync(url, parte, ct);
                await Verificar(ultima, "cargar una parte", ct);
            }
            item = JsonElement.Parse(await ultima!.Content.ReadAsStringAsync(ct));
            ultima.Dispose();
        }
        return new ArchivoRemoto(item.GetProperty("id").GetString()!, item.GetProperty("webUrl").GetString()!);
    }

    public async Task<byte[]> DescargarAsync(string itemId, CancellationToken ct)
    {
        using var c = await ClienteAsync(ct);
        using var r = await c.GetAsync($"{Drive}/items/{Uri.EscapeDataString(itemId)}/content", ct);
        await Verificar(r, "traer la copia editada", ct);
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task BorrarAsync(string itemId, CancellationToken ct)
    {
        using var c = await ClienteAsync(ct);
        using var r = await c.DeleteAsync($"{Drive}/items/{Uri.EscapeDataString(itemId)}", ct);
        if (r.StatusCode != System.Net.HttpStatusCode.NotFound) await Verificar(r, "borrar la copia", ct);
    }
}

/// <summary>
/// Edición en línea: abre una copia de trabajo de la última versión (formatos de Office) y, al guardar, la trae de vuelta
/// como versión nueva cifrada si cambió. Una sola edición abierta por documento; si mientras tanto se registró otra
/// versión, no se pisa.
/// </summary>
public sealed class ServicioEdicion(SgdiDbContext db, ServicioAlmacenamiento almacenamiento, IProveedorEdicion proveedor, TimeProvider reloj)
{
    public static readonly IReadOnlySet<string> Extensiones = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".docx", ".xlsx", ".pptx" };

    public sealed record Resultado(bool Ok, string? Error, int Estado = 200, SesionEdicion? Sesion = null, int? VersionNueva = null);

    public async Task<Resultado> AbrirAsync(Guid documentoId, Guid usuario, CancellationToken ct)
    {
        if (!proveedor.Configurado) return new(false, "La edición en línea no está configurada (Integraciones › Microsoft 365).", 409);
        var d = await db.Documentos.Include(x => x.Versiones).Include(x => x.Expediente).FirstOrDefaultAsync(x => x.Id == documentoId, ct);
        if (d is null) return new(false, "El documento no existe.", 404);
        if (d.Estado != EstadoDocumento.Registrado || d.Fase != Dominio.Archivo.FaseArchivo.Gestion) return new(false, "Solo se editan documentos vigentes del archivo de gestión.", 409);
        if (d.Expediente?.Estado == EstadoExpediente.Cerrado) return new(false, "El expediente está cerrado.", 409);
        if (d.NivelAcceso == NivelesAcceso.Restringido) return new(false, "Los documentos restringidos no se editan fuera del sistema.", 409);
        if (await db.SesionesEdicion.FirstOrDefaultAsync(s => s.DocumentoId == documentoId && s.Estado == EstadoEdicion.Abierta, ct) is { } abierta)
            return new(true, null, 200, abierta);
        var v = d.Versiones.Where(x => x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstOrDefault();
        if (v is null || !Extensiones.Contains(Path.GetExtension(v.NombreArchivo))) return new(false, "Solo se editan en línea archivos de Word, Excel o PowerPoint (.docx, .xlsx, .pptx).", 409);
        using var ms = new MemoryStream();
        var huella = await almacenamiento.LeerAsync(v, ms, ct);
        if (huella != v.HuellaSha256) return new(false, "El archivo no pasó la verificación de integridad.", 500);
        var nombre = $"{d.Codigo}-v{v.Numero}-{Guid.NewGuid().ToString("N")[..8]}{Path.GetExtension(v.NombreArchivo).ToLowerInvariant()}";
        var remoto = await proveedor.SubirAsync(nombre, ms.ToArray(), ct);
        var s = new SesionEdicion
        {
            DocumentoId = documentoId, VersionBase = v.Numero, ItemId = remoto.ItemId, UrlEdicion = remoto.UrlEdicion, NombreArchivo = v.NombreArchivo,
            IniciadaPor = usuario, IniciadaEn = reloj.GetUtcNow(),
        };
        db.SesionesEdicion.Add(s);
        await db.SaveChangesAsync(ct);
        return new(true, null, 201, s);
    }

    public async Task<Resultado> GuardarAsync(Guid documentoId, Guid usuario, CancellationToken ct)
    {
        var s = await db.SesionesEdicion.FirstOrDefaultAsync(x => x.DocumentoId == documentoId && x.Estado == EstadoEdicion.Abierta, ct);
        if (s is null) return new(false, "No hay una edición abierta.", 404);
        var d = await db.Documentos.Include(x => x.Versiones).FirstAsync(x => x.Id == documentoId, ct);
        var ultima = d.Versiones.Where(x => x.DestruidaEn == null).Max(x => x.Numero);
        if (ultima != s.VersionBase)
            return new(false, $"Mientras se editaba se registró la versión {ultima}. Descarte esta edición y ábrala de nuevo sobre la última versión.", 409, s);
        var contenido = await proveedor.DescargarAsync(s.ItemId, ct);
        var baseV = d.Versiones.First(x => x.Numero == s.VersionBase);
        var nuevaHuella = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(contenido)).ToLowerInvariant();
        int? nueva = null;
        if (!nuevaHuella.Equals(baseV.HuellaSha256, StringComparison.OrdinalIgnoreCase))
        {
            ArchivoGuardado g;
            using (var ms = new MemoryStream(contenido)) g = await almacenamiento.GuardarAsync(ms, d.NivelAcceso, ct);
            nueva = ultima + 1;
            db.Versiones.Add(new VersionDocumento
            {
                DocumentoId = d.Id, Numero = nueva.Value, NombreArchivo = baseV.NombreArchivo, TipoContenido = baseV.TipoContenido, Tamano = g.Cifrado.Tamano,
                HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
                Comentario = "Editada en Office para la web", CreadoPor = usuario,
            });
        }
        s.Estado = EstadoEdicion.Guardada; s.CerradaPor = usuario; s.CerradaEn = reloj.GetUtcNow(); s.VersionResultado = nueva;
        await db.SaveChangesAsync(ct);
        try { await proveedor.BorrarAsync(s.ItemId, ct); } catch (InvalidOperationException) { /* la copia de trabajo se puede borrar a mano */ }
        return new(true, null, 200, s, nueva);
    }

    public async Task<Resultado> DescartarAsync(Guid documentoId, Guid usuario, CancellationToken ct)
    {
        var s = await db.SesionesEdicion.FirstOrDefaultAsync(x => x.DocumentoId == documentoId && x.Estado == EstadoEdicion.Abierta, ct);
        if (s is null) return new(false, "No hay una edición abierta.", 404);
        s.Estado = EstadoEdicion.Descartada; s.CerradaPor = usuario; s.CerradaEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        try { await proveedor.BorrarAsync(s.ItemId, ct); } catch (InvalidOperationException) { }
        return new(true, null, 200, s);
    }
}
