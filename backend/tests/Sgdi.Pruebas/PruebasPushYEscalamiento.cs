using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>Web Push (cifrado RFC 8291 y firma VAPID) y escalamiento de lo vencido a la jefatura.</summary>
public class PruebasPushYEscalamiento
{
    private static byte[] B(string s) => CifradoWebPush.DesdeBase64Url(s);

    [Fact]
    public void El_cifrado_coincide_con_el_ejemplo_del_RFC_8291()
    {
        // RFC 8291, apéndice A.
        var asPublica = B("BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8");
        using var efimera = ECDiffieHellman.Create(CifradoWebPush.Parametros(asPublica, B("yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw")));
        var cuerpo = CifradoWebPush.Cifrar(Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon"),
            B("BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"), B("BTBZMqHH6r4Tts7J_aSIgg"),
            efimera, B("DGv6ra1nlYgDCS1FRnbzlw"));
        Assert.Equal("DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            CifradoWebPush.Base64Url(cuerpo));
    }

    [Fact]
    public void Solo_el_navegador_suscrito_puede_descifrar_el_mensaje()
    {
        using var navegador = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var uaPublica = CifradoWebPush.PuntoPublico(navegador.ExportParameters(false));
        var auth = RandomNumberGenerator.GetBytes(16);
        var mensaje = JsonSerializer.SerializeToUtf8Bytes(new { titulo = "Le asignaron DOC-2026-000076", enlace = "/documentos/x" });
        var cuerpo = CifradoWebPush.Cifrar(mensaje, uaPublica, auth);

        // Lado del navegador (RFC 8291 §3.4 y RFC 8188).
        var sal = cuerpo[..16];
        var largo = cuerpo[20];
        var asPublica = cuerpo[21..(21 + largo)];
        using var servidor = ECDiffieHellman.Create(CifradoWebPush.Parametros(asPublica));
        var ecdh = navegador.DeriveRawSecretAgreement(servidor.PublicKey);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, ecdh, 32, auth, [.. Encoding.ASCII.GetBytes("WebPush: info\0"), .. uaPublica, .. asPublica]);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, sal, Encoding.ASCII.GetBytes("Content-Encoding: aes128gcm\0"));
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, sal, Encoding.ASCII.GetBytes("Content-Encoding: nonce\0"));
        var datos = cuerpo[(21 + largo)..];
        var plano = new byte[datos.Length - 16];
        using (var gcm = new AesGcm(cek, 16)) gcm.Decrypt(nonce, datos[..^16], datos[^16..], plano);
        Assert.Equal(0x02, plano[^1]);
        Assert.Equal(mensaje, plano[..^1]);
    }

    [Fact]
    public void La_firma_VAPID_se_verifica_con_la_llave_publica_y_apunta_al_servicio_push()
    {
        using var llave = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var publica = CifradoWebPush.PuntoPublico(llave.ExportParameters(false));
        var ahora = DateTimeOffset.UtcNow;
        var h = CifradoWebPush.Vapid("https://fcm.googleapis.com/fcm/send/abc", llave, publica, "https://sgdi.empresa.com", ahora);
        Assert.StartsWith("vapid t=", h);
        var jwt = h["vapid t=".Length..h.IndexOf(", k=", StringComparison.Ordinal)];
        Assert.Equal(CifradoWebPush.Base64Url(publica), h[(h.IndexOf(", k=", StringComparison.Ordinal) + 4)..]);
        var partes = jwt.Split('.');
        using var verificador = ECDsa.Create(CifradoWebPush.Parametros(publica));
        Assert.True(verificador.VerifyData(Encoding.ASCII.GetBytes($"{partes[0]}.{partes[1]}"), B(partes[2]), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        var claims = JsonDocument.Parse(B(partes[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.Equal("https://sgdi.empresa.com", claims.GetProperty("sub").GetString());
        Assert.True(claims.GetProperty("exp").GetInt64() <= ahora.AddHours(24).ToUnixTimeSeconds());
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", true)]
    [InlineData("https://wns2-bl2p.notify.windows.com/w/?token=abc", true)]
    [InlineData("https://web.push.apple.com/QGa", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]       // sin TLS
    [InlineData("https://fcm.googleapis.com:8443/x", false)]            // otro puerto
    [InlineData("https://169.254.169.254/latest/meta-data", false)]     // red interna
    [InlineData("https://notify.windows.com.evil.example/x", false)]
    [InlineData("https://localhost/x", false)]
    public void Solo_se_aceptan_servicios_push_de_navegador(string endpoint, bool permitido)
        => Assert.Equal(permitido, CifradoWebPush.EndpointPermitido(endpoint));

    [Theory]
    [InlineData("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36 Edg/131.0", "Edge en Windows")]
    [InlineData("Mozilla/5.0 (Linux; Android 14) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Mobile Safari/537.36", "Chrome en Android")]
    [InlineData("Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1", "Safari en iPhone o iPad")]
    public void El_dispositivo_se_describe_en_corto(string agente, string esperado) => Assert.Equal(esperado, PushApi.Dispositivo(agente));

    // ── Escalamiento ──────────────────────────────────────────────────────────

    private static readonly Guid Gerencia = Guid.NewGuid();
    private static readonly Guid Finanzas = Guid.NewGuid();
    private static readonly Guid Jose = Guid.NewGuid();
    private static readonly Guid Jefa = Guid.NewGuid();
    private static readonly Guid Gerente = Guid.NewGuid();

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

    private static async Task<(ServiceProvider Sp, SgdiDbContext Db, Guid Doc)> EscenarioAsync(int? diasFinanzas = null)
    {
        var nombre = Guid.NewGuid().ToString();
        var sp = new ServiceCollection().AddDbContext<SgdiDbContext>(o => o.UseInMemoryDatabase(nombre)).AddMemoryCache()
            .AddSingleton(TimeProvider.System).AddSingleton<ServicioPermisos>().BuildServiceProvider();
        var db = sp.CreateScope().ServiceProvider.GetRequiredService<SgdiDbContext>();
        db.Unidades.AddRange(new Unidad { Id = Gerencia, Codigo = "GG", Nombre = "Gerencia" },
            new Unidad { Id = Finanzas, Codigo = "FIN", Nombre = "Finanzas", UnidadPadreId = Gerencia, DiasEscalamiento = diasFinanzas });
        db.Usuarios.AddRange(
            new Usuario { Id = Jose, NombreUsuario = "jose", NombreCompleto = "José Chaves", Correo = "j@e", UnidadId = Finanzas },
            new Usuario { Id = Jefa, NombreUsuario = "jefa", NombreCompleto = "Mariela Jiménez", Correo = "m@e", UnidadId = Finanzas },
            new Usuario { Id = Gerente, NombreUsuario = "gerente", NombreCompleto = "Gerente", Correo = "g@e", UnidadId = Gerencia });
        var rol = new Rol { Codigo = "jefatura", Nombre = "Jefatura" };
        rol.Permisos.Add(new RolPermiso { PermisoCodigo = Permisos.DocumentosUnidad });
        db.Roles.Add(rol);
        db.UsuariosRoles.AddRange(new UsuarioRol { UsuarioId = Jefa, RolId = rol.Id }, new UsuarioRol { UsuarioId = Gerente, RolId = rol.Id });
        var doc = new Documento { Codigo = "DOC-2026-000076", Titulo = "x", TipoDocumental = "OFI", UnidadId = Finanzas };
        db.Documentos.Add(doc);
        await db.SaveChangesAsync();
        return (sp, db, doc.Id);
    }

    private static Task<int> EscalarAsync(ServiceProvider sp, SgdiDbContext db, DateOnly hoy, int general = 3)
        => ResumenDiario.EscalarVencidosAsync(db, new ServicioNotificaciones(db, new SinParametros(), new SinProveedor()), sp.GetRequiredService<ServicioPermisos>(),
            general, hoy, CancellationToken.None);

    private static Task<int> AvisosA(SgdiDbContext db, Guid u) => db.Notificaciones.CountAsync(n => n.UsuarioId == u && n.Tipo == "distribucion.escalada");

    [Fact]
    public async Task Lo_vencido_se_escala_a_la_jefatura_y_luego_a_la_superior_una_sola_vez_por_nivel()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        var hoy = new DateOnly(2026, 12, 20);
        var d = new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = hoy.AddDays(-2) };
        db.Distribuciones.Add(d);
        await db.SaveChangesAsync();

        Assert.Equal(0, await EscalarAsync(sp, db, hoy));                  // 2 días de atraso: aún no
        Assert.Equal(1, await EscalarAsync(sp, db, hoy.AddDays(1)));       // 3: a la jefatura de Finanzas
        Assert.Equal(0, await EscalarAsync(sp, db, hoy.AddDays(2)));       // no se repite
        Assert.Equal(1, await EscalarAsync(sp, db, hoy.AddDays(4)));       // 6: a la jefatura de Gerencia
        Assert.Equal(0, await EscalarAsync(sp, db, hoy.AddDays(20)));

        Assert.Equal(1, await AvisosA(db, Jefa));
        Assert.Equal(1, await AvisosA(db, Gerente));
        Assert.Equal(0, await AvisosA(db, Jose));
        var n = await db.Notificaciones.FirstAsync(x => x.UsuarioId == Gerente);
        Assert.Equal("Escalamiento: DOC-2026-000076 lleva 6 día(s) vencido", n.Titulo);
        Assert.Contains("José Chaves", n.Mensaje);
        Assert.Contains("jefatura superior", n.Mensaje);
    }

    [Fact]
    public async Task Si_se_salta_dias_avisa_de_una_vez_los_niveles_que_faltan()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        var hoy = new DateOnly(2026, 12, 20);
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, EnviadoPor = Gerente, FechaLimite = hoy.AddDays(-10) });
        await db.SaveChangesAsync();
        Assert.Equal(2, await EscalarAsync(sp, db, hoy));
        Assert.Equal(1, await AvisosA(db, Jefa));
        Assert.Equal(1, await AvisosA(db, Gerente));
        Assert.Contains("la unidad Finanzas", (await db.Notificaciones.FirstAsync(x => x.UsuarioId == Jefa)).Mensaje);
    }

    [Theory]
    [InlineData(0, 0)]   // la unidad no escala
    [InlineData(10, 0)]  // su plazo propio aún no se cumple
    [InlineData(1, 2)]   // su plazo propio (1 y 2 días) ya se cumplió para los dos niveles
    public async Task Cada_unidad_puede_tener_su_propio_plazo(int diasUnidad, int avisos)
    {
        var (sp, db, doc) = await EscenarioAsync(diasUnidad);
        await using var _ = sp;
        var hoy = new DateOnly(2026, 12, 20);
        db.Distribuciones.Add(new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, Asignacion = true, FechaLimite = hoy.AddDays(-4) });
        await db.SaveChangesAsync();
        Assert.Equal(avisos, await EscalarAsync(sp, db, hoy));
    }

    [Fact]
    public async Task Lo_atendido_o_sin_plazo_no_se_escala()
    {
        var (sp, db, doc) = await EscenarioAsync();
        await using var _ = sp;
        var hoy = new DateOnly(2026, 12, 20);
        db.Distribuciones.AddRange(
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa, FechaLimite = hoy.AddDays(-9), Estado = EstadoDistribucion.Atendida },
            new Distribucion { DocumentoId = doc, UnidadDestinoId = Finanzas, UsuarioDestinoId = Jose, EnviadoPor = Jefa });
        await db.SaveChangesAsync();
        Assert.Equal(0, await EscalarAsync(sp, db, hoy));
    }

    [Fact]
    public async Task Un_aviso_a_quien_tiene_un_dispositivo_suscrito_queda_pendiente_de_push()
    {
        var (sp, db, _) = await EscenarioAsync();
        await using var __ = sp;
        db.SuscripcionesPush.Add(new SuscripcionPush { UsuarioId = Jefa, Endpoint = "https://fcm.googleapis.com/fcm/send/x", P256dh = "p", Auth = "a" });
        await db.SaveChangesAsync();
        await new ServicioNotificaciones(db, new SinParametros(), new SinProveedor())
            .AUsuariosAsync([Jefa, Jose], new Aviso("distribucion.recibida", "Le distribuyeron DOC-1", null, "/bandeja"), null, CancellationToken.None);
        var n = await db.Notificaciones.AsNoTracking().ToDictionaryAsync(x => x.UsuarioId, x => x.PushPendiente);
        Assert.True(n[Jefa]);
        Assert.False(n[Jose]);
    }
}
