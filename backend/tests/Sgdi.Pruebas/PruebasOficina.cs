using System.Text.Json.Nodes;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

public sealed class PruebasOficina
{
    private static readonly EncabezadoWord Encabezado = new("Empresa Demo", "Gestión documental", "Oficio", "#1e4fd8");

    /// <summary>Documento con una variable partida en varios tramos con formato distinto, como la deja Word al editar.</summary>
    private static byte[] DocxConVariablePartida()
    {
        using var ms = new MemoryStream();
        using (var d = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            main.Document = new Document(new Body(
                new Paragraph(
                    new Run(new Text("Señor ") { Space = SpaceProcessingModeValues.Preserve }),
                    new Run(new RunProperties(new Bold()), new Text("{{desti")),
                    new Run(new Text("natario}}, asunto: {{asunto}}."))),
                new Paragraph(new Run(new Text("Atentamente,"))),
                new Paragraph(new Run(new Text("{{bloque_firma}}"))),
                new Paragraph(new Run(new Text("Copia: archivo")))));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    [Fact]
    public void Reemplaza_variables_aunque_Word_las_parta_en_tramos()
    {
        var docx = DocxConVariablePartida();
        Assert.Contains("destinatario", DocumentoWord.Variables(docx));
        var r = DocumentoWord.Aplicar(docx, new Dictionary<string, string?> { ["destinatario"] = "Ana Mora", ["asunto"] = null });
        var texto = DocumentoWord.Texto(r);
        Assert.Contains("Señor Ana Mora, asunto: {{asunto}}.", texto);
        // La desconocida o sin valor sigue pendiente; la reemplazada ya no.
        Assert.Equal(["asunto", "bloque_firma"], DocumentoWord.Variables(r));
    }

    [Fact]
    public void Un_valor_de_varias_lineas_queda_con_saltos_de_linea()
    {
        var r = DocumentoWord.Aplicar(DocxConVariablePartida(), new Dictionary<string, string?> { ["destinatario"] = "Ana Mora\nDirectora" });
        Assert.Contains("Señor Ana Mora\nDirectora, asunto:", DocumentoWord.Texto(r));
    }

    [Fact]
    public void El_bloque_de_firma_va_donde_lo_pide_la_plantilla()
    {
        var r = DocumentoWord.ConFirma(DocxConVariablePartida(), ["Ana Mora", "Directora", "Código de verificación: ABC"]);
        var lineas = DocumentoWord.Texto(r).Split('\n');
        var i = Array.IndexOf(lineas, "Ana Mora");
        Assert.True(i > Array.IndexOf(lineas, "Atentamente,"));
        Assert.True(i < Array.IndexOf(lineas, "Copia: archivo"));
        Assert.DoesNotContain("bloque_firma", DocumentoWord.Variables(r));
    }

    [Fact]
    public void Sin_marca_el_bloque_de_firma_va_al_final()
    {
        var docx = DocumentoWord.Aplicar(DocxConVariablePartida(), new Dictionary<string, string?>());
        // Plantilla sin {{bloque_firma}}: se quita la marca para simular una plantilla que no la tiene.
        var sinMarca = DocumentoWord.Aplicar(docx, new Dictionary<string, string?> { ["bloque_firma"] = "" });
        var r = DocumentoWord.ConFirma(sinMarca, ["Ana Mora", "Directora"]);
        Assert.EndsWith("Ana Mora\nDirectora", DocumentoWord.Texto(r));
    }

    [Fact]
    public void Crea_un_docx_valido_desde_el_cuerpo_de_texto()
    {
        var docx = DocumentoWord.DesdeTexto(Encabezado, "Primer párrafo con **negrita**.\n\n- uno\n- dos\n\nCierre.");
        Assert.True(DocumentoWord.EsDocx(docx));
        var texto = DocumentoWord.Texto(docx);
        Assert.Contains("Primer párrafo con negrita.", texto);
        Assert.Contains("•\tuno", texto);
        Assert.Contains("Cierre.", texto);
        Assert.Contains("consecutivo", DocumentoWord.Variables(docx));
        Assert.Contains("bloque_firma", DocumentoWord.Variables(docx));
        // El membrete está en el encabezado de página.
        using var ms = new MemoryStream(docx);
        using var d = WordprocessingDocument.Open(ms, false);
        Assert.Contains("Empresa Demo", d.MainDocumentPart!.HeaderParts.Single().Header!.InnerText);
    }

    [Fact]
    public void Sin_destinatario_la_linea_Para_se_quita_y_el_resto_queda()
    {
        var docx = DocumentoWord.DesdeTexto(Encabezado, "Texto del oficio.");
        Assert.Contains("Para: {{destinatario}}", DocumentoWord.Texto(docx));
        var r = DocumentoWord.QuitarLineasVacias(docx, ["destinatario"]);
        var texto = DocumentoWord.Texto(r);
        Assert.DoesNotContain("Para:", texto);
        Assert.Contains("Asunto: {{asunto}}", texto);
        Assert.Contains("Texto del oficio.", texto);
    }

    [Fact]
    public void Si_la_plantilla_ya_trae_destinatario_no_se_repite_en_el_encabezado()
    {
        var texto = DocumentoWord.Texto(DocumentoWord.DesdeTexto(Encabezado, "{{lugar}}, {{fecha}}\n\n{{destinatario}}\n\nEstimado señor:"));
        Assert.DoesNotContain("Para:", texto);
        Assert.DoesNotContain("fecha_emision", texto);
        Assert.Contains("Asunto: {{asunto}}", texto);
    }

    [Fact]
    public void Rechaza_lo_que_no_es_un_docx()
    {
        Assert.False(DocumentoWord.EsDocx("%PDF-1.7 hola"u8.ToArray()));
        Assert.False(DocumentoWord.EsDocx([]));
        Assert.False(DocumentoWord.EsDocx("PK\u0003\u0004basura"u8.ToArray()));
    }

    // ───────────── Servicio de oficina: JWT y enlaces firmados ─────────────

    private static ServicioOficina Servicio(FakeTimeProvider reloj, string secreto = "secreto-de-pruebas-0123456789-abcdefghij")
        => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Oficina:UrlPublica"] = "/oficina", ["Oficina:UrlInterna"] = "http://oficina", ["Oficina:UrlSgdi"] = "http://api:8080", ["Oficina:Secreto"] = secreto,
            }).Build(), null!, reloj, NullLogger<ServicioOficina>.Instance);

    [Fact]
    public void El_jwt_firmado_se_verifica_y_uno_alterado_no()
    {
        var s = Servicio(new FakeTimeProvider(DateTimeOffset.UtcNow));
        var token = s.FirmarJwt(new JsonObject { ["key"] = "b-1", ["status"] = 2 });
        Assert.Equal(2, s.VerificarJwt(token)!["status"]!.GetValue<int>());
        var partes = token.Split('.');
        Assert.Null(s.VerificarJwt($"{partes[0]}.{partes[1]}x.{partes[2]}"));
        Assert.Null(Servicio(new FakeTimeProvider(DateTimeOffset.UtcNow), "otro-secreto-de-pruebas-0123456789-xyz").VerificarJwt(token));
    }

    [Fact]
    public void El_enlace_firmado_sirve_solo_para_su_uso_y_vence()
    {
        var reloj = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var s = Servicio(reloj);
        var id = Guid.NewGuid();
        var usuario = Guid.NewGuid();
        var t = s.Enlace(UsoEnlace.Retorno, id, 3, usuario);
        var e = s.LeerEnlace(t, UsoEnlace.Retorno);
        Assert.Equal((id, 3, usuario), (e!.Id, e.Version, e.Usuario));
        Assert.Null(s.LeerEnlace(t, UsoEnlace.Borrador));
        reloj.Advance(TimeSpan.FromHours(13));
        Assert.Null(s.LeerEnlace(t, UsoEnlace.Retorno));
    }

    [Fact]
    public void Las_direcciones_publicas_del_editor_se_traducen_a_la_interna()
    {
        var s = Servicio(new FakeTimeProvider(DateTimeOffset.UtcNow));
        Assert.Equal("http://oficina/cache/files/data/x/output.docx?md5=1",
            s.DireccionInterna("https://sgdi.empresa.com/oficina/cache/files/data/x/output.docx?md5=1").ToString());
        Assert.Equal("http://oficina/cache/a.docx", s.DireccionInterna("http://oficina/cache/a.docx").ToString());
        Assert.Throws<InvalidOperationException>(() => s.DireccionInterna("https://otro.sitio.com/robar"));
    }
}
