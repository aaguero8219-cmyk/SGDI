using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Dominio.Comun;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Edicion;

namespace Sgdi.Pruebas;

public sealed class PruebasEdicion : IDisposable
{
    private readonly string _ruta = Path.Combine(Path.GetTempPath(), $"sgdi-edicion-{Guid.NewGuid():N}");

    public void Dispose()
    {
        try { Directory.Delete(_ruta, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Imitación de SharePoint: guarda la copia en memoria y deja «editarla».</summary>
    private sealed class ProveedorFalso : IProveedorEdicion
    {
        public readonly Dictionary<string, byte[]> Archivos = [];
        public bool Configurado => true;
        public Task<ArchivoRemoto> SubirAsync(string nombre, byte[] contenido, CancellationToken ct)
        {
            var id = Guid.NewGuid().ToString("N");
            Archivos[id] = contenido;
            return Task.FromResult(new ArchivoRemoto(id, $"https://empresa.sharepoint.com/edicion/{nombre}"));
        }
        public Task<byte[]> DescargarAsync(string itemId, CancellationToken ct) => Task.FromResult(Archivos[itemId]);
        public Task BorrarAsync(string itemId, CancellationToken ct) { Archivos.Remove(itemId); return Task.CompletedTask; }
    }

    private (ServiceProvider Sp, ProveedorFalso Falso) Servicios()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Datos:Proveedor"] = "Memoria", ["Datos:NombreMemoria"] = Guid.NewGuid().ToString(),
            ["Almacenamiento:SistemaArchivos:Ruta"] = _ruta, ["Almacenamiento:Claves:Activa"] = "k",
            ["Almacenamiento:Claves:Lista:k"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["Busqueda:Indexar"] = "false", ["Preservacion:Verificar"] = "false", ["Ia:Indexar"] = "false",
        }).Build();
        var s = new ServiceCollection();
        s.AddLogging();
        s.AddSingleton<IConfiguration>(config);
        s.AgregarInfraestructura(config);
        s.AddSingleton<IContextoUsuario>(ContextoSistema.Instancia);
        var falso = new ProveedorFalso();
        s.AddSingleton<IProveedorEdicion>(falso);
        return (s.BuildServiceProvider(), falso);
    }

    private static async Task<Documento> DocumentoAsync(SgdiDbContext db, ServicioAlmacenamiento alm, string nombre, byte[] contenido, string nivel = NivelesAcceso.Interno)
    {
        var d = new Documento { Codigo = $"DOC-{Guid.NewGuid():N}"[..16], Titulo = "Informe", TipoDocumental = "INF", NivelAcceso = nivel, CreadoPor = Guid.NewGuid() };
        ArchivoGuardado g;
        using (var ms = new MemoryStream(contenido)) g = await alm.GuardarAsync(ms, nivel, default);
        d.Versiones.Add(new VersionDocumento
        {
            DocumentoId = d.Id, Numero = 1, NombreArchivo = nombre, TipoContenido = "application/octet-stream", Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256,
            Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, CreadoPor = d.CreadoPor,
        });
        db.Documentos.Add(d);
        await db.SaveChangesAsync();
        return d;
    }

    [Fact]
    public async Task Abre_guarda_como_version_nueva_y_no_pisa_otra_version()
    {
        var (sp, falso) = Servicios();
        using var alcance = sp.CreateScope();
        var db = alcance.ServiceProvider.GetRequiredService<SgdiDbContext>();
        var alm = alcance.ServiceProvider.GetRequiredService<ServicioAlmacenamiento>();
        var edicion = alcance.ServiceProvider.GetRequiredService<ServicioEdicion>();
        var yo = Guid.NewGuid();

        // Formato no editable y nivel restringido: no se abren.
        var pdf = await DocumentoAsync(db, alm, "a.pdf", [1, 2, 3]);
        Assert.False((await edicion.AbrirAsync(pdf.Id, yo, default)).Ok);
        var res = await DocumentoAsync(db, alm, "r.docx", [1, 2, 3], NivelesAcceso.Restringido);
        Assert.False((await edicion.AbrirAsync(res.Id, yo, default)).Ok);

        var doc = await DocumentoAsync(db, alm, "informe.docx", "contenido original"u8.ToArray());
        var a = await edicion.AbrirAsync(doc.Id, yo, default);
        Assert.True(a.Ok);
        Assert.Equal(201, a.Estado);
        Assert.Equal("contenido original"u8.ToArray(), falso.Archivos[a.Sesion!.ItemId]);
        // Abrir de nuevo devuelve la misma sesión (una sola edición abierta).
        Assert.Equal(a.Sesion.Id, (await edicion.AbrirAsync(doc.Id, yo, default)).Sesion!.Id);

        // Sin cambios: se cierra sin versión nueva y se borra la copia.
        var sinCambios = await edicion.GuardarAsync(doc.Id, yo, default);
        Assert.True(sinCambios.Ok);
        Assert.Null(sinCambios.VersionNueva);
        Assert.Empty(falso.Archivos);

        // Con cambios: versión 2 cifrada con el contenido editado.
        var b = await edicion.AbrirAsync(doc.Id, yo, default);
        falso.Archivos[b.Sesion!.ItemId] = "contenido editado en Word"u8.ToArray();
        var guardado = await edicion.GuardarAsync(doc.Id, yo, default);
        Assert.Equal(2, guardado.VersionNueva);
        var v2 = await db.Versiones.AsNoTracking().SingleAsync(v => v.DocumentoId == doc.Id && v.Numero == 2);
        using var salida = new MemoryStream();
        await alm.LeerAsync(v2, salida, default);
        Assert.Equal("contenido editado en Word"u8.ToArray(), salida.ToArray());

        // Si mientras se edita aparece otra versión, no se pisa.
        var c = await edicion.AbrirAsync(doc.Id, yo, default);
        db.Versiones.Add(new VersionDocumento
        {
            DocumentoId = doc.Id, Numero = 3, NombreArchivo = "informe.docx", TipoContenido = "x", Tamano = v2.Tamano, HuellaSha256 = "00", Proveedor = v2.Proveedor,
            Ubicacion = v2.Ubicacion, DekEnvuelta = v2.DekEnvuelta, KekId = v2.KekId, CreadoPor = yo,
        });
        await db.SaveChangesAsync();
        var conflicto = await edicion.GuardarAsync(doc.Id, yo, default);
        Assert.False(conflicto.Ok);
        Assert.Equal(409, conflicto.Estado);
        Assert.True((await edicion.DescartarAsync(doc.Id, yo, default)).Ok);
        Assert.Empty(falso.Archivos);
        Assert.Equal(EstadoEdicion.Descartada, (await db.SesionesEdicion.SingleAsync(s => s.Id == c.Sesion!.Id)).Estado);
    }
}
