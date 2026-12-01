using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Sgdi.Firmador;

public sealed record VersionPublicada(string? Version, string? Url, string? Sha256);

/// <summary>
/// Actualización verificada: el servidor publica versión, URL y SHA-256 del instalador. El agente solo descarga desde el
/// mismo servidor autorizado, compara la huella y exige que el instalador tenga una firma Authenticode válida de la
/// organización (huella del certificado fijada en firmador.json). Si algo no coincide, no instala nada.
/// </summary>
public static class Actualizacion
{
    public static async Task RevisarAsync(Uri servidor, string? huellaFirmaCodigo)
    {
        VersionPublicada? v;
        try
        {
            using var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = servidor, Timeout = TimeSpan.FromSeconds(5) };
            v = await c.GetFromJsonAsync<VersionPublicada>("api/publico/agente");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException) { return; }
        if (v?.Version is null || !Version.TryParse(v.Version, out var nueva) || !Version.TryParse(Protocolo.Version, out var actual) || nueva <= actual) return;
        if (string.IsNullOrWhiteSpace(v.Url) || string.IsNullOrWhiteSpace(v.Sha256)) return;
        if (string.IsNullOrWhiteSpace(huellaFirmaCodigo))
        {
            MessageBox.Show($"Hay una versión nueva del agente ({v.Version}). Este equipo no tiene configurada la huella del certificado de firma de código, así que no se instala sola: pida a soporte que la instale.",
                "Agente de firma de SGDI", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show($"Hay una versión nueva del agente ({v.Version}). ¿Instalarla ahora?", "Agente de firma de SGDI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        try
        {
            var archivo = await DescargarAsync(servidor, v);
            if (!FirmaValida(archivo, huellaFirmaCodigo))
            {
                File.Delete(archivo);
                throw new ErrorAgente("El instalador no tiene la firma de código esperada de la organización: no se instaló.");
            }
            // La versión la declara el servidor: se comprueba que el instalador sea de verdad esa versión (más nueva), para
            // que un servidor comprometido no pueda reinstalar una versión vieja firmada con vulnerabilidades conocidas.
            if (VersionMsi(archivo) is not { } real || !Version.TryParse(real, out var vReal) || vReal != nueva)
            {
                File.Delete(archivo);
                throw new ErrorAgente("La versión del instalador no coincide con la publicada: no se instaló.");
            }
            Process.Start(new ProcessStartInfo(archivo) { UseShellExecute = true });
            Environment.Exit(0);
        }
        catch (Exception ex) when (ex is ErrorAgente or HttpRequestException or IOException or CryptographicException)
        {
            MessageBox.Show(ex.Message, "Agente de firma de SGDI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static async Task<string> DescargarAsync(Uri servidor, VersionPublicada v)
    {
        var url = new Uri(servidor, v.Url);
        if (!url.AbsolutePath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) throw new ErrorAgente("La actualización debe ser un instalador .msi.");
        // Solo del mismo servidor autorizado (nunca de una dirección que venga de otra parte).
        if (!string.Equals(url.GetLeftPart(UriPartial.Authority), servidor.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase))
            throw new ErrorAgente("La actualización no proviene del servidor autorizado.");
        using var c = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(5), MaxResponseContentBufferSize = TamanoMaximo };
        var bytes = await c.GetByteArrayAsync(url);
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), v.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new ErrorAgente("La huella SHA-256 del instalador no coincide con la publicada: no se instaló.");
        var destino = Path.Combine(Path.GetTempPath(), $"SgdiFirmador-{v.Version}-{Guid.NewGuid():N}.msi");
        await File.WriteAllBytesAsync(destino, bytes);
        return destino;
    }

    private const long TamanoMaximo = 200L * 1024 * 1024;

    /// <summary>ProductVersion del paquete MSI (Windows Installer por COM), o null si no se puede leer.</summary>
    public static string? VersionMsi(string archivo)
    {
        try
        {
            var tipo = Type.GetTypeFromProgID("WindowsInstaller.Installer");
            if (tipo is null) return null;
            dynamic instalador = Activator.CreateInstance(tipo)!;
            dynamic bd = instalador.OpenDatabase(archivo, 0);
            dynamic vista = bd.OpenView("SELECT `Value` FROM `Property` WHERE `Property` = 'ProductVersion'");
            vista.Execute();
            dynamic? fila = vista.Fetch();
            return fila is null ? null : (string)fila.StringData(1);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException) { return null; }
    }

    /// <summary>Firma Authenticode válida (WinVerifyTrust) y emitida con el certificado cuya huella está fijada.</summary>
    public static bool FirmaValida(string archivo, string huellaEsperada)
    {
        if (!WinVerifyTrust(archivo)) return false;
#pragma warning disable SYSLIB0057 // el certificado del firmante de un archivo con Authenticode
        using var firmante = new X509Certificate2(X509Certificate.CreateFromSignedFile(archivo));
#pragma warning restore SYSLIB0057
        return string.Equals(firmante.GetCertHashString(HashAlgorithmName.SHA256), huellaEsperada.Replace(":", "").Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
    }

    private static bool WinVerifyTrust(string archivo)
    {
        var accion = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        var info = new WinTrustFileInfo { cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(), pcwszFilePath = archivo };
        var pInfo = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
        try
        {
            Marshal.StructureToPtr(info, pInfo, false);
            var datos = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(), dwUIChoice = 2 /* sin interfaz */, fdwRevocationChecks = 1 /* cadena completa */,
                dwUnionChoice = 1 /* archivo */, pFile = pInfo, dwStateAction = 0, dwProvFlags = 0x80 /* revocación de toda la cadena */,
            };
            return WinVerifyTrustNativo(IntPtr.Zero, ref accion, ref datos) == 0;
        }
        finally { Marshal.FreeHGlobal(pInfo); }
    }

    [DllImport("wintrust.dll", EntryPoint = "WinVerifyTrust", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int WinVerifyTrustNativo(IntPtr hwnd, ref Guid accion, ref WinTrustData datos);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFileInfo
    {
        public uint cbStruct;
        [MarshalAs(UnmanagedType.LPWStr)] public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
