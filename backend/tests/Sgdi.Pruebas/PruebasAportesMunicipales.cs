using System.Text;
using System.IO.Compression;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;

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

    private static byte[] PdfConObjetosComprimidos(byte[] contenido, string filtro = "/FlateDecode")
    {
        using var ms = new MemoryStream();
        ms.Write(Encoding.Latin1.GetBytes($"%PDF-1.7\n5 0 obj<</Type/ObjStm/N 1/First 4/Filter{filtro}/Length {contenido.Length}>>stream\n"));
        ms.Write(contenido);
        ms.Write(Encoding.Latin1.GetBytes("\nendstream\nendobj\n%%EOF\n"));
        return ms.ToArray();
    }

    private static byte[] Comprimir(byte[] datos)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Optimal)) z.Write(datos);
        return ms.ToArray();
    }

    [Fact]
    public void SeDetectaElJavaScriptEscondidoEnObjetosComprimidos()
        => Assert.Equal("código JavaScript", AccesosMunicipalesApi.ContenidoActivoPdf(
            PdfConObjetosComprimidos(Comprimir(Encoding.Latin1.GetBytes("7 0 <</S/JavaScript/JS(app.alert(1))>>")))));

    [Fact]
    public void LosObjetosComprimidosLimpiosPasan()
        => Assert.Null(AccesosMunicipalesApi.ContenidoActivoPdf(PdfConObjetosComprimidos(Comprimir(Encoding.Latin1.GetBytes("7 0 <</Type/Page/Parent 2 0 R>>")))));

    [Fact]
    public void UnaBombaDeCompresionSeRechaza()
        => Assert.Equal("objetos comprimidos dañados o desproporcionados",
            AccesosMunicipalesApi.ContenidoActivoPdf(PdfConObjetosComprimidos(Comprimir(new byte[40 * 1024 * 1024]))));

    [Fact]
    public void ObjetosComprimidosConFiltroDesconocidoSeRechazan()
        => Assert.NotNull(AccesosMunicipalesApi.ContenidoActivoPdf(PdfConObjetosComprimidos("xyz"u8.ToArray(), "/LZWDecode")));

    [Fact]
    public void ElComprobanteDeRecibidoEsUnPdf()
    {
        var acceso = new SolicitudAccesoExpediente
        {
            Codigo = "AEX-2026-0001", MunicipalidadCodigo = "201", Municipalidad = "Municipalidad de Alajuela", Cargo = "Catastro",
            Motivo = "Prueba", ExpedienteId = Guid.NewGuid(), CuentaCiudadanaId = Guid.NewGuid(),
        };
        var a = new AporteMunicipal
        {
            Acceso = acceso, AccesoId = acceso.Id, ExpedienteId = acceso.ExpedienteId, Titulo = "Plano catastrado", NombreArchivo = "plano.pdf",
            TipoContenido = "application/pdf", CreadoEn = DateTimeOffset.UtcNow, FirmaEstado = "valida", FirmaDetalle = "Firma válida. Ana Mora",
            Archivo = new Sgdi.Dominio.Produccion.ArchivoCifrado { Proveedor = "local", Ubicacion = "x", DekEnvuelta = "d", KekId = "k", HuellaSha256 = new string('a', 64), Tamano = 1234 },
        };
        var pdf = ComprobanteAporte.Pdf("Empresa", "#1d2958", a, null);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.StartsWith("AEX-2026-0001-", ComprobanteAporte.Recibo(acceso.Codigo, a.Id));
    }
}
