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
