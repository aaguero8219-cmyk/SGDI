using Sgdi.Api.Funciones;
using Sgdi.Dominio.Produccion;

namespace Sgdi.Pruebas;

/// <summary>Remitentes del oficio (todos firman; el primero es el principal) y cuerpo inicial desde una plantilla de texto.</summary>
public class PruebasRemitentes
{
    private static Borrador Borrador(Guid autor, Guid? firmante = null, string? remitentes = null)
        => new() { Titulo = "Oficio", TipoDocumental = "OFI", AutorId = autor, FirmanteId = firmante, Remitentes = remitentes };

    [Fact]
    public void Los_remitentes_elegidos_se_respetan_en_su_orden()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        var borrador = Borrador(a, b, RedaccionFormulario.AJson(new List<Guid> { b, c }));
        Assert.Equal([b, c], RedaccionFormulario.RemitentesDe(borrador));
    }

    [Fact]
    public void Sin_remitentes_guardados_es_quien_firma_o_el_autor()
    {
        Guid autor = Guid.NewGuid(), firmante = Guid.NewGuid();
        Assert.Equal([firmante], RedaccionFormulario.RemitentesDe(Borrador(autor, firmante)));
        Assert.Equal([autor], RedaccionFormulario.RemitentesDe(Borrador(autor)));
    }

    [Fact]
    public void Cada_remitente_o_destinatario_va_con_su_nombre_y_abajo_el_area()
    {
        Assert.Equal("Ana Mora Solís\nFinanzas", Redaccion.Bloque("Ana Mora Solís", "Finanzas"));
        Assert.Equal("Ana Mora Solís", Redaccion.Bloque("Ana Mora Solís", null));
        Assert.Equal("Municipalidad de Cartago", Redaccion.Bloque("Municipalidad de Cartago", "municipalidad de cartago"));
        // Texto libre «Nombre, Cargo, Área»: el nombre y, abajo, el último tramo.
        Assert.Equal("Luis Rojas\nProveeduría", Redaccion.BloqueLibre("Luis Rojas, Jefe, Proveeduría"));
        Assert.Equal("Público en general", Redaccion.BloqueLibre("Público en general"));
    }

    [Fact]
    public void Varios_remitentes_quedan_uno_tras_otro_con_un_renglon_en_blanco_en_el_Word()
    {
        var docx = Sgdi.Infraestructura.Oficina.DocumentoWord.Aplicar(PlantillaWord("De: {{remitente}}"),
            new Dictionary<string, string?> { ["remitente"] = "Ana Mora\nFinanzas\n\nLuis Rojas\nAsesoría Legal" });
        using var ms = new MemoryStream(docx);
        using var d = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(ms, false);
        var p = d.MainDocumentPart!.Document.Body!.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().First();
        var textos = p.Descendants<DocumentFormat.OpenXml.Wordprocessing.Text>().Select(t => t.Text).ToList();
        Assert.Equal(["De: Ana Mora", "Finanzas", "", "Luis Rojas", "Asesoría Legal"], textos);
        Assert.Equal(4, p.Descendants<DocumentFormat.OpenXml.Wordprocessing.Break>().Count());
    }

    private static byte[] PlantillaWord(string texto)
    {
        using var ms = new MemoryStream();
        using (var d = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(ms, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = d.AddMainDocumentPart();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(new DocumentFormat.OpenXml.Wordprocessing.Body(
                new DocumentFormat.OpenXml.Wordprocessing.Paragraph(new DocumentFormat.OpenXml.Wordprocessing.Run(new DocumentFormat.OpenXml.Wordprocessing.Text(texto)))));
        }
        return ms.ToArray();
    }

    [Fact]
    public void El_texto_de_una_plantilla_libre_pasa_al_cuerpo_sin_las_lineas_del_encabezado()
    {
        const string modelo = "{{consecutivo}}\n\n{{lugar}}, {{fecha}}\n\n**Para:** {{destinatario}}\n\n**Asunto:** {{asunto}}\n\n"
            + "Estimado señor:\n\nLe saludo en nombre de {{empresa}} y de **{{unidad}}**.\n\n- Primer punto\n- Segundo punto\n\nAtentamente,";
        var html = System.Net.WebUtility.HtmlDecode(RedaccionFormulario.CuerpoDesdeModelo(modelo, new Dictionary<string, string?> { ["unidad"] = "Tecnologías de Información", ["empresa"] = "Empresa Demo" }));

        Assert.DoesNotContain("{{", html);
        Assert.DoesNotContain("Para:", html);
        Assert.DoesNotContain("Asunto:", html);
        Assert.Contains("Estimado señor:", html);
        Assert.Contains("<strong>Tecnologías de Información</strong>", html);
        Assert.Contains("<li>Primer punto</li>", html);
        Assert.Contains("Atentamente,", html);
    }
}
