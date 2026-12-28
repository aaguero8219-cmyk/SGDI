using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>
/// Paso de la contraseña a la firma digital: intentos con tarjetas sin cuenta, certificados de cada ingreso, invitaciones y
/// recordatorios antes de la fecha de exigencia.
/// </summary>
public sealed class PruebasPasoFirmaDigital
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class Parametros(Dictionary<string, string> valores) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult(valores.GetValueOrDefault(clave));
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default)
            => Task.FromResult(clave == ClavesParametro.CorreoHabilitado || (valores.TryGetValue(clave, out var v) ? bool.Parse(v) : porDefecto));
        public void Invalidar() { }
    }

    /// <summary>Guarda los eventos también en la base, como la bitácora real (el recordatorio se apoya en eso para no repetirse).</summary>
    private sealed class Bitacora(SgdiDbContext db) : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public async Task RegistrarAsync(NuevoEvento e, CancellationToken ct = default)
        {
            Eventos.Add(e);
            db.Bitacora.Add(new EventoBitacora { Fecha = Ahora, Categoria = e.Categoria, Accion = e.Accion, EntidadTipo = e.EntidadTipo, EntidadId = e.EntidadId, Descripcion = e.Descripcion });
            await db.SaveChangesAsync(ct);
        }
    }

    private sealed class Correo : IProveedorCorreo
    {
        public List<MensajeCorreo> Enviados { get; } = [];
        public bool Configurado => true;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) { Enviados.Add(m); return Task.FromResult<string?>(null); }
    }

    private static async Task<(SgdiDbContext Db, Usuario Ana, Usuario Luis, Usuario Marta)> SembrarAsync()
    {
        var db = Db();
        var fin = new Unidad { Codigo = "FIN", Nombre = "Finanzas" };
        var jefatura = new Rol { Codigo = "jefatura", Nombre = "Jefatura" };
        db.AddRange(fin, jefatura);
        var ana = new Usuario { NombreUsuario = "ana", NombreCompleto = "Ana Solís", Correo = "ana@x.cr", UnidadId = fin.Id };
        ana.Roles.Add(new UsuarioRol { UsuarioId = ana.Id, RolId = jefatura.Id, AsignadoEn = Ahora });
        var luis = new Usuario { NombreUsuario = "luis", NombreCompleto = "Luis Mora", Correo = "luis@x.cr" };
        var marta = new Usuario { NombreUsuario = "marta", NombreCompleto = "Marta Vega", Correo = "marta@x.cr", Identificacion = "101110111" };
        db.Usuarios.AddRange(ana, luis, marta);
        await db.SaveChangesAsync();
        return (db, ana, luis, marta);
    }

    [Fact]
    public async Task Los_intentos_con_una_tarjeta_sin_cuenta_se_agrupan_por_cedula()
    {
        var db = Db();
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, "1-0234-0567", "PEDRO ROJAS (FIRMA)", "AB01", "rubrica", Ahora, default);
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, "102340567", "PEDRO ROJAS (FIRMA)", "AB02", "agente", Ahora.AddHours(2), default);
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, "203450678", "SARA LUNA", null, "rubrica", Ahora, default);
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, null, "SIN CEDULA", null, "rubrica", Ahora, default);
        var l = await db.IntentosFirmaSinCuenta.OrderBy(i => i.Identificacion).ToListAsync();
        Assert.Equal(2, l.Count);
        Assert.Equal("102340567", l[0].Identificacion);
        Assert.Equal(2, l[0].Veces);
        Assert.Equal("AB02", l[0].SerieCertificado);
        Assert.Equal(Ahora.AddHours(2), l[0].UltimoEn);
    }

    [Fact]
    public async Task Un_intento_ya_atendido_no_se_reabre_sino_que_se_abre_otro()
    {
        var db = Db();
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, "102340567", "PEDRO ROJAS", null, "rubrica", Ahora, default);
        (await db.IntentosFirmaSinCuenta.SingleAsync()).Estado = EstadoIntentoFirma.Descartado;
        await db.SaveChangesAsync();
        await RegistroIngresoFirma.IntentoSinCuentaAsync(db, "102340567", "PEDRO ROJAS", null, "rubrica", Ahora, default);
        Assert.Equal(2, await db.IntentosFirmaSinCuenta.CountAsync());
        Assert.Equal(1, await db.IntentosFirmaSinCuenta.CountAsync(i => i.Estado == EstadoIntentoFirma.Pendiente));
    }

    [Fact]
    public async Task Ingresar_con_otra_tarjeta_queda_en_la_bitacora_pero_la_primera_y_las_repetidas_no()
    {
        var (db, ana, _, _) = await SembrarAsync();
        var b = new Bitacora(db);
        await RegistroIngresoFirma.CertificadoAsync(db, b, ana.Id, "S1", "CA SINPE", "ANA SOLIS", "rubrica", Ahora, default);
        await RegistroIngresoFirma.CertificadoAsync(db, b, ana.Id, "S1", "CA SINPE", "ANA SOLIS", "rubrica", Ahora.AddDays(1), default);
        Assert.Empty(b.Eventos);
        var c = await db.CertificadosIngreso.SingleAsync();
        Assert.Equal(2, c.Veces);
        await RegistroIngresoFirma.CertificadoAsync(db, b, ana.Id, "S2", "CA SINPE", "ANA SOLIS", "agente", Ahora.AddDays(2), default);
        var e = Assert.Single(b.Eventos);
        Assert.Equal("usuario.certificado_nuevo", e.Accion);
        Assert.Equal(ana.Id.ToString(), e.EntidadId);
        Assert.Equal(2, await db.CertificadosIngreso.CountAsync(x => x.UsuarioId == ana.Id));
        // Sin serie no se anota nada.
        await RegistroIngresoFirma.CertificadoAsync(db, b, ana.Id, null, null, null, "rubrica", Ahora, default);
        Assert.Equal(2, await db.CertificadosIngreso.CountAsync());
    }

    [Fact]
    public void El_cambio_de_tarjeta_avisa_a_la_persona_y_tiene_plantilla()
    {
        Assert.Contains("usuario.certificado_nuevo", AvisosSeguridad.Acciones);
        Assert.Contains(CatalogoPlantillas.Todas, p => p.Tipo == "seguridad.usuario_certificado_nuevo");
        Assert.Contains(CatalogoPlantillas.Todas, p => p.Tipo == "seguridad.invitacion_firma");
    }

    [Fact]
    public async Task Se_invita_a_las_cuentas_sin_cedula_o_solo_a_las_que_se_exige()
    {
        var (db, ana, luis, _) = await SembrarAsync();
        var todas = await IngresoFirmaGestion.DestinatariosAsync(db, new Parametros([]), false, Ahora, default);
        Assert.Equal(new[] { ana.Id, luis.Id }.Order(), todas.Order());
        Assert.Empty(await IngresoFirmaGestion.DestinatariosAsync(db, new Parametros([]), true, Ahora, default));
        var porRol = await IngresoFirmaGestion.DestinatariosAsync(db, new Parametros(new() { [ClavesParametro.IngresoFirmaRoles] = "jefatura" }), true, Ahora, default);
        Assert.Equal([ana.Id], porRol);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(1, true)]
    [InlineData(5, false)]
    [InlineData(0, false)]
    public async Task El_recordatorio_sale_7_dias_y_1_dia_antes_una_sola_vez(int diasAntes, bool sale)
    {
        var (db, ana, _, _) = await SembrarAsync();
        var desde = DateOnly.FromDateTime(Ahora.UtcDateTime).AddDays(diasAntes);
        var parametros = new Parametros(new() { [ClavesParametro.IngresoFirmaRoles] = "jefatura", [ClavesParametro.IngresoFirmaDesde] = desde.ToString("yyyy-MM-dd") });
        var correo = new Correo();
        var sp = new ServiceCollection().AddSingleton(db).AddSingleton<IServicioParametros>(parametros).AddSingleton<IProveedorCorreo>(correo)
            .AddSingleton<IRegistroBitacora>(new Bitacora(db)).AddSingleton<ServicioNotificaciones>().BuildServiceProvider();
        var n = await RecordatoriosFirma.RevisarAsync(sp, Ahora, default);
        Assert.Equal(sale ? 1 : 0, n);
        if (!sale) return;
        var aviso = await db.Notificaciones.SingleAsync();
        Assert.Equal(ana.Id, aviso.UsuarioId);
        Assert.Contains(desde.ToString("dd/MM/yyyy"), aviso.Mensaje);
        // Una hora después (la tarea revisa cada hora) no se repite.
        Assert.Equal(0, await RecordatoriosFirma.RevisarAsync(sp, Ahora.AddHours(1), default));
        Assert.Equal(1, await db.Notificaciones.CountAsync());
    }
}
