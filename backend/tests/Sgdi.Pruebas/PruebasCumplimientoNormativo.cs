using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Api.Funciones;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Pruebas;

/// <summary>Piezas del plan de cumplimiento normativo: PDF accesibles, datos abiertos, captura de correo y urgencias.</summary>
public sealed class PruebasCumplimientoNormativo
{
    [Fact]
    public void El_documento_generado_es_PDF_UA_y_PDF_A_etiquetado_en_espanol()
    {
        var pdf = GeneradorPdf.Generar(new DatosPdf("Empresa de prueba", null, "#1D2958", "Oficio de prueba", "OFI-0001-2026", "Oficio", "Persona", "Asunto",
            "<p>Primer párrafo.</p><p>Segundo párrafo.</p>", DateTimeOffset.UtcNow, "America/Costa_Rica", false, [], null));
        var texto = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF", texto);
        Assert.Contains("/StructTreeRoot", texto);
        Assert.Contains("/MarkInfo", texto);
        Assert.Contains("es-CR", texto);
        Assert.Contains("pdfuaid", texto);
        Assert.Contains("pdfaid", texto);
    }

    [Theory]
    [InlineData("Notificación de recurso de amparo 26-001234-0007-CO", null, true)]
    [InlineData("Consulta", "La Contraloría General de la República solicita en un plazo de 48 horas…", true)]
    [InlineData("URGENTE: firma del contrato", null, true)]
    [InlineData("Invitación al taller", "Le recordamos que no es urgente confirmar.", false)]
    [InlineData("Boletín mensual", "Noticias del juzgado de la comunidad", false)]
    public void Clasifica_la_urgencia_por_el_asunto_y_el_texto(string asunto, string? texto, bool urgente)
    {
        var (u, motivo) = ClasificadorUrgencia.Evaluar(asunto, texto);
        Assert.Equal(urgente, u);
        Assert.Equal(urgente, motivo is not null);
    }

    [Theory]
    [InlineData(null, "cualquiera@dominio.com", true)]
    [InlineData("poder-judicial.go.cr, cgr.go.cr", "notifica@poder-judicial.go.cr", true)]
    [InlineData("poder-judicial.go.cr", "x@sub.poder-judicial.go.cr", true)]
    [InlineData("poder-judicial.go.cr", "x@falso-poder-judicial.go.cr", false)]
    [InlineData("persona@correo.com", "otra@correo.com", false)]
    [InlineData("cgr.go.cr", null, false)]
    public void Filtra_los_remitentes_del_buzon(string? lista, string? correo, bool esperado)
        => Assert.Equal(esperado, BuzonesCapturaApi.RemitentePermitido(lista, correo));

    [Fact]
    public void El_CSV_de_datos_abiertos_lleva_BOM_y_neutraliza_formulas()
    {
        var csv = DatosAbiertosApi.Csv(["a", "b"], [["=HYPERLINK(\"x\")", "texto, con coma"], [null, 5]]);
        Assert.Equal([0xEF, 0xBB, 0xBF], csv[..3]);
        var s = Encoding.UTF8.GetString(csv[3..]);
        Assert.DoesNotContain("\n=HYPERLINK", s);
        Assert.Contains("'=HYPERLINK", s);
        Assert.Contains("\"texto, con coma\"", s);
    }

    private sealed class Folios(int porTomo) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(clave == ClavesParametro.FoliosPorTomo ? porTomo : porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    [Fact]
    public async Task Los_tomos_se_cortan_por_folios_sin_partir_un_documento()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var exp = new Expediente { Codigo = "EXP-2026-0001", Titulo = "Licitación" };
        db.Expedientes.Add(exp);
        int[] paginas = [80, 90, 50, 120, 10];
        for (var i = 0; i < paginas.Length; i++)
        {
            var d = new Documento { Codigo = $"DOC-{i + 1}", Titulo = $"Documento {i + 1}", TipoDocumental = "OFI", ExpedienteId = exp.Id, Folio = i + 1 };
            d.Versiones.Add(new VersionDocumento { DocumentoId = d.Id, Numero = 1, NombreArchivo = "a.pdf", TipoContenido = "application/pdf", HuellaSha256 = new string('a', 64),
                Proveedor = "Local", Ubicacion = "x", DekEnvuelta = "x", KekId = "x", Paginas = paginas[i] });
            db.Documentos.Add(d);
        }
        await db.SaveChangesAsync();

        var tomos = await TomosExpediente.CalcularAsync(db, new Folios(200), exp.Id, default);

        // 80+90 = 170 (el 50 lo pasaría de 200) · 50+120+10 = 180.
        Assert.Equal(2, tomos.Count);
        Assert.Equal((1, 170, 2), (tomos[0].FolioDesde, tomos[0].FolioHasta, tomos[0].Documentos));
        Assert.Equal((171, 350, 3), (tomos[1].FolioDesde, tomos[1].FolioHasta, tomos[1].Documentos));
        Assert.Equal("DOC-3", tomos[1].PrimerDocumento);
    }
}
