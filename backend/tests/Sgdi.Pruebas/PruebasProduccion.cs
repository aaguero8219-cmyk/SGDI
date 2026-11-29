using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Pruebas;

public sealed class PruebasProduccion
{
    private static IProveedorSello Sello(params (string Id, string Clave)[] claves)
    {
        var datos = new Dictionary<string, string?> { ["Firma:Claves:Activa"] = claves[^1].Id };
        foreach (var (id, clave) in claves) datos[$"Firma:Claves:Lista:{id}"] = clave;
        return new SelloEcdsaConfigurado(new ConfigurationBuilder().AddInMemoryCollection(datos).Build());
    }

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static SolicitudFirma Solicitud(string huella = "abc123") => new(
        new Documento { Codigo = "DOC-2026-000001", Titulo = "t", TipoDocumental = "OFI" }, 1, huella,
        new Usuario { NombreUsuario = "ana", NombreCompleto = "Ana Mora", Correo = "a@e.local", Cargo = "Jefa" }, "Firma", "TOTP", "127.0.0.1");

    [Fact]
    public void La_firma_se_verifica_y_detecta_cualquier_alteracion()
    {
        var s = new ServicioFirma(Db(), Sello(("k1", SelloEcdsaConfigurado.NuevaClave())), TimeProvider.System);
        var f = s.Firmar(Solicitud(), "ABCD-EFGH-JKLM");
        Assert.True(s.Valida(f, "DOC-2026-000001"));
        Assert.False(s.Valida(f, "DOC-2026-000002"));
        f.HuellaSha256 = "otra";
        Assert.False(s.Valida(f, "DOC-2026-000001"));
    }

    [Fact]
    public void Rotar_la_clave_no_invalida_firmas_anteriores()
    {
        var vieja = SelloEcdsaConfigurado.NuevaClave();
        var antes = new ServicioFirma(Db(), Sello(("k1", vieja)), TimeProvider.System);
        var f = antes.Firmar(Solicitud(), "ABCD-EFGH-JKLM");
        var despues = new ServicioFirma(Db(), Sello(("k1", vieja), ("k2", SelloEcdsaConfigurado.NuevaClave())), TimeProvider.System);
        Assert.True(despues.Valida(f, "DOC-2026-000001"));
        Assert.Equal("k2", despues.Firmar(Solicitud(), "ZZZZ-YYYY-XXXX").ClaveId);
    }

    [Fact]
    public void Sin_la_clave_la_firma_no_se_puede_validar()
    {
        var f = new ServicioFirma(Db(), Sello(("k1", SelloEcdsaConfigurado.NuevaClave())), TimeProvider.System).Firmar(Solicitud(), "ABCD-EFGH-JKLM");
        Assert.False(new ServicioFirma(Db(), Sello(("k1", SelloEcdsaConfigurado.NuevaClave())), TimeProvider.System).Valida(f, "DOC-2026-000001"));
    }

    [Fact]
    public void Una_clave_corrupta_falla_al_iniciar_con_mensaje_claro()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Sello(("k1", "no-es-base64-valido")));
        Assert.Contains("k1", ex.Message);
    }

    [Fact]
    public async Task Los_codigos_de_verificacion_son_legibles_y_unicos()
    {
        var s = new ServicioFirma(Db(), Sello(("k1", SelloEcdsaConfigurado.NuevaClave())), TimeProvider.System);
        var codigos = new HashSet<string>();
        for (var i = 0; i < 200; i++) codigos.Add(await s.NuevoCodigoAsync(CancellationToken.None));
        Assert.Equal(200, codigos.Count);
        Assert.All(codigos, c => Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", c));
    }

    [Fact]
    public void Las_variables_conocidas_se_reemplazan_y_las_demas_quedan_pendientes()
    {
        var t = VariablesPlantilla.Aplicar("Hola {{ destinatario }}, {{fecha}} y {{otra}}", new Dictionary<string, string?> { ["destinatario"] = "Ana", ["fecha"] = null });
        Assert.Equal("Hola Ana, {{fecha}} y {{otra}}", t);
        Assert.Equal(["fecha", "otra"], VariablesPlantilla.Pendientes(t));
    }

    [Fact]
    public void Genera_un_pdf_valido_con_firma_y_como_borrador()
    {
        var datos = new DatosPdf("Empresa", "Lema", "#1e4fd8", "Título", "DOC-2026-000001", "Oficio", "Ana", "Asunto",
            "Párrafo con **negrita**.\n\n- uno\n- dos\n\nCierre.", DateTimeOffset.UtcNow, "America/Costa_Rica", false,
            [new FirmaEnPdf("Ana Mora", "Jefa", "Firma", DateTimeOffset.UtcNow, "ABCD-EFGH-JKLM")], "https://empresa.local/verificar");
        var pdf = GeneradorPdf.Generar(datos);
        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        var texto = Extraer(pdf);
        Assert.Contains("ABCD-EFGH-JKLM", texto);
        Assert.Contains("negrita", texto);
        Assert.Contains("BORRADOR", Extraer(GeneradorPdf.Generar(datos with { EsBorrador = true, Firmas = [] })));
    }

    private static string Extraer(byte[] pdf)
    {
        using var d = UglyToad.PdfPig.PdfDocument.Open(pdf);
        return string.Join("\n", d.GetPages().Select(p => p.Text));
    }

    private static readonly HerramientasOcr SinOcr = new(null, null, 0);

    [Fact]
    public async Task Extrae_texto_de_word_y_de_texto_plano()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            var e = zip.CreateEntry("word/document.xml");
            await using var s = e.Open();
            await s.WriteAsync(Encoding.UTF8.GetBytes("""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Contrato de arrendamiento</w:t></w:r></w:p><w:p><w:r><w:t>Cláusula segunda</w:t></w:r></w:p></w:body></w:document>"""));
        }
        var docx = await Extraccion.ExtraerAsync(ms.ToArray(), "contrato.docx", SinOcr, false, CancellationToken.None);
        Assert.Contains("Contrato de arrendamiento", docx.Texto);
        Assert.Contains("Cláusula segunda", docx.Texto);

        var txt = await Extraccion.ExtraerAsync(Encoding.Latin1.GetBytes("Año fiscal"), "nota.txt", SinOcr, false, CancellationToken.None);
        Assert.Equal("Año fiscal", txt.Texto);

        var img = await Extraccion.ExtraerAsync([1, 2, 3], "escaneo.png", SinOcr, true, CancellationToken.None);
        Assert.Null(img.Texto);
        Assert.Contains("Tesseract", img.Detalle);
    }
}
