using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>
/// Adjuntos del portal, consulta de documentos recibidos, feriados de Costa Rica, tendencia, informe exportable,
/// carga por persona y búsquedas guardadas con alerta.
/// </summary>
public class PruebasMejorasPortalYGestion
{
    private static readonly Guid Finanzas = Guid.NewGuid();
    private static readonly Guid Jose = Guid.NewGuid();
    private static readonly Guid Ana = Guid.NewGuid();

    private sealed class Parametros : IServicioParametros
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

    private static async Task<(SgdiDbContext Db, ServicioPermisos Permisos)> EscenarioAsync()
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<SgdiDbContext>();
        db.Unidades.Add(new Unidad { Id = Finanzas, Codigo = "FIN", Nombre = "Finanzas" });
        db.Usuarios.AddRange(new Usuario { Id = Jose, NombreUsuario = "jose", NombreCompleto = "José Chaves", Correo = "j@e", UnidadId = Finanzas },
            new Usuario { Id = Ana, NombreUsuario = "ana", NombreCompleto = "Ana Rojas", Correo = "a@e", UnidadId = Finanzas });
        var rol = new Rol { Codigo = "consulta", Nombre = "Consulta" };
        rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosVer });
        db.Roles.Add(rol);
        db.UsuariosRoles.AddRange(new UsuarioRol { UsuarioId = Jose, RolId = rol.Id }, new UsuarioRol { UsuarioId = Ana, RolId = rol.Id });
        await db.SaveChangesAsync();
        return (db, sp.GetRequiredService<ServicioPermisos>());
    }

    // ── 1. Adjuntos del portal ──

    [Fact]
    public void Adjuntos_SeReconocenPorSuContenidoNoPorElNombre()
    {
        Assert.Equal("pdf", PortalCiudadanoApi.TipoAdjunto("%PDF-1.7\n..."u8)?.Ext);
        Assert.Equal("jpg", PortalCiudadanoApi.TipoAdjunto(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0 })?.Ext);
        Assert.Equal("png", PortalCiudadanoApi.TipoAdjunto(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0 })?.Ext);
        Assert.Null(PortalCiudadanoApi.TipoAdjunto("<html><script>alert(1)</script>"u8));
        Assert.Null(PortalCiudadanoApi.TipoAdjunto("MZ\x90\0"u8));   // ejecutable renombrado a .pdf
        Assert.Null(PortalCiudadanoApi.TipoAdjunto([]));
    }

    // ── 2. Consulta de documentos recibidos ──

    [Fact]
    public async Task ConsultaDeDocumento_MuestraUnidadesYPlazoSinNombresNiAsuntoConfidencial()
    {
        var (db, _) = await EscenarioAsync();
        var doc = new Documento { Codigo = "DOC-2026-000100", Titulo = "Oficio de la Contraloría", Asunto = "Solicitud de información", TipoDocumental = "OFI",
            CanalRecepcion = "VENTANILLA", NivelAcceso = NivelesAcceso.Confidencial, UnidadId = Finanzas };
        db.Documentos.Add(doc);
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Ana, Asignacion = true,
            Tipo = TipoDistribucion.Tramite, FechaLimite = new DateOnly(2026, 12, 30) });
        await db.SaveChangesAsync();
        var r = await PortalCiudadanoApi.EstadoDocumentoAsync(db, doc, default);
        Assert.Equal("EnTramite", r.Estado);
        Assert.Equal(["Finanzas"], r.Unidades);
        Assert.Equal(new DateOnly(2026, 12, 30), r.FechaLimite);
        Assert.Null(r.Asunto);   // confidencial: no se muestra el asunto
        var json = System.Text.Json.JsonSerializer.Serialize(r);
        Assert.DoesNotContain("José", json);
    }

    [Fact]
    public void ClaveDeDocumento_VaLigadaAlDocumento()
    {
        var a = Guid.NewGuid();
        var (clave, huella) = PortalCiudadanoApi.NuevaClaveDocumento(a);
        Assert.Equal(10, clave.Length);
        Assert.NotEqual(huella, PortalCiudadanoApi.NuevaClaveDocumento(a).Huella);
    }

    // ── 4. Feriados ──

    [Theory]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    [InlineData(2028, 4, 16)]
    public void Pascua_SeCalculaBien(int anio, int mes, int dia) => Assert.Equal(new DateOnly(anio, mes, dia), FeriadosCostaRica.Pascua(anio));

    [Fact]
    public void FeriadosCostaRica_AgregaSoloLosQueFaltan()
    {
        var existentes = new List<Feriado> { new() { Fecha = new DateOnly(2000, 12, 25), Nombre = "Navidad", Anual = true } };
        var nuevos = FeriadosCostaRica.Faltantes(2027, existentes);
        Assert.DoesNotContain(nuevos, f => f.Nombre == "Navidad");
        Assert.Contains(nuevos, f => f.Nombre == "Jueves Santo" && f.Fecha == new DateOnly(2027, 3, 25) && !f.Anual);
        Assert.Contains(nuevos, f => f.Nombre == "Viernes Santo" && f.Fecha == new DateOnly(2027, 3, 26));
        Assert.Equal(FeriadosCostaRica.Fijos.Length - 1 + 2, nuevos.Count);
        existentes.AddRange(nuevos);
        Assert.Empty(FeriadosCostaRica.Faltantes(2027, existentes));
        // Los anuales ya sirven para 2028; solo falta la Semana Santa de ese año.
        Assert.Equal(2, FeriadosCostaRica.Faltantes(2028, existentes).Count);
        Assert.True(FeriadosCostaRica.FaltanMoviles(2028, existentes));
        Assert.False(FeriadosCostaRica.FaltanMoviles(2027, existentes));
    }

    [Fact]
    public async Task RecordatorioDeDiciembre_UnaSolaVezYSoloSiFalta()
    {
        var (db, _) = await EscenarioAsync();
        var avisos = new ServicioNotificaciones(db, new Parametros(), new SinProveedor());
        Assert.Equal(0, await FeriadosCostaRica.RecordarProximoAnioAsync(db, avisos, new DateOnly(2026, 11, 30), default));
        Assert.Equal(1, await FeriadosCostaRica.RecordarProximoAnioAsync(db, avisos, new DateOnly(2026, 12, 1), default));
        Assert.Equal(0, await FeriadosCostaRica.RecordarProximoAnioAsync(db, avisos, new DateOnly(2026, 12, 2), default));
    }

    // ── 5 y 6. Tendencia e informe ──

    [Fact]
    public async Task Tendencia_DoceMesesConPorcentajeEnPlazo()
    {
        var (db, _) = await EscenarioAsync();
        var doc = new Documento { Codigo = "D1", Titulo = "x", TipoDocumental = "OFI", UnidadId = Finanzas };
        db.Documentos.Add(doc);
        var nov = new DateTimeOffset(2026, 11, 10, 15, 0, 0, TimeSpan.Zero);
        db.Distribuciones.AddRange(
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, EnviadoPor = Ana, Tipo = TipoDistribucion.Tramite, CreadoEn = nov, Estado = EstadoDistribucion.Atendida, AtendidoEn = nov.AddDays(2), FechaLimite = new DateOnly(2026, 11, 20) },
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, EnviadoPor = Ana, Tipo = TipoDistribucion.Tramite, CreadoEn = nov, Estado = EstadoDistribucion.Atendida, AtendidoEn = nov.AddDays(15), FechaLimite = new DateOnly(2026, 11, 20) });
        await db.SaveChangesAsync();
        var t = await TableroGestionApi.TendenciaAsync(db, Finanzas, new DateOnly(2026, 12, 15), default);
        Assert.Equal(12, t.Count);
        Assert.Equal("2026-01", t[0].Mes);
        var n = t.Single(m => m.Mes == "2026-11");
        Assert.Equal((2, 2, 1, 50), (n.Recibidos, n.ConLimite, n.EnPlazo, n.PctEnPlazo!.Value));
        Assert.Null(t.Single(m => m.Mes == "2026-12").PctEnPlazo);
        Assert.DoesNotContain(await TableroGestionApi.TendenciaAsync(db, Guid.NewGuid(), new DateOnly(2026, 12, 15), default), m => m.Recibidos > 0);
    }

    [Fact]
    public void InformeUnidad_PeriodosYCsvSeguro()
    {
        var (d, h, da, ha) = InformeUnidad.Periodos("mes", new DateOnly(2026, 12, 15));
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31)), (d, h, da, ha));
        var (t, th, ta, tha) = InformeUnidad.Periodos("trimestre", new DateOnly(2026, 12, 15));
        Assert.Equal((new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30), new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31)), (t, th, ta, tha));
        var csv = Encoding.UTF8.GetString(InformeUnidad.Csv("Informe", "rango", [new("Recibidos", "3", "2")],
            [new CargaPersona(Jose, "=HYPERLINK(\"http://x\")", 2, 1, 0)]));
        Assert.Contains("Recibidos;3;2", csv);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\")\";2;1;0", csv);
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(InformeUnidad.Pdf("Empresa", "Informe", "rango", [new("Recibidos", "3", "2")], [], DateTimeOffset.UtcNow)[..4]));
    }

    // ── 7. Carga por persona ──

    [Fact]
    public async Task CargaPorPersona_CuentaAbiertosYVencidos()
    {
        var (db, _) = await EscenarioAsync();
        var doc = new Documento { Codigo = "D1", Titulo = "x", TipoDocumental = "OFI", UnidadId = Finanzas };
        db.Documentos.Add(doc);
        db.Distribuciones.AddRange(
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Ana, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 10) },
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Ana, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 16) },
            new Distribucion { DocumentoId = doc.Id, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Ana, Asignacion = true, Estado = EstadoDistribucion.Atendida });
        await db.SaveChangesAsync();
        var c = await CargaPersonas.DeUnidadAsync(db, Finanzas, new DateOnly(2026, 12, 15), default);
        Assert.Equal("José Chaves", c[0].Nombre);
        Assert.Equal((2, 1, 1), (c[0].Abiertos, c[0].Vencidos, c[0].PorVencer));
        Assert.Equal(0, c.Single(x => x.UsuarioId == Ana).Abiertos);
    }

    // ── 8. Búsquedas guardadas ──

    [Fact]
    public void BusquedaGuardada_SoloGuardaFiltrosConocidos()
    {
        Assert.Equal("texto=Contralor%C3%ADa&tipo=OFI", BusquedasGuardadas.Normalizar("?tipo=OFI&pagina=3&texto=Contralor%C3%ADa&orden=fecha&malo=1"));
        var f = BusquedasGuardadas.Leer("texto=Contralor%C3%ADa&tipo=OFI&estado=Registrado&desde=2026-01-01&correspondencia=true&area=no-es-guid");
        Assert.Equal("Contraloría", f.Texto);
        Assert.Equal(EstadoDocumento.Registrado, f.Estado);
        Assert.Equal(new DateOnly(2026, 1, 1), f.Desde);
        Assert.True(f.Correspondencia);
        Assert.Null(f.Area);
    }

    [Fact]
    public async Task AlertaDeBusqueda_AvisaSoloLoNuevoQueCumpleYUnaVez()
    {
        var (db, permisos) = await EscenarioAsync();
        var antes = DateTimeOffset.UtcNow.AddMinutes(-30);
        db.BusquedasGuardadas.Add(new BusquedaGuardada { UsuarioId = Jose, Nombre = "Contraloría", Filtros = "texto=Contralor%C3%ADa", Alerta = true, UltimaRevision = antes });
        db.BusquedasGuardadas.Add(new BusquedaGuardada { UsuarioId = Ana, Nombre = "Sin alerta", Filtros = "texto=Contralor%C3%ADa", Alerta = false, UltimaRevision = antes });
        db.Documentos.AddRange(
            new Documento { Codigo = "D1", CreadoPor = Jose, Titulo = "Oficio", Remitente = "Contraloría General", TipoDocumental = "OFI", UnidadId = Finanzas, CreadoEn = antes.AddMinutes(10) },
            new Documento { Codigo = "D2", CreadoPor = Jose, Titulo = "Factura", Remitente = "Proveedor", TipoDocumental = "FAC", UnidadId = Finanzas, CreadoEn = antes.AddMinutes(10) },
            new Documento { Codigo = "D0", CreadoPor = Jose, Titulo = "Viejo de la Contraloría", TipoDocumental = "OFI", UnidadId = Finanzas, CreadoEn = antes.AddMinutes(-10) });
        await db.SaveChangesAsync();
        var acceso = new ControlAccesoDocumentos(db, permisos, TimeProvider.System);
        var avisos = new ServicioNotificaciones(db, new Parametros(), new SinProveedor());
        var productor = new ServicioProductor(db, new Parametros());
        Assert.Equal(1, await AlertasBusqueda.RevisarAsync(db, acceso, productor, avisos, DateTimeOffset.UtcNow, default));
        var n = await db.Notificaciones.SingleAsync(x => x.Tipo == "busqueda.alerta");
        Assert.Equal(Jose, n.UsuarioId);
        Assert.Contains("D1", n.Titulo);
        Assert.Equal(0, await AlertasBusqueda.RevisarAsync(db, acceso, productor, avisos, DateTimeOffset.UtcNow, default));
    }
}
