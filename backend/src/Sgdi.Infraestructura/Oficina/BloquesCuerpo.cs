using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace Sgdi.Infraestructura.Oficina;

/// <summary>
/// Párrafos de un cuerpo con formato a los que se les puede proponer un cambio: cada párrafo, título, punto de lista o celda que no
/// contiene otro de ellos, en el orden del documento. La pantalla los numera igual (mismo selector), y al aplicar un cambio se ubica
/// el párrafo por su posición y, si el cuerpo cambió desde entonces, por su texto.
/// </summary>
public static partial class BloquesCuerpo
{
    /// <summary>El mismo selector usa la pantalla de revisión de la minuta: no cambiar uno sin el otro.</summary>
    public const string Selector = "p,h1,h2,h3,h4,li,td,th,blockquote,div";
    public const int MaximoTexto = 8000;
    private static readonly HtmlParser Analizador = new();

    public sealed record Bloque(int Indice, string Etiqueta, string Texto);

    public sealed record Resultado(string? Html, string? Error, bool Conflicto = false);

    public static IReadOnlyList<Bloque> Listar(string? html)
    {
        var doc = Analizador.ParseDocument($"<!DOCTYPE html><html><body>{html}</body></html>");
        return Elementos(doc).Select((e, i) => new Bloque(i, e.LocalName, Texto(e))).ToList();
    }

    /// <summary>Texto visible del párrafo: los saltos de línea se conservan y los espacios repetidos se juntan.</summary>
    public static string Texto(IElement e)
    {
        var sb = new StringBuilder();
        void Recorrer(INode n)
        {
            foreach (var h in n.ChildNodes)
            {
                if (h is IElement el && el.LocalName == "br") sb.Append('\n');
                else if (h.NodeType == NodeType.Text) sb.Append(h.TextContent);
                else Recorrer(h);
            }
        }
        Recorrer(e);
        var lineas = sb.ToString().Replace("\r", "").Split('\n').Select(l => Espacios().Replace(l, " ").Trim());
        return string.Join("\n", lineas).Trim();
    }

    /// <summary>
    /// Actualiza en el cuerpo los datos generados de la minuta sin tocar lo demás: la tabla cuyo encabezado coincide con
    /// <paramref name="encabezados"/> se reemplaza por <paramref name="tablaNueva"/> (o se quita si viene vacía) y el párrafo que empieza
    /// con <paramref name="prefijoDatos"/> se reemplaza por <paramref name="datosNuevos"/>. Si falta la tabla, se inserta después de ese
    /// párrafo. Devuelve null si no encontró dónde ponerla.
    /// </summary>
    public static string? ActualizarDatosMinuta(string? html, string[] encabezados, string tablaNueva, string prefijoDatos, string datosNuevos)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var doc = Analizador.ParseDocument($"<!DOCTYPE html><html><body>{html}</body></html>");
        var cuerpo = doc.Body!;
        var esperado = encabezados.Select(Normalizar).ToList();
        var tabla = cuerpo.QuerySelectorAll("table").FirstOrDefault(t =>
            t.QuerySelector("tr") is { } fila && fila.Children.Select(c => Normalizar(Texto(c))).SequenceEqual(esperado));
        var datos = cuerpo.QuerySelectorAll("p").FirstOrDefault(x => Normalizar(Texto(x)).StartsWith(prefijoDatos, StringComparison.Ordinal));
        if (tabla is null && datos is null) return null;
        if (datos is not null && datosNuevos.Length > 0) datos = Reemplazar(doc, datos, datosNuevos) ?? datos;
        if (tabla is not null)
        {
            if (tablaNueva.Length == 0) tabla.Remove();
            else Reemplazar(doc, tabla, tablaNueva);
        }
        else if (tablaNueva.Length > 0 && datos is not null)
        {
            var nuevo = Fragmento(doc, tablaNueva);
            var referencia = datos.NextSibling;
            foreach (var n in nuevo) datos.Parent!.InsertBefore(n, referencia);
        }
        else if (tablaNueva.Length > 0) return null;
        return cuerpo.InnerHtml;
    }

    private static List<INode> Fragmento(IDocument doc, string html)
    {
        var contenedor = doc.CreateElement("div");
        contenedor.InnerHtml = html;
        return contenedor.ChildNodes.ToList();
    }

    /// <summary>Reemplaza el elemento por el HTML dado; devuelve el primer elemento nuevo.</summary>
    private static IElement? Reemplazar(IDocument doc, IElement viejo, string html)
    {
        var nuevos = Fragmento(doc, html);
        foreach (var n in nuevos) viejo.Parent!.InsertBefore(n, viejo);
        viejo.Remove();
        return nuevos.OfType<IElement>().FirstOrDefault();
    }

    /// <summary>Para comparar: sin diferencias de espacios ni de saltos de línea.</summary>
    public static string Normalizar(string? texto) => Espacios().Replace(texto ?? "", " ").Trim();

    /// <summary>Aplica un cambio propuesto: reescribir, agregar después o quitar el párrafo.</summary>
    public static Resultado Aplicar(string? html, string tipo, int indice, string original, string? nuevo)
    {
        var doc = Analizador.ParseDocument($"<!DOCTYPE html><html><body>{html}</body></html>");
        var lista = Elementos(doc);
        var buscado = Normalizar(original);
        IElement? e = indice >= 0 && indice < lista.Count && Normalizar(Texto(lista[indice])) == buscado ? lista[indice] : null;
        if (e is null)
        {
            var iguales = lista.Where(x => Normalizar(Texto(x)) == buscado).ToList();
            if (iguales.Count != 1)
                return new(null, "El párrafo cambió desde que se hizo la observación: incorpórela a mano en el cuerpo y márquela como aprobada, o descártela.", true);
            e = iguales[0];
        }
        var lineas = (nuevo ?? "").Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0).ToList();
        var etiqueta = e.LocalName;
        var celda = etiqueta is "td" or "th";
        switch (tipo)
        {
            case "Cambio" when lineas.Count == 0:
            case "Eliminar":
                if (celda) e.TextContent = "";
                else
                {
                    var padre = e.ParentElement;
                    e.Remove();
                    if (etiqueta == "li" && padre is not null && padre.LocalName is "ul" or "ol" && padre.Children.Length == 0) padre.Remove();
                }
                break;
            case "Cambio":
                if (celda)
                {
                    e.InnerHtml = string.Join("<br>", lineas.Select(System.Net.WebUtility.HtmlEncode));
                    break;
                }
                e.TextContent = lineas[0].Trim();
                Insertar(doc, e, etiqueta is "li" ? "li" : etiqueta is "h1" or "h2" or "h3" or "h4" ? "p" : etiqueta, lineas.Skip(1));
                break;
            case "Agregar":
                if (lineas.Count == 0) return new(null, "Escriba el texto que se agrega.");
                if (celda) return new(null, "En una tabla no se agregan párrafos: proponga el cambio de la celda.");
                Insertar(doc, e, etiqueta == "li" ? "li" : "p", lineas);
                break;
            default:
                return new(null, "Esta observación no cambia el texto automáticamente.");
        }
        return new(doc.Body!.InnerHtml, null);
    }

    private static void Insertar(IDocument doc, IElement despuesDe, string etiqueta, IEnumerable<string> lineas)
    {
        var ultimo = despuesDe;
        foreach (var l in lineas)
        {
            var n = doc.CreateElement(etiqueta);
            n.TextContent = l.Trim();
            ultimo.After(n);
            ultimo = n;
        }
    }

    private static List<IElement> Elementos(IDocument doc)
        => doc.Body!.QuerySelectorAll(Selector).Where(e => e.QuerySelector(Selector) is null).ToList();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();
}
