using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones;
using Sgdi.Api.Web;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Xunit;

namespace Sgdi.Pruebas;

/// <summary>
/// Puesta en marcha del ingreso con firma digital: exigencia por rol, unidad y fecha; vínculo de la firma desde «Mi perfil»;
/// carga masiva de cédulas y clasificación de los ingresos para medir la adopción.
/// </summary>
public sealed class PruebasIngresoFirmaDigital
{
    private static readonly DateTimeOffset Ahora = new(2026, 12, 28, 15, 0, 0, TimeSpan.Zero);

    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private sealed class Parametros(Dictionary<string, string> valores) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult(valores.GetValueOrDefault(clave));
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default)
            => Task.FromResult(valores.TryGetValue(clave, out var v) ? bool.Parse(v) : porDefecto);
        public void Invalidar() { }
    }

    private sealed class Bitacora : IRegistroBitacora
    {
        public List<NuevoEvento> Eventos { get; } = [];
        public Task RegistrarAsync(NuevoEvento evento, CancellationToken ct = default) { Eventos.Add(evento); return Task.CompletedTask; }
    }

    private sealed class Reloj : TimeProvider { public override DateTimeOffset GetUtcNow() => Ahora; }

    private static Parametros P(params (string Clave, string Valor)[] v) => new(v.ToDictionary(x => x.Clave, x => x.Valor));

    private static async Task<(SgdiDbContext Db, Usuario Ana, Usuario Admin, Usuario Luis)> SembrarAsync()
    {
        var db = Db();
        var finanzas = new Unidad { Codigo = "FIN", Nombre = "Finanzas" };
        var legal = new Unidad { Codigo = "LEG", Nombre = "Asesoría Legal" };
        var jefatura = new Rol { Codigo = "jefatura", Nombre = "Jefatura" };
        var admin = new Rol { Codigo = RolesSistema.Administrador, Nombre = "Administrador" };
        db.AddRange(finanzas, legal, jefatura, admin);
        var ana = new Usuario { NombreUsuario = "ana", NombreCompleto = "Ana María Solís", Correo = "ana@x.cr", UnidadId = finanzas.Id };
        var luis = new Usuario { NombreUsuario = "luis", NombreCompleto = "Luis Mora", Correo = "luis@x.cr", UnidadId = finanzas.Id };
        luis.UnidadesAdicionales.Add(new UsuarioUnidad { UsuarioId = luis.Id, UnidadId = legal.Id });
        var adm = new Usuario { NombreUsuario = "admin", NombreCompleto = "Admin General", Correo = "admin@x.cr" };
        ana.Roles.Add(new UsuarioRol { UsuarioId = ana.Id, RolId = jefatura.Id, AsignadoEn = Ahora });
        adm.Roles.Add(new UsuarioRol { UsuarioId = adm.Id, RolId = admin.Id, AsignadoEn = Ahora });
        db.Usuarios.AddRange(ana, luis, adm);
        await db.SaveChangesAsync();
        return (db, ana, adm, luis);
    }

    [Theory]
    [InlineData("José Chaves", "JOSE ANTONIO CHAVES ROJAS (FIRMA)", true)]
    [InlineData("Ana María Solís", "ANA MARIA SOLIS VARGAS", true)]
    [InlineData("Ana María Solís", "ANA SOLIS VARGAS", false)]
    [InlineData("Luis Mora", "PEDRO MORA LUNA", false)]
    [InlineData("Admin", "ADMIN", false)]
    [InlineData("Luis Mora", null, false)]
    public void El_vinculo_es_automatico_solo_si_cada_palabra_del_nombre_esta_en_el_certificado(string cuenta, string? certificado, bool coincide)
        => Assert.Equal(coincide, VinculoFirmaApi.NombresCoinciden(cuenta, certificado));

    [Fact]
    public async Task Sin_ninguna_exigencia_todos_entran_con_contrasena()
    {
        var (db, ana, _, _) = await SembrarAsync();
        var e = await ExigenciaFirma.EvaluarAsync(db, P(), ana.Id, Ahora, default);
        Assert.False(e.Exigida);
        Assert.Null(e.Aviso);
    }

    [Fact]
    public async Task La_exigencia_por_rol_y_por_unidad_adicional_alcanza_a_quien_corresponde()
    {
        var (db, ana, adm, luis) = await SembrarAsync();
        var p = P((ClavesParametro.IngresoFirmaRoles, "Jefatura, otro"), (ClavesParametro.IngresoFirmaUnidades, "leg"));
        var eAna = await ExigenciaFirma.EvaluarAsync(db, p, ana.Id, Ahora, default);
        Assert.True(eAna.Exigida);
        Assert.Equal("rol jefatura", eAna.Motivo);
        var eLuis = await ExigenciaFirma.EvaluarAsync(db, p, luis.Id, Ahora, default);
        Assert.True(eLuis.Exigida);
        Assert.Equal("unidad LEG", eLuis.Motivo);
        Assert.False((await ExigenciaFirma.EvaluarAsync(db, p, adm.Id, Ahora, default)).Exigida);
    }

    [Fact]
    public async Task Antes_de_la_fecha_solo_avisa_y_desde_la_fecha_exige()
    {
        var (db, ana, _, _) = await SembrarAsync();
        var futura = await ExigenciaFirma.EvaluarAsync(db, P((ClavesParametro.IngresoFirmaRoles, "jefatura"), (ClavesParametro.IngresoFirmaDesde, "2027-01-15")), ana.Id, Ahora, default);
        Assert.False(futura.Exigida);
        Assert.Contains("15/01/2027", futura.Aviso);
        var vigente = await ExigenciaFirma.EvaluarAsync(db, P((ClavesParametro.IngresoFirmaRoles, "jefatura"), (ClavesParametro.IngresoFirmaDesde, "2026-12-28")), ana.Id, Ahora, default);
        Assert.True(vigente.Exigida);
        // Una fecha mal escrita no pospone la exigencia.
        Assert.True((await ExigenciaFirma.EvaluarAsync(db, P((ClavesParametro.IngresoFirmaRoles, "jefatura"), (ClavesParametro.IngresoFirmaDesde, "15/01/2027")), ana.Id, Ahora, default)).Exigida);
    }

    [Fact]
    public async Task Con_ingreso_solo_con_firma_se_exige_a_todos_y_la_administracion_queda_marcada_para_emergencia()
    {
        var (db, ana, adm, _) = await SembrarAsync();
        var p = P((ClavesParametro.IngresoSoloFirmaDigital, "true"), (ClavesParametro.IngresoFirmaDesde, "2030-01-01"));
        var eAdm = await ExigenciaFirma.EvaluarAsync(db, p, adm.Id, Ahora, default);
        Assert.True(eAdm.Exigida);
        Assert.True(eAdm.Administrador);
        var eAna = await ExigenciaFirma.EvaluarAsync(db, p, ana.Id, Ahora, default);
        Assert.True(eAna.Exigida);
        Assert.False(eAna.Administrador);
    }

    private static readonly ProveedorOidc Rubrica = new() { Id = Oidc.IdRubrica, Nombre = "RÚBRICA", FirmaDigital = true, VincularPorCedula = true };

    private static ContextoUsuarioHttp Contexto() => new(new HttpContextAccessor { HttpContext = new DefaultHttpContext() });

    private static string Fragmento(IResult r) => Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult>(r).Url;

    [Fact]
    public async Task Vincular_con_el_nombre_que_coincide_registra_la_cedula_y_el_vinculo_de_una_vez()
    {
        var (db, ana, _, _) = await SembrarAsync();
        var b = new Bitacora();
        var r = await VinculoFirmaApi.CompletarAsync(ana.Id, Rubrica, "sub-1", "1-0234-0567", "ANA MARIA SOLIS VARGAS (FIRMA)", "S1", db, b, Contexto(), Ahora, default);
        Assert.Equal("/perfil#firma-vinculada=1", Fragmento(r));
        Assert.Equal("102340567", (await db.Usuarios.FindAsync(ana.Id))!.Identificacion);
        Assert.True(await db.VinculosExternos.AnyAsync(v => v.UsuarioId == ana.Id && v.Proveedor == Oidc.IdRubrica));
        var s = await db.SolicitudesVinculoFirma.SingleAsync();
        Assert.Equal(EstadoVinculoFirma.Aprobada, s.Estado);
        Assert.True(s.Automatica);
        Assert.Contains(b.Eventos, e => e.Accion == "usuario.firma_vinculada");
    }

    [Fact]
    public async Task Vincular_con_otro_nombre_queda_por_aprobar_sin_tocar_la_cuenta()
    {
        var (db, ana, _, _) = await SembrarAsync();
        var r = await VinculoFirmaApi.CompletarAsync(ana.Id, Rubrica, "sub-2", "109870654", "PEDRO PICADO LUNA", null, db, new Bitacora(), Contexto(), Ahora, default);
        Assert.Equal("/perfil#firma-pendiente=1", Fragmento(r));
        Assert.Null((await db.Usuarios.FindAsync(ana.Id))!.Identificacion);
        Assert.Equal(EstadoVinculoFirma.Pendiente, (await db.SolicitudesVinculoFirma.SingleAsync()).Estado);
    }

    [Fact]
    public async Task No_se_vincula_una_cedula_de_otra_cuenta_ni_se_reemplaza_la_identificacion()
    {
        var (db, ana, _, luis) = await SembrarAsync();
        luis.Identificacion = "102340567";
        await db.SaveChangesAsync();
        var b = new Bitacora();
        var duplicada = await VinculoFirmaApi.CompletarAsync(ana.Id, Rubrica, "sub-3", "102340567", "ANA MARIA SOLIS", null, db, b, Contexto(), Ahora, default);
        Assert.StartsWith("/perfil#firma-error=", Fragmento(duplicada));
        Assert.Contains(b.Eventos, e => e.Accion == "usuario.firma_vinculo_duplicado");
        Assert.Null((await db.Usuarios.FindAsync(ana.Id))!.Identificacion);

        var otra = await VinculoFirmaApi.CompletarAsync(luis.Id, Rubrica, "sub-4", "305550111", "LUIS MORA PEREZ", null, db, b, Contexto(), Ahora, default);
        Assert.StartsWith("/perfil#firma-error=", Fragmento(otra));
        Assert.Equal("102340567", (await db.Usuarios.FindAsync(luis.Id))!.Identificacion);
        Assert.Empty(await db.SolicitudesVinculoFirma.ToListAsync());
    }

    private static HttpContext Como(Guid usuario)
        => new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, usuario.ToString())], "Prueba")) };

    private static JsonElement Json(IResult r) => JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<IValueHttpResult>(r).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public async Task La_carga_masiva_revisa_cada_fila_y_solo_registra_las_validas_al_aplicar()
    {
        var (db, ana, adm, luis) = await SembrarAsync();
        luis.Identificacion = "305550111";
        var otro = new Usuario { NombreUsuario = "eva", NombreCompleto = "Eva Rojas", Correo = "eva@x.cr" };
        db.Usuarios.Add(otro);
        await db.SaveChangesAsync();
        var b = new Bitacora();
        var confirmacion = new ConfirmacionReforzada(db, P(), b, new Reloj());
        var filas = new List<FilaIdentificacion>
        {
            new("ana", "1-0234-0567"),       // válida
            new("EVA@x.cr", "305550111"),    // cédula de otra cuenta
            new("luis", "305550111"),        // ya la tiene
            new("nadie", "111111111"),       // no existe
            new("admin", "222222222"),       // la propia
            new("eva", "12"),                // no válida
        };

        var revision = Json(await IngresoFirmaApi.CargarIdentificaciones(new SolicitudIdentificaciones(filas, false), Como(adm.Id), db, b, confirmacion, default));
        Assert.False(revision.GetProperty("aplicado").GetBoolean());
        Assert.Equal(1, revision.GetProperty("resumen").GetProperty("aplicables").GetInt32());
        Assert.Equal(1, revision.GetProperty("resumen").GetProperty("sinCambios").GetInt32());
        Assert.Equal(4, revision.GetProperty("resumen").GetProperty("errores").GetInt32());
        Assert.Null((await db.Usuarios.FindAsync(ana.Id))!.Identificacion);

        // La cuenta admin aparece una vez, pero la carga la hace otra persona administradora: entonces sí vale.
        var aplicada = Json(await IngresoFirmaApi.CargarIdentificaciones(new SolicitudIdentificaciones(filas, true), Como(luis.Id), db, b, confirmacion, default));
        Assert.True(aplicada.GetProperty("aplicado").GetBoolean());
        Assert.Equal("102340567", (await db.Usuarios.FindAsync(ana.Id))!.Identificacion);
        Assert.Equal("222222222", (await db.Usuarios.FindAsync(adm.Id))!.Identificacion);
        Assert.Equal(2, b.Eventos.Count(e => e.Accion == "usuario.identificacion"));
    }

    [Fact]
    public async Task Una_cuenta_repetida_en_la_carga_no_se_registra()
    {
        var (db, ana, adm, _) = await SembrarAsync();
        var b = new Bitacora();
        var filas = new List<FilaIdentificacion> { new("ana", "102340567"), new("ana@x.cr", "109870654") };
        var r = Json(await IngresoFirmaApi.CargarIdentificaciones(new SolicitudIdentificaciones(filas, true), Como(adm.Id), db, b, new ConfirmacionReforzada(db, P(), b, new Reloj()), default));
        Assert.Equal(0, r.GetProperty("resumen").GetProperty("aplicables").GetInt32());
        Assert.Null((await db.Usuarios.FindAsync(ana.Id))!.Identificacion);
    }

    [Theory]
    [InlineData("{\"metodo\":\"contraseña\"}", "contrasena")]
    [InlineData("{\"metodo\":\"contraseña + TOTP\"}", "contrasena")]
    [InlineData("{\"metodo\":\"firma_digital\",\"proveedor\":\"rubrica\"}", "firma")]
    [InlineData("{\"metodo\":\"firma digital certificada\"}", "firma")]
    [InlineData("{\"metodo\":\"llave de acceso\"}", "otro")]
    [InlineData("{\"metodo\":\"oidc\"}", "otro")]
    [InlineData("no es json", "otro")]
    [InlineData(null, "otro")]
    public void Cada_ingreso_se_clasifica_por_metodo(string? detalle, string metodo) => Assert.Equal(metodo, IngresoFirmaApi.Metodo(detalle));
}
