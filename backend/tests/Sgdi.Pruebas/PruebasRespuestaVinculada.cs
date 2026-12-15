using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>
/// Respuesta vinculada: al emitir la respuesta se atiende lo que el documento original tenía abierto para quien respondió
/// (lo suyo, lo de su unidad sin asignar y lo de quien suple); lo de otras personas sigue abierto.
/// </summary>
public class PruebasRespuestaVinculada
{
    private static readonly Guid Unidad = Guid.NewGuid();
    private static readonly Guid Otra = Guid.NewGuid();
    private static readonly Guid Yo = Guid.NewGuid();
    private static readonly Guid Colega = Guid.NewGuid();
    private static readonly Guid Titular = Guid.NewGuid();
    private static readonly Guid Jefa = Guid.NewGuid();
    private static readonly Guid Registro = Guid.NewGuid();

    private sealed class SinParametros : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class SinProveedor : IProveedorCorreo
    {
        public bool Configurado => false;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    private static async Task<(SgdiDbContext Db, Documento Original)> BaseAsync()
    {
        var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Usuarios.AddRange(
            new Usuario { Id = Yo, NombreUsuario = "yo", NombreCompleto = "José Chaves", Correo = "yo@e", UnidadId = Unidad },
            new Usuario { Id = Colega, NombreUsuario = "co", NombreCompleto = "Silvia Navarro", Correo = "co@e", UnidadId = Unidad },
            new Usuario { Id = Titular, NombreUsuario = "ti", NombreCompleto = "Mariela Jiménez", Correo = "ti@e", UnidadId = Unidad },
            new Usuario { Id = Jefa, NombreUsuario = "je", NombreCompleto = "Jefa", Correo = "je@e", UnidadId = Unidad },
            new Usuario { Id = Registro, NombreUsuario = "re", NombreCompleto = "Recepción", Correo = "re@e", UnidadId = Otra });
        var doc = new Documento { Codigo = "DOC-2026-000001", Titulo = "Solicitud", TipoDocumental = "OFI", UnidadId = Otra };
        db.Documentos.Add(doc);
        await db.SaveChangesAsync();
        return (db, doc);
    }

    private static Distribucion Dist(Guid doc, Guid? persona, Guid unidad, Guid enviadoPor, Guid? origen = null, EstadoDistribucion estado = EstadoDistribucion.Pendiente)
        => new() { DocumentoId = doc, UsuarioDestinoId = persona, UnidadDestinoId = unidad, EnviadoPor = enviadoPor, OrigenId = origen, Asignacion = origen is not null, Estado = estado };

    private static Task<int> ResponderAsync(SgdiDbContext db, Bitacora bit, Guid original, params Solicitante[] personas)
        => RecepcionDistribucion.AtenderConRespuestaAsync(db, bit, new ServicioNotificaciones(db, new SinParametros(), new SinProveedor()), personas,
            original, Guid.NewGuid(), "FIN-OFI-0001-2026", DateTimeOffset.UtcNow, CancellationToken.None);

    [Fact]
    public async Task Atiende_lo_propio_lo_de_la_unidad_sin_asignar_y_lo_suplido_pero_no_lo_de_otros()
    {
        var (db, doc) = await BaseAsync();
        await using var _ = db;
        var mia = Dist(doc.Id, Yo, Unidad, Registro);
        var deColega = Dist(doc.Id, Colega, Unidad, Registro);
        var delTitular = Dist(doc.Id, Titular, Unidad, Registro, estado: EstadoDistribucion.Recibida);
        var aLaUnidad = Dist(doc.Id, null, Unidad, Registro);
        var yaAtendida = Dist(doc.Id, Yo, Unidad, Registro, estado: EstadoDistribucion.Atendida);
        db.Distribuciones.AddRange(mia, deColega, delTitular, aLaUnidad, yaAtendida);
        await db.SaveChangesAsync();
        var hoy = Suplencias.Dia(DateTimeOffset.UtcNow);
        var yo = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer })
        {
            Suplidos = [Titular], Suplencias = [new SuplenciaActiva(Guid.NewGuid(), Titular, "Mariela Jiménez", null, null, hoy)],
        };
        var bit = new Bitacora();

        Assert.Equal(3, await ResponderAsync(db, bit, doc.Id, yo));

        var estados = await db.Distribuciones.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x);
        Assert.Equal(EstadoDistribucion.Atendida, estados[mia.Id].Estado);
        Assert.Equal(EstadoDistribucion.Atendida, estados[delTitular.Id].Estado);
        Assert.Equal(EstadoDistribucion.Atendida, estados[aLaUnidad.Id].Estado);
        Assert.Equal(EstadoDistribucion.Pendiente, estados[deColega.Id].Estado);
        Assert.Equal("Respondido con FIN-OFI-0001-2026.", estados[mia.Id].Respuesta);
        Assert.Equal(Yo, estados[mia.Id].AtendidoPor);
        Assert.Contains(bit.Eventos, e => e.Descripcion!.Contains("(en suplencia de Mariela Jiménez)"));
        // Quien lo distribuyó se entera de cada atención.
        Assert.Equal(3, await db.Notificaciones.CountAsync(n => n.UsuarioId == Registro));
    }

    [Fact]
    public async Task La_asignacion_atendida_con_la_respuesta_cierra_su_origen_y_lo_asignado_a_otro_queda_abierto()
    {
        var (db, doc) = await BaseAsync();
        await using var _ = db;
        // A la unidad, asignado a mí por la jefatura; y otra distribución a la unidad, asignada a una colega.
        var origen = Dist(doc.Id, null, Unidad, Registro, estado: EstadoDistribucion.Recibida);
        var otroOrigen = Dist(doc.Id, null, Unidad, Registro, estado: EstadoDistribucion.Recibida);
        db.Distribuciones.AddRange(origen, otroOrigen);
        await db.SaveChangesAsync();
        var asignada = Dist(doc.Id, Yo, Unidad, Jefa, origen.Id);
        var aColega = Dist(doc.Id, Colega, Unidad, Jefa, otroOrigen.Id);
        db.Distribuciones.AddRange(asignada, aColega);
        await db.SaveChangesAsync();

        Assert.Equal(1, await ResponderAsync(db, new Bitacora(), doc.Id, new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer })));

        var estados = await db.Distribuciones.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Estado);
        Assert.Equal(EstadoDistribucion.Atendida, estados[asignada.Id]);
        Assert.Equal(EstadoDistribucion.Atendida, estados[origen.Id]);
        Assert.Equal(EstadoDistribucion.Pendiente, estados[aColega.Id]);
        Assert.Equal(EstadoDistribucion.Recibida, estados[otroOrigen.Id]);
        // Avisos a la jefatura que asignó y a quien envió el documento a la unidad.
        Assert.Equal(1, await db.Notificaciones.CountAsync(n => n.UsuarioId == Jefa));
        Assert.Equal(1, await db.Notificaciones.CountAsync(n => n.UsuarioId == Registro));
    }

    [Fact]
    public async Task Sin_nada_abierto_no_cambia_nada()
    {
        var (db, doc) = await BaseAsync();
        await using var _ = db;
        db.Distribuciones.Add(Dist(doc.Id, Colega, Unidad, Registro));
        await db.SaveChangesAsync();
        var bit = new Bitacora();
        Assert.Equal(0, await ResponderAsync(db, bit, doc.Id, new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer })));
        Assert.Empty(bit.Eventos);
    }
}
