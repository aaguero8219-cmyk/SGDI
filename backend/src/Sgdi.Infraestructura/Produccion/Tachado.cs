using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using Sgdi.Infraestructura.Busqueda;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>Rectángulo a tachar, en fracciones de la página (0 a 1, origen arriba a la izquierda).</summary>
public sealed record MarcaTachado(int Pagina, double X, double Y, double Ancho, double Alto, string? Texto = null);

/// <summary>Imagen RGB de 8 bits por canal, fila por fila.</summary>
public sealed record ImagenRgb(int Ancho, int Alto, byte[] Pixeles);

/// <summary>
/// Versiones públicas con tachado irreversible. Cada página se convierte en imagen (Poppler), los rectángulos se pintan
/// de negro sobre los píxeles y con las imágenes se arma un PDF/A nuevo: no queda capa de texto, ni objetos ocultos, ni
/// metadatos del original. Lo tachado no se puede recuperar del archivo resultante.
/// </summary>
public static partial class Tachado
{
    public const int Resolucion = 150;

    static Tachado() => QuestPDF.Settings.License = LicenseType.Community;

    // ───────────── Imagen ─────────────

    /// <summary>Lee un PPM binario (P6, 8 bits) como el que produce pdftoppm.</summary>
    public static ImagenRgb LeerPpm(byte[] b)
    {
        var pos = 0;
        string Token()
        {
            while (true)
            {
                while (pos < b.Length && char.IsWhiteSpace((char)b[pos])) pos++;
                if (pos < b.Length && b[pos] == (byte)'#') { while (pos < b.Length && b[pos] != (byte)'\n') pos++; continue; }
                break;
            }
            var inicio = pos;
            while (pos < b.Length && !char.IsWhiteSpace((char)b[pos])) pos++;
            return Encoding.ASCII.GetString(b, inicio, pos - inicio);
        }
        if (Token() != "P6") throw new InvalidDataException("La imagen no es PPM binario (P6).");
        var ancho = int.Parse(Token(), CultureInfo.InvariantCulture);
        var alto = int.Parse(Token(), CultureInfo.InvariantCulture);
        if (int.Parse(Token(), CultureInfo.InvariantCulture) != 255) throw new InvalidDataException("Solo se admiten PPM de 8 bits.");
        pos++; // un único separador antes de los datos
        var largo = checked(ancho * alto * 3);
        if (ancho <= 0 || alto <= 0 || b.Length - pos < largo) throw new InvalidDataException("PPM incompleto.");
        return new ImagenRgb(ancho, alto, b.AsSpan(pos, largo).ToArray());
    }

    /// <summary>Pinta de negro los rectángulos (con un píxel de margen) sobre la imagen.</summary>
    public static void Tachar(ImagenRgb img, IEnumerable<MarcaTachado> marcas)
    {
        foreach (var m in marcas)
        {
            var x0 = Math.Clamp((int)Math.Floor(m.X * img.Ancho) - 1, 0, img.Ancho);
            var y0 = Math.Clamp((int)Math.Floor(m.Y * img.Alto) - 1, 0, img.Alto);
            var x1 = Math.Clamp((int)Math.Ceiling((m.X + m.Ancho) * img.Ancho) + 1, 0, img.Ancho);
            var y1 = Math.Clamp((int)Math.Ceiling((m.Y + m.Alto) * img.Alto) + 1, 0, img.Alto);
            for (var y = y0; y < y1; y++)
                Array.Clear(img.Pixeles, (y * img.Ancho + x0) * 3, (x1 - x0) * 3);
        }
    }

    private static readonly uint[] TablaCrc = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(ReadOnlySpan<byte> datos)
    {
        var c = 0xFFFFFFFFu;
        foreach (var x in datos) c = TablaCrc[(c ^ x) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    /// <summary>Codifica la imagen como PNG (RGB, sin filtros, zlib).</summary>
    public static byte[] Png(ImagenRgb img)
    {
        using var salida = new MemoryStream();
        salida.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Bloque(string tipo, ReadOnlySpan<byte> datos)
        {
            Span<byte> largo = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(largo, (uint)datos.Length);
            salida.Write(largo);
            var cuerpo = new byte[4 + datos.Length];
            Encoding.ASCII.GetBytes(tipo, cuerpo);
            datos.CopyTo(cuerpo.AsSpan(4));
            salida.Write(cuerpo);
            BinaryPrimitives.WriteUInt32BigEndian(largo, Crc(cuerpo));
            salida.Write(largo);
        }
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)img.Ancho);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)img.Alto);
        ihdr[8] = 8; ihdr[9] = 2; // 8 bits, RGB
        Bloque("IHDR", ihdr);
        using (var comprimido = new MemoryStream())
        {
            using (var z = new ZLibStream(comprimido, CompressionLevel.Optimal, leaveOpen: true))
            {
                var fila = img.Ancho * 3;
                for (var y = 0; y < img.Alto; y++)
                {
                    z.WriteByte(0);
                    z.Write(img.Pixeles, y * fila, fila);
                }
            }
            Bloque("IDAT", comprimido.ToArray());
        }
        Bloque("IEND", []);
        return salida.ToArray();
    }

    // ───────────── PDF ─────────────

    /// <summary>Arma el PDF/A de la versión pública: una imagen por página, al tamaño original.</summary>
    public static byte[] ArmarPdf(IReadOnlyList<ImagenRgb> paginas, int resolucion, string titulo, string asunto)
        => Document.Create(doc =>
        {
            foreach (var img in paginas)
            {
                var png = Png(img);
                doc.Page(p =>
                {
                    p.Size(img.Ancho * 72f / resolucion, img.Alto * 72f / resolucion, Unit.Point);
                    p.Margin(0);
                    p.Content().Image(png).FitArea();
                });
            }
        }).WithMetadata(new DocumentMetadata { Title = titulo, Subject = asunto, Creator = "SGDI", Producer = "SGDI" })
          .WithSettings(new DocumentSettings { PDFA_Conformance = PDFA_Conformance.PDFA_2B }).GeneratePdf();

    /// <summary>Tamaño de cada página en puntos (para la vista previa) y si tiene capa de texto.</summary>
    public static IReadOnlyList<(double Ancho, double Alto, bool ConTexto)> Paginas(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.GetPages().Select(p => ((double)p.Width, (double)p.Height, p.Letters.Count > 0)).ToList();
    }

    // ───────────── Sugerencias ─────────────

    [GeneratedRegex(@"^\(?(\d-?\d{3,4}-?\d{3,4}|\d{9}|\d{11,12})[),.;:]?$")]
    private static partial Regex Identificacion();
    [GeneratedRegex(@"^[\w.+-]+@[\w-]+(\.[\w-]+)+[),.;:]?$")]
    private static partial Regex Correo();
    [GeneratedRegex(@"^\(?(\+?506)?[ -]?[2-8]\d{3}[ -]?\d{4}[),.;:]?$")]
    private static partial Regex Telefono();
    [GeneratedRegex(@"^\d{4}[),.;:]?$")]
    private static partial Regex CuatroDigitos();

    private static string Normalizar(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && !char.IsPunctuation(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    /// <summary>
    /// Propone marcas sobre la capa de texto del PDF: identificaciones, correos, teléfonos y los términos indicados
    /// (sin distinguir mayúsculas ni tildes, también de varias palabras). Las páginas sin texto o rotadas no reciben
    /// sugerencias: se marcan a mano.
    /// </summary>
    public static IReadOnlyList<MarcaTachado> Sugerir(byte[] pdf, bool identificaciones, bool correos, bool telefonos, IReadOnlyList<string> terminos)
    {
        var resultado = new List<MarcaTachado>();
        var buscados = terminos.Select(t => Normalizar(t).Split(' ', StringSplitOptions.RemoveEmptyEntries)).Where(t => t.Length > 0).ToList();
        using var doc = PdfDocument.Open(pdf);
        foreach (var pagina in doc.GetPages())
        {
            if (pagina.Rotation.Value != 0) continue;
            var palabras = pagina.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
            void Marcar(IEnumerable<Word> grupo)
            {
                var g = grupo.ToList();
                var izq = g.Min(w => w.BoundingBox.Left); var der = g.Max(w => w.BoundingBox.Right);
                var arriba = g.Max(w => w.BoundingBox.Top); var abajo = g.Min(w => w.BoundingBox.Bottom);
                // La caja de PdfPig va de la línea base a la altura de las mayúsculas: se amplía con el tamaño de la letra
                // para cubrir los rasgos descendentes (g, p, @, paréntesis) y los acentos, con un pequeño margen lateral.
                var tam = Math.Max(g.SelectMany(w => w.Letters).Max(l => l.PointSize), (arriba - abajo) * 1.35);
                izq = Math.Max(0, izq - tam * 0.06); der = Math.Min(pagina.Width, der + tam * 0.06);
                arriba = Math.Min(pagina.Height, arriba + tam * 0.14); abajo = Math.Max(0, abajo - tam * 0.3);
                resultado.Add(new MarcaTachado(pagina.Number, izq / pagina.Width, 1 - arriba / pagina.Height, (der - izq) / pagina.Width, (arriba - abajo) / pagina.Height,
                    string.Join(' ', g.Select(w => w.Text))));
            }
            var normal = palabras.Select(w => Normalizar(w.Text)).ToList();
            for (var i = 0; i < palabras.Count; i++)
            {
                var t = palabras[i].Text.Trim();
                if (identificaciones && Identificacion().IsMatch(t) || correos && Correo().IsMatch(t) || telefonos && Telefono().IsMatch(t)) { Marcar([palabras[i]]); continue; }
                // Teléfonos escritos en dos bloques: «8888 8888».
                if (telefonos && i + 1 < palabras.Count && CuatroDigitos().IsMatch(t) && CuatroDigitos().IsMatch(palabras[i + 1].Text) && t[0] is >= '2' and <= '8')
                { Marcar([palabras[i], palabras[i + 1]]); i++; continue; }
                foreach (var b in buscados)
                {
                    if (i + b.Length > palabras.Count) continue;
                    var coincide = true;
                    for (var k = 0; k < b.Length && coincide; k++) coincide = normal[i + k] == b[k];
                    if (coincide) { Marcar(palabras.Skip(i).Take(b.Length)); break; }
                }
            }
        }
        return resultado;
    }
}

/// <summary>Convierte páginas de PDF en imágenes con pdftoppm (Poppler), en temporales que se borran al terminar.</summary>
public sealed class RenderizadorPdf(IConfiguration config)
{
    private readonly string? _pdftoppm = IndexadorContenido.BuscarHerramienta(config["Busqueda:Pdftoppm"], "pdftoppm", null);

    public bool Disponible => _pdftoppm is not null;

    /// <summary>Una página como PPM (para tachar) o PNG (para la vista previa).</summary>
    public async Task<byte[]> PaginaAsync(byte[] pdf, int pagina, int resolucion, bool png, CancellationToken ct)
    {
        if (_pdftoppm is null) throw new InvalidOperationException("Falta Poppler (pdftoppm) en el servidor.");
        var carpeta = Path.Combine(Path.GetTempPath(), $"sgdi-vp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(carpeta);
        try
        {
            var entrada = Path.Combine(carpeta, "e.pdf");
            await File.WriteAllBytesAsync(entrada, pdf, ct);
            var salida = Path.Combine(carpeta, "p");
            var psi = new ProcessStartInfo(_pdftoppm) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            // Sin -png, pdftoppm escribe PPM (su formato por defecto).
            var args = new List<string> { "-f", pagina.ToString(CultureInfo.InvariantCulture), "-l", pagina.ToString(CultureInfo.InvariantCulture),
                "-r", resolucion.ToString(CultureInfo.InvariantCulture), "-singlefile" };
            if (png) args.Add("-png");
            args.AddRange([entrada, salida]);
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(60));
            var error = p.StandardError.ReadToEndAsync(cts.Token);
            _ = p.StandardOutput.ReadToEndAsync(cts.Token);
            await p.WaitForExitAsync(cts.Token);
            var archivo = salida + (png ? ".png" : ".ppm");
            if (p.ExitCode != 0 || !File.Exists(archivo)) throw new InvalidOperationException($"pdftoppm: {(await error).Trim()}");
            return await File.ReadAllBytesAsync(archivo, ct);
        }
        finally
        {
            // El contenido en claro solo vive lo que dura la conversión.
            try { Directory.Delete(carpeta, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
