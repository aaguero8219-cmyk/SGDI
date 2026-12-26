using System.Text;
using Sgdi.Api.Funciones;

namespace Sgdi.Pruebas;

/// <summary>Revisión de seguridad de los PDF que suben las municipalidades desde el portal.</summary>
public sealed class PruebasAportesMunicipales
{
    private static byte[] Pdf(string cuerpo) => Encoding.Latin1.GetBytes("%PDF-1.7\n" + cuerpo + "\n%%EOF\n");

    [Fact]
    public void UnPdfComunNoTraeContenidoActivo()
        => Assert.Null(AccesosMunicipalesApi.ContenidoActivoPdf(Pdf("1 0 obj<</Type/Catalog/Pages 2 0 R>>endobj")));

    [Theory]
    [InlineData("1 0 obj<</S/JavaScript/JS(app.alert(1))>>endobj", "código JavaScript")]
    [InlineData("1 0 obj<</OpenAction<</S/Launch/F(cmd.exe)>>>>endobj", "una acción que ejecuta programas")]
    [InlineData("1 0 obj<</Names<</EmbeddedFiles 3 0 R>>>>endobj", "archivos incrustados")]
    [InlineData("1 0 obj<</S/J#61vaScript>>endobj", "código JavaScript")]
    [InlineData("1 0 obj<</S/SubmitForm/F(https://x.test)>>endobj", "un formulario que envía datos a internet")]
    public void SeDetectaElContenidoActivo(string cuerpo, string esperado)
        => Assert.Equal(esperado, AccesosMunicipalesApi.ContenidoActivoPdf(Pdf(cuerpo)));

    [Fact]
    public void LasImagenesNoSeRevisanComoPdf()
        => Assert.Null(AccesosMunicipalesApi.ContenidoActivoPdf([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, .. "/JavaScript"u8.ToArray()]));
}
