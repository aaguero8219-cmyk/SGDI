using System.Globalization;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace Sgdi.Api.Web;

/// <summary>
/// Exportación a Excel (.xlsx). Toda exportación CSV del sistema sale también como hoja de cálculo real con <c>?hoja=xlsx</c>:
/// el middleware toma el CSV que produce el endpoint (con sus filtros, permisos y registro en la bitácora intactos) y lo
/// convierte. Encabezado en negrita y fijo, autofiltro, números y fechas como tales, texto siempre como texto (sin fórmulas).
/// </summary>
public static class HojaExcel
{
    public const string TipoContenido = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    private const int MaxBytesCsv = 80 * 1024 * 1024;

    /// <summary>Lee un CSV (separador «;» o «,», comillas dobles, BOM opcional).</summary>
    public static List<List<string>> LeerCsv(string texto)
    {
        if (texto.Length > 0 && texto[0] == '﻿') texto = texto[1..];
        var sep = Separador(texto);
        var filas = new List<List<string>>();
        var fila = new List<string>();
        var celda = new StringBuilder();
        var entreComillas = false;
        for (var i = 0; i < texto.Length; i++)
        {
            var c = texto[i];
            if (entreComillas)
            {
                if (c == '"' && i + 1 < texto.Length && texto[i + 1] == '"') { celda.Append('"'); i++; }
                else if (c == '"') entreComillas = false;
                else celda.Append(c);
            }
            else if (c == '"' && celda.Length == 0) entreComillas = true;
            else if (c == sep) { fila.Add(celda.ToString()); celda.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n') i++;
                fila.Add(celda.ToString()); celda.Clear();
                filas.Add(fila); fila = [];
            }
            else celda.Append(c);
        }
        if (celda.Length > 0 || fila.Count > 0) { fila.Add(celda.ToString()); filas.Add(fila); }
        return filas;
    }

    /// <summary>
    /// Lee la primera hoja de un .xlsx como filas de texto. Toma el valor guardado de cada celda (no evalúa fórmulas); los
    /// números salen en formato invariante, así que una fecha de Excel llega como su número de serie (ver <see cref="FechaDe"/>).
    /// </summary>
    public static List<List<string>> LeerXlsx(Stream xlsx, int maxFilas = 5000)
    {
        using var doc = SpreadsheetDocument.Open(xlsx, false);
        var libro = doc.WorkbookPart ?? throw new InvalidDataException("El archivo no tiene hojas.");
        var hoja = libro.Workbook.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw new InvalidDataException("El archivo no tiene hojas.");
        var parte = (WorksheetPart)libro.GetPartById(hoja.Id!.Value!);
        var compartidas = libro.SharedStringTablePart?.SharedStringTable.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
        var filas = new List<List<string>>();
        foreach (var fila in parte.Worksheet.Descendants<Row>())
        {
            if (filas.Count >= maxFilas) break;
            var celdas = new List<string>();
            foreach (var c in fila.Elements<Cell>())
            {
                var col = c.CellReference?.Value is { } r ? IndiceColumna(r) : celdas.Count;
                while (celdas.Count < col) celdas.Add("");
                celdas.Add(ValorCelda(c, compartidas));
            }
            // Las filas vacías de en medio se conservan (la numeración de filas debe coincidir con la que ve la persona).
            var indice = (int)(fila.RowIndex?.Value ?? (uint)(filas.Count + 1)) - 1;
            while (filas.Count < indice) filas.Add([]);
            filas.Add(celdas);
        }
        return filas;
    }

    private static string ValorCelda(Cell c, List<string> compartidas)
    {
        if (c.DataType?.Value == CellValues.InlineString) return c.InlineString?.InnerText ?? "";
        var v = c.CellValue?.Text ?? "";
        if (c.DataType?.Value == CellValues.SharedString) return int.TryParse(v, out var i) && i >= 0 && i < compartidas.Count ? compartidas[i] : "";
        if (c.DataType?.Value == CellValues.Boolean) return v == "1" ? "VERDADERO" : "FALSO";
        return v;
    }

    /// <summary>Índice (desde 0) de la columna de una referencia como «AB12».</summary>
    public static int IndiceColumna(string referencia)
    {
        var n = 0;
        foreach (var ch in referencia)
        {
            if (!char.IsLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
        }
        return Math.Max(0, n - 1);
    }

    private static readonly string[] FormatosFechaCelda = ["d/M/yyyy", "dd/MM/yyyy", "d-M-yyyy", "dd-MM-yyyy", "yyyy-MM-dd", "d/M/yy", "yyyy-MM-ddTHH:mm:ss", "d/M/yyyy H:mm:ss"];

    /// <summary>Fecha de una celda: número de serie de Excel, «dd/mm/aaaa», «d-m-aaaa» o «aaaa-mm-dd». Null si no se reconoce.</summary>
    public static DateOnly? FechaDe(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) return null;
        var v = valor.Trim();
        if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var serie) && serie is > 20_000 and < 80_000)
            return DateOnly.FromDateTime(DateTime.FromOADate(Math.Floor(serie)));
        return DateOnly.TryParseExact(v, FormatosFechaCelda, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d
            : DateTime.TryParseExact(v, FormatosFechaCelda, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? DateOnly.FromDateTime(dt) : null;
    }

    private static char Separador(string texto)
    {
        int pc = 0, co = 0;
        var entre = false;
        foreach (var c in texto)
        {
            if (c == '"') entre = !entre;
            else if (!entre && c is '\r' or '\n') break;
            else if (!entre && c == ';') pc++;
            else if (!entre && c == ',') co++;
        }
        return co > pc ? ',' : ';';
    }

    /// <summary>Quita el apóstrofo que el CSV pone ante «= + - @» para neutralizar fórmulas: en la hoja la celda es texto.</summary>
    public static string Limpiar(string v) => v.Length > 1 && v[0] == '\'' && v[1] is '=' or '+' or '-' or '@' or '\t' or '\r' ? v[1..] : v;

    private static readonly string[] FormatosFecha = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssK", "yyyy-MM-ddTHH:mm:ss.FFFFFFFK"];

    /// <summary>Tipo de una celda: número, fecha (con o sin hora) o texto. Los códigos con ceros a la izquierda quedan como texto.</summary>
    public static (CellValues Tipo, string Valor, uint Estilo) Celda(string v)
    {
        if (v.Length is > 0 and < 20 && (v[0] != '0' || v.Length == 1 || v[1] is '.' or ',') && !v.Contains(' ')
            && decimal.TryParse(v, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n))
            return (CellValues.Number, n.ToString(CultureInfo.InvariantCulture), 0);
        if (v.Length is >= 10 and <= 33 && char.IsDigit(v[0]) && v[4] == '-'
            && DateTime.TryParseExact(v, FormatosFecha, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var f))
            return (CellValues.Number, f.ToOADate().ToString(CultureInfo.InvariantCulture), f.TimeOfDay == TimeSpan.Zero && v.Length == 10 ? 2u : 3u);
        return (CellValues.InlineString, v, 0);
    }

    public static byte[] Crear(IReadOnlyList<IReadOnlyList<string>> filas, string nombreHoja = "Datos") => CrearLibro([(nombreHoja, filas)]);

    /// <summary>Libro con varias hojas; la primera fila de cada una es el encabezado.</summary>
    public static byte[] CrearLibro(IReadOnlyList<(string Nombre, IReadOnlyList<IReadOnlyList<string>> Filas)> hojas)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var libro = doc.AddWorkbookPart();
            libro.Workbook = new Workbook();
            var estilos = libro.AddNewPart<WorkbookStylesPart>();
            estilos.Stylesheet = new Stylesheet(
                new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "dd/mm/yyyy" }, new NumberingFormat { NumberFormatId = 165, FormatCode = "dd/mm/yyyy hh:mm" }) { Count = 2 },
                new Fonts(new Font(), new Font(new Bold(), new Color { Rgb = "FFFFFFFF" })) { Count = 2 },
                new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                    new Fill(new PatternFill(new ForegroundColor { Rgb = "FF1D2958" }) { PatternType = PatternValues.Solid })) { Count = 3 },
                new Borders(new Border()) { Count = 1 },
                new CellFormats(
                    new CellFormat(),
                    new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true },
                    new CellFormat { NumberFormatId = 164, ApplyNumberFormat = true },
                    new CellFormat { NumberFormatId = 165, ApplyNumberFormat = true }) { Count = 4 });
            var sheets = new Sheets();
            libro.Workbook.Append(sheets);
            uint n = 0;
            foreach (var (nombreHoja, filas) in hojas)
            {
                var hojaParte = libro.AddNewPart<WorksheetPart>();
                var columnas = filas.Count == 0 ? 0 : filas.Max(f => f.Count);
                var anchos = new double[columnas];
                var datos = new SheetData();
                for (var r = 0; r < filas.Count; r++)
                {
                    var row = new Row { RowIndex = (uint)(r + 1) };
                    for (var c = 0; c < filas[r].Count; c++)
                    {
                        var v = Limpiar(filas[r][c]);
                        var referencia = Columna(c) + (r + 1);
                        anchos[c] = Math.Max(anchos[c], Math.Min(60, v.Length + 2));
                        if (r == 0)
                        {
                            row.Append(new Cell { CellReference = referencia, DataType = CellValues.InlineString, StyleIndex = 1, InlineString = new InlineString(new Text(v)) });
                            continue;
                        }
                        if (v.Length == 0) continue;
                        var (tipo, valor, estilo) = Celda(v);
                        row.Append(tipo == CellValues.InlineString
                            ? new Cell { CellReference = referencia, DataType = CellValues.InlineString, InlineString = new InlineString(new Text(valor) { Space = SpaceProcessingModeValues.Preserve }) }
                            : new Cell { CellReference = referencia, StyleIndex = estilo == 0 ? null : estilo, CellValue = new CellValue(valor) });
                    }
                    datos.Append(row);
                }
                var hoja = new Worksheet();
                if (filas.Count > 1)
                    hoja.Append(new SheetViews(new SheetView(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }) { WorkbookViewId = 0 }));
                if (columnas > 0)
                    hoja.Append(new Columns(anchos.Select((a, i) => new Column { Min = (uint)(i + 1), Max = (uint)(i + 1), Width = Math.Max(10, a), CustomWidth = true })));
                hoja.Append(datos);
                if (columnas > 0 && filas.Count > 1) hoja.Append(new AutoFilter { Reference = $"A1:{Columna(columnas - 1)}{filas.Count}" });
                hojaParte.Worksheet = hoja;
                n++;
                sheets.Append(new Sheet { Id = libro.GetIdOfPart(hojaParte), SheetId = n, Name = NombreHoja(nombreHoja) });
            }
            libro.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static string NombreHoja(string n)
    {
        var limpio = new string(n.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray()).Trim();
        return limpio.Length == 0 ? "Datos" : limpio[..Math.Min(31, limpio.Length)];
    }

    public static string Columna(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }

    /// <summary>Middleware: con <c>?hoja=xlsx</c>, la respuesta CSV del endpoint sale como .xlsx.</summary>
    public static async Task Middleware(HttpContext http, Func<Task> siguiente)
    {
        if (!http.Request.Path.StartsWithSegments("/api") || !string.Equals(http.Request.Query["hoja"], "xlsx", StringComparison.OrdinalIgnoreCase))
        {
            await siguiente();
            return;
        }
        var original = http.Response.Body;
        await using var buffer = new MemoryStream();
        http.Response.Body = buffer;
        try { await siguiente(); }
        finally { http.Response.Body = original; }
        var tipo = http.Response.ContentType ?? "";
        if (http.Response.StatusCode != 200 || !tipo.StartsWith("text/csv", StringComparison.OrdinalIgnoreCase) || buffer.Length > MaxBytesCsv)
        {
            buffer.Position = 0;
            await buffer.CopyToAsync(original, http.RequestAborted);
            return;
        }
        var texto = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        var nombre = NombreArchivo(http.Response.Headers.ContentDisposition.ToString());
        var bytes = Crear(LeerCsv(texto).Select(f => (IReadOnlyList<string>)f).ToList(), Path.GetFileNameWithoutExtension(nombre));
        http.Response.ContentType = TipoContenido;
        http.Response.ContentLength = bytes.Length;
        http.Response.Headers.ContentDisposition = $"attachment; filename=\"{Path.ChangeExtension(nombre, ".xlsx")}\"";
        await original.WriteAsync(bytes, http.RequestAborted);
    }

    private static string NombreArchivo(string disposicion)
    {
        if (System.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(disposicion, out var cd))
        {
            var n = (cd.FileNameStar ?? cd.FileName)?.Trim('"');
            if (!string.IsNullOrWhiteSpace(n)) return Path.GetFileName(n);
        }
        return "exportacion.csv";
    }
}
