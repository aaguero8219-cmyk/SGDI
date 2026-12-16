using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Antivirus;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Infraestructura.Almacenamiento;

public sealed record ArchivoGuardado(string Proveedor, string Ubicacion, ResultadoCifrado Cifrado);

/// <summary>
/// Elige el proveedor según el nivel de acceso (reglas en Parametrización), cifra el archivo y lo guarda.
/// El archivo en claro solo existe en memoria por segmentos: nunca toca el disco ni el proveedor sin cifrar.
/// </summary>
public sealed class ServicioAlmacenamiento(IEnumerable<IProveedorAlmacenamiento> proveedores, CifradoEnvolvente cifrado, IServicioParametros parametros, TimeProvider reloj,
    IAnalizadorAntivirus? antivirus = null)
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
        // El antivirus recibe el contenido a medida que se cifra; se guarda en el proveedor solo si salió limpio.
        await using var sesion = antivirus is null ? null : await antivirus.AbrirAsync(ct);
        var r = await cifrado.CifrarAsync(sesion is null ? contenido : new FlujoAnalizado(contenido, sesion), buffer, ct);
        if (sesion is not null)
        {
            var veredicto = await sesion.TerminarAsync(ct);
            if (!veredicto.Limpio) throw new ArchivoInfectadoException(veredicto.Amenaza ?? "desconocida");
            if (!veredicto.Analizado && antivirus!.Obligatorio) throw new AntivirusNoDisponibleException(veredicto.Detalle ?? "sin respuesta");
        }
        buffer.Position = 0;
        await proveedor.GuardarAsync(ubicacion, buffer, buffer.Length, ct);
        return new ArchivoGuardado(proveedor.Codigo, ubicacion, r);
    }

    /// <summary>Cifra y guarda un archivo de trabajo (el .docx de un borrador o plantilla) y devuelve su referencia.</summary>
    public async Task<Dominio.Produccion.ArchivoCifrado> GuardarArchivoAsync(byte[] contenido, string nivelAcceso, CancellationToken ct)
    {
        await using var flujo = new MemoryStream(contenido, writable: false);
        var g = await GuardarAsync(flujo, nivelAcceso, ct);
        return new Dominio.Produccion.ArchivoCifrado
        {
            Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId,
            HuellaSha256 = g.Cifrado.HuellaSha256, Tamano = g.Cifrado.Tamano,
        };
    }

    /// <summary>Descifra un archivo de trabajo completo en memoria y comprueba su huella.</summary>
    public async Task<byte[]> LeerArchivoAsync(Dominio.Produccion.ArchivoCifrado a, CancellationToken ct)
    {
        await using var origen = await Proveedor(a.Proveedor).AbrirAsync(a.Ubicacion, ct);
        using var salida = new MemoryStream();
        var huella = await cifrado.DescifrarAsync(origen, salida, a.DekEnvuelta, a.KekId, ct);
        if (!string.Equals(huella, a.HuellaSha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("La huella del archivo de trabajo no coincide.");
        return salida.ToArray();
    }

    /// <summary>Borra un archivo de trabajo reemplazado (si falla, el objeto cifrado queda huérfano y sin uso).</summary>
    public async Task EliminarArchivoAsync(Dominio.Produccion.ArchivoCifrado a, CancellationToken ct)
    {
        try { await Proveedor(a.Proveedor).EliminarAsync(a.Ubicacion, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    /// <summary>
    /// Repositorios de respaldo fuera de línea (secundario y terciario) que están elegidos, sin repetir.
    /// Un repositorio que no está configurado se devuelve igual, para que la pantalla de estado lo muestre.
    /// </summary>
    public async Task<IReadOnlyList<(string Rol, IProveedorAlmacenamiento Proveedor)>> RespaldosAsync(CancellationToken ct)
    {
        var l = new List<(string, IProveedorAlmacenamiento)>();
        foreach (var (rol, clave) in new[] { ("secundario", ClavesParametro.RepositorioSecundario), ("terciario", ClavesParametro.RepositorioTerciario) })
        {
            var codigo = await parametros.TextoAsync(clave, ct);
            if (string.IsNullOrWhiteSpace(codigo) || l.Any(x => x.Item2.Codigo == codigo)) continue;
            var p = Proveedores.FirstOrDefault(x => x.Codigo == codigo);
            if (p is not null) l.Add((rol, p));
        }
        return l;
    }

    /// <summary>
    /// Descifra una versión hacia la salida y devuelve la huella calculada (para comparar con la registrada).
    /// Si el repositorio principal no se puede abrir (caído o sin el objeto) y se permiten las réplicas, lee la copia del
    /// repositorio secundario o terciario: es el mismo archivo cifrado y la huella se comprueba igual.
    /// </summary>
    public async Task<string> LeerAsync(VersionDocumento v, Stream salida, CancellationToken ct, bool usarReplicas = true)
    {
        if (v.DestruidaEn is not null) throw new InvalidOperationException("La versión fue destruida por disposición documental.");
        Stream origen;
        try { origen = await Proveedor(v.Proveedor).AbrirAsync(v.Ubicacion, ct); }
        catch (Exception ex) when (usarReplicas && ex is not OperationCanceledException)
        {
            var replica = await AbrirReplicaAsync(v, ct);
            if (replica is null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex);
            origen = replica;
        }
        await using (origen)
            return await cifrado.DescifrarAsync(origen, salida, v.DekEnvuelta, v.KekId, ct);
    }

    private async Task<Stream?> AbrirReplicaAsync(VersionDocumento v, CancellationToken ct)
    {
        foreach (var (_, p) in await RespaldosAsync(ct))
        {
            if (p.Codigo == v.Proveedor || !p.Configurado) continue;
            try { return await p.AbrirAsync(v.Ubicacion, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
        return null;
    }

    /// <summary>
    /// Destrucción criptográfica: se descarta la clave (DEK) de la versión y se borra el objeto cifrado.
    /// Aunque el proveedor conserve copias (versionado, respaldos, WORM), sin la DEK el contenido es irrecuperable.
    /// Devuelve null si todo se borró, o el motivo por el que el objeto no se pudo borrar (la DEK se descarta igual).
    /// </summary>
    public async Task<string?> DestruirAsync(VersionDocumento v, CancellationToken ct)
    {
        string? aviso = null;
        try
        {
            var p = Proveedor(v.Proveedor);
            if (p.Configurado) await p.EliminarAsync(v.Ubicacion, ct);
            else aviso = $"El proveedor «{p.Nombre}» no está configurado; el objeto cifrado queda sin clave.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            aviso = $"No se pudo borrar el objeto cifrado ({ex.GetType().Name}); queda inservible al descartar su clave.";
        }
        // Las copias de los repositorios fuera de línea también se borran (sin la DEK ya no sirven, pero no deben quedar).
        foreach (var (_, p) in await RespaldosAsync(ct))
        {
            if (p.Codigo == v.Proveedor || !p.Configurado) continue;
            try { await p.EliminarAsync(v.Ubicacion, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { }
        }
        v.DekEnvuelta = "destruida";
        v.DestruidaEn = reloj.GetUtcNow();
        return aviso;
    }
}

public sealed class AlmacenamientoNoDisponibleException(string mensaje) : Exception(mensaje);
