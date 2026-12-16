using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>
/// Suplencias, segunda parte: las tareas de flujo del titular pasan al suplente, la firma delegada (el suplente firma «en suplencia
/// de» lo que espera la firma del titular) y la foto de plazos por unidad del tablero.
/// </summary>
public class PruebasFirmaSuplenciaYPlazos
{
    private static readonly Guid UnidadTitular = Guid.NewGuid();
    private static readonly Guid UnidadSuplente = Guid.NewGuid();
    private static readonly Guid Titular = Guid.NewGuid();
    private static readonly Guid Suplente = Guid.NewGuid();
    private static readonly Guid Otro = Guid.NewGuid();

    private sealed class SinCorreo : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class CorreoListo : IProveedorCorreo
    {
        public bool Configurado => true;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private static (ServiceProvider Sp, SgdiDbContext Db) Servicios()
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().BuildServiceProvider();
        return (sp, sp.CreateScope().ServiceProvider.GetRequiredService<SgdiDbContext>());
    }

    /// <summary>Titular y suplente; el titular firma si <paramref name="titularFirma"/>.</summary>
    private static async Task PersonasAsync(SgdiDbContext db, bool titularFirma = true)
    {
        db.Unidades.AddRange(new Unidad { Id = UnidadTitular, Codigo = "T", Nombre = "Finanzas" }, new Unidad { Id = UnidadSuplente, Codigo = "S", Nombre = "Tesorería" });
        db.Usuarios.AddRange(
            new Usuario { Id = Titular, NombreUsuario = "t", NombreCompleto = "Titular", Cargo = "Jefe financiero", Correo = "t@e", UnidadId = UnidadTitular },
            new Usuario { Id = Suplente, NombreUsuario = "s", NombreCompleto = "Suplente", Correo = "s@e", UnidadId = UnidadSuplente },
            new Usuario { Id = Otro, NombreUsuario = "o", NombreCompleto = "Otro", Correo = "o@e", UnidadId = UnidadSuplente });
        if (titularFirma)
        {
            var rol = new Rol { Codigo = "firma", Nombre = "Firma" };
            rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosFirmar });
            db.Roles.Add(rol);
            db.UsuariosRoles.Add(new UsuarioRol { UsuarioId = Titular, RolId = rol.Id });
        }
        await db.SaveChangesAsync();
    }

    private static Delegacion Suplencia(bool firma, int desde = 0, int hasta = 3) => new()
    {
        TitularId = Titular, SuplenteId = Suplente, Desde = Suplencias.Dia(DateTimeOffset.UtcNow).AddDays(desde),
        Hasta = Suplencias.Dia(DateTimeOffset.UtcNow).AddDays(hasta), Firma = firma, Motivo = "Vacaciones",
    };

    // ── Tareas de flujo ──

    private static FlujoTarea Tarea(string nombre, Guid? usuario = null, Guid? rol = null, Guid? unidad = null)
        => new() { PasoId = nombre, PasoNombre = nombre, InstanciaId = Guid.NewGuid(), UsuarioId = usuario, RolId = rol, UnidadId = unidad, CreadaEn = DateTimeOffset.UtcNow };

    [Fact]
    public async Task El_suplente_ve_las_tareas_personales_del_titular_y_las_de_su_unidad_solo_con_jefatura()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        var rolTitular = Guid.NewGuid();
        db.FlujosTareas.AddRange(Tarea("PERSONAL", usuario: Titular), Tarea("UNIDAD", unidad: UnidadTitular), Tarea("ROL", rol: rolTitular), Tarea("AJENA", usuario: Otro));
        await db.SaveChangesAsync();
        string[] Ver(Solicitante s) => FlujosApi.MiasQuery(db, s).Select(t => t.PasoNombre).OrderBy(x => x).ToArray();
        var sinSuplencia = new Solicitante(Suplente, UnidadSuplente, new HashSet<string> { Permisos.DocumentosVer });
        Assert.Empty(Ver(sinSuplencia));
        Assert.Equal(["PERSONAL"], Ver(sinSuplencia with { Suplidos = [Titular] }));
        // Con la jefatura, también lo de la unidad del titular. Las de un rol nunca: son del rol, no de la persona.
        Assert.Equal(["PERSONAL", "UNIDAD"], Ver(sinSuplencia with { Suplidos = [Titular], UnidadesSuplidas = [UnidadTitular] }));
    }

    [Fact]
    public async Task El_aviso_de_una_tarea_personal_llega_al_suplente_y_el_de_un_rol_no()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db);
        db.Delegaciones.Add(Suplencia(firma: false));
        await db.SaveChangesAsync();
        var avisos = new ServicioNotificaciones(db, new SinCorreo(), new CorreoListo());
        await avisos.AUsuariosAsync([Titular], new Aviso("flujo.tarea", "Aprobar: DOC-1", null, "/tareas"), null, CancellationToken.None);
        await avisos.AGrupoAsync([Titular], new Aviso("flujo.tarea", "Revisar: DOC-2", null, "/tareas"), null, CancellationToken.None);
        var copia = Assert.Single(await db.Notificaciones.AsNoTracking().Where(n => n.UsuarioId == Suplente).ToListAsync());
        Assert.Equal("Suplencia de Titular: Aprobar: DOC-1", copia.Titulo);
    }

    // ── Firma delegada ──

    [Theory]
    [InlineData(true, true, true)]    // suplencia con firma y el titular firma
    [InlineData(false, true, false)]  // suplencia sin firma
    [InlineData(true, false, false)]  // el titular no firma: no hay firma que delegar
    public async Task Solo_se_suple_la_firma_si_se_delego_y_el_titular_firma(bool conFirma, bool titularFirma, bool espera)
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db, titularFirma);
        db.Delegaciones.Add(Suplencia(conFirma));
        await db.SaveChangesAsync();
        var r = await Suplencias.ConFirmaAsync(db, sp.GetRequiredService<ServicioPermisos>(), Suplente, DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.Equal(espera, r.Count == 1);
        if (espera) Assert.Equal(("Titular", "Jefe financiero"), (r[0].Nombre, r[0].Cargo));
    }

    [Fact]
    public async Task La_suplencia_con_firma_vencida_no_cuenta()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db);
        db.Delegaciones.Add(Suplencia(firma: true, desde: -5, hasta: -1));
        await db.SaveChangesAsync();
        Assert.Empty(await Suplencias.ConFirmaAsync(db, sp.GetRequiredService<ServicioPermisos>(), Suplente, DateTimeOffset.UtcNow, CancellationToken.None));
    }

    [Fact]
    public void Firma_en_suplencia_solo_lo_que_espera_la_firma_del_titular()
    {
        var suplidos = new[] { new TitularFirma(Titular, "Titular", null) };
        var delTitular = new Borrador { Titulo = "x", TipoDocumental = "OFI", AutorId = Otro, FirmanteId = Titular };
        var conVarios = new Borrador { Titulo = "x", TipoDocumental = "OFI", AutorId = Otro, Remitentes = $"[\"{Otro}\",\"{Titular}\"]" };
        var ajeno = new Borrador { Titulo = "x", TipoDocumental = "OFI", AutorId = Otro, FirmanteId = Otro };
        var propio = new Borrador { Titulo = "x", TipoDocumental = "OFI", AutorId = Otro, Remitentes = $"[\"{Suplente}\",\"{Titular}\"]" };
        Assert.Equal(Titular, Redaccion.EnSuplencia(delTitular, Suplente, suplidos)?.Id);
        Assert.Equal(Titular, Redaccion.EnSuplencia(conVarios, Suplente, suplidos)?.Id);
        Assert.Null(Redaccion.EnSuplencia(ajeno, Suplente, suplidos));
        // Si también es remitente, firma por sí mismo.
        Assert.Null(Redaccion.EnSuplencia(propio, Suplente, suplidos));
        Assert.Null(Redaccion.EnSuplencia(delTitular, Suplente, []));
    }

    private static FirmaCertificada FirmaDe(Guid documento, Guid quien, DateTimeOffset en) => new()
    {
        DocumentoId = documento, FirmanteId = quien, Calidad = "Firma", NombreCertificado = "x", Identificacion = quien.ToString()[..8], SerieCertificado = "1",
        EmisorCertificado = "CA", Nivel = "B-LT", Indicacion = "x", FirmadoEn = en, CreadoEn = en,
    };

    [Theory]
    [InlineData(0, true)]   // firmó durante la suplencia
    [InlineData(-10, false)] // firmó antes de la suplencia
    public async Task La_firma_digital_del_suplente_cuenta_por_el_titular_solo_durante_la_suplencia(int diasFirma, bool cuenta)
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db);
        var doc = Guid.NewGuid();
        db.Delegaciones.Add(Suplencia(firma: true));
        db.FirmasCertificadas.Add(FirmaDe(doc, Suplente, DateTimeOffset.UtcNow.AddDays(diasFirma)));
        await db.SaveChangesAsync();
        var firmaron = await RedaccionFormulario.FirmaronDigitalAsync(db, doc, [Titular, Otro], CancellationToken.None);
        Assert.Equal(cuenta ? [Titular] : [], firmaron);
    }

    [Fact]
    public async Task Sin_firma_delegada_la_firma_del_suplente_no_cuenta_por_el_titular()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        await PersonasAsync(db);
        var doc = Guid.NewGuid();
        db.Delegaciones.Add(Suplencia(firma: false));
        db.FirmasCertificadas.Add(FirmaDe(doc, Suplente, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync();
        Assert.Empty(await RedaccionFormulario.FirmaronDigitalAsync(db, doc, [Titular], CancellationToken.None));
    }

    [Fact]
    public void El_aviso_de_firma_en_suplencia_tiene_plantilla()
        => Assert.Contains(CatalogoPlantillas.Todas, p => p.Tipo == "documento.firma_suplencia");

    // ── Plazos por unidad, hoy ──

    [Fact]
    public async Task Los_plazos_de_hoy_agrupan_los_tramites_abiertos_por_vencimiento()
    {
        var (sp, db) = Servicios();
        await using var _ = sp;
        db.Unidades.AddRange(new Unidad { Id = UnidadTitular, Codigo = "T", Nombre = "Finanzas", DiasEscalamiento = 5 }, new Unidad { Id = UnidadSuplente, Codigo = "S", Nombre = "Tesorería" });
        var hoy = new DateOnly(2026, 12, 15);
        Distribucion D(Guid unidad, int? dias, EstadoDistribucion estado = EstadoDistribucion.Pendiente, int escalamiento = 0, TipoDistribucion tipo = TipoDistribucion.Tramite)
            => new() { DocumentoId = Guid.NewGuid(), UnidadDestinoId = unidad, FechaLimite = dias is { } d ? hoy.AddDays(d) : null, Estado = estado, Escalamiento = escalamiento, Tipo = tipo };
        db.Distribuciones.AddRange(
            D(UnidadTitular, -8, escalamiento: 2), D(UnidadTitular, -2, EstadoDistribucion.Recibida), D(UnidadTitular, 0), D(UnidadTitular, 3), D(UnidadTitular, 4), D(UnidadTitular, null),
            D(UnidadTitular, -9, EstadoDistribucion.Atendida),                         // atendido: no cuenta
            D(UnidadTitular, -9, tipo: TipoDistribucion.Copia),                 // copia: no tiene plazo que cumplir
            D(UnidadSuplente, 1));
        await db.SaveChangesAsync();
        var p = await TableroGestionApi.PlazosHoyAsync(db, 3, hoy, CancellationToken.None);
        Assert.Equal(["Finanzas", "Tesorería"], p.Select(x => x.Unidad));
        Assert.Equal(new PlazoUnidad("T", "Finanzas", 6, 2, 1, 1, 1, 1, 1, 8, 5, UnidadTitular), p[0]);
        Assert.Equal(new PlazoUnidad("S", "Tesorería", 1, 0, 0, 1, 0, 0, 0, null, 3, UnidadSuplente), p[1]);
    }
}
