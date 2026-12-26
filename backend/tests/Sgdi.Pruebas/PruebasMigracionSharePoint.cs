using Sgdi.Api.Funciones;
using Sgdi.Infraestructura.Integraciones;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>Migración desde SharePoint: dirección del sitio y paquete que se arma a partir del inventario.</summary>
public sealed class PruebasMigracionSharePoint
{
    private static readonly Dictionary<string, string> SinCampos = [];

    [Theory]
    [InlineData("https://empresa.sharepoint.com/sites/Expedientes", "empresa.sharepoint.com:/sites/Expedientes:")]
    [InlineData("https://empresa.sharepoint.com/sites/Expedientes/Documentos%20compartidos/Forms/AllItems.aspx", "empresa.sharepoint.com:/sites/Expedientes:")]
    [InlineData("https://empresa.sharepoint.com/teams/Archivo%20Central", "empresa.sharepoint.com:/teams/Archivo%20Central:")]
    [InlineData("https://empresa.sharepoint.com/", "empresa.sharepoint.com")]
    [InlineData("http://empresa.sharepoint.com/sites/X", null)]
    [InlineData("no es una dirección", null)]
    public void Direccion_del_sitio_a_ruta_de_Graph(string direccion, string? esperado) =>
        Assert.Equal(esperado, ProbadorIntegraciones.RutaSitioGraph(direccion));

    private static ArchivoSp A(string id, string nombre, string fecha, string modificado, string sub = "", string? correo = null, Dictionary<string, string>? campos = null) =>
        new(id, nombre, sub, 1000, DateTimeOffset.Parse(fecha), DateTimeOffset.Parse(modificado), "Autor", correo, campos ?? SinCampos);

    private static InventarioSp Inventario() => new(Guid.NewGuid(), "sitio", "drive", "Expedientes", "", 1,
    [
        new CarpetaSp("C1", "Contratación 2023-001", "Contratación 2023-001", DateTimeOffset.Parse("2023-01-01T00:00:00Z"),
        [
            A("F2", "Oferta; empresa \"B\".pdf", "2023-02-10T15:00:00Z", "2023-02-11T15:00:00Z", "Ofertas", "ana@empresa.cr"),
            A("F1", "Cartel.docx", "2023-01-05T05:00:00Z", "2023-03-30T20:00:00Z", campos: new() { ["TipoDoc"] = "Oficio", ["FechaDoc"] = "2022-12-20" }),
        ]),
        new CarpetaSp("C2", "Excluida", "Excluida", DateTimeOffset.Parse("2023-01-01T00:00:00Z"), [A("F3", "x.pdf", "2023-01-01T00:00:00Z", "2023-01-01T00:00:00Z")]),
    ], [new ColumnaSp("TipoDoc", "Tipo"), new ColumnaSp("FechaDoc", "Fecha")], true, 0, Guid.NewGuid(), DateTimeOffset.UtcNow);

    private static MigracionSharePoint.Plan Plan(InventarioSp inv) => MigracionSharePoint.Planificar(inv,
        new MapeoSp(inv.Id, new DefectoSp("SER-01", "int", null, null, "DOC", "cerrado"),
            [new CarpetaMapeoSp("C2", false, null, null, null, null), new CarpetaMapeoSp("C1", true, "Licitación 2023-001", null, null, "CON")],
            true, "TipoDoc", "FechaDoc", null),
        "UNI", "jefa", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Oficio"] = "OFI", ["OFI"] = "OFI", ["DOC"] = "DOC" },
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["ana@empresa.cr"] = "ana.rojas" });

    [Fact]
    public void Carpetas_excluidas_y_valores_propios_de_cada_carpeta()
    {
        var p = Plan(Inventario());
        var c = Assert.Single(p.Carpetas);
        Assert.Equal("SP-C1", c.Ref);
        Assert.Equal("Licitación 2023-001", c.Titulo);
        Assert.Equal("CON", c.Nivel);
        Assert.Equal("SER-01", c.Serie);
        Assert.True(c.Cerrado);
    }

    [Fact]
    public void Paquete_con_referencias_estables_fechas_tipos_y_subcarpetas()
    {
        var p = Plan(Inventario());
        var entradas = new Dictionary<string, IReadOnlyList<string>>
        {
            ["F1"] = ["archivos/F1/1/Cartel.docx", "archivos/F1/2/Cartel.docx"],
            ["F2"] = ["archivos/F2/1/Oferta; empresa \"B\".pdf"],
        };
        var (exp, docs) = MigracionSharePoint.Csvs(p, entradas);
        var filasExp = Csv.Leer(new StringReader(exp));
        var e = Assert.Single(filasExp);
        Assert.Equal("SP-C1", e["referencia"]);
        Assert.Equal("cerrado", e["estado"]);
        Assert.Equal("2022-12-20", e["fecha_apertura"]);   // la fecha más antigua (de la columna propia)
        Assert.Equal("2023-03-30", e["fecha_cierre"]);     // la última modificación, en hora de Costa Rica
        Assert.Equal("UNI", e["unidad"]);
        Assert.Equal("jefa", e["responsable"]);

        var filas = Csv.Leer(new StringReader(docs)).ToDictionary(f => f["referencia"]);
        Assert.Equal(2, filas.Count);
        var cartel = filas["SP-F1"];
        Assert.Equal("SP-C1", cartel["expediente"]);
        Assert.Equal("Cartel", cartel["titulo"]);
        Assert.Equal("OFI", cartel["tipo"]);               // el nombre del catálogo se traduce a su código
        Assert.Equal("2022-12-20", cartel["fecha"]);
        Assert.Equal("archivos/F1/1/Cartel.docx|archivos/F1/2/Cartel.docx", cartel["archivos"]);
        Assert.Equal("CON", cartel["nivel"]);
        Assert.Equal("", cartel["creado_por"]);

        var oferta = filas["SP-F2"];
        Assert.Equal("Oferta; empresa \"B\"", oferta["titulo"]);   // el separador y las comillas sobreviven
        Assert.Equal("Carpeta: Ofertas", oferta["asunto"]);
        Assert.Equal("DOC", oferta["tipo"]);                        // sin columna: el tipo por defecto
        Assert.Equal("2023-02-10", oferta["fecha"]);
        Assert.Equal("ana.rojas", oferta["creado_por"]);            // el autor se reconoce por su correo
    }

    [Fact]
    public void Archivo_rechazado_no_entra_al_paquete()
    {
        var p = Plan(Inventario());
        var (_, docs) = MigracionSharePoint.Csvs(p, new Dictionary<string, IReadOnlyList<string>> { ["F2"] = ["archivos/F2/1/x.pdf"] });
        Assert.Equal("SP-F2", Assert.Single(Csv.Leer(new StringReader(docs)))["referencia"]);
    }

    [Fact]
    public void La_entrada_conserva_el_nombre_original_sin_caracteres_peligrosos() =>
        Assert.Equal("archivos/ABC/3/a_b.pdf", MigracionSharePoint.Entrada(A("ABC", "a|b.pdf", "2024-01-01T00:00:00Z", "2024-01-01T00:00:00Z"), 3));
}
