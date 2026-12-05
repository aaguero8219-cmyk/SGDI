using System.Text.Json.Nodes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Archivo;
using Sgdi.Infraestructura.Digitalizacion;

namespace Sgdi.Pruebas;

/// <summary>Separación de documentos en las capturas de digitalización (por regla y con IA) y división del PDF.</summary>
public sealed class PruebasDigitalizacionEscaner
{
    private static readonly DateOnly Hoy = new(2026, 12, 5);
    private static readonly string[] Textos = ["Oficio uno", "Anexo del oficio uno", "Acta de la sesion", "Factura 77"];
    private static readonly HashSet<string> Tipos = new(["OFI", "ACT", "FAC"], StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Un_solo_documento_y_cada_n_paginas()
    {
        var seis = Enumerable.Repeat(false, 6).ToList();
        Assert.Equal([new Tramo(1, 6)], SeparadorDocumentos.PorRegla(ModoSeparacion.Unico, seis, true, null));
        Assert.Equal([new Tramo(1, 4), new Tramo(5, 6)], SeparadorDocumentos.PorRegla(ModoSeparacion.CadaN, seis, true, 4));
        Assert.Equal([new Tramo(1, 2), new Tramo(3, 4), new Tramo(5, 6)], SeparadorDocumentos.PorRegla(ModoSeparacion.CadaN, seis, true, 2));
    }

    [Fact]
    public void Las_hojas_en_blanco_se_descartan_o_separan_documentos()
    {
        // B = blanca: [doc1 p1, p2] B [doc2 p3] B B [doc3 p4, p5] B
        bool[] paginas = [false, false, true, false, true, true, false, false, true];
        Assert.Equal([new Tramo(1, 2), new Tramo(3, 3), new Tramo(4, 5)], SeparadorDocumentos.PorRegla(ModoSeparacion.HojaSeparadora, paginas, false, null));
        // Sin separadoras: las blancas se quitan (5 conservadas) o se dejan (9).
        Assert.Equal([new Tramo(1, 5)], SeparadorDocumentos.PorRegla(ModoSeparacion.Unico, paginas, true, null));
        Assert.Equal([new Tramo(1, 9)], SeparadorDocumentos.PorRegla(ModoSeparacion.Unico, paginas, false, null));
        Assert.Empty(SeparadorDocumentos.PorRegla(ModoSeparacion.HojaSeparadora, [true, true], false, null));
    }

    [Fact]
    public void Los_tramos_deben_cubrir_todo_sin_huecos_ni_solapes()
    {
        Assert.True(SeparadorDocumentos.Validos([new Tramo(1, 3), new Tramo(4, 4), new Tramo(5, 9)], 9));
        Assert.False(SeparadorDocumentos.Validos([new Tramo(1, 3), new Tramo(5, 9)], 9));   // hueco
        Assert.False(SeparadorDocumentos.Validos([new Tramo(1, 4), new Tramo(4, 9)], 9));   // solape
        Assert.False(SeparadorDocumentos.Validos([new Tramo(1, 8)], 9));                    // no llega al final
        Assert.False(SeparadorDocumentos.Validos([new Tramo(2, 9)], 9));                    // no empieza en 1
        Assert.False(SeparadorDocumentos.Validos([], 9));
    }

    [Fact]
    public void La_separacion_de_la_ia_se_valida_y_limpia()
    {
        var j = JsonNode.Parse("""
            {"documentos":[
              {"desde":1,"hasta":2,"titulo":"  Oficio DAF-123-2026 sobre compra de equipo ","tipoDocumental":"ofi","fechaDocumento":"2026-03-14",
               "remitente":"Dirección Administrativa","asunto":"Solicita compra.","palabrasClave":"compra, equipo","confianza":0.93,"motivo":"Membrete nuevo"},
              {"desde":3,"hasta":5,"titulo":"Acta 12","tipoDocumental":"INVENTADO","fechaDocumento":"2099-01-01","confianza":"0.4"}
            ]}
            """)!.AsObject();
        var docs = SeparadorDocumentos.Interpretar(j, 5, null, Tipos, Hoy);
        Assert.Equal(2, docs.Count);
        var a = docs[0];
        Assert.Equal((1, 2, "Oficio DAF-123-2026 sobre compra de equipo", "OFI"), (a.Desde, a.Hasta, a.Titulo, a.TipoDocumental));
        Assert.Equal(new DateOnly(2026, 3, 14), a.Fecha);
        Assert.Equal(0.93, a.Confianza);
        Assert.Equal("Membrete nuevo", a.Nota);
        // Tipo que no existe y fecha futura se descartan; la confianza en texto se lee.
        var b = docs[1];
        Assert.Equal((3, 5), (b.Desde, b.Hasta));
        Assert.Null(b.TipoDocumental);
        Assert.Null(b.Fecha);
        Assert.Equal(0.4, b.Confianza);
    }

    [Fact]
    public void Si_la_ia_separa_mal_queda_un_solo_documento_para_revisar()
    {
        var j = JsonNode.Parse("""{"documentos":[{"desde":1,"hasta":2,"titulo":"A"},{"desde":4,"hasta":6,"titulo":"B"}]}""")!.AsObject();
        var d = Assert.Single(SeparadorDocumentos.Interpretar(j, 6, null, Tipos, Hoy));
        Assert.Equal((1, 6, "A"), (d.Desde, d.Hasta, d.Titulo));
        Assert.True(d.Confianza <= 0.3);
        Assert.Contains("revise", d.Nota);
    }

    [Fact]
    public void Con_tramos_fijos_la_ia_solo_describe()
    {
        var j = JsonNode.Parse("""{"documentos":[{"desde":9,"hasta":9,"titulo":"Primero"}]}""")!.AsObject();
        var docs = SeparadorDocumentos.Interpretar(j, 6, [new Tramo(1, 3), new Tramo(4, 6)], Tipos, Hoy);
        Assert.Equal([(1, 3, "Primero"), (4, 6, (string?)null)], docs.Select(d => (d.Desde, d.Hasta, d.Titulo)));
    }

    [Fact]
    public void El_pdf_se_divide_por_tramos_y_conserva_el_texto()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var pdf = Document.Create(d =>
        {
            foreach (var t in Textos)
                d.Page(p => { p.Size(PageSizes.Letter); p.Content().Text(t); });
        }).GeneratePdf();
        Assert.Equal(4, PdfEscaneo.Paginas(pdf));
        Assert.Equal("Acta de la sesion", PdfEscaneo.TextoPorPagina(pdf)[2]);

        var partes = PdfEscaneo.Dividir(pdf, [(1, 2), (3, 3), (4, 4)]);
        Assert.Equal([2, 1, 1], partes.Select(PdfEscaneo.Paginas));
        Assert.Equal(["Oficio uno", "Anexo del oficio uno"], PdfEscaneo.TextoPorPagina(partes[0]));
        Assert.Equal("Factura 77", PdfEscaneo.TextoPorPagina(partes[2])[0]);
        // Un solo tramo que cubre todo devuelve el original, sin rearmarlo.
        Assert.Same(pdf, Assert.Single(PdfEscaneo.Dividir(pdf, [(1, 4)])));
    }
}
