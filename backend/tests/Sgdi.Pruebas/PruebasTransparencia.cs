using System.IO.Compression;
using System.Text;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Pruebas;

public sealed class PruebasTransparencia
{
    // ───────────── Días hábiles ─────────────

    private static readonly Feriado[] Feriados =
    [
        new() { Fecha = new DateOnly(2000, 12, 25), Nombre = "Navidad", Anual = true },
        new() { Fecha = new DateOnly(2026, 12, 24), Nombre = "Asueto", Anual = false },
    ];

    [Fact]
    public void El_plazo_salta_fines_de_semana_y_feriados()
    {
        // Lunes 21/12/2026 + 5 hábiles: 22, 23, (24 asueto), (25 Navidad), (26-27 fin de semana), 28, 29, 30.
        Assert.Equal(new DateOnly(2026, 12, 30), CalendarioHabil.Sumar(new DateOnly(2026, 12, 21), 5, Feriados));
        // Viernes + 1 hábil = lunes.
        Assert.Equal(new DateOnly(2026, 12, 7), CalendarioHabil.Sumar(new DateOnly(2026, 12, 4), 1, []));
    }

    [Fact]
    public void Los_feriados_anuales_se_repiten_y_los_otros_no()
    {
        Assert.False(CalendarioHabil.EsHabil(new DateOnly(2031, 12, 25), Feriados));
        Assert.True(CalendarioHabil.EsHabil(new DateOnly(2027, 12, 24), Feriados));
        Assert.False(CalendarioHabil.EsHabil(new DateOnly(2026, 12, 24), Feriados));
    }

    [Fact]
    public void Los_dias_restantes_cuentan_solo_habiles_y_son_negativos_al_vencer()
    {
        var vence = new DateOnly(2026, 12, 30);
        Assert.Equal(0, CalendarioHabil.Restantes(vence, vence, Feriados));
        Assert.Equal(3, CalendarioHabil.Restantes(new DateOnly(2026, 12, 23), vence, Feriados)); // 28, 29, 30
        Assert.Equal(-2, CalendarioHabil.Restantes(new DateOnly(2027, 1, 1), vence, Feriados)); // 31 y 1 (viernes)
    }

    // ───────────── Declaratoria ─────────────

    [Fact]
    public void La_declaratoria_obliga_a_conservar_aunque_la_tabla_diga_eliminar()
    {
        var serie = new NodoClasificacion { Codigo = "S", Nombre = "S", Tipo = TipoNodoClasificacion.Serie, Disposicion = DisposicionFinal.Eliminacion, PlazoGestionAnios = 0, PlazoCentralAnios = 0 };
        var e = new Expediente { Codigo = "E", Titulo = "E", Estado = EstadoExpediente.Cerrado, CerradoEn = DateTimeOffset.UtcNow.AddYears(-3), Fase = FaseArchivo.Central };
        var ahora = DateTimeOffset.UtcNow;
        Assert.Equal([TipoActa.Eliminacion], Retencion.AccionesAdmitidas(e, serie, ahora));
        e.DeclaratoriaValor = true;
        Assert.Equal([TipoActa.Conservacion], Retencion.AccionesAdmitidas(e, serie, ahora));
        e.DeclaratoriaValor = false;
        serie.DeclaratoriaValor = true;
        Assert.Equal([TipoActa.Conservacion], Retencion.AccionesAdmitidas(e, serie, ahora));
    }

    // ───────────── Tachado ─────────────

    private static byte[] Ppm(int ancho, int alto, byte valor)
    {
        var cab = Encoding.ASCII.GetBytes($"P6\n# comentario\n{ancho} {alto}\n255\n");
        var datos = Enumerable.Repeat(valor, ancho * alto * 3).ToArray();
        return [.. cab, .. datos];
    }

    [Fact]
    public void El_tachado_pinta_de_negro_solo_la_zona_marcada()
    {
        var img = Tachado.LeerPpm(Ppm(100, 50, 255));
        Assert.Equal((100, 50), (img.Ancho, img.Alto));
        Tachado.Tachar(img, [new MarcaTachado(1, 0.5, 0.5, 0.2, 0.2)]);
        byte Px(int x, int y) => img.Pixeles[(y * img.Ancho + x) * 3];
        Assert.Equal(0, Px(55, 30));
        Assert.Equal(0, Px(69, 34));
        Assert.Equal(255, Px(10, 10));
        Assert.Equal(255, Px(90, 45));
    }

    [Fact]
    public void El_png_es_valido_y_conserva_los_pixeles()
    {
        var img = Tachado.LeerPpm(Ppm(7, 10, 200));
        Tachado.Tachar(img, [new MarcaTachado(1, 0, 0, 1, 0.2)]);
        var png = Tachado.Png(img);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        // IDAT: descomprimido son 10 filas de (1 + 7 × 3) bytes; las primeras quedaron negras (con un píxel de margen).
        var i = IndiceDe(png, "IDAT"u8.ToArray());
        var largo = (png[i - 4] << 24) | (png[i - 3] << 16) | (png[i - 2] << 8) | png[i - 1];
        using var z = new ZLibStream(new MemoryStream(png, i + 4, largo), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        z.CopyTo(ms);
        var filas = ms.ToArray();
        Assert.Equal(10 * 22, filas.Length);
        Assert.All(filas[1..22], b => Assert.Equal(0, b));
        Assert.All(filas[(9 * 22 + 1)..], b => Assert.Equal(200, b));
    }

    private static int IndiceDe(byte[] datos, byte[] buscado)
    {
        for (var i = 0; i + buscado.Length <= datos.Length; i++)
            if (datos.AsSpan(i, buscado.Length).SequenceEqual(buscado)) return i;
        return -1;
    }

    [Fact]
    public void El_pdf_de_la_version_publica_es_pdfa_y_no_tiene_texto()
    {
        var img = Tachado.LeerPpm(Ppm(300, 400, 255));
        var pdf = Tachado.ArmarPdf([img, img], 150, "Versión pública", "Prueba");
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        var paginas = Tachado.Paginas(pdf);
        Assert.Equal(2, paginas.Count);
        Assert.All(paginas, p => Assert.False(p.ConTexto));
        Assert.Equal(144, paginas[0].Ancho, 1); // 300 px a 150 ppp = 2 pulgadas = 144 pt
    }

    [Fact]
    public void Las_sugerencias_encuentran_identificaciones_correos_telefonos_y_terminos()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var pdf = Document.Create(d => d.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2, Unit.Centimetre);
            p.Content().Column(c =>
            {
                c.Item().Text("Solicitante: María José Pérez, cédula 1-1234-5678.");
                c.Item().Text("Correo maria.perez@correo.cr y teléfono 8888 7777.");
                c.Item().Text("Otro número sin interés: 2026.");
            });
        })).GeneratePdf();
        var marcas = Tachado.Sugerir(pdf, true, true, true, ["maria jose perez"]);
        var textos = marcas.Select(m => m.Texto).ToList();
        Assert.Contains(textos, t => t!.Contains("1-1234-5678"));
        Assert.Contains(textos, t => t!.Contains("maria.perez@correo.cr"));
        Assert.Contains(textos, t => t!.StartsWith("8888 7777"));
        Assert.Contains(textos, t => t!.StartsWith("María José Pérez"));
        Assert.DoesNotContain(textos, t => t == "2026.");
        Assert.All(marcas, m => Assert.True(m.X is >= 0 and < 1 && m.Y is >= 0 and < 1 && m.Ancho > 0 && m.Alto > 0));
        // La marca cubre la palabra entera: desde arriba de las mayúsculas hasta los rasgos bajo la línea base (la «p» del correo).
        using (var doc = UglyToad.PdfPig.PdfDocument.Open(pdf))
        {
            var pagina = doc.GetPage(1);
            var palabra = pagina.GetWords().First(w => w.Text.Contains('@'));
            var correo = marcas.First(m => m.Texto!.Contains('@'));
            var baseLinea = 1 - palabra.Letters[0].StartBaseLine.Y / pagina.Height;
            var tope = 1 - palabra.BoundingBox.Top / pagina.Height;
            Assert.True(correo.Y + correo.Alto > baseLinea + 2.0 / pagina.Height, "La marca debe bajar de la línea base.");
            Assert.True(correo.Y < tope, "La marca debe empezar por encima de las letras.");
            Assert.True(correo.X < palabra.BoundingBox.Left / pagina.Width && correo.X + correo.Ancho > palabra.BoundingBox.Right / pagina.Width);
        }
        // Sin nada activado ni términos: ninguna sugerencia.
        Assert.Empty(Tachado.Sugerir(pdf, false, false, false, []));
    }
}
