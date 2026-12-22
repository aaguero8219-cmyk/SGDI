using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

/// <summary>El acta en Word: mismo texto que el PDF; la marca de borrador y la nota de corrección se agregan al convertir.</summary>
public sealed class PruebasActaWord
{
    private static DatosActa Datos(string? nota = null)
    {
        var s = new SesionOrgano
        {
            Numero = "001-2026", Consecutivo = 1, Tipo = TipoSesionOrgano.Ordinaria, Fecha = new DateOnly(2026, 12, 15), HoraInicio = new TimeOnly(14, 5), HoraFin = new TimeOnly(16, 40),
            Modalidad = ModalidadSesion.Presencial, Lugar = "Sala de sesiones", Estado = EstadoSesionOrgano.Finalizada, QuorumRequerido = 3, NotaCorreccion = nota,
        };
        var votacion = new VotacionActa(TipoVotacion.Acuerdo, "Presupuesto", "Aprobar el presupuesto ordinario 2027.", null, 1, "JD-3-001-2026",
            ResultadoVotacion.Aprobada, 3, 0, 0, false, true,
            [new("Ana Mora", SentidoVotoSesion.AFavor, null), new("Luis Soto", SentidoVotoSesion.AFavor, null), new("Eva Ruiz", SentidoVotoSesion.AFavor, null)]);
        return new DatosActa(new MarcaActa("Institución de prueba", "#1e4fd8", "San José"), "Junta Directiva", "JD", s, ModalidadActa.ResumenFiel, 5,
            [new("Ana Mora", "Presidenta", TipoAsistente.Miembro, EstadoAsistencia.Presente, null, ModalidadSesion.Presencial, null, null, null, true)],
            [new(3, "3", "Presupuesto ordinario 2027", null, TipoPuntoSesion.Resolucion, null, EstadoPunto.Conocido, false,
                "Primer párrafo de la deliberación.\nSegundo párrafo.", [new("Ana Mora", "Abrimos la discusión.", null)], [votacion])],
            [new("Ana Mora", "Presidencia"), new("Luis Soto", "Secretaría")], Borrador: true);
    }

    [Fact]
    public void El_word_del_acta_lleva_el_texto_del_acta_y_las_firmas()
    {
        var docx = WordActa.Generar(Datos());
        Assert.True(DocumentoWord.EsDocx(docx));
        var texto = DocumentoWord.Texto(docx);
        Assert.Contains("ARTÍCULO 3. Presupuesto ordinario 2027", texto);
        Assert.Contains("ACUERDO 1. Aprobar el presupuesto ordinario 2027.", texto);
        Assert.Contains("ACUERDO FIRME.", texto);
        Assert.Contains("Segundo párrafo.", texto);
        Assert.Contains("Ana Mora", texto);
        Assert.Contains("Secretaría", texto);
        Assert.Empty(DocumentoWord.Variables(docx));
    }

    [Fact]
    public void El_word_del_acta_numera_los_renglones_y_es_valido()
    {
        using var ms = new MemoryStream(WordActa.Generar(Datos()));
        using var d = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(ms, false);
        var numeracion = d.MainDocumentPart!.Document!.Body!.GetFirstChild<DocumentFormat.OpenXml.Wordprocessing.SectionProperties>()!
            .GetFirstChild<DocumentFormat.OpenXml.Wordprocessing.LineNumberType>();
        Assert.NotNull(numeracion);
        Assert.Equal(DocumentFormat.OpenXml.Wordprocessing.LineNumberRestartValues.Continuous, numeracion!.Restart!.Value);
        var errores = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2019).Validate(d)
            .Select(e => $"{e.Path?.XPath}: {e.Description}").ToList();
        Assert.True(errores.Count == 0, string.Join("\n", errores));
    }

    [Fact]
    public void La_marca_de_borrador_se_agrega_solo_al_convertir()
    {
        var docx = WordActa.Generar(Datos());
        Assert.DoesNotContain(WordActa.MarcaBorrador, DocumentoWord.Texto(docx));
        Assert.StartsWith(WordActa.MarcaBorrador, DocumentoWord.Texto(WordActa.ConMarcaBorrador(docx)));
    }

    [Fact]
    public void La_nota_de_correccion_no_va_en_el_word_y_se_agrega_al_convertir()
    {
        var d = Datos("En el artículo 3 léase «2027».");
        Assert.DoesNotContain("Nota de corrección", DocumentoWord.Texto(WordActa.Generar(d)));
        Assert.Contains(DocumentosActas.TextoActa(d), b => b.Tramos.Any(t => t.Texto.StartsWith("Nota de corrección")));
        var conNota = WordActa.ConNota(WordActa.Generar(d), d.Sesion.NotaCorreccion!);
        Assert.Contains("Nota de corrección: En el artículo 3 léase «2027».", DocumentoWord.Texto(conNota));
    }

    [Theory]
    [InlineData(EstadoActaSesion.SinIniciar, false)]
    [InlineData(EstadoActaSesion.EnRedaccion, true)]
    [InlineData(EstadoActaSesion.EnRevision, true)]
    [InlineData(EstadoActaSesion.Aprobada, false)]
    [InlineData(EstadoActaSesion.Firmada, false)]
    public void El_word_del_acta_se_edita_solo_mientras_es_borrador(EstadoActaSesion estado, bool editable)
        => Assert.Equal(editable, ActaWordApi.Editable(estado));
}
