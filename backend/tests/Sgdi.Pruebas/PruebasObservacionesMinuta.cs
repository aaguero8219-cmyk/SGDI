using System.Net;
using Sgdi.Infraestructura.Oficina;

namespace Sgdi.Pruebas;

/// <summary>Observaciones de los participantes al cuerpo de la minuta: ubicar el párrafo y aplicar el cambio aprobado.</summary>
public class PruebasObservacionesMinuta
{
    private const string Cuerpo = "<h3>Acuerdos</h3><ol><li>Entregar el módulo de proveedores.</li><li>Enviar el oficio el viernes.</li></ol>"
        + "<p>Primer párrafo con <b>negrita</b>.</p><p>Segundo<br>con salto.</p>"
        + "<table><tr><th>Nombre</th><th>Asistencia</th></tr><tr><td>José Chaves</td><td>Presente</td></tr></table>";

    private static List<string> Textos(string? html) => BloquesCuerpo.Listar(html).Select(b => b.Texto).ToList();

    [Fact]
    public void Lista_los_parrafos_puntos_y_celdas_en_orden()
    {
        var b = BloquesCuerpo.Listar(Cuerpo);
        Assert.Equal(["h3", "li", "li", "p", "p", "th", "th", "td", "td"], b.Select(x => x.Etiqueta));
        Assert.Equal("Primer párrafo con negrita.", b[3].Texto);
        Assert.Equal("Segundo\ncon salto.", b[4].Texto);
        // Un punto de lista con párrafo adentro cuenta una sola vez (el párrafo).
        Assert.Single(BloquesCuerpo.Listar("<ul><li><p>Uno</p></li></ul>"));
    }

    [Fact]
    public void El_cambio_reescribe_el_parrafo_y_las_lineas_nuevas_son_parrafos()
    {
        var r = BloquesCuerpo.Aplicar(Cuerpo, "Cambio", 3, "Primer párrafo con negrita.", "Primer párrafo corregido.\nY otro más.");
        Assert.Null(r.Error);
        var t = Textos(r.Html);
        Assert.Equal("Primer párrafo corregido.", t[3]);
        Assert.Equal("Y otro más.", t[4]);
        Assert.Equal("Segundo\ncon salto.", t[5]);
    }

    [Fact]
    public void Agregar_despues_de_un_punto_crea_otro_punto_de_la_lista()
    {
        var r = BloquesCuerpo.Aplicar(Cuerpo, "Agregar", 2, "Enviar el oficio el viernes.", "Convocar a la próxima reunión.");
        Assert.Null(r.Error);
        Assert.Contains("<li>Enviar el oficio el viernes.</li><li>Convocar a la próxima reunión.</li>", r.Html);
    }

    [Fact]
    public void Quitar_el_ultimo_punto_quita_la_lista_vacia_y_en_una_celda_la_vacia()
    {
        var html = "<ul><li>Único</li></ul><p>Fin</p>";
        var r = BloquesCuerpo.Aplicar(html, "Eliminar", 0, "Único", null);
        Assert.Equal("<p>Fin</p>", r.Html);
        var c = BloquesCuerpo.Aplicar(Cuerpo, "Eliminar", 8, "Presente", null);
        Assert.Contains("<td>José Chaves</td><td></td>", c.Html);
    }

    [Fact]
    public void Si_el_cuerpo_cambio_ubica_el_parrafo_por_su_texto()
    {
        // Se agregó un párrafo al inicio: la posición guardada ya no coincide, pero el texto sí.
        var movido = "<p>Nuevo inicio.</p>" + Cuerpo;
        var r = BloquesCuerpo.Aplicar(movido, "Cambio", 1, "Entregar el módulo de proveedores.", "Entregar el módulo de proveedores el 15 de febrero.");
        Assert.Null(r.Error);
        Assert.Contains("<li>Entregar el módulo de proveedores el 15 de febrero.</li>", r.Html);
    }

    [Fact]
    public void Si_el_parrafo_ya_no_existe_avisa_conflicto_sin_tocar_nada()
    {
        var r = BloquesCuerpo.Aplicar(Cuerpo, "Cambio", 3, "Un texto que ya no está.", "Otro.");
        Assert.Null(r.Html);
        Assert.True(r.Conflicto);
    }

    [Fact]
    public void El_texto_propuesto_se_escapa_y_sobrevive_la_depuracion()
    {
        var r = BloquesCuerpo.Aplicar(Cuerpo, "Cambio", 3, "Primer párrafo con negrita.", "Texto <script>alert(1)</script> & más");
        var html = CuerpoHtml.Depurar(r.Html);
        Assert.DoesNotContain("<script", html);
        Assert.Contains("Texto <script>alert(1)</script> & más", WebUtility.HtmlDecode(html));
    }

    [Fact]
    public void En_una_tabla_no_se_agregan_parrafos()
    {
        var r = BloquesCuerpo.Aplicar(Cuerpo, "Agregar", 7, "José Chaves", "Otra persona");
        Assert.Null(r.Html);
        Assert.False(r.Conflicto);
    }
}
