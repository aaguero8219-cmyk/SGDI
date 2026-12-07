using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Sgdi.Api.Funciones;
using Sgdi.Infraestructura.FirmaDigital;

namespace Sgdi.Pruebas;

/// <summary>Revisión automática de firmas al subir un documento: sin firma se admite; una firma no válida lo rechaza.</summary>
public sealed class PruebasRevisionFirmas
{
    // Cada prueba usa el mismo PDF con otra respuesta del servicio: sin resultados recordados de la anterior.
    public PruebasRevisionFirmas() => RevisionFirmas.OlvidarRecientes();

    private static readonly byte[] PdfSinFirma = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << /Type /Catalog >> endobj\n%%EOF");
    private static readonly byte[] PdfFirmado = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << /Type /Sig /Filter /Adobe.PPKLite /ByteRange [0 10 20 30] /Contents <00> >> endobj\n%%EOF");

    private sealed class Respuesta(HttpStatusCode estado, string json) : HttpMessageHandler
    {
        public int Llamadas { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Llamadas++;
            return Task.FromResult(new HttpResponseMessage(estado) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        }
    }

    private static ClienteFirmaDigital Cliente(HttpMessageHandler h, bool configurado = true) => new(new HttpClient(h),
        new ConfigurationBuilder().AddInMemoryCollection(configurado
            ? new Dictionary<string, string?> { ["FirmaDigital:Servicio"] = "http://firma:8095", ["FirmaDigital:Clave"] = "x" }
            : []).Build());

    private static string Firma(string indicacion, string? sub = null) => $$"""
        {"firmas":[{"id":"S1","indicacion":"{{indicacion}}","subindicacion":{{(sub is null ? "null" : $"\"{sub}\"")}},"firmadoPor":"MARIA PEREZ","nivel":"PAdES_BASELINE_LTA",
          "errores":[],"advertencias":[],"nombreComun":"MARIA PEREZ (FIRMA)","numeroSerieSujeto":"CPF-01-1234-0150","usos":["NON_REPUDIATION"],"sellos":[]}],"ultimoSello":null}
        """;

    [Fact]
    public void Detecta_firmas_PAdES_XAdES_y_CAdES()
    {
        Assert.False(RevisionFirmas.PareceFirmado(PdfSinFirma, "a.pdf"));
        Assert.True(RevisionFirmas.PareceFirmado(PdfFirmado, "a.pdf"));
        Assert.True(RevisionFirmas.PareceFirmado(Encoding.UTF8.GetBytes("<doc><ds:Signature xmlns:ds=\"http://www.w3.org/2000/09/xmldsig#\"/></doc>"), "a.xml"));
        Assert.False(RevisionFirmas.PareceFirmado(Encoding.UTF8.GetBytes("<doc><firma>texto</firma></doc>"), "a.xml"));
        Assert.True(RevisionFirmas.PareceFirmado([0x30, 0x82, 1, 2, 3, 4, 5, 6, 7], "a.pdf.p7m"));
        Assert.False(RevisionFirmas.PareceFirmado(Encoding.ASCII.GetBytes("PK\u0003\u0004 documento de Word"), "a.docx"));
    }

    [Fact]
    public async Task Sin_firma_se_admite_sin_llamar_al_servicio()
    {
        var h = new Respuesta(HttpStatusCode.OK, "{}");
        var r = await RevisionFirmas.RevisarAsync(PdfSinFirma, "a.pdf", Cliente(h), default);
        Assert.Equal(RevisionFirmas.SinFirma, r.Estado);
        Assert.Null(RevisionFirmas.Rechazo(r));
        Assert.Equal(0, h.Llamadas);
    }

    [Fact]
    public async Task Firma_valida_se_admite()
    {
        var r = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.OK, Firma("TOTAL_PASSED"))), default);
        Assert.Equal(RevisionFirmas.Valida, r.Estado);
        Assert.Null(RevisionFirmas.Rechazo(r));
    }

    [Theory]
    [InlineData("TOTAL_FAILED", "HASH_FAILURE")]
    [InlineData("TOTAL_FAILED", "REVOKED")]
    [InlineData("INDETERMINATE", "NO_CERTIFICATE_CHAIN_FOUND")]
    [InlineData("INDETERMINATE", "OUT_OF_BOUNDS_NO_POE")]
    public async Task Firma_no_valida_o_indeterminada_rechaza_el_documento(string indicacion, string sub)
    {
        var r = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.OK, Firma(indicacion, sub))), default);
        Assert.Equal(RevisionFirmas.Invalida, r.Estado);
        Assert.Contains("firmas no válidas", r.Mensaje);
        Assert.NotNull(RevisionFirmas.Rechazo(r));
    }

    [Fact]
    public async Task Revocacion_no_disponible_no_rechaza_por_firma_invalida()
    {
        var r = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.OK, Firma("INDETERMINATE", "TRY_LATER"))), default);
        Assert.Equal(RevisionFirmas.NoVerificable, r.Estado);
    }

    [Fact]
    public async Task Certificado_sin_no_repudio_no_cuenta_como_firma_valida()
    {
        var json = Firma("TOTAL_PASSED").Replace("\"NON_REPUDIATION\"", "\"DIGITAL_SIGNATURE\"");
        var r = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.OK, json)), default);
        Assert.Equal(RevisionFirmas.Invalida, r.Estado);
    }

    [Fact]
    public async Task El_mismo_contenido_no_se_valida_dos_veces()
    {
        var h = new Respuesta(HttpStatusCode.OK, Firma("TOTAL_PASSED"));
        var c = Cliente(h);
        var primera = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", c, default);
        var segunda = await RevisionFirmas.RevisarAsync(PdfFirmado, "otro-nombre.pdf", c, default);
        Assert.Equal(RevisionFirmas.Valida, segunda.Estado);
        Assert.Same(primera, segunda);
        Assert.Equal(1, h.Llamadas);
    }

    [Fact]
    public async Task Si_el_servicio_no_respondio_se_vuelve_a_intentar()
    {
        var caido = new Respuesta(HttpStatusCode.ServiceUnavailable, "{\"error\":\"caido\"}");
        Assert.Equal(RevisionFirmas.NoVerificable, (await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(caido), default)).Estado);
        var bien = new Respuesta(HttpStatusCode.OK, Firma("TOTAL_PASSED"));
        Assert.Equal(RevisionFirmas.Valida, (await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(bien), default)).Estado);
        Assert.Equal(1, bien.Llamadas);
    }

    [Fact]
    public async Task Firmado_sin_servicio_de_validacion_no_se_puede_subir()
    {
        var sinConfig = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.OK, "{}"), configurado: false), default);
        Assert.Equal(RevisionFirmas.NoVerificable, sinConfig.Estado);
        Assert.NotNull(RevisionFirmas.Rechazo(sinConfig));
        var caido = await RevisionFirmas.RevisarAsync(PdfFirmado, "a.pdf", Cliente(new Respuesta(HttpStatusCode.ServiceUnavailable, "{\"error\":\"caido\"}")), default);
        Assert.Equal(RevisionFirmas.NoVerificable, caido.Estado);
    }
}
