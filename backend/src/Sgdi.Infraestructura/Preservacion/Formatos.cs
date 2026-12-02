using System.Text;

namespace Sgdi.Infraestructura.Preservacion;

/// <summary>Riesgo de obsolescencia de un formato para la preservación a largo plazo.</summary>
public enum RiesgoFormato
{
    /// <summary>Formato abierto, estable y recomendado para preservar (PDF/A, TIFF, PNG, texto, XML, ODF).</summary>
    Preferente,
    /// <summary>Muy extendido y documentado, pero no ideal para el largo plazo (PDF sin perfil A, Office OOXML, JPEG).</summary>
    Aceptable,
    /// <summary>Propietario, binario u obsoleto: conviene migrarlo (Office 97-2003, MSG, RTF, GIF, WordPerfect…).</summary>
    EnRiesgo,
    /// <summary>No se reconoció: hay que revisarlo a mano.</summary>
    Desconocido,
}

/// <summary>Formato identificado con su identificador PRONOM (registro técnico de formatos de The National Archives, Reino Unido).</summary>
public sealed record FormatoIdentificado(string Puid, string Nombre, string? Version, string TipoMime, RiesgoFormato Riesgo, string? Destino, string? Accion);

/// <summary>
/// Identificación de formatos por su firma interna (los primeros bytes y, para PDF/A y OOXML, su contenido), al estilo de
/// DROID/Siegfried, con los PUID de PRONOM de los formatos que usa una oficina. No depende de la extensión del archivo:
/// la extensión solo desempata los formatos de texto. Lo que no reconoce queda «Desconocido» para revisarlo.
/// </summary>
public static class IdentificadorFormatos
{
    private const string PdfA = "PDF/A-2b (fmt/477)";

    public static FormatoIdentificado Identificar(ReadOnlySpan<byte> inicio, ReadOnlySpan<byte> final, string nombreArchivo)
    {
        var ext = Path.GetExtension(nombreArchivo).TrimStart('.').ToLowerInvariant();
        if (Empieza(inicio, "%PDF-")) return Pdf(inicio, final);
        if (Empieza(inicio, "PK\u0003\u0004")) return Zip(inicio, ext);
        if (inicio.Length >= 8 && inicio[0] == 0xD0 && inicio[1] == 0xCF && inicio[2] == 0x11 && inicio[3] == 0xE0) return Ole(inicio, ext);
        if (inicio.Length >= 3 && inicio[0] == 0xFF && inicio[1] == 0xD8 && inicio[2] == 0xFF)
            return new("fmt/43", "JPEG File Interchange Format", "1.01", "image/jpeg", RiesgoFormato.Aceptable, "TIFF o PNG (sin pérdida) si es una digitalización maestra", "Conservar; para copias maestras, migrar a TIFF sin compresión");
        if (Empieza(inicio, "\u0089PNG\r\n\u001a\n")) return new("fmt/13", "Portable Network Graphics", "1.2", "image/png", RiesgoFormato.Preferente, null, null);
        if (Empieza(inicio, "II*\0") || Empieza(inicio, "MM\0*")) return new("fmt/353", "Tagged Image File Format", null, "image/tiff", RiesgoFormato.Preferente, null, null);
        if (Empieza(inicio, "GIF87a") || Empieza(inicio, "GIF89a"))
            return new(Empieza(inicio, "GIF87a") ? "fmt/3" : "fmt/4", "Graphics Interchange Format", Empieza(inicio, "GIF87a") ? "87a" : "89a", "image/gif",
                RiesgoFormato.EnRiesgo, "PNG", "Migrar a PNG (sin pérdida, 256 colores o más)");
        if (Empieza(inicio, "{\\rtf")) return new("fmt/355", "Rich Text Format", null, "application/rtf", RiesgoFormato.EnRiesgo, "PDF/A u ODF", "Migrar a PDF/A (o a ODT si debe seguir editándose)");
        if (Empieza(inicio, "ÿWPC")) return new("x-fmt/44", "WordPerfect", null, "application/vnd.wordperfect", RiesgoFormato.EnRiesgo, PdfA, "Migrar a PDF/A");
        return Texto(inicio, ext);
    }

    /// <summary>Formato destino y acción recomendados para un PUID ya identificado (plan de migración).</summary>
    public static (string? Destino, string? Accion) Recomendacion(string? puid) => puid switch
    {
        "fmt/14" or "fmt/15" or "fmt/16" or "fmt/17" => (PdfA, "Migrar a PDF/A (versión antigua de PDF)"),
        "fmt/18" or "fmt/19" or "fmt/20" or "fmt/276" or "fmt/1129" => (PdfA, "Para la conservación permanente, migrar a PDF/A al transferir al archivo histórico"),
        "fmt/412" or "fmt/215" or "fmt/96" => (PdfA, "Al cerrar o transferir, guardar una versión en PDF/A"),
        "fmt/214" => ("PDF/A para la vista y CSV u ODS para los datos", "Al transferir, agregar PDF/A y CSV de los datos"),
        "fmt/43" => ("TIFF o PNG (sin pérdida) si es una digitalización maestra", "Conservar; para copias maestras, migrar a TIFF sin compresión"),
        "fmt/3" or "fmt/4" => ("PNG", "Migrar a PNG (sin pérdida)"),
        "fmt/355" => ("PDF/A u ODF", "Migrar a PDF/A (o a ODT si debe seguir editándose)"),
        "x-fmt/44" or "fmt/126" => (PdfA, "Migrar a PDF/A"),
        "fmt/40" => (PdfA, "Migrar a PDF/A (o a DOCX u ODT si debe seguir editándose)"),
        "fmt/61" => ("XLSX u ODS y PDF/A", "Migrar a XLSX u ODS (y PDF/A para la vista)"),
        "x-fmt/430" => ("EML (RFC 5322) y PDF/A del mensaje", "Migrar a EML y PDF/A, con los adjuntos como documentos"),
        "fmt/278" => ("EML y PDF/A", "Conservar el EML y agregar su PDF/A"),
        "x-fmt/263" => ("Archivos sueltos en formatos preferentes", "Descomprimir y registrar cada archivo por separado"),
        "UNKNOWN" => (null, "Revisar el archivo y registrarlo en un formato conocido"),
        _ => (null, null),
    };

    private static FormatoIdentificado Pdf(ReadOnlySpan<byte> inicio, ReadOnlySpan<byte> final)
    {
        var version = inicio.Length >= 8 ? Encoding.ASCII.GetString(inicio[5..8]) : "?";
        // PDF/A se declara en los metadatos XMP: pdfaid:part y pdfaid:conformance (como atributo o como elemento).
        var texto = Encoding.Latin1.GetString(inicio) + Encoding.Latin1.GetString(final);
        var parte = Valor(texto, "pdfaid:part");
        var conf = Valor(texto, "pdfaid:conformance")?.ToUpperInvariant();
        if (parte is not null)
        {
            var (puid, nombre) = (parte, conf) switch
            {
                ("1", "A") => ("fmt/95", "PDF/A-1a"), ("1", _) => ("fmt/354", "PDF/A-1b"),
                ("2", "A") => ("fmt/476", "PDF/A-2a"), ("2", "U") => ("fmt/478", "PDF/A-2u"), ("2", _) => ("fmt/477", "PDF/A-2b"),
                ("3", "A") => ("fmt/479", "PDF/A-3a"), ("3", "U") => ("fmt/481", "PDF/A-3u"), ("3", _) => ("fmt/480", "PDF/A-3b"),
                ("4", _) => ("fmt/1129", "PDF/A-4"),
                _ => ("fmt/477", $"PDF/A-{parte}"),
            };
            return new(puid, nombre, version, "application/pdf", RiesgoFormato.Preferente, null, null);
        }
        var puidPdf = version switch
        {
            "1.0" => "fmt/14", "1.1" => "fmt/15", "1.2" => "fmt/16", "1.3" => "fmt/17", "1.4" => "fmt/18", "1.5" => "fmt/19", "1.6" => "fmt/20", "1.7" => "fmt/276",
            "2.0" => "fmt/1129", _ => "fmt/276",
        };
        var antiguo = string.CompareOrdinal(version, "1.4") < 0;
        return new(puidPdf, "Portable Document Format", version, "application/pdf", antiguo ? RiesgoFormato.EnRiesgo : RiesgoFormato.Aceptable, PdfA,
            antiguo ? "Migrar a PDF/A (versión antigua de PDF)" : "Para la conservación permanente, migrar a PDF/A al transferir al archivo histórico");
    }

    /// <summary>Valor de una propiedad XMP: <c>pdfaid:part="2"</c> o <c>&lt;pdfaid:part&gt;2&lt;/pdfaid:part&gt;</c>.</summary>
    private static string? Valor(string texto, string propiedad)
    {
        var i = texto.IndexOf(propiedad, StringComparison.Ordinal);
        while (i >= 0)
        {
            var j = i + propiedad.Length;
            while (j < texto.Length && (texto[j] is ' ' or '=' or '"' or '\'' or '>')) j++;
            if (j < texto.Length && char.IsLetterOrDigit(texto[j])) return texto[j].ToString();
            i = texto.IndexOf(propiedad, j, StringComparison.Ordinal);
        }
        return null;
    }

    /// <summary>ZIP: Office Open XML, OpenDocument o un ZIP genérico (según los nombres de las primeras entradas).</summary>
    private static FormatoIdentificado Zip(ReadOnlySpan<byte> inicio, string ext)
    {
        var t = Encoding.Latin1.GetString(inicio);
        if (t.Contains("mimetypeapplication/vnd.oasis.opendocument.text", StringComparison.Ordinal))
            return new("fmt/291", "OpenDocument Text", "1.2", "application/vnd.oasis.opendocument.text", RiesgoFormato.Preferente, null, null);
        if (t.Contains("mimetypeapplication/vnd.oasis.opendocument.spreadsheet", StringComparison.Ordinal))
            return new("fmt/295", "OpenDocument Spreadsheet", "1.2", "application/vnd.oasis.opendocument.spreadsheet", RiesgoFormato.Preferente, null, null);
        if (t.Contains("word/", StringComparison.Ordinal) || ext == "docx")
            return new("fmt/412", "Microsoft Word (OOXML)", "2007+", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", RiesgoFormato.Aceptable,
                PdfA, "Al cerrar o transferir, guardar una versión en PDF/A");
        if (t.Contains("xl/", StringComparison.Ordinal) || ext == "xlsx")
            return new("fmt/214", "Microsoft Excel (OOXML)", "2007+", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", RiesgoFormato.Aceptable,
                "PDF/A para la vista y CSV u ODS para los datos", "Al transferir, agregar PDF/A y CSV de los datos");
        if (t.Contains("ppt/", StringComparison.Ordinal) || ext == "pptx")
            return new("fmt/215", "Microsoft PowerPoint (OOXML)", "2007+", "application/vnd.openxmlformats-officedocument.presentationml.presentation", RiesgoFormato.Aceptable,
                PdfA, "Al transferir, guardar en PDF/A");
        return new("x-fmt/263", "ZIP", null, "application/zip", RiesgoFormato.EnRiesgo, "Archivos sueltos en formatos preferentes", "Descomprimir y registrar cada archivo por separado");
    }

    /// <summary>Contenedor OLE2 (Office 97-2003 y Outlook MSG): formatos binarios propietarios, en riesgo.</summary>
    private static FormatoIdentificado Ole(ReadOnlySpan<byte> inicio, string ext)
    {
        var t = Encoding.Unicode.GetString(inicio[..(inicio.Length & ~1)]);
        if (t.Contains("__substg1.0_", StringComparison.Ordinal) || ext == "msg")
            return new("x-fmt/430", "Mensaje de Microsoft Outlook (MSG)", null, "application/vnd.ms-outlook", RiesgoFormato.EnRiesgo,
                "EML (RFC 5322) y PDF/A del mensaje", "Migrar a EML y PDF/A, con los adjuntos como documentos");
        if (t.Contains("Workbook", StringComparison.Ordinal) || ext == "xls")
            return new("fmt/61", "Microsoft Excel 97-2003", "8", "application/vnd.ms-excel", RiesgoFormato.EnRiesgo, "XLSX u ODS y PDF/A", "Migrar a XLSX u ODS (y PDF/A para la vista)");
        if (t.Contains("PowerPoint", StringComparison.Ordinal) || ext == "ppt")
            return new("fmt/126", "Microsoft PowerPoint 97-2003", "8", "application/vnd.ms-powerpoint", RiesgoFormato.EnRiesgo, PdfA, "Migrar a PDF/A");
        return new("fmt/40", "Microsoft Word 97-2003", "8", "application/msword", RiesgoFormato.EnRiesgo, PdfA, "Migrar a PDF/A (o a DOCX u ODT si debe seguir editándose)");
    }

    private static FormatoIdentificado Texto(ReadOnlySpan<byte> inicio, string ext)
    {
        if (!EsTexto(inicio)) return new("UNKNOWN", "Formato no identificado", null, "application/octet-stream", RiesgoFormato.Desconocido, null, "Revisar el archivo y registrarlo en un formato conocido");
        var t = Encoding.UTF8.GetString(inicio).TrimStart('﻿', ' ', '\r', '\n', '\t');
        if (t.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) || ext == "xml")
            return new("fmt/101", "Extensible Markup Language", "1.0", "application/xml", RiesgoFormato.Preferente, null, null);
        if (t.StartsWith("<!DOCTYPE html", StringComparison.OrdinalIgnoreCase) || t.StartsWith("<html", StringComparison.OrdinalIgnoreCase) || ext is "html" or "htm")
            return new("fmt/96", "Hypertext Markup Language", null, "text/html", RiesgoFormato.Aceptable, PdfA, "Para conservar, guardar en PDF/A");
        if (ext == "eml" || (t.Contains("\nSubject:", StringComparison.Ordinal) && t.Contains("\nFrom:", StringComparison.Ordinal)))
            return new("fmt/278", "Mensaje de correo electrónico (RFC 5322)", null, "message/rfc822", RiesgoFormato.Aceptable, "EML y PDF/A", "Conservar el EML y agregar su PDF/A");
        if (ext == "csv") return new("x-fmt/18", "Comma Separated Values", null, "text/csv", RiesgoFormato.Preferente, null, null);
        if (ext == "json") return new("fmt/817", "JSON", null, "application/json", RiesgoFormato.Preferente, null, null);
        return new("x-fmt/111", "Texto plano", null, "text/plain", RiesgoFormato.Preferente, null, null);
    }

    private static bool EsTexto(ReadOnlySpan<byte> b)
    {
        if (b.Length == 0) return false;
        var control = 0;
        foreach (var x in b[..Math.Min(b.Length, 4096)]) if (x == 0) return false; else if (x < 9 || (x > 13 && x < 32)) control++;
        return control < 8;
    }

    private static bool Empieza(ReadOnlySpan<byte> b, string firma)
    {
        if (b.Length < firma.Length) return false;
        for (var i = 0; i < firma.Length; i++) if (b[i] != (byte)firma[i]) return false;
        return true;
    }
}

/// <summary>Flujo de escritura que no guarda el contenido, solo una muestra del inicio y del final (para identificar el formato).</summary>
public sealed class MuestraStream(int inicio = 1 << 20, int final = 256 * 1024) : Stream
{
    private readonly MemoryStream _inicio = new();
    private readonly byte[] _final = new byte[final];
    private long _total;

    public ReadOnlySpan<byte> Inicio => _inicio.GetBuffer().AsSpan(0, (int)_inicio.Length);
    public ReadOnlySpan<byte> Final
    {
        get
        {
            if (_total <= inicio) return [];
            var n = (int)Math.Min(final, _total - inicio);
            var r = new byte[n];
            var p = (int)(_total % final);
            for (var i = 0; i < n; i++) r[i] = _final[(p - n + i + final) % final];
            return r;
        }
    }
    public long Total => _total;

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> b)
    {
        var resto = (int)Math.Max(0, inicio - _inicio.Length);
        if (resto > 0) _inicio.Write(b[..Math.Min(resto, b.Length)]);
        foreach (var x in b) _final[(int)(_total++ % final)] = x;
    }
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken ct = default) { Write(b.Span); return ValueTask.CompletedTask; }
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) { Write(buffer, offset, count); return Task.CompletedTask; }
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => _total;
    public override long Position { get => _total; set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) _inicio.Dispose(); base.Dispose(disposing); }
}
