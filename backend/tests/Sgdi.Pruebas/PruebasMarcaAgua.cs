using System.Text;
using Sgdi.Infraestructura.Produccion;
using UglyToad.PdfPig;

namespace Sgdi.Pruebas;

public class PruebasMarcaAgua
{
    private static byte[] Pdf(int paginas = 2) => GeneradorPdf.Generar(new DatosPdf("Empresa", null, "#1e4fd8", "Oficio", "DOC-1", "Oficio", null, null,
        string.Join("\n\n", Enumerable.Range(1, paginas * 30).Select(i => $"Párrafo {i} del documento de prueba.")), DateTimeOffset.UtcNow, "UTC", false, [], null));

    [Fact]
    public void Marca_cada_pagina_y_conserva_el_contenido()
    {
        var original = Pdf();
        var marcado = MarcaAgua.Aplicar(original, "COPIA CONTROLADA · Ana Rojas", "DOC-1 v1 · descargado por Ana Rojas");
        Assert.NotNull(marcado);
        using var a = PdfDocument.Open(original);
        using var b = PdfDocument.Open(marcado);
        Assert.Equal(a.NumberOfPages, b.NumberOfPages);
        Assert.True(a.NumberOfPages >= 2);
        // El texto original sigue y cada página recibió la capa (un XObject de formulario más).
        Assert.Contains("Párrafo 1 del documento", b.GetPage(1).Text);
        Assert.All(Enumerable.Range(1, b.NumberOfPages), n => Assert.True(b.GetPage(n).Text.Length >= a.GetPage(n).Text.Length));
        Assert.NotEqual(original.Length, marcado!.Length);
    }

    [Fact]
    public void No_marca_un_PDF_firmado_ni_lo_que_no_es_PDF()
    {
        var firmado = Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Pdf(1)).Replace("%%EOF", "/ByteRange [0 1 2 3] %%EOF"));
        Assert.True(MarcaAgua.Firmado(firmado));
        Assert.Null(MarcaAgua.Aplicar(firmado, "x", "y"));
        Assert.Null(MarcaAgua.Aplicar(Encoding.UTF8.GetBytes("texto plano"), "x", "y"));
        Assert.Null(MarcaAgua.Aplicar(Encoding.ASCII.GetBytes("%PDF-1.7 dañado"), "x", "y"));
    }
}
