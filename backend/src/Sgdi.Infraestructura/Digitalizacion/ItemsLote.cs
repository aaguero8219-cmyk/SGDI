using System.Security.Cryptography;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Busqueda;

namespace Sgdi.Infraestructura.Digitalizacion;

/// <summary>Alta de un archivo en un lote de digitalización: lo analiza (alertas de calidad), lo cifra y arma el ítem.</summary>
public static class ItemsLote
{
    public static readonly string[] Imagenes = ["png", "jpg", "jpeg", "tif", "tiff", "bmp", "gif"];

    /// <summary>Lee, analiza y cifra un archivo del lote; devuelve el ítem (sin guardar) o el motivo por el que no se acepta.</summary>
    public static async Task<(ItemLote? Item, string? Error)> PrepararAsync(byte[] bytes, string nombreArchivo, string? tipoContenido, LoteDigitalizacion lote,
        ServicioAlmacenamiento almacenamiento, int maxMb, IReadOnlyCollection<(string Huella, int Orden)> existentes, CancellationToken ct)
    {
        if (bytes.Length == 0) return (null, $"{nombreArchivo}: está vacío.");
        if (bytes.Length > maxMb * 1024L * 1024L) return (null, $"{nombreArchivo}: supera el máximo de {maxMb} MB.");
        var ext = Path.GetExtension(nombreArchivo).TrimStart('.').ToLowerInvariant();
        if (ext != "pdf" && !Imagenes.Contains(ext)) return (null, $"{nombreArchivo}: solo se digitalizan PDF o imágenes.");
        var huella = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var alertas = new List<string>();
        int? paginas = null;
        if (ext == "pdf")
        {
            paginas = Extraccion.PaginasPdf(bytes);
            if (paginas is null) alertas.Add("PDF dañado o ilegible");
            else
            {
                var r = await Extraccion.ExtraerAsync(bytes, nombreArchivo, new HerramientasOcr(null, null, 0), false, ct);
                if (string.IsNullOrWhiteSpace(r.Texto)) alertas.Add("PDF sin capa de texto: se reconocerá con OCR");
                if (bytes.Length / Math.Max(1, paginas.Value) < 15_000) alertas.Add("Muy liviano por página: revise la resolución");
            }
        }
        else
        {
            paginas = 1;
            if (bytes.Length < 30_000) alertas.Add("Imagen muy liviana: posible baja resolución");
        }
        if (existentes.FirstOrDefault(x => x.Huella == huella) is { Orden: > 0 } dup) alertas.Add($"Duplicado del ítem {dup.Orden}");
        ArchivoGuardado g;
        await using (var flujo = new MemoryStream(bytes, writable: false)) g = await almacenamiento.GuardarAsync(flujo, lote.NivelAcceso, ct);
        var nombre = Path.GetFileName(nombreArchivo.Replace('\\', '/'));
        return (new ItemLote
        {
            LoteId = lote.Id, Titulo = Recortar(Path.GetFileNameWithoutExtension(nombre).Replace('_', ' ').Replace('-', ' ').Trim(), 300),
            NombreArchivo = nombre.Length > 200 ? nombre[^200..] : nombre,
            TipoContenido = string.IsNullOrWhiteSpace(tipoContenido) ? "application/octet-stream" : tipoContenido, Tamano = g.Cifrado.Tamano,
            HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            Paginas = paginas, Alertas = alertas.Count == 0 ? null : Recortar(string.Join(" · ", alertas), 500),
        }, null);
    }

    internal static string Recortar(string t, int n) => t.Length <= n ? t : t[..n];
}
