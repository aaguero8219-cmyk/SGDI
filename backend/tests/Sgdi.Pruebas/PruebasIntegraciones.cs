using Sgdi.Dominio.FirmaDigital;
using Sgdi.Api.Funciones;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Pruebas;

public sealed class PruebasIntegraciones
{
    private static (string Base64, string Clave) Certificado()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=Sello de prueba, O=Empresa", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation, true));
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return (Convert.ToBase64String(cert.Export(X509ContentType.Pkcs12, "clave-prueba")), "clave-prueba");
    }

    private static FirmaPades Pades()
    {
        var (b64, clave) = Certificado();
        return new FirmaPades(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Firma:Certificado:Base64"] = b64, ["Firma:Certificado:Contrasena"] = clave,
        }).Build());
    }

    private static byte[] Pdf() => GeneradorPdf.Generar(new DatosPdf("Empresa", null, "#1e4fd8", "T", "DOC-1", "Oficio", null, null, "Cuerpo de prueba.",
        DateTimeOffset.UtcNow, "UTC", false, [], null));

    [Fact]
    public void La_firma_PAdES_es_valida_y_cubre_todo_el_archivo()
    {
        using var pades = Pades();
        var r = pades.Firmar(Pdf(), "Prueba", "San José", "https://empresa.local");
        var v = FirmaPades.Verificar(r.Pdf);
        Assert.True(v.Presente);
        Assert.True(v.Valida, v.Detalle);
        Assert.True(v.CubreTodo);
        Assert.Contains("Sello de prueba", v.Sujeto);
        Assert.Equal(64, r.HuellaCertificado.Length);
    }

    [Fact]
    public void Alterar_el_contenido_firmado_invalida_la_firma()
    {
        using var pades = Pades();
        var pdf = pades.Firmar(Pdf(), "Prueba", null, null).Pdf;
        pdf[200] ^= 0x01;
        Assert.False(FirmaPades.Verificar(pdf).Valida);
    }

    [Fact]
    public void Agregar_contenido_despues_de_firmar_se_detecta()
    {
        using var pades = Pades();
        var pdf = pades.Firmar(Pdf(), "Prueba", null, null).Pdf;
        var v = FirmaPades.Verificar([.. pdf, .. "\n% agregado\n"u8.ToArray()]);
        Assert.True(v.Valida);
        Assert.False(v.CubreTodo);
    }

    [Fact]
    public void Un_pdf_sin_firma_lo_informa()
    {
        var v = FirmaPades.Verificar(Pdf());
        Assert.False(v.Presente);
    }

    [Fact]
    public void Sin_certificado_no_queda_configurado()
        => Assert.False(new FirmaPades(new ConfigurationBuilder().Build()).Configurado);

    [Fact]
    public void Contrasena_incorrecta_falla_con_mensaje_claro()
    {
        var (b64, _) = Certificado();
        var ex = Assert.Throws<InvalidOperationException>(() => new FirmaPades(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Firma:Certificado:Base64"] = b64, ["Firma:Certificado:Contrasena"] = "otra" }).Build()));
        Assert.Contains("contraseña", ex.Message);
    }

    [Fact]
    public void El_correo_escapa_el_html_y_arma_el_enlace()
    {
        var n = new Notificacion { Tipo = "x", Titulo = "<script>alert(1)</script>", Mensaje = "a & b", Enlace = "/bandeja" };
        var m = PlantillaCorreo.Componer("a@e.local", "Ana", "Empresa", "SGDI", "#123456", "https://sgdi.empresa.local/", n);
        Assert.DoesNotContain("<script>", m.Html);
        Assert.Contains("&lt;script&gt;", m.Html);
        Assert.Contains("https://sgdi.empresa.local/bandeja", m.Html);
        Assert.Contains("a &amp; b", m.Html);
        Assert.StartsWith("[SGDI]", m.Asunto);
    }

    private sealed class ParametrosFijos(bool correo) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(clave == ClavesParametro.CorreoHabilitado ? correo : porDefecto);
        public void Invalidar() { }
    }

    private sealed class CorreoFalso(bool configurado) : IProveedorCorreo
    {
        public bool Configurado => configurado;
        public Task<string?> EnviarAsync(MensajeCorreo m, string nombreRemitente, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task Los_avisos_excluyen_al_autor_y_respetan_la_preferencia_de_correo()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var actor = new Usuario { NombreUsuario = "a", NombreCompleto = "A", Correo = "a@e" };
        var conCorreo = new Usuario { NombreUsuario = "b", NombreCompleto = "B", Correo = "b@e" };
        var sinCorreo = new Usuario { NombreUsuario = "c", NombreCompleto = "C", Correo = "c@e", NotificarPorCorreo = false };
        var inactivo = new Usuario { NombreUsuario = "d", NombreCompleto = "D", Correo = "d@e", Activo = false };
        db.Usuarios.AddRange(actor, conCorreo, sinCorreo, inactivo);
        await db.SaveChangesAsync();
        var s = new ServicioNotificaciones(db, new ParametrosFijos(true), new CorreoFalso(true));
        await s.AUsuariosAsync([actor.Id, conCorreo.Id, sinCorreo.Id, inactivo.Id], new Aviso("t", "Título", null, "/x"), actor.Id, CancellationToken.None);
        var n = await db.Notificaciones.ToListAsync();
        Assert.Equal(2, n.Count);
        Assert.Equal(EstadoCorreo.Pendiente, n.Single(x => x.UsuarioId == conCorreo.Id).Correo);
        Assert.Equal(EstadoCorreo.NoAplica, n.Single(x => x.UsuarioId == sinCorreo.Id).Correo);
    }

    [Fact]
    public async Task El_aviso_de_seguridad_va_por_correo_aunque_la_persona_lo_haya_desactivado()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var u = new Usuario { NombreUsuario = "c", NombreCompleto = "C", Correo = "c@e", NotificarPorCorreo = false };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        var s = new SesionFirmaDigital { Tipo = TipoSesionFirma.Ingreso, HuellaToken = "h", Codigo = "1", Origen = "o", Ip = "10.1.2.3" };
        var aviso = await FirmaDigitalApi.AvisoIngresoAsync(s, new ParametrosFijos(true), new DateTimeOffset(2026, 3, 4, 15, 30, 0, TimeSpan.Zero), CancellationToken.None);
        Assert.Contains("10.1.2.3", aviso.Mensaje);
        Assert.Contains("04/03/2026", aviso.Mensaje);
        await new ServicioNotificaciones(db, new ParametrosFijos(true), new CorreoFalso(true)).SeguridadAsync(u.Id, aviso, CancellationToken.None);
        var n = await db.Notificaciones.SingleAsync();
        Assert.Equal(EstadoCorreo.Pendiente, n.Correo);
        var m = PlantillaCorreo.Componer("c@e", "C", "Empresa", "SGDI", "#123456", null, n);
        Assert.Contains("Aviso de seguridad", m.Html);
        Assert.DoesNotContain("Puede desactivar", m.Html);
    }

    [Fact]
    public async Task Sin_servidor_de_correo_el_aviso_queda_con_error_explicito()
    {
        await using var db = new SgdiDbContext(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var u = new Usuario { NombreUsuario = "b", NombreCompleto = "B", Correo = "b@e" };
        db.Usuarios.Add(u);
        await db.SaveChangesAsync();
        await new ServicioNotificaciones(db, new ParametrosFijos(true), new CorreoFalso(false)).AUsuariosAsync([u.Id], new Aviso("t", "T", null, null), null, CancellationToken.None);
        var n = await db.Notificaciones.SingleAsync();
        Assert.Equal(EstadoCorreo.Error, n.Correo);
        Assert.Contains("no está configurado", n.ErrorCorreo);
    }
}
