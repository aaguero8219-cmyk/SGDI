using System.Text.RegularExpressions;
using UglyToad.PdfPig;

namespace Sgdi.Infraestructura.Produccion;

/// <summary>Dato personal encontrado en el texto: categoría, el texto exacto (para buscarlo y tacharlo) y cuántas veces aparece.</summary>
public sealed record DatoPersonal(string Categoria, string Texto, int Apariciones);

/// <summary>
/// Detecta datos personales en el texto de un documento para proponer qué tachar en la versión pública: nombres después
/// de un tratamiento o una etiqueta («Sr.», «paciente:», «Yo, …»), direcciones, cuentas IBAN, placas, fincas, fechas de
/// nacimiento, salarios y diagnósticos. Corre en el servidor, sin enviar nada a servicios externos, así sirve también para
/// documentos confidenciales. Las identificaciones, correos y teléfonos los marca <see cref="Tachado"/> por patrón.
/// Es una ayuda: la persona revisa lo propuesto antes de generar la versión pública.
/// </summary>
public static partial class DetectorDatosPersonales
{
    private const string Palabra = @"[A-ZÁÉÍÓÚÑ][a-záéíóúñü]+(?:-[A-ZÁÉÍÓÚÑ][a-záéíóúñü]+)?";
    private const string Nombre = Palabra + @"(?:\s+(?:de\s+la\s+|de\s+los\s+|del\s+|de\s+)?" + Palabra + @"){1,4}";

    [GeneratedRegex(@"\b(?:señora|señorita|señor|sra|srta|sr|doña|don|licenciada|licenciado|licda|lic|doctora|doctor|dra|dr|ingeniera|ingeniero|ing|msc|máster)\.?\s+(?<v>" + Nombre + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tratamiento();
    [GeneratedRegex(@"\b(?:nombre(?:\s+completo)?|paciente|estudiante|solicitante|denunciante|denunciado|denunciada|propietari[oa]|beneficiari[oa]|cliente|persona\s+(?:usuaria|interesada|trabajadora)|funcionari[oa]|trabajador(?:a)?|contribuyente|testigo|representante\s+legal)\s*[:,]?\s+(?<v>" + Nombre + ")", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Etiqueta();
    [GeneratedRegex(@"(?:^|[.\n]\s*)Yo,?\s+(?<v>" + Nombre + ")", RegexOptions.CultureInvariant)]
    private static partial Regex Yo();
    [GeneratedRegex(@"\b(?:direcci[oó]n(?:\s+exacta|\s+de\s+domicilio)?|domicilio|reside\s+en|vive\s+en|otras\s+señas)\s*[:,]?\s+(?<v>[^\n.;]{8,120})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Direccion();
    [GeneratedRegex(@"\b(?<v>CR\s?\d{2}(?:\s?\d{4}){4}\s?\d{2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Iban();
    [GeneratedRegex(@"\bcuenta(?:\s+(?:bancaria|cliente|corriente|de\s+ahorros?))?\s*(?:n\.?\s*[ºo°]?|número|#)?\s*[:,]?\s*(?<v>\d[\d-]{9,24}\d)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Cuenta();
    [GeneratedRegex(@"\bplaca\s*(?:n\.?\s*[ºo°]?|número)?\s*[:,]?\s*(?<v>[A-Z]{0,4}[\s-]?\d{3,6})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Placa();
    [GeneratedRegex(@"\b(?:finca|folio\s+real|plano\s+catastrado|matr[ií]cula)\s*(?:n\.?\s*[ºo°]?|número)?\s*[:,]?\s*(?<v>[A-Z0-9][A-Z0-9-]{4,24})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Finca();
    [GeneratedRegex(@"\b(?:fecha\s+de\s+nacimiento|nacid[oa]\s+el)\s*[:,]?\s*(?<v>\d{1,2}[/-]\d{1,2}[/-]\d{2,4}|\d{1,2}\s+de\s+[a-záéíóú]+\s+de\s+\d{4})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Nacimiento();
    [GeneratedRegex(@"\b(?:salario|sueldo|ingreso\s+mensual|pensi[oó]n)\s*(?:bruto|neto|mensual|base)?\s*(?:de|:)?\s*(?<v>(?:₡|¢|CRC|\$|US\$)\s?[\d.,]{3,}(?:\s?colones)?)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Salario();
    [GeneratedRegex(@"\b(?:diagn[oó]stico|padecimiento|enfermedad|condici[oó]n\s+de\s+salud)\s*[:,]?\s+(?<v>[^\n.;]{3,90})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Salud();

    private static readonly (string Categoria, Func<Regex> Patron)[] Patrones =
    [
        ("Nombre", Tratamiento), ("Nombre", Etiqueta), ("Nombre", Yo), ("Dirección", Direccion), ("Cuenta bancaria", Iban), ("Cuenta bancaria", Cuenta),
        ("Placa de vehículo", Placa), ("Finca o matrícula", Finca), ("Fecha de nacimiento", Nacimiento), ("Salario o ingreso", Salario), ("Dato de salud", Salud),
    ];

    // Palabras con mayúscula que no son nombres de persona (cargos, unidades, inicios de oración).
    private static readonly HashSet<string> NoNombres = new(StringComparer.OrdinalIgnoreCase)
    {
        "Presente", "Estimado", "Estimada", "General", "Gerente", "Director", "Directora", "Jefe", "Jefa", "Departamento", "Unidad", "Área", "Municipalidad",
        "Instituto", "Ministerio", "Caja", "Banco", "Proveeduría", "Recursos", "Humanos", "Asesoría", "Legal", "Archivo", "Central", "Atentamente", "Saludos",
    };

    /// <summary>Datos encontrados en el texto, sin repetir, ordenados por categoría y apariciones.</summary>
    public static IReadOnlyList<DatoPersonal> Detectar(string? texto, int maximo = 200)
    {
        if (string.IsNullOrWhiteSpace(texto)) return [];
        var t = Regex.Replace(texto, @"[ \t ]+", " ");
        var encontrados = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (categoria, patron) in Patrones)
            foreach (Match m in patron().Matches(t))
            {
                var v = Limpiar(m.Groups["v"].Value);
                if (categoria == "Nombre") v = RecortarNombre(v);
                if (v.Length < 3 || encontrados.ContainsKey(v)) continue;
                encontrados[v] = categoria;
            }
        return encontrados.Select(e => new DatoPersonal(e.Value, e.Key, Contar(t, e.Key)))
            .OrderBy(d => Array.FindIndex(Patrones, p => p.Categoria == d.Categoria)).ThenByDescending(d => d.Apariciones).ThenBy(d => d.Texto)
            .Take(maximo).ToList();
    }

    /// <summary>Texto de la capa del PDF (sin OCR), página por página.</summary>
    public static string TextoPdf(byte[] pdf, int maxPaginas = 300)
    {
        using var doc = PdfDocument.Open(pdf);
        return string.Join("\n", doc.GetPages().Take(maxPaginas).Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))));
    }

    private static string Limpiar(string v) => v.Trim().TrimEnd(',', ':', ' ', '-');

    private static string RecortarNombre(string v)
    {
        var partes = v.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (partes.Count > 0 && NoNombres.Contains(partes[^1])) partes.RemoveAt(partes.Count - 1);
        while (partes.Count > 0 && partes[^1] is "de" or "del" or "la" or "los") partes.RemoveAt(partes.Count - 1);
        return partes.Count >= 2 && !NoNombres.Contains(partes[0]) ? string.Join(' ', partes) : "";
    }

    private static int Contar(string texto, string valor)
    {
        var n = 0;
        for (var i = texto.IndexOf(valor, StringComparison.OrdinalIgnoreCase); i >= 0; i = texto.IndexOf(valor, i + valor.Length, StringComparison.OrdinalIgnoreCase)) n++;
        return Math.Max(1, n);
    }
}
