using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

/// <summary>Envío por Correo InnovaSoft, preferencias por categoría y avisos derivados de la bitácora.</summary>
public sealed class PruebasCorreoInnovaSoft
{
    private sealed class Manejador(HttpStatusCode codigo, string cuerpo) : HttpMessageHandler
    {
        public HttpRequestMessage? Ultima;
        public string? CuerpoEnviado;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Ultima = request;
            CuerpoEnviado = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(codigo) { Content = new StringContent(cuerpo, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class Fabrica(HttpMessageHandler h) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(h, false);
    }

    private static IConfiguration Config(string? llave = "cis_prueba", string? remitente = "avisos@crinnovasoft.com") => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Correo:InnovaSoft:Url"] = "https://correo.ejemplo.test/",
            ["Correo:InnovaSoft:Llave"] = llave,
            ["Correo:InnovaSoft:Remitente"] = remitente,
        }).Build();

    private static MensajeCorreo Mensaje() => new("ana@empresa.cr", "Ana Pérez", "[SGDI] Hola", "<p>Hola</p>", "Hola",
        [new AdjuntoCorreo("a.pdf", "application/pdf", [1, 2, 3])], IdExterno: "sgdi-aviso-123", Etiquetas: ["sgdi", "bandeja"], Prioridad: "alta");

    [Fact]
    public async Task Envia_con_llave_idempotencia_remitente_y_adjuntos()
    {
        var h = new Manejador(HttpStatusCode.Accepted, """{"id":"0193b2c4-0000-7000-8000-000000000001","estado":"EnCola","duplicado":false}""");
        var p = new CorreoInnovaSoft(new Fabrica(h), Config());
        Assert.True(p.Configurado);
        var id = await p.EnviarAsync(Mensaje(), "SGDI · Empresa", CancellationToken.None);

        Assert.Equal("0193b2c4-0000-7000-8000-000000000001", id);
        Assert.Equal("https://correo.ejemplo.test/api/v1/correos", h.Ultima!.RequestUri!.ToString());
        Assert.Equal("Bearer", h.Ultima.Headers.Authorization!.Scheme);
        Assert.Equal("cis_prueba", h.Ultima.Headers.Authorization.Parameter);
        Assert.Equal("sgdi-aviso-123", h.Ultima.Headers.GetValues("Idempotency-Key").Single());
        using var j = JsonDocument.Parse(h.CuerpoEnviado!);
        var r = j.RootElement;
        Assert.Equal("\"Ana Pérez\" <ana@empresa.cr>", r.GetProperty("para")[0].GetString());
        Assert.Equal("\"SGDI · Empresa\" <avisos@crinnovasoft.com>", r.GetProperty("de").GetString());
        Assert.Equal("sgdi-aviso-123", r.GetProperty("idExterno").GetString());
        Assert.Equal("alta", r.GetProperty("prioridad").GetString());
        Assert.False(r.GetProperty("marco").GetBoolean());
        Assert.Equal(Convert.ToBase64String([1, 2, 3]), r.GetProperty("adjuntos")[0].GetProperty("contenidoBase64").GetString());
    }

    [Fact]
    public async Task Un_rechazo_es_definitivo_y_una_cuota_pide_esperar()
    {
        var rechazo = new CorreoInnovaSoft(new Fabrica(new Manejador(HttpStatusCode.BadRequest, """{"title":"VALIDATION_ERROR","detail":"Dirección inválida."}""")), Config());
        var ex = await Assert.ThrowsAsync<CorreoRechazadoException>(() => rechazo.EnviarAsync(Mensaje(), "SGDI", CancellationToken.None));
        Assert.Contains("Dirección inválida", ex.Message);

        var cuota = new CorreoInnovaSoft(new Fabrica(new Manejador(HttpStatusCode.TooManyRequests, """{"title":"QUOTA_EXCEEDED","detail":"Límite.","reintentarEnSegundos":42}""")), Config());
        var lim = await Assert.ThrowsAsync<CorreoLimitadoException>(() => cuota.EnviarAsync(Mensaje(), "SGDI", CancellationToken.None));
        Assert.Equal(TimeSpan.FromSeconds(42), lim.Espera);

        var caido = new CorreoInnovaSoft(new Fabrica(new Manejador(HttpStatusCode.BadGateway, "")), Config());
        await Assert.ThrowsAsync<HttpRequestException>(() => caido.EnviarAsync(Mensaje(), "SGDI", CancellationToken.None));
    }

    [Fact]
    public void El_selector_usa_InnovaSoft_si_tiene_llave_y_si_no_SMTP()
    {
        IProveedorCorreo Elegir(IConfiguration c)
        {
            var s = new ServiceCollection().AddSingleton(c).AddSingleton<IHttpClientFactory>(new Fabrica(new Manejador(HttpStatusCode.OK, "{}")));
            return SelectorProveedorCorreo.Crear(s.BuildServiceProvider());
        }
        Assert.IsType<CorreoInnovaSoft>(Elegir(Config()));
        Assert.IsType<CorreoSmtp>(Elegir(Config(llave: "")));
    }

    [Fact]
    public void La_firma_del_webhook_se_valida_con_el_secreto()
    {
        const string cuerpo = """{"evento":"correo.fallido","idExterno":"sgdi-aviso-x","estado":"Fallido"}""";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes("whs_secreto"));
        var firma = "sha256=" + Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(cuerpo))).ToLowerInvariant();
        Assert.True(CorreoInnovaSoft.FirmaValida(cuerpo, firma, "whs_secreto"));
        Assert.False(CorreoInnovaSoft.FirmaValida(cuerpo + " ", firma, "whs_secreto"));
        Assert.False(CorreoInnovaSoft.FirmaValida(cuerpo, firma, "otro"));
        Assert.False(CorreoInnovaSoft.FirmaValida(cuerpo, null, "whs_secreto"));
    }

    [Theory]
    [InlineData("distribucion.recibida", "bandeja")]
    [InlineData("borrador.firma", "redaccion")]
    [InlineData("prestamo.aprobado", "prestamos")]
    [InlineData("acta.propuesta", "archivo")]
    [InlineData("seguridad.contrasena_cambiada", "seguridad")]
    [InlineData("algo.nuevo", "general")]
    public void Cada_tipo_cae_en_su_categoria(string tipo, string categoria) => Assert.Equal(categoria, CatalogoAvisos.De(tipo).Codigo);

    [Fact]
    public void Las_preferencias_por_categoria_se_respetan_salvo_en_seguridad()
    {
        Assert.True(CatalogoAvisos.VaPorCorreo("distribucion.recibida", true, []));
        Assert.False(CatalogoAvisos.VaPorCorreo("distribucion.recibida", true, ["bandeja"]));
        Assert.True(CatalogoAvisos.VaPorCorreo("borrador.firma", true, ["bandeja"]));
        Assert.False(CatalogoAvisos.VaPorCorreo("borrador.firma", false, []));
        Assert.True(CatalogoAvisos.VaPorCorreo("seguridad.cuenta_bloqueada", false, ["seguridad"]));
    }

    [Fact]
    public void La_plantilla_lleva_idempotencia_categoria_y_enlace_a_preferencias()
    {
        var n = new Notificacion { UsuarioId = Guid.NewGuid(), Tipo = "distribucion.recibida", Titulo = "Le distribuyeron <OF-1>", Mensaje = "Para trámite", Enlace = "/bandeja" };
        var m = PlantillaCorreo.Componer("a@e.cr", "Ana", "Empresa", "SGDI", "#1e4fd8", "https://sgdi.ejemplo.cr/", n);
        Assert.Equal($"sgdi-aviso-{n.Id:N}", m.IdExterno);
        Assert.Contains("bandeja", m.Etiquetas!);
        Assert.Contains(WebUtility.HtmlEncode("Bandeja y trámites"), m.Html);
        Assert.Contains("Le distribuyeron &lt;OF-1&gt;", m.Html);
        Assert.Contains("https://sgdi.ejemplo.cr/bandeja", m.Html);
        Assert.Contains("https://sgdi.ejemplo.cr/perfil", m.Html);
        Assert.Contains("https://sgdi.ejemplo.cr/bandeja", m.Texto);
        Assert.Null(m.Prioridad);
    }

    private sealed class ParametrosCorreo : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(clave == ClavesParametro.CorreoHabilitado || porDefecto);
        public void Invalidar() { }
    }

    private sealed class CorreoListo : IProveedorCorreo
    {
        public bool Configurado => true;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task Una_categoria_desactivada_queda_solo_en_la_campana()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var u = new Usuario { NombreUsuario = "a", NombreCompleto = "A", Correo = "a@e", CorreoCategoriasDesactivadas = ["prestamos"] };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        var s = new ServicioNotificaciones(db, new ParametrosCorreo(), new CorreoListo());
        await s.AUsuariosAsync([u.Id], new Aviso("prestamo.aprobado", "P", null, null), null, CancellationToken.None);
        await s.AUsuariosAsync([u.Id], new Aviso("distribucion.recibida", "D", null, null), null, CancellationToken.None);
        var n = await db.Notificaciones.ToListAsync();
        Assert.Equal(EstadoCorreo.NoAplica, n.Single(x => x.Tipo == "prestamo.aprobado").Correo);
        Assert.Equal(EstadoCorreo.Pendiente, n.Single(x => x.Tipo == "distribucion.recibida").Correo);
    }

    [Fact]
    public async Task Un_evento_de_seguridad_de_la_bitacora_avisa_al_titular()
    {
        var nombre = Guid.NewGuid().ToString();
        var servicios = new ServiceCollection()
            .AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre))
            .AddSingleton<IServicioParametros, ParametrosCorreo>()
            .AddSingleton<IProveedorCorreo, CorreoListo>()
            .AddScoped<ServicioNotificaciones>()
            .BuildServiceProvider();
        var u = new Usuario { NombreUsuario = "a", NombreCompleto = "A", Correo = "a@e", NotificarPorCorreo = false };
        await using (var a = servicios.CreateAsyncScope())
        {
            var db = a.ServiceProvider.GetRequiredService<SgdiDbContext>();
            db.Usuarios.Add(u);
            await db.SaveChangesAsync();
        }
        await using (var a = servicios.CreateAsyncScope())
        {
            var e = new Sgdi.Dominio.Bitacora.EventoBitacora { Categoria = "Seguridad", Accion = "cuenta.bloqueada", Resultado = Sgdi.Dominio.Bitacora.ResultadoEvento.Fallo,
                EntidadTipo = "Usuario", EntidadId = u.Id.ToString() };
            await AvisosSeguridad.AvisarAsync(a.ServiceProvider, e, CancellationToken.None);
            var otro = new Sgdi.Dominio.Bitacora.EventoBitacora { Categoria = "Seguridad", Accion = "ingreso.fallido", Resultado = Sgdi.Dominio.Bitacora.ResultadoEvento.Fallo,
                EntidadTipo = "Usuario", EntidadId = u.Id.ToString() };
            await AvisosSeguridad.AvisarAsync(a.ServiceProvider, otro, CancellationToken.None);
        }
        await using (var a = servicios.CreateAsyncScope())
        {
            var n = await a.ServiceProvider.GetRequiredService<SgdiDbContext>().Notificaciones.SingleAsync();
            Assert.Equal("seguridad.cuenta_bloqueada", n.Tipo);
            Assert.Equal(EstadoCorreo.Pendiente, n.Correo);
            Assert.Contains("bloque", n.Titulo);
        }
    }
}
