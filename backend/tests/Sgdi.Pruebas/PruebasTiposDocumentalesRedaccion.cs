using Sgdi.Api.Funciones;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Produccion;

namespace Sgdi.Pruebas;

/// <summary>Redacción con los datos del tipo documental: un solo juego de datos propios, el título opcional y lo que falta.</summary>
public sealed class PruebasTiposDocumentalesRedaccion
{
    private static CampoTipoDocumental Campo(string clave, string etiqueta, TipoCampoDocumental tipo, bool obligatorio = false, string? opciones = null, bool activo = true)
        => new() { TipoDocumental = "FAC", Clave = clave, Etiqueta = etiqueta, Tipo = tipo, Obligatorio = obligatorio, Opciones = opciones, Activo = activo };

    [Fact]
    public void Une_los_datos_del_tipo_con_los_de_la_plantilla_sin_repetir_variables()
    {
        var delTipo = new[]
        {
            Campo("numero_factura", "Número de factura", TipoCampoDocumental.Texto, obligatorio: true),
            Campo("monto", "Monto", TipoCampoDocumental.Numero),
            Campo("pagada", "Pagada", TipoCampoDocumental.SiNo),
            Campo("moneda", "Moneda", TipoCampoDocumental.Lista, opciones: "Colones\nDólares"),
            Campo("viejo", "Viejo", TipoCampoDocumental.Texto, activo: false),
        };
        List<CampoPlantilla> propios = [new("monto", "Monto (plantilla)", "Texto", false), new("observacion", "Observación", "TextoLargo", false)];

        var r = RedaccionFormulario.Unir(delTipo, propios);

        Assert.Equal(["numero_factura", "monto", "pagada", "moneda", "observacion"], r.Select(c => c.Clave));
        Assert.True(r[0].Obligatorio);
        Assert.Equal("Numero", r[1].Tipo);
        Assert.Equal("Monto", r[1].Etiqueta);
        Assert.Equal(["Sí", "No"], r[2].Opciones);
        Assert.Equal(["Colones", "Dólares"], r[3].Opciones);
    }

    [Fact]
    public void Lo_llenado_al_redactar_se_guarda_como_dato_del_tipo()
    {
        var delTipo = new[] { Campo("pagada", "Pagada", TipoCampoDocumental.SiNo), Campo("monto", "Monto", TipoCampoDocumental.Numero) };
        var defs = RedaccionFormulario.Unir(delTipo, []);
        var (valores, error) = RedaccionFormulario.ValidarValores(defs, new Dictionary<string, string?> { ["pagada"] = "Sí", ["monto"] = "1500.5" });
        Assert.Null(error);

        var (metadatos, errores) = MetadatosApi.Normalizar(delTipo, valores, estricto: false);

        Assert.Empty(errores);
        Assert.Contains(metadatos, m => m.Clave == "pagada" && m.Valor == "si");
        Assert.Contains(metadatos, m => m.Clave == "monto" && m.Numero == 1500.5m);
    }

    [Fact]
    public void Sin_titulo_ni_asunto_falta_el_titulo()
    {
        var vacio = new Dictionary<string, string?>();
        Assert.Equal(["Título o asunto", "Cuerpo del documento"], RedaccionFormulario.Faltantes([], vacio, "", ""));
        Assert.Equal(["Cuerpo del documento"], RedaccionFormulario.Faltantes([], vacio, "", "Informe mensual"));
        Assert.Equal(["Cuerpo del documento"], RedaccionFormulario.Faltantes([], vacio, ""));
    }

    [Fact]
    public void Los_datos_que_el_diseno_no_ubica_van_al_inicio_del_cuerpo()
    {
        var defs = RedaccionFormulario.Unir([Campo("ambito", "Ámbito", TipoCampoDocumental.Texto), Campo("monto", "Monto <MN>", TipoCampoDocumental.Texto)], []);
        var valores = new Dictionary<string, string?> { ["ambito"] = "Internacional", ["monto"] = "5 & 6" };

        var html = RedaccionFormulario.SinUbicar(defs, valores, new HashSet<string>(["ambito"], StringComparer.OrdinalIgnoreCase));

        Assert.Equal("<p><strong>Monto &lt;MN&gt;:</strong> 5 &amp; 6</p>", html);
        Assert.Equal("", RedaccionFormulario.SinUbicar(defs, new Dictionary<string, string?>(), new HashSet<string>()));
    }

    [Fact]
    public void El_filtro_por_dato_del_tipo_respeta_el_tipo_de_dato()
    {
        var monto = Campo("monto", "Monto", TipoCampoDocumental.Numero);
        var pagada = Campo("pagada", "Pagada", TipoCampoDocumental.SiNo);
        var vals = new List<ValorMetadato>
        {
            new() { DocumentoId = Guid.NewGuid(), Clave = "monto", Valor = "100", Numero = 100m },
            new() { DocumentoId = Guid.NewGuid(), Clave = "monto", Valor = "2500", Numero = 2500m },
            new() { DocumentoId = Guid.NewGuid(), Clave = "pagada", Valor = "si" },
            new() { DocumentoId = Guid.NewGuid(), Clave = "pagada", Valor = "no" },
        }.AsQueryable();

        Assert.Equal([2500m], MetadatosApi.FiltrarValores(vals.Where(v => v.Clave == "monto"), monto, null, "1000", null).Select(v => v.Numero!.Value));
        Assert.Equal([100m], MetadatosApi.FiltrarValores(vals.Where(v => v.Clave == "monto"), monto, null, null, "1000").Select(v => v.Numero!.Value));
        Assert.Single(MetadatosApi.FiltrarValores(vals.Where(v => v.Clave == "pagada"), pagada, "si", null, null));
    }
}
