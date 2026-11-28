using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Almacenamiento;

public sealed record ArchivoGuardado(string Proveedor, string Ubicacion, ResultadoCifrado Cifrado);

/// <summary>
/// Elige el proveedor según el nivel de acceso (reglas en Parametrización), cifra el archivo y lo guarda.
/// El archivo en claro solo existe en memoria por segmentos: nunca toca el disco ni el proveedor sin cifrar.
/// </summary>
public sealed class ServicioAlmacenamiento(IEnumerable<IProveedorAlmacenamiento> proveedores, CifradoEnvolvente cifrado, IServicioParametros parametros, TimeProvider reloj)
{
    public IReadOnlyList<IProveedorAlmacenamiento> Proveedores { get; } = proveedores.ToList();

    public IProveedorAlmacenamiento Proveedor(string codigo)
        => Proveedores.FirstOrDefault(p => p.Codigo == codigo) ?? throw new InvalidOperationException($"Proveedor «{codigo}» desconocido.");

    /// <summary>Proveedor que corresponde a un nivel de acceso según las reglas parametrizadas.</summary>
    public async Task<IProveedorAlmacenamiento> ElegirAsync(string nivelAcceso, CancellationToken ct)
    {
        var regla = nivelAcceso switch
        {
            NivelesAcceso.Restringido => await parametros.TextoAsync(ClavesParametro.ProveedorRestringido, ct),
            NivelesAcceso.Confidencial => await parametros.TextoAsync(ClavesParametro.ProveedorConfidencial, ct),
            _ => null,
        };
        var codigo = string.IsNullOrWhiteSpace(regla) ? await parametros.TextoAsync(ClavesParametro.ProveedorPredeterminado, ct) ?? CodigosProveedor.SistemaArchivos : regla;
        var p = Proveedor(codigo);
        if (!p.Configurado) throw new AlmacenamientoNoDisponibleException($"El proveedor «{p.Nombre}» que corresponde a este nivel de acceso no está configurado.");
        return p;
    }

    public async Task<ArchivoGuardado> GuardarAsync(Stream contenido, string nivelAcceso, CancellationToken ct)
    {
        var proveedor = await ElegirAsync(nivelAcceso, ct);
        var ahora = reloj.GetUtcNow();
        var ubicacion = $"{ahora:yyyy}/{ahora:MM}/{Guid.CreateVersion7():N}.sgdi";
        // El contenido cifrado se prepara en un temporal propio (se borra al cerrar) para conocer su largo exacto.
        var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-{Guid.NewGuid():N}.tmp");
        await using var buffer = new FileStream(temporal, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        var r = await cifrado.CifrarAsync(contenido, buffer, ct);
        buffer.Position = 0;
        await proveedor.GuardarAsync(ubicacion, buffer, buffer.Length, ct);
        return new ArchivoGuardado(proveedor.Codigo, ubicacion, r);
    }

    /// <summary>Descifra una versión hacia la salida y devuelve la huella calculada (para comparar con la registrada).</summary>
    public async Task<string> LeerAsync(VersionDocumento v, Stream salida, CancellationToken ct)
    {
        await using var origen = await Proveedor(v.Proveedor).AbrirAsync(v.Ubicacion, ct);
        return await cifrado.DescifrarAsync(origen, salida, v.DekEnvuelta, v.KekId, ct);
    }
}

public sealed class AlmacenamientoNoDisponibleException(string mensaje) : Exception(mensaje);
