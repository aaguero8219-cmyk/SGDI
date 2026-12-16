using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>Plazos en días hábiles (recordatorios, escalamiento, tablero), informe periódico a jefaturas y clave de consulta sin cuenta.</summary>
public class PruebasPlazosHabilesEInformes
{
    private static readonly Guid Finanzas = Guid.NewGuid();
    private static readonly Guid Gerencia = Guid.NewGuid();
    private static readonly Guid Jose = Guid.NewGuid();
    private static readonly Guid Jefa = Guid.NewGuid();
    // Viernes 25 de diciembre de 2026, feriado anual.
    private static readonly Feriado[] Navidad = [new() { Fecha = new DateOnly(2020, 12, 25), Nombre = "Navidad", Anual = true }];

    private sealed class Parametros(Dictionary<string, string>? textos = null) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult(textos?.GetValueOrDefault(clave));
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private sealed class SinProveedor : IProveedorCorreo
    {
        public bool Configurado => false;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    private static async Task<(ServiceProvider Sp, SgdiDbContext Db, Guid Doc)> EscenarioAsync()
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<SgdiDbContext>();
        db.Unidades.AddRange(new Unidad { Id = Gerencia, Codigo = "GG", Nombre = "Gerencia" }, new Unidad { Id = Finanzas, Codigo = "FIN", Nombre = "Finanzas", UnidadPadreId = Gerencia });
        db.Usuarios.AddRange(new Usuario { Id = Jose, NombreUsuario = "jose", NombreCompleto = "José Chaves", Correo = "j@e", UnidadId = Finanzas },
            new Usuario { Id = Jefa, NombreUsuario = "jefa", NombreCompleto = "Mariela Jiménez", Correo = "m@e", UnidadId = Finanzas });
        var rol = new Rol { Codigo = "jefatura", Nombre = "Jefatura" };
        rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosUnidad });
        db.Roles.Add(rol);
        db.UsuariosRoles.Add(new UsuarioRol { UsuarioId = Jefa, RolId = rol.Id });
        var doc = new Documento { Codigo = "DOC-2026-000076", Titulo = "x", TipoDocumental = "OFI", UnidadId = Finanzas };
        db.Documentos.Add(doc);
        await db.SaveChangesAsync();
        return (sp, db, doc.Id);
    }

    private static ServicioNotificaciones Avisos(SgdiDbContext db) => new(db, new Parametros(), new SinProveedor());

    [Fact]
    public void Dias_y_fechas_se_cuentan_habiles_o_naturales()
    {
        var mar22 = new DateOnly(2026, 12, 22);
        Assert.Equal(new DateOnly(2026, 12, 28), CalendarioHabil.Mas(mar22, 3, Navidad));   // mié, jue, (vie feriado), lun
        Assert.Equal(new DateOnly(2026, 12, 25), CalendarioHabil.Mas(mar22, 3, null));
        Assert.Equal(3, CalendarioHabil.Dias(mar22, new DateOnly(2026, 12, 28), Navidad));
        Assert.Equal(6, CalendarioHabil.Dias(mar22, new DateOnly(2026, 12, 28), null));
        // Vencido el viernes 18: el lunes lleva 1 día hábil (3 naturales); el sábado, al menos 1.
        Assert.Equal(-1, CalendarioHabil.Dias(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 18), Navidad));
        Assert.Equal(-3, CalendarioHabil.Dias(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 18), null));
        Assert.Equal(-1, CalendarioHabil.Dias(new DateOnly(2026, 12, 19), new DateOnly(2026, 12, 18), Navidad));
    }

    [Fact]
    public async Task El_escalamiento_cuenta_dias_habiles_si_hay_calendario()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 18) });
        await db.SaveChangesAsync();
        var permisos = sp.GetRequiredService<ServicioPermisos>();
        // Lunes 21: 1 día hábil de atraso (3 naturales). Con días hábiles aún no se escala.
        Assert.Equal(0, await ResumenDiario.EscalarVencidosAsync(db, Avisos(db), permisos, 3, new DateOnly(2026, 12, 21), CancellationToken.None, Navidad));
        // Lunes 28: mar, mié, jue (vie 25 feriado), lun = 4 hábiles. Ya toca la jefatura.
        Assert.Equal(1, await ResumenDiario.EscalarVencidosAsync(db, Avisos(db), permisos, 3, new DateOnly(2026, 12, 28), CancellationToken.None, Navidad));
        Assert.Equal(1, await db.Notificaciones.CountAsync(n => n.UsuarioId == Jefa && n.Tipo == "distribucion.escalada"));
    }

    [Fact]
    public async Task Los_recordatorios_cuentan_dias_habiles_y_no_salen_en_dias_inhabiles()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        // Vence el lunes 28: dos días hábiles antes es el miércoles 23 (el jueves 24 es 1; el viernes 25 es feriado).
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 28) });
        await db.SaveChangesAsync();
        Assert.Equal(0, await ResumenDiario.RecordarAsignacionesAsync(db, Avisos(db), new DateOnly(2026, 12, 26), CancellationToken.None, Navidad)); // sábado
        Assert.Equal(1, await ResumenDiario.RecordarAsignacionesAsync(db, Avisos(db), new DateOnly(2026, 12, 23), CancellationToken.None, Navidad));
        Assert.Equal(0, await ResumenDiario.RecordarAsignacionesAsync(db, Avisos(db), new DateOnly(2026, 12, 24), CancellationToken.None, Navidad));
    }

    [Fact]
    public async Task El_tablero_mide_el_atraso_en_dias_habiles()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 18) });
        await db.SaveChangesAsync();
        var hoy = new DateOnly(2026, 12, 28);
        var habil = await TableroGestionApi.PlazosHoyAsync(db, 3, hoy, CancellationToken.None, Navidad);
        var natural = await TableroGestionApi.PlazosHoyAsync(db, 3, hoy, CancellationToken.None);
        Assert.Equal(5, habil.Single().MayorAtraso);   // lun 21, mar, mié, jue (vie feriado), lun 28
        Assert.Equal(10, natural.Single().MayorAtraso);
        Assert.Equal(Finanzas, habil.Single().UnidadId);
    }

    [Theory]
    [InlineData("semanal", "lunes", 2026, 12, 21, null, true)]
    [InlineData("semanal", "lunes", 2026, 12, 22, null, false)]
    [InlineData("semanal", "lunes", 2026, 12, 21, "2026-12-21", false)]   // ya salió esta semana
    [InlineData("semanal", "viernes", 2026, 12, 18, "2026-12-11", true)]
    [InlineData("mensual", "lunes", 2027, 1, 1, null, false)]              // 1 de enero, feriado: sale el lunes 4
    [InlineData("mensual", "lunes", 2027, 1, 4, "2026-12-01", true)]
    [InlineData("mensual", "lunes", 2027, 1, 4, "2027-01-04", false)]
    [InlineData("no", "lunes", 2026, 12, 21, null, false)]
    public void El_informe_sale_el_dia_que_toca(string frecuencia, string dia, int a, int m, int d, string? ultimo, bool toca)
    {
        Feriado[] feriados = [.. Navidad, new() { Fecha = new DateOnly(2020, 1, 1), Nombre = "Año nuevo", Anual = true }];
        Assert.Equal(toca, InformeJefaturas.Toca(frecuencia, dia, new DateOnly(a, m, d), ultimo is null ? null : DateOnly.Parse(ultimo), feriados));
    }

    [Fact]
    public async Task El_informe_lleva_las_cifras_de_la_unidad_y_llega_solo_a_la_jefatura()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        var hoy = new DateOnly(2026, 12, 21);
        DateTimeOffset En(int dia) => new(2026, 12, dia, 15, 0, 0, TimeSpan.Zero);
        db.Distribuciones.AddRange(
            // Atendida en plazo en la semana.
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, Estado = EstadoDistribucion.Atendida,
                FechaLimite = new DateOnly(2026, 12, 18), CreadoEn = En(15), AtendidoEn = En(17) },
            // Atendida fuera de plazo.
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, Estado = EstadoDistribucion.Atendida,
                FechaLimite = new DateOnly(2026, 12, 15), CreadoEn = En(1), AtendidoEn = En(18) },
            // Abierta y vencida, ya escalada.
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 17),
                CreadoEn = En(16), Escalamiento = 1 },
            // Abierta, vence en 2 días hábiles.
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = new DateOnly(2026, 12, 23), CreadoEn = En(18) });
        await db.SaveChangesAsync();

        var c = (await InformeJefaturas.CifrasAsync(db, new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 20), hoy, Navidad, CancellationToken.None))[Finanzas];
        Assert.Equal(new CifrasUnidad(Recibidos: 3, Atendidos: 2, EnPlazoPct: 50, Abiertos: 2, Vencidos: 1, PorVencer: 1, MayorAtraso: 2, Escalados: 1), c);

        Assert.Equal(1, await InformeJefaturas.EnviarAsync(db, Avisos(db), sp.GetRequiredService<ServicioPermisos>(), "semanal", hoy, Navidad, CancellationToken.None));
        var n = await db.Notificaciones.SingleAsync(x => x.Tipo == "resumen.unidad");
        Assert.Equal(Jefa, n.UsuarioId);
        Assert.Equal("Informe semanal de Finanzas", n.Titulo);
        Assert.Contains("50 % en plazo", n.Mensaje);
        Assert.Contains("1 vencido(s)", n.Mensaje);
    }

    [Fact]
    public void La_clave_de_consulta_no_tiene_caracteres_ambiguos_y_se_muestra_en_dos_grupos()
    {
        for (var i = 0; i < 50; i++)
        {
            var (clave, huella) = PortalCiudadanoApi.NuevaClave("SOL-2026-000001");
            Assert.Equal(10, clave.Length);
            Assert.DoesNotContain(clave, ch => "01OIL".Contains(ch));
            Assert.Equal(64, huella.Length);
            Assert.Matches("^[A-Z2-9]{5}-[A-Z2-9]{5}$", PortalCiudadanoApi.Formato(clave));
        }
    }
}
