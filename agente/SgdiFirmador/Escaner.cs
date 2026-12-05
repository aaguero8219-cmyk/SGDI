using System.Runtime.InteropServices;

namespace Sgdi.Firmador;

public sealed record DispositivoEscaner(string Id, string Nombre)
{
    public override string ToString() => Nombre;
}

public enum OrigenPapel { Alimentador, AlimentadorDobleCara, CamaPlana }

/// <summary>Intención de color de WIA (WIA_IPS_CUR_INTENT).</summary>
public enum ModoColor { Color = 1, Grises = 2, BlancoNegro = 4 }

/// <summary>
/// Escaneo con WIA (Windows Image Acquisition), el servicio de imágenes de Windows que traen los controladores de casi todos
/// los escáneres de oficina. Se usa por automatización COM; las llamadas deben hacerse en un hilo STA.
/// </summary>
public static class Escaner
{
    private const string FormatoJpeg = "{B96B3CAE-0728-11D3-9D7B-0000F81EF32E}";
    private const string FormatoBmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";
    private const int TipoEscaner = 1;
    private const int PropSeleccionDocumento = 3088;   // WIA_DPS_DOCUMENT_HANDLING_SELECT: 1 alimentador, 2 cama plana, 4 doble cara
    private const int PropPaginas = 3096;              // WIA_DPS_PAGES
    private const int PropIntencion = 6146;            // WIA_IPS_CUR_INTENT
    private const int PropResolucionX = 6147;
    private const int PropResolucionY = 6148;

    private const uint SinPapel = 0x80210003;
    private const uint Atascado = 0x80210002;
    private const uint Ocupado = 0x80210006;
    private const uint Apagado = 0x80210005;
    private const uint TapaAbierta = 0x80210016;
    private const uint Cancelado = 0x80210064;
    private const uint ArgumentoInvalido = 0x80070057;

    private static dynamic Administrador()
    {
        var tipo = Type.GetTypeFromProgID("WIA.DeviceManager")
            ?? throw new ErrorAgente("Este equipo no tiene el servicio de imágenes de Windows (WIA). Instale el controlador de su escáner.");
        return Activator.CreateInstance(tipo)!;
    }

    /// <summary>Ejecuta una función en un hilo STA (WIA lo exige) y devuelve su resultado.</summary>
    public static Task<T> EnStaAsync<T>(Func<T> fn)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var hilo = new Thread(() =>
        {
            try { tcs.SetResult(fn()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true };
        hilo.SetApartmentState(ApartmentState.STA);
        hilo.Start();
        return tcs.Task;
    }

    public static List<DispositivoEscaner> Listar()
    {
        var lista = new List<DispositivoEscaner>();
        dynamic dm = Administrador();
        foreach (dynamic info in dm.DeviceInfos)
        {
            if ((int)info.Type != TipoEscaner) continue;
            string id = info.DeviceID;
            lista.Add(new DispositivoEscaner(id, Leer(info.Properties, "Name") as string ?? id));
        }
        return lista;
    }

    private static object? Leer(dynamic propiedades, string nombre)
    {
        foreach (dynamic p in propiedades)
            if ((string)p.Name == nombre) return p.Value;
        return null;
    }

    private static void Fijar(dynamic propiedades, int id, object valor)
    {
        foreach (dynamic p in propiedades)
        {
            if ((int)p.PropertyID != id) continue;
            // Algunos controladores no admiten el valor (por ejemplo, 300 ppp en modo borrador): se deja el suyo.
            try { p.Value = valor; } catch (COMException) { }
            return;
        }
    }

    /// <summary>
    /// Escanea: con alimentador, todas las hojas hasta que se acaba el papel; en cama plana, una. Cada imagen se guarda en
    /// <paramref name="carpeta"/> y se informa con <paramref name="alPagina"/> apenas llega. Devuelve cuántas se escanearon.
    /// </summary>
    public static int Escanear(string idDispositivo, OrigenPapel origen, ModoColor color, int dpi, string carpeta, Action<string> alPagina, Func<bool> detener)
    {
        dynamic dm = Administrador();
        dynamic? info = null;
        foreach (dynamic d in dm.DeviceInfos)
            if ((string)d.DeviceID == idDispositivo) { info = d; break; }
        if (info is null) throw new ErrorAgente("No se encontró el escáner. Revise que esté encendido y conectado, y pulse «Actualizar».");
        dynamic dispositivo;
        try { dispositivo = info.Connect(); }
        catch (COMException ex) { throw new ErrorAgente(Mensaje(ex)); }

        Fijar(dispositivo.Properties, PropSeleccionDocumento, origen switch { OrigenPapel.CamaPlana => 2, OrigenPapel.Alimentador => 1, _ => 1 | 4 });
        Fijar(dispositivo.Properties, PropPaginas, 1);
        dynamic? item = null;
        foreach (dynamic i in dispositivo.Items) { item = i; break; }
        if (item is null) throw new ErrorAgente("El escáner no ofrece ninguna fuente de imagen.");
        Fijar(item.Properties, PropIntencion, (int)color);
        Fijar(item.Properties, PropResolucionX, dpi);
        Fijar(item.Properties, PropResolucionY, dpi);

        var formato = FormatoJpeg;
        var n = 0;
        while (!detener())
        {
            dynamic imagen;
            try { imagen = item.Transfer(formato); }
            catch (COMException ex) when ((uint)ex.HResult == ArgumentoInvalido && formato == FormatoJpeg)
            {
                // El controlador no entrega JPEG: se pide BMP y el agente lo convierte.
                formato = FormatoBmp;
                continue;
            }
            catch (COMException ex) when ((uint)ex.HResult == SinPapel && n > 0) { break; }
            catch (COMException ex) { throw new ErrorAgente(Mensaje(ex)); }
            string extension = imagen.FileExtension;
            var ruta = Path.Combine(carpeta, $"wia-{Guid.NewGuid():N}.{extension.TrimStart('.')}");
            imagen.SaveFile(ruta);
            n++;
            alPagina(ruta);
            if (origen == OrigenPapel.CamaPlana) break;
        }
        return n;
    }

    private static string Mensaje(COMException ex) => (uint)ex.HResult switch
    {
        SinPapel => "No hay papel en el alimentador. Coloque las hojas y vuelva a escanear (o elija «Cama plana»).",
        Atascado => "Se atascó el papel. Retírelo y vuelva a escanear las hojas que faltan.",
        Ocupado => "El escáner está ocupado. Espere a que termine y vuelva a intentar.",
        Apagado => "El escáner no responde. Revise que esté encendido y conectado.",
        TapaAbierta => "La tapa del escáner está abierta.",
        Cancelado => "Se canceló el escaneo.",
        _ => $"El escáner devolvió un error ({ex.Message.Trim()}).",
    };
}
