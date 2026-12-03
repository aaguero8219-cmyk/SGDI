using System.Buffers.Binary;
using System.Text;
using MimeKit;
using Sgdi.Infraestructura.Correo;

namespace Sgdi.Pruebas;

public class PruebasCorreo
{
    [Fact]
    public void Lee_un_eml_con_adjuntos_y_cuerpo_html()
    {
        var m = new MimeMessage { Subject = "Solicitud de constancia", Date = new DateTimeOffset(2026, 11, 30, 14, 5, 0, TimeSpan.Zero) };
        m.From.Add(new MailboxAddress("Laura Gómez", "laura@ejemplo.cr"));
        m.To.Add(new MailboxAddress("Archivo", "archivo@empresa.cr"));
        m.Cc.Add(new MailboxAddress("", "copia@empresa.cr"));
        m.MessageId = "abc123@ejemplo.cr";
        var b = new BodyBuilder { HtmlBody = "<p>Buen día,</p><p>Adjunto la <b>solicitud</b>.</p><script>x()</script>" };
        b.Attachments.Add("solicitud.pdf", Encoding.ASCII.GetBytes("%PDF-1.4 contenido"), new ContentType("application", "pdf"));
        b.Attachments.Add("datos.csv", Encoding.UTF8.GetBytes("a;b\n1;2"));
        m.Body = b.ToMessageBody();
        using var ms = new MemoryStream();
        m.WriteTo(ms);

        var r = LectorCorreo.Leer(ms.ToArray(), "correo.eml");
        Assert.Equal("EML", r.Formato);
        Assert.Equal("Solicitud de constancia", r.Asunto);
        Assert.Contains("laura@ejemplo.cr", r.De);
        Assert.Contains("archivo@empresa.cr", r.Para);
        Assert.Contains("copia@empresa.cr", r.Cc);
        Assert.Equal("abc123@ejemplo.cr", r.MessageId);
        Assert.Equal(2026, r.Fecha!.Value.Year);
        Assert.Contains("Adjunto la solicitud.", r.Cuerpo);
        Assert.DoesNotContain("x()", r.Cuerpo);
        Assert.Equal(["solicitud.pdf", "datos.csv"], r.Adjuntos.Select(a => a.Nombre));
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(r.Adjuntos[0].Contenido));
    }

    [Fact]
    public void Lee_un_msg_de_Outlook_con_destinatarios_y_adjuntos_pequenos_y_grandes()
    {
        var grande = Enumerable.Range(0, 9000).Select(i => (byte)(i % 251)).ToArray();
        var fecha = new DateTimeOffset(2026, 10, 15, 9, 30, 0, TimeSpan.Zero);
        var msg = CfbPrueba.Escribir(new Carpeta("Root Entry",
        [
            Uni("0037", "Reclamo por cobro duplicado"), Uni("0C1A", "Marta Solano"), Uni("5D01", "marta@correo.cr"),
            Uni("1000", "Estimados:\r\nAdjunto el comprobante."), Uni("1035", "<msg-77@correo.cr>"),
            new Flujo("__properties_version1.0", Propiedades(32, (0x0039, 0x0040, fecha.ToFileTime()))),
            new Carpeta("__recip_version1.0_#00000000", [Uni("3001", "Servicio al Cliente"), Uni("39FE", "scl@empresa.cr"),
                new Flujo("__properties_version1.0", Propiedades(8, (0x0C15, 0x0003, 1)))]),
            new Carpeta("__recip_version1.0_#00000001", [Uni("3001", "Auditoría"), Uni("39FE", "auditoria@empresa.cr"),
                new Flujo("__properties_version1.0", Propiedades(8, (0x0C15, 0x0003, 2)))]),
            new Carpeta("__attach_version1.0_#00000000", [Uni("3707", "comprobante.pdf"), new Flujo("__substg1.0_37010102", grande)]),
            new Carpeta("__attach_version1.0_#00000001", [Uni("3707", "nota.txt"), new Flujo("__substg1.0_37010102", Encoding.UTF8.GetBytes("nota breve"))]),
        ]));

        var r = LectorCorreo.Leer(msg, "reclamo.msg");
        Assert.Equal("MSG", r.Formato);
        Assert.Equal("Reclamo por cobro duplicado", r.Asunto);
        Assert.Equal("Marta Solano <marta@correo.cr>", r.De);
        Assert.Equal("Servicio al Cliente <scl@empresa.cr>", r.Para);
        Assert.Equal("Auditoría <auditoria@empresa.cr>", r.Cc);
        Assert.Equal(fecha, r.Fecha);
        Assert.Equal("<msg-77@correo.cr>", r.MessageId);
        Assert.Contains("Adjunto el comprobante.", r.Cuerpo);
        var pdf = r.Adjuntos.Single(a => a.Nombre == "comprobante.pdf");
        Assert.Equal(grande, pdf.Contenido);
        Assert.Equal("nota breve", Encoding.UTF8.GetString(r.Adjuntos.Single(a => a.Nombre == "nota.txt").Contenido));
    }

    [Fact]
    public void Rechaza_lo_que_no_es_correo()
    {
        Assert.Throws<FormatException>(() => LectorCorreo.Leer(Encoding.UTF8.GetBytes("no es un correo"), "x.msg"));
        Assert.Throws<FormatException>(() => LectorCorreo.Leer([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0], "x.msg"));
    }

    private static Flujo Uni(string id, string texto) => new($"__substg1.0_{id}001F", Encoding.Unicode.GetBytes(texto));

    private static byte[] Propiedades(int cabecera, params (int Id, int Tipo, long Valor)[] props)
    {
        var b = new byte[cabecera + props.Length * 16];
        for (var i = 0; i < props.Length; i++)
        {
            var o = cabecera + i * 16;
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o), (uint)(props[i].Id << 16 | props[i].Tipo));
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(o + 4), 6);
            BinaryPrimitives.WriteInt64LittleEndian(b.AsSpan(o + 8), props[i].Valor);
        }
        return b;
    }
}

internal abstract record Nodo(string Nombre);
internal sealed record Flujo(string Nombre, byte[] Datos) : Nodo(Nombre);
internal sealed record Carpeta(string Nombre, IReadOnlyList<Nodo> Hijos) : Nodo(Nombre);

/// <summary>Escritor mínimo de archivos compuestos (CFB v3, sectores de 512) para las pruebas: mini flujo y FAT.</summary>
internal static class CfbPrueba
{
    private const uint Fin = 0xFFFFFFFE, Libre = 0xFFFFFFFF, SectorFat = 0xFFFFFFFD, Nada = 0xFFFFFFFF;

    private sealed class Ent { public required Nodo N; public int Izq = -1, Der = -1, Hijo = -1; public uint Inicio = Fin; public long Tam; }

    public static byte[] Escribir(Carpeta raiz)
    {
        var ents = new List<Ent>();
        int Agregar(Nodo n)
        {
            var e = new Ent { N = n };
            ents.Add(e);
            var i = ents.Count - 1;
            if (n is Carpeta c)
            {
                var anterior = -1;
                foreach (var h in c.Hijos)
                {
                    var j = Agregar(h);
                    if (anterior < 0) e.Hijo = j; else ents[anterior].Der = j;
                    anterior = j;
                }
            }
            return i;
        }
        Agregar(raiz);

        // Mini flujo (lo menor de 4096 bytes) y flujos grandes.
        var mini = new MemoryStream();
        var miniFat = new List<uint>();
        var grandes = new List<Ent>();
        foreach (var e in ents.Where(x => x.N is Flujo))
        {
            var d = ((Flujo)e.N).Datos;
            e.Tam = d.Length;
            if (d.Length >= 4096) { grandes.Add(e); continue; }
            if (d.Length == 0) continue;
            var n = (d.Length + 63) / 64;
            e.Inicio = (uint)miniFat.Count;
            for (var k = 0; k < n; k++) miniFat.Add(k == n - 1 ? Fin : (uint)(miniFat.Count + 1));
            mini.Write(d);
            mini.Write(new byte[n * 64 - d.Length]);
        }
        int Sectores(long bytes) => (int)((bytes + 511) / 512);
        var nDir = Sectores(ents.Count * 128L);
        var nMiniFat = Sectores(miniFat.Count * 4L);
        var nMini = Sectores(mini.Length);
        var nGrandes = grandes.Sum(g => Sectores(g.Tam));
        var resto = nDir + nMiniFat + nMini + nGrandes;
        var nFat = 1;
        while ((resto + nFat) > nFat * 128) nFat++;

        var fat = Enumerable.Repeat(Libre, nFat * 128).ToArray();
        for (var i = 0; i < nFat; i++) fat[i] = SectorFat;
        var siguiente = nFat;
        uint Cadena(int n)
        {
            if (n == 0) return Fin;
            var inicio = siguiente;
            for (var k = 0; k < n; k++) fat[siguiente + k] = k == n - 1 ? Fin : (uint)(siguiente + k + 1);
            siguiente += n;
            return (uint)inicio;
        }
        var dirInicio = Cadena(nDir);
        var miniFatInicio = Cadena(nMiniFat);
        var miniInicio = Cadena(nMini);
        foreach (var g in grandes) g.Inicio = Cadena(Sectores(g.Tam));
        ents[0].Inicio = nMini == 0 ? Fin : miniInicio;
        ents[0].Tam = mini.Length;

        var salida = new byte[(1 + siguiente) * 512];
        var h = salida.AsSpan(0, 512);
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(h);
        BinaryPrimitives.WriteUInt16LittleEndian(h[0x18..], 0x3E);
        BinaryPrimitives.WriteUInt16LittleEndian(h[0x1A..], 3);
        BinaryPrimitives.WriteUInt16LittleEndian(h[0x1C..], 0xFFFE);
        BinaryPrimitives.WriteUInt16LittleEndian(h[0x1E..], 9);
        BinaryPrimitives.WriteUInt16LittleEndian(h[0x20..], 6);
        BinaryPrimitives.WriteInt32LittleEndian(h[0x2C..], nFat);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0x30..], dirInicio);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0x38..], 4096);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0x3C..], miniFatInicio);
        BinaryPrimitives.WriteInt32LittleEndian(h[0x40..], nMiniFat);
        BinaryPrimitives.WriteUInt32LittleEndian(h[0x44..], Fin);
        for (var i = 0; i < 109; i++) BinaryPrimitives.WriteUInt32LittleEndian(h[(0x4C + i * 4)..], i < nFat ? (uint)i : Libre);

        Span<byte> Sector(uint s) => salida.AsSpan((int)(s + 1) * 512, 512);
        for (var i = 0; i < nFat; i++)
            for (var k = 0; k < 128; k++) BinaryPrimitives.WriteUInt32LittleEndian(Sector((uint)i)[(k * 4)..], fat[i * 128 + k]);
        void Copiar(uint inicio, byte[] datos)
        {
            for (int s = (int)inicio, o = 0; o < datos.Length; s++, o += 512) datos.AsSpan(o, Math.Min(512, datos.Length - o)).CopyTo(Sector((uint)s));
        }
        var dir = new byte[nDir * 512];
        for (var i = 0; i < dir.Length / 128; i++)
        {
            var e = dir.AsSpan(i * 128, 128);
            BinaryPrimitives.WriteUInt32LittleEndian(e[68..], Nada); BinaryPrimitives.WriteUInt32LittleEndian(e[72..], Nada); BinaryPrimitives.WriteUInt32LittleEndian(e[76..], Nada);
            if (i >= ents.Count) continue;
            var x = ents[i];
            var nombre = Encoding.Unicode.GetBytes(x.N.Nombre);
            nombre.CopyTo(e);
            BinaryPrimitives.WriteUInt16LittleEndian(e[64..], (ushort)(nombre.Length + 2));
            e[66] = (byte)(i == 0 ? 5 : x.N is Carpeta ? 1 : 2);
            e[67] = 1;
            BinaryPrimitives.WriteInt32LittleEndian(e[68..], x.Izq); BinaryPrimitives.WriteInt32LittleEndian(e[72..], x.Der); BinaryPrimitives.WriteInt32LittleEndian(e[76..], x.Hijo);
            BinaryPrimitives.WriteUInt32LittleEndian(e[116..], x.N is Carpeta && i != 0 ? 0 : x.Inicio);
            BinaryPrimitives.WriteUInt32LittleEndian(e[120..], (uint)(x.N is Carpeta && i != 0 ? 0 : x.Tam));
        }
        Copiar(dirInicio, dir);
        var mf = new byte[nMiniFat * 512];
        for (var k = 0; k < mf.Length / 4; k++) BinaryPrimitives.WriteUInt32LittleEndian(mf.AsSpan(k * 4), k < miniFat.Count ? miniFat[k] : Libre);
        if (nMiniFat > 0) Copiar(miniFatInicio, mf);
        if (nMini > 0) Copiar(miniInicio, mini.ToArray());
        foreach (var g in grandes) Copiar(g.Inicio, ((Flujo)g.N).Datos);
        return salida;
    }
}
