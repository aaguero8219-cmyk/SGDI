using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;

namespace Sgdi.Infraestructura.Correo;

public sealed record AdjuntoCorreo(string Nombre, string? TipoContenido, byte[] Contenido);

public sealed record MensajeCapturado(string Formato, string? Asunto, string? De, string? Para, string? Cc, DateTimeOffset? Fecha, string? MessageId, string? Cuerpo,
    IReadOnlyList<AdjuntoCorreo> Adjuntos, IReadOnlyList<string> Omitidos);

/// <summary>
/// Lee un correo guardado como .eml (RFC 5322, con MimeKit) o como .msg de Outlook (archivo compuesto OLE/CFB con
/// propiedades MAPI): asunto, remitente, destinatarios, fecha, identificador, cuerpo en texto y adjuntos.
/// </summary>
public static partial class LectorCorreo
{
    public static MensajeCapturado Leer(byte[] contenido, string nombre)
    {
        if (Cfb.EsCfb(contenido)) return LeerMsg(contenido);
        if (Path.GetExtension(nombre).Equals(".msg", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("El archivo .msg no es un mensaje de Outlook válido.");
        return LeerEml(contenido);
    }

    // ───────────── EML ─────────────

    private static MensajeCapturado LeerEml(byte[] contenido)
    {
        MimeMessage m;
        try { m = MimeMessage.Load(new MemoryStream(contenido)); }
        catch (Exception ex) when (ex is FormatException or ParseException) { throw new FormatException("El archivo no es un correo .eml válido."); }
        if (m.From.Count == 0 && string.IsNullOrEmpty(m.Subject) && m.Date == DateTimeOffset.MinValue) throw new FormatException("El archivo no es un correo .eml válido.");
        var adjuntos = new List<AdjuntoCorreo>();
        var omitidos = new List<string>();
        var n = 0;
        foreach (var a in m.Attachments)
        {
            n++;
            using var ms = new MemoryStream();
            switch (a)
            {
                case MessagePart { Message: not null } mp:
                    mp.Message.WriteTo(ms);
                    adjuntos.Add(new AdjuntoCorreo(NombreSeguro($"{mp.Message.Subject ?? $"mensaje-{n}"}.eml"), "message/rfc822", ms.ToArray()));
                    break;
                case MimePart p when p.Content is not null:
                    p.Content.DecodeTo(ms);
                    adjuntos.Add(new AdjuntoCorreo(NombreSeguro(p.FileName ?? $"adjunto-{n}"), p.ContentType.MimeType, ms.ToArray()));
                    break;
                default:
                    omitidos.Add($"adjunto {n} sin contenido");
                    break;
            }
        }
        static string? Lista(InternetAddressList l) => l.Count == 0 ? null : string.Join("; ", l.Mailboxes.Select(x => string.IsNullOrEmpty(x.Name) ? x.Address : $"{x.Name} <{x.Address}>"));
        return new MensajeCapturado("EML", m.Subject, Lista(m.From), Lista(m.To), Lista(m.Cc), m.Date == DateTimeOffset.MinValue ? null : m.Date,
            m.MessageId, m.TextBody ?? Texto(m.HtmlBody), adjuntos, omitidos);
    }

    // ───────────── MSG (Outlook) ─────────────

    private static MensajeCapturado LeerMsg(byte[] contenido)
    {
        var cfb = new Cfb(contenido);
        var raiz = cfb.Raiz;
        string? Cadena(Cfb.Entrada carpeta, int id)
        {
            if (cfb.Hijo(carpeta, $"__substg1.0_{id:X4}001F") is { } u) return Encoding.Unicode.GetString(cfb.Leer(u)).TrimEnd('\0');
            if (cfb.Hijo(carpeta, $"__substg1.0_{id:X4}001E") is { } a) return Encoding.Latin1.GetString(cfb.Leer(a)).TrimEnd('\0');
            return null;
        }
        byte[]? Binario(Cfb.Entrada carpeta, int id) => cfb.Hijo(carpeta, $"__substg1.0_{id:X4}0102") is { } b ? cfb.Leer(b) : null;

        // Propiedades de tamaño fijo (fechas, tipo de destinatario): 32 bytes de cabecera en la raíz y 8 en las demás.
        Dictionary<int, long> Fijas(Cfb.Entrada carpeta, int cabecera)
        {
            var r = new Dictionary<int, long>();
            if (cfb.Hijo(carpeta, "__properties_version1.0") is not { } p) return r;
            var b = cfb.Leer(p);
            for (var i = cabecera; i + 16 <= b.Length; i += 16)
                r[(int)(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i)) >> 16)] = BinaryPrimitives.ReadInt64LittleEndian(b.AsSpan(i + 8));
            return r;
        }
        var fijas = Fijas(raiz, 32);
        DateTimeOffset? fecha = null;
        foreach (var id in new[] { 0x0039, 0x0E06, 0x3007 })
            if (fijas.TryGetValue(id, out var ft) && ft > 0) { try { fecha = DateTimeOffset.FromFileTime(ft).ToUniversalTime(); break; } catch (ArgumentOutOfRangeException) { } }

        var para = new List<string>();
        var cc = new List<string>();
        foreach (var r in cfb.Hijos(raiz).Where(h => h.Nombre.StartsWith("__recip_version1.0_", StringComparison.Ordinal)))
        {
            var nombre = Cadena(r, 0x3001);
            var correo = Cadena(r, 0x39FE) ?? Cadena(r, 0x3003);
            var texto = string.IsNullOrEmpty(nombre) || nombre == correo ? correo ?? "" : correo is null ? nombre : $"{nombre} <{correo}>";
            (Fijas(r, 8).GetValueOrDefault(0x0C15) == 2 ? cc : para).Add(texto);
        }

        var adjuntos = new List<AdjuntoCorreo>();
        var omitidos = new List<string>();
        foreach (var a in cfb.Hijos(raiz).Where(h => h.Nombre.StartsWith("__attach_version1.0_", StringComparison.Ordinal)))
        {
            var nombre = Cadena(a, 0x3707) ?? Cadena(a, 0x3704) ?? Cadena(a, 0x3001) ?? "adjunto";
            if (Binario(a, 0x3701) is { } datos) adjuntos.Add(new AdjuntoCorreo(NombreSeguro(nombre), Cadena(a, 0x370E), datos));
            else omitidos.Add($"{nombre} (mensaje u objeto incrustado)");
        }

        var de = Cadena(raiz, 0x0C1A);
        var correoDe = Cadena(raiz, 0x5D01) ?? Cadena(raiz, 0x0C1F);
        var cuerpo = Cadena(raiz, 0x1000);
        if (string.IsNullOrWhiteSpace(cuerpo) && Binario(raiz, 0x1013) is { } html) cuerpo = Texto(Encoding.UTF8.GetString(html));
        return new MensajeCapturado("MSG", Cadena(raiz, 0x0037), de is null ? correoDe : correoDe is null || de == correoDe ? de : $"{de} <{correoDe}>",
            para.Count > 0 ? string.Join("; ", para) : Cadena(raiz, 0x0E04), cc.Count > 0 ? string.Join("; ", cc) : Cadena(raiz, 0x0E03),
            fecha, Cadena(raiz, 0x1035), cuerpo, adjuntos, omitidos);
    }

    // ───────────── Utilidades ─────────────

    [GeneratedRegex("<(script|style)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Bloques();
    [GeneratedRegex("<br\\s*/?>|</p>|</div>|</tr>", RegexOptions.IgnoreCase)]
    private static partial Regex Saltos();
    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Etiquetas();
    [GeneratedRegex("\\n{3,}")]
    private static partial Regex LineasVacias();

    private static string? Texto(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var t = Etiquetas().Replace(Saltos().Replace(Bloques().Replace(html, ""), "\n"), "");
        return LineasVacias().Replace(System.Net.WebUtility.HtmlDecode(t).Replace("\r", ""), "\n\n").Trim();
    }

    private static string NombreSeguro(string nombre)
    {
        var n = Path.GetFileName(nombre.Replace('\\', '/').Trim());
        foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
        if (string.IsNullOrWhiteSpace(n)) n = "adjunto";
        return n.Length > 180 ? n[^180..] : n;
    }
}

/// <summary>
/// Lector mínimo del formato de archivo compuesto de Microsoft (CFB, [MS-CFB]): sectores de 512 o 4096 bytes, FAT con
/// DIFAT, mini flujo para los flujos pequeños y el árbol del directorio. Solo lectura y con límites para archivos dañados.
/// </summary>
internal sealed class Cfb
{
    internal sealed record Entrada(int Indice, string Nombre, int Tipo, int Izquierdo, int Derecho, int Hijo, uint Inicio, long Tamano);

    private const uint FinCadena = 0xFFFFFFFE;
    private readonly byte[] _d;
    private readonly int _tamSector, _tamMini;
    private readonly uint _corte;
    private readonly uint[] _fat;
    private readonly uint[] _miniFat;
    private readonly List<Entrada> _dir = [];
    private readonly byte[] _mini;

    public static bool EsCfb(ReadOnlySpan<byte> d) => d.Length >= 512 && d[..8].SequenceEqual(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 });

    public Cfb(byte[] d)
    {
        if (!EsCfb(d)) throw new FormatException("No es un archivo compuesto (CFB).");
        _d = d;
        _tamSector = 1 << BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(0x1E));
        _tamMini = 1 << BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(0x20));
        if (_tamSector is not (512 or 4096) || _tamMini != 64) throw new FormatException("Tamaño de sector no admitido.");
        var nFat = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(0x2C));
        var dirInicio = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x30));
        _corte = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x38));
        var miniFatInicio = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x3C));
        var difatInicio = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x44));
        if (nFat is < 0 or > 1 << 20) throw new FormatException("Archivo compuesto dañado.");

        // DIFAT: 109 entradas en la cabecera y el resto encadenado.
        var sectoresFat = new List<uint>();
        for (var i = 0; i < 109 && sectoresFat.Count < nFat; i++) sectoresFat.Add(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(0x4C + i * 4)));
        var porDifat = _tamSector / 4 - 1;
        for (uint s = difatInicio, vueltas = 0; sectoresFat.Count < nFat && s < FinCadena - 2 && vueltas < 100_000; vueltas++)
        {
            var o = Desplazamiento(s);
            for (var i = 0; i < porDifat && sectoresFat.Count < nFat; i++) sectoresFat.Add(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + i * 4)));
            s = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + porDifat * 4));
        }
        var fat = new List<uint>(sectoresFat.Count * (_tamSector / 4));
        foreach (var s in sectoresFat)
        {
            var o = Desplazamiento(s);
            for (var i = 0; i < _tamSector / 4; i++) fat.Add(BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o + i * 4)));
        }
        _fat = [.. fat];

        var dir = Cadena(dirInicio, long.MaxValue);
        for (var i = 0; i + 128 <= dir.Length; i += 128)
        {
            var e = dir.AsSpan(i, 128);
            var largo = Math.Clamp(BinaryPrimitives.ReadUInt16LittleEndian(e[64..]), (ushort)2, (ushort)64);
            _dir.Add(new Entrada(i / 128, Encoding.Unicode.GetString(e[..(largo - 2)]), e[66], BinaryPrimitives.ReadInt32LittleEndian(e[68..]),
                BinaryPrimitives.ReadInt32LittleEndian(e[72..]), BinaryPrimitives.ReadInt32LittleEndian(e[76..]), BinaryPrimitives.ReadUInt32LittleEndian(e[116..]),
                _tamSector == 512 ? BinaryPrimitives.ReadUInt32LittleEndian(e[120..]) : BinaryPrimitives.ReadInt64LittleEndian(e[120..])));
        }
        if (_dir.Count == 0 || _dir[0].Tipo != 5) throw new FormatException("Archivo compuesto sin raíz.");
        _miniFat = MiniFat(miniFatInicio);
        _mini = Cadena(_dir[0].Inicio, _dir[0].Tamano);
    }

    public Entrada Raiz => _dir[0];

    private int Desplazamiento(uint sector)
    {
        var o = (long)(sector + 1) * _tamSector;
        if (o < 0 || o + _tamSector > _d.Length) throw new FormatException("Archivo compuesto dañado (sector fuera del archivo).");
        return (int)o;
    }

    private byte[] Cadena(uint inicio, long tamano)
    {
        using var ms = new MemoryStream();
        var vistos = new HashSet<uint>();
        for (var s = inicio; s < FinCadena - 2 && ms.Length < tamano; s = s < _fat.Length ? _fat[s] : FinCadena)
        {
            if (!vistos.Add(s)) throw new FormatException("Archivo compuesto dañado (cadena circular).");
            ms.Write(_d, Desplazamiento(s), _tamSector);
        }
        var r = ms.ToArray();
        return tamano < r.Length ? r[..(int)tamano] : r;
    }

    private uint[] MiniFat(uint inicio)
    {
        if (inicio >= FinCadena - 2) return [];
        var b = Cadena(inicio, long.MaxValue);
        var r = new uint[b.Length / 4];
        for (var i = 0; i < r.Length; i++) r[i] = BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(i * 4));
        return r;
    }

    public byte[] Leer(Entrada e)
    {
        if (e.Tamano > 200L * 1024 * 1024) throw new FormatException("Flujo demasiado grande.");
        if (e.Tamano >= _corte) return Cadena(e.Inicio, e.Tamano);
        using var ms = new MemoryStream();
        var vistos = new HashSet<uint>();
        for (var s = e.Inicio; s < FinCadena - 2 && ms.Length < e.Tamano; s = s < _miniFat.Length ? _miniFat[s] : FinCadena)
        {
            if (!vistos.Add(s) || (s + 1) * _tamMini > _mini.Length) throw new FormatException("Archivo compuesto dañado (mini flujo).");
            ms.Write(_mini, (int)(s * _tamMini), _tamMini);
        }
        return ms.ToArray()[..(int)Math.Min(e.Tamano, ms.Length)];
    }

    /// <summary>Hijos directos de una carpeta (recorre el árbol rojo-negro de hermanos).</summary>
    public IEnumerable<Entrada> Hijos(Entrada carpeta)
    {
        var pila = new Stack<int>();
        var vistos = new HashSet<int>();
        if (carpeta.Hijo >= 0 && carpeta.Hijo < _dir.Count) pila.Push(carpeta.Hijo);
        while (pila.Count > 0)
        {
            var i = pila.Pop();
            if (!vistos.Add(i)) continue;
            var e = _dir[i];
            yield return e;
            if (e.Izquierdo >= 0 && e.Izquierdo < _dir.Count) pila.Push(e.Izquierdo);
            if (e.Derecho >= 0 && e.Derecho < _dir.Count) pila.Push(e.Derecho);
        }
    }

    public Entrada? Hijo(Entrada carpeta, string nombre) => Hijos(carpeta).FirstOrDefault(h => h.Nombre.Equals(nombre, StringComparison.OrdinalIgnoreCase));
}
