using System.Text.Json;
using Microsoft.Win32;

namespace Sgdi.Firmador;

internal static class Program
{
    private const string Esquema = "sgdi-firma";

    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        try
        {
            if (args.Length == 1 && args[0] == "--registrar") { Registrar(); return Mensaje("Listo: los enlaces de firma de SGDI se abrirán con este agente."); }
            if (args.Length == 1 && args[0] == "--quitar") { Quitar(); return Mensaje("Se quitó el registro del agente."); }
            if (args.Length != 1) return Mensaje($"Agente de firma y escaneo de SGDI {Protocolo.Version}.\n\nSe abre desde el sistema al firmar, al ingresar con firma digital o al escanear hacia un lote de digitalización.\nPara instalarlo en este usuario: SgdiFirmador.exe --registrar");
            var (servidores, huellaCodigo) = Configuracion();
            var solicitud = Protocolo.Interpretar(args[0], servidores);
            Actualizacion.RevisarAsync(solicitud.Servidor, huellaCodigo).GetAwaiter().GetResult();
            if (solicitud.Accion == "escanear")
            {
                using var escaneo = new VentanaEscaneo(solicitud);
                Application.Run(escaneo);
                return escaneo.DialogResult == DialogResult.OK ? 0 : 1;
            }
            using var ventana = new VentanaFirma(solicitud);
            Application.Run(ventana);
            return ventana.DialogResult == DialogResult.OK ? 0 : 1;
        }
        catch (ErrorAgente ex)
        {
            MessageBox.Show(ex.Message, "Agente de firma de SGDI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 2;
        }
    }

    private static int Mensaje(string texto)
    {
        MessageBox.Show(texto, "Agente de firma de SGDI", MessageBoxButtons.OK, MessageBoxIcon.Information);
        return 0;
    }

    /// <summary>
    /// Lista de servidores permitidos: primero la de la organización (%ProgramData%\SGDI\firmador.json, la fija el instalador),
    /// si no, la que acompaña al ejecutable.
    /// </summary>
    private static (List<string> Servidores, string? HuellaFirmaCodigo) Configuracion()
    {
        foreach (var ruta in new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SGDI", "firmador.json"),
                                     Path.Combine(AppContext.BaseDirectory, "firmador.json") })
        {
            if (!File.Exists(ruta)) continue;
            using var doc = JsonDocument.Parse(File.ReadAllText(ruta));
            if (doc.RootElement.TryGetProperty("servidores", out var s))
                return (s.EnumerateArray().Select(x => x.GetString()).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!).ToList(),
                    doc.RootElement.TryGetProperty("huellaFirmaCodigo", out var h) ? h.GetString() : null);
        }
        throw new ErrorAgente("El agente no tiene servidores autorizados (firmador.json).");
    }

    /// <summary>Registra el protocolo para el usuario actual (no requiere permisos de administrador).</summary>
    private static void Registrar()
    {
        var exe = Environment.ProcessPath ?? throw new ErrorAgente("No se pudo ubicar el ejecutable.");
        using var raiz = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{Esquema}");
        raiz.SetValue("", "URL:Agente de firma de SGDI");
        raiz.SetValue("URL Protocol", "");
        using (var icono = raiz.CreateSubKey("DefaultIcon")) icono.SetValue("", $"\"{exe}\",0");
        using var comando = raiz.CreateSubKey(@"shell\open\command");
        comando.SetValue("", $"\"{exe}\" \"%1\"");
    }

    private static void Quitar() => Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{Esquema}", throwOnMissingSubKey: false);
}
