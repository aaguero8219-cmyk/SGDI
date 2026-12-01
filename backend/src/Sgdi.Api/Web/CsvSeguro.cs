namespace Sgdi.Api.Web;

/// <summary>
/// Celda CSV segura para abrir en Excel: entre comillas si hace falta y con apóstrofo delante cuando el valor empieza
/// con un carácter que la hoja interpreta como fórmula (= + - @ tabulador o retorno), para evitar la inyección de fórmulas.
/// </summary>
public static class CsvSeguro
{
    public static string Celda(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.Contains(';') || v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
    }
}
