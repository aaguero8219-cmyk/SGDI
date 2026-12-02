using System.Text;
using Sgdi.Infraestructura.Preservacion;

namespace Sgdi.Pruebas;

public class PruebasFormatos
{
    private static FormatoIdentificado Id(byte[] b, string nombre, byte[]? final = null) => IdentificadorFormatos.Identificar(b, final ?? [], nombre);
    private static readonly string[] EnRiesgo = ["fmt/40", "fmt/61", "x-fmt/430"];
    private static byte[] A(string s) => Encoding.Latin1.GetBytes(s);

    [Fact]
    public void Pdf_comun_es_aceptable_con_migracion_a_PDF_A()
    {
        var f = Id(A("%PDF-1.7\n%âãÏÓ\n1 0 obj"), "x.pdf");
        Assert.Equal("fmt/276", f.Puid);
        Assert.Equal(RiesgoFormato.Aceptable, f.Riesgo);
        Assert.NotNull(IdentificadorFormatos.Recomendacion(f.Puid).Accion);
    }

    [Fact]
    public void Pdf_antiguo_queda_en_riesgo() => Assert.Equal(RiesgoFormato.EnRiesgo, Id(A("%PDF-1.2\n"), "viejo.pdf").Riesgo);

    [Theory]
    [InlineData("<pdfaid:part>2</pdfaid:part><pdfaid:conformance>B</pdfaid:conformance>", "fmt/477")]
    [InlineData("pdfaid:part=\"1\" pdfaid:conformance=\"A\"", "fmt/95")]
    [InlineData("<pdfaid:part>3</pdfaid:part><pdfaid:conformance>U</pdfaid:conformance>", "fmt/481")]
    public void Pdf_A_se_reconoce_por_sus_metadatos_XMP(string xmp, string puid)
    {
        var f = Id(A("%PDF-1.7\n"), "a.pdf", A($"<x:xmpmeta>{xmp}</x:xmpmeta>"));
        Assert.Equal(puid, f.Puid);
        Assert.Equal(RiesgoFormato.Preferente, f.Riesgo);
    }

    [Fact]
    public void Ooxml_odf_y_zip_generico()
    {
        Assert.Equal("fmt/412", Id(A("PK\u0003\u0004....[Content_Types].xml....word/document.xml"), "a.docx").Puid);
        Assert.Equal("fmt/214", Id(A("PK\u0003\u0004....xl/workbook.xml"), "a.xlsx").Puid);
        Assert.Equal("fmt/291", Id(A("PK\u0003\u0004\0\0mimetypeapplication/vnd.oasis.opendocument.text"), "a.odt").Puid);
        Assert.Equal(RiesgoFormato.EnRiesgo, Id(A("PK\u0003\u0004....datos.csv"), "a.zip").Riesgo);
    }

    [Fact]
    public void Office_97_y_correo_MSG_quedan_en_riesgo()
    {
        var ole = new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };
        Assert.Equal("fmt/40", Id([.. ole, .. Encoding.Unicode.GetBytes("WordDocument")], "a.doc").Puid);
        Assert.Equal("fmt/61", Id([.. ole, .. Encoding.Unicode.GetBytes("Workbook")], "a.xls").Puid);
        Assert.Equal("x-fmt/430", Id([.. ole, .. Encoding.Unicode.GetBytes("__substg1.0_0037001F")], "a.msg").Puid);
        Assert.All(EnRiesgo, p => Assert.NotNull(IdentificadorFormatos.Recomendacion(p).Destino));
    }

    [Fact]
    public void Imagenes_texto_y_desconocido()
    {
        Assert.Equal("fmt/13", Id([0x89, .. A("PNG\r\n\u001a\n")], "a.png").Puid);
        Assert.Equal("fmt/43", Id([0xFF, 0xD8, 0xFF, 0xE0], "a.jpg").Puid);
        Assert.Equal("fmt/353", Id(A("II*\0"), "a.tif").Puid);
        Assert.Equal(RiesgoFormato.EnRiesgo, Id(A("GIF89a"), "a.gif").Riesgo);
        Assert.Equal("x-fmt/111", Id(Encoding.UTF8.GetBytes("Hola, mundo"), "nota.txt").Puid);
        Assert.Equal("x-fmt/18", Id(Encoding.UTF8.GetBytes("a;b\n1;2"), "datos.csv").Puid);
        Assert.Equal("fmt/101", Id(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><a/>"), "a.xml").Puid);
        Assert.Equal(RiesgoFormato.Desconocido, Id([0, 1, 2, 3, 0, 9, 0], "a.bin").Riesgo);
        // La extensión no engaña: un PDF con extensión .txt sigue siendo PDF.
        Assert.Equal("fmt/18", Id(A("%PDF-1.4\n"), "disfrazado.txt").Puid);
    }

    [Fact]
    public void La_muestra_guarda_el_inicio_y_el_final_sin_retener_el_resto()
    {
        using var m = new MuestraStream(inicio: 8, final: 4);
        m.Write(Encoding.ASCII.GetBytes("0123456789ABCDEFGHIJ"));
        Assert.Equal("01234567", Encoding.ASCII.GetString(m.Inicio));
        Assert.Equal("GHIJ", Encoding.ASCII.GetString(m.Final));
        Assert.Equal(20, m.Total);
    }
}
