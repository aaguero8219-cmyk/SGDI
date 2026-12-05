using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Sgdi.Firmador;

/// <summary>Una página escaneada (o importada) que el agente tiene lista: JPEG en una carpeta temporal, con su miniatura.</summary>
public sealed class PaginaEscaneada
{
    public required string Ruta { get; set; }
    public required byte[] Miniatura { get; set; }
    public int Dpi { get; set; }
    public bool EnBlanco { get; set; }
}

/// <summary>Conversión a JPEG, miniaturas, giro y detección de hojas en blanco (con GDI+ de Windows).</summary>
public static class Imagenes
{
    private static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
    public const int LadoMiniatura = 512;

    /// <summary>
    /// Deja la imagen escaneada como JPEG en <paramref name="carpeta"/> (si ya es JPEG, se conserva tal cual) y calcula su
    /// miniatura y si está en blanco. Una TIFF de varias páginas da varias páginas.
    /// </summary>
    public static List<PaginaEscaneada> Preparar(string origen, string carpeta, int dpiEscaneo, bool borrarOrigen)
    {
        var paginas = new List<PaginaEscaneada>();
        // Un JPEG se conserva tal cual (sin recomprimir): se copia antes de abrirlo, porque GDI+ deja el archivo bloqueado.
        string? copia = null;
        if (EsJpeg(origen)) { copia = Path.Combine(carpeta, $"pag-{Guid.NewGuid():N}.jpg"); File.Copy(origen, copia); }
        using (var img = Image.FromFile(origen))
        {
            var cuadros = img.FrameDimensionsList.Contains(FrameDimension.Page.Guid) ? img.GetFrameCount(FrameDimension.Page) : 1;
            for (var i = 0; i < cuadros; i++)
            {
                if (cuadros > 1) img.SelectActiveFrame(FrameDimension.Page, i);
                var dpi = img.HorizontalResolution is > 96.5f and <= 1200 ? (int)Math.Round(img.HorizontalResolution) : dpiEscaneo;
                string ruta;
                if (copia is not null && cuadros == 1) ruta = copia;
                else
                {
                    ruta = Path.Combine(carpeta, $"pag-{Guid.NewGuid():N}.jpg");
                    using var bmp = new Bitmap(img.Width, img.Height, PixelFormat.Format24bppRgb);
                    bmp.SetResolution(dpi, dpi);
                    using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(img, 0, 0, img.Width, img.Height); }
                    GuardarJpeg(bmp, ruta, 82);
                }
                paginas.Add(new PaginaEscaneada { Ruta = ruta, Dpi = dpi, Miniatura = Miniatura(img), EnBlanco = EnBlanco(img) });
            }
        }
        if (borrarOrigen) File.Delete(origen);
        return paginas;
    }

    private static bool EsJpeg(string ruta)
    {
        using var f = File.OpenRead(ruta);
        Span<byte> b = stackalloc byte[3];
        return f.Read(b) == 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    }

    public static void GuardarJpeg(Image img, string ruta, long calidad)
    {
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, calidad);
        img.Save(ruta, Jpeg, p);
    }

    /// <summary>Miniatura JPEG (lado mayor de 512 px) para ver la página y para que la IA reconozca su diseño.</summary>
    public static byte[] Miniatura(Image img)
    {
        var escala = Math.Min(1.0, (double)LadoMiniatura / Math.Max(img.Width, img.Height));
        var (w, h) = (Math.Max(1, (int)(img.Width * escala)), Math.Max(1, (int)(img.Height * escala)));
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, 0, 0, w, h);
        }
        using var ms = new MemoryStream();
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 60L);
        bmp.Save(ms, Jpeg, p);
        return ms.ToArray();
    }

    /// <summary>
    /// Hoja en blanco: menos de 0,4 % de píxeles oscuros, sin contar un margen del 6 % (sombras del borde y perforaciones).
    /// Se mide sobre una reducción de unos 300 px de ancho.
    /// </summary>
    public static bool EnBlanco(Image img)
    {
        var escala = Math.Min(1.0, 300.0 / img.Width);
        var (w, h) = (Math.Max(1, (int)(img.Width * escala)), Math.Max(1, (int)(img.Height * escala)));
        using var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp)) { g.Clear(Color.White); g.DrawImage(img, 0, 0, w, h); }
        var datos = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var fila = new byte[datos.Stride];
            int mx = (int)(w * 0.06), my = (int)(h * 0.06), oscuros = 0, total = 0;
            for (var y = my; y < h - my; y++)
            {
                Marshal.Copy(datos.Scan0 + y * datos.Stride, fila, 0, datos.Stride);
                for (var x = mx; x < w - mx; x++)
                {
                    var i = x * 3;
                    var lum = (fila[i] * 114 + fila[i + 1] * 587 + fila[i + 2] * 299) / 1000;
                    if (lum < 150) oscuros++;
                    total++;
                }
            }
            return total > 0 && oscuros < total * 0.004;
        }
        finally { bmp.UnlockBits(datos); }
    }

    /// <summary>Gira la página 90° (a la derecha o a la izquierda) y rehace su miniatura.</summary>
    public static void Girar(PaginaEscaneada p, bool derecha)
    {
        var nueva = Path.Combine(Path.GetDirectoryName(p.Ruta)!, $"pag-{Guid.NewGuid():N}.jpg");
        using (var img = Image.FromFile(p.Ruta))
        {
            img.RotateFlip(derecha ? RotateFlipType.Rotate90FlipNone : RotateFlipType.Rotate270FlipNone);
            GuardarJpeg(img, nueva, 85);
            p.Miniatura = Miniatura(img);
        }
        File.Delete(p.Ruta);
        p.Ruta = nueva;
    }

    public static Image DesdeBytes(byte[] b)
    {
        using var ms = new MemoryStream(b);
        return new Bitmap(Image.FromStream(ms));
    }
}
