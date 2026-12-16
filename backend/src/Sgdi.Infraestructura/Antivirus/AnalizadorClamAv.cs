using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Sgdi.Infraestructura.Antivirus;

/// <summary>Resultado de analizar un archivo. <c>Analizado=false</c> si el antivirus no estaba disponible o el archivo excede su límite.</summary>
public sealed record ResultadoAntivirus(bool Analizado, bool Limpio, string? Amenaza, string? Detalle = null)
{
    public static readonly ResultadoAntivirus SinAnalizar = new(false, true, null, "Antivirus no configurado.");
}

/// <summary>Se rechaza un archivo porque el antivirus encontró una amenaza.</summary>
public sealed class ArchivoInfectadoException(string amenaza)
    : Exception("El archivo fue bloqueado porque el antivirus detectó una amenaza («" + amenaza + "»). No se guardó.")
{
    public string Amenaza { get; } = amenaza;
}

/// <summary>El antivirus es obligatorio pero no respondió: no se guarda nada sin analizar.</summary>
public sealed class AntivirusNoDisponibleException(string detalle)
    : Exception("No se pudo analizar el archivo con el antivirus. Intente de nuevo en unos minutos. (" + detalle + ")");

/// <summary>Sesión de análisis en curso: recibe el contenido por segmentos mientras se cifra y al final da el veredicto.</summary>
public interface ISesionAntivirus : IAsyncDisposable
{
    ValueTask EnviarAsync(ReadOnlyMemory<byte> segmento, CancellationToken ct);
    Task<ResultadoAntivirus> TerminarAsync(CancellationToken ct);
}

public interface IAnalizadorAntivirus
{
    bool Configurado { get; }
    bool Obligatorio { get; }
    /// <summary>Abre una sesión de análisis; null si no hay antivirus (o no respondió y no es obligatorio).</summary>
    Task<ISesionAntivirus?> AbrirAsync(CancellationToken ct);
    /// <summary>Versión de firmas del antivirus, o null si no responde.</summary>
    Task<string?> VersionAsync(CancellationToken ct);
}

/// <summary>
/// ClamAV por el protocolo de clamd (INSTREAM sobre TCP). El contenido viaja en claro solo por la red interna
/// hacia el contenedor del antivirus y nunca se escribe en disco. Configuración: <c>Antivirus:Host</c>,
/// <c>Antivirus:Puerto</c> (3310) y <c>Antivirus:Obligatorio</c> (si es true y clamd no responde, no se acepta el archivo).
/// </summary>
public sealed class AnalizadorClamAv(IConfiguration config, ILogger<AnalizadorClamAv> log) : IAnalizadorAntivirus
{
    private readonly string? _host = config["Antivirus:Host"] is { Length: > 0 } h ? h : null;
    private readonly int _puerto = config.GetValue("Antivirus:Puerto", 3310);
    private readonly TimeSpan _espera = TimeSpan.FromSeconds(config.GetValue("Antivirus:SegundosEspera", 60));

    public bool Configurado => _host is not null;
    public bool Obligatorio { get; } = config.GetValue("Antivirus:Obligatorio", false);

    public async Task<ISesionAntivirus?> AbrirAsync(CancellationToken ct)
    {
        if (_host is null) return null;
        try
        {
            var cliente = new TcpClient { ReceiveTimeout = (int)_espera.TotalMilliseconds, SendTimeout = (int)_espera.TotalMilliseconds };
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(5));
            await cliente.ConnectAsync(_host, _puerto, limite.Token);
            var flujo = cliente.GetStream();
            await flujo.WriteAsync("zINSTREAM\0"u8.ToArray(), ct);
            return new Sesion(cliente, flujo, log);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException && !ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "El antivirus ({Host}:{Puerto}) no respondió", _host, _puerto);
            if (Obligatorio) throw new AntivirusNoDisponibleException("sin conexión");
            return null;
        }
    }

    public async Task<string?> VersionAsync(CancellationToken ct)
    {
        if (_host is null) return null;
        try
        {
            using var cliente = new TcpClient();
            using var limite = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limite.CancelAfter(TimeSpan.FromSeconds(5));
            await cliente.ConnectAsync(_host, _puerto, limite.Token);
            var flujo = cliente.GetStream();
            await flujo.WriteAsync("zVERSION\0"u8.ToArray(), limite.Token);
            return (await LeerRespuestaAsync(flujo, limite.Token)).Trim();
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException or IOException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    internal static async Task<string> LeerRespuestaAsync(Stream flujo, CancellationToken ct)
    {
        var buffer = new byte[512];
        var texto = new StringBuilder();
        int n;
        while ((n = await flujo.ReadAsync(buffer, ct)) > 0)
        {
            var fin = Array.IndexOf(buffer, (byte)0, 0, n);
            texto.Append(Encoding.ASCII.GetString(buffer, 0, fin < 0 ? n : fin));
            if (fin >= 0 || texto.Length > 4096) break;
        }
        return texto.ToString();
    }

    /// <summary>Interpreta la respuesta de clamd: «stream: OK», «stream: X FOUND» o «… ERROR».</summary>
    public static ResultadoAntivirus Interpretar(string respuesta)
    {
        var r = respuesta.Trim();
        if (r.EndsWith(" OK", StringComparison.Ordinal)) return new(true, true, null);
        if (r.EndsWith(" FOUND", StringComparison.Ordinal))
        {
            var cuerpo = r[..^" FOUND".Length];
            var dos = cuerpo.IndexOf(": ", StringComparison.Ordinal);
            var amenaza = (dos >= 0 ? cuerpo[(dos + 2)..] : cuerpo).Trim();
            return new(true, false, amenaza.Length > 200 ? amenaza[..200] : amenaza);
        }
        return new(false, true, null, r.Length > 300 ? r[..300] : r);
    }

    private sealed class Sesion(TcpClient cliente, NetworkStream flujo, ILogger log) : ISesionAntivirus
    {
        private bool _fallo;
        private readonly byte[] _largo = new byte[4];

        public async ValueTask EnviarAsync(ReadOnlyMemory<byte> segmento, CancellationToken ct)
        {
            if (_fallo || segmento.IsEmpty) return;
            try
            {
                // clamd acepta bloques con su largo en 4 bytes big-endian.
                for (var i = 0; i < segmento.Length; i += 1 << 20)
                {
                    var parte = segmento.Slice(i, Math.Min(1 << 20, segmento.Length - i));
                    BinaryPrimitives.WriteUInt32BigEndian(_largo, (uint)parte.Length);
                    await flujo.WriteAsync(_largo, ct);
                    await flujo.WriteAsync(parte, ct);
                }
            }
            catch (IOException ex)
            {
                // Suele ser el límite de tamaño de clamd (StreamMaxLength): cierra la conexión y responde al leer.
                log.LogDebug(ex, "clamd cortó la recepción del archivo");
                _fallo = true;
            }
        }

        public async Task<ResultadoAntivirus> TerminarAsync(CancellationToken ct)
        {
            try
            {
                if (!_fallo) await flujo.WriteAsync(new byte[4], ct);
                return Interpretar(await LeerRespuestaAsync(flujo, ct));
            }
            catch (IOException ex)
            {
                return new(false, true, null, ex.Message);
            }
        }

        public ValueTask DisposeAsync()
        {
            cliente.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Flujo de lectura que entrega a la sesión de antivirus cada segmento que pasa por él.</summary>
internal sealed class FlujoAnalizado(Stream origen, ISesionAntivirus sesion) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count).GetAwaiter().GetResult();
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var n = await origen.ReadAsync(buffer, ct);
        if (n > 0) await sesion.EnviarAsync(buffer[..n], ct);
        return n;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
