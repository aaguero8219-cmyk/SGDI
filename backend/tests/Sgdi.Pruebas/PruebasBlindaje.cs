using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using OtpNet;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Pruebas;

/// <summary>Pruebas de las protecciones agregadas en la revisión de seguridad (diciembre 2026).</summary>
public sealed class PruebasBlindaje
{
    // ── Archivos: el tipo lo decide el servidor y solo PDF e imágenes se abren en el navegador ──

    [Theory]
    [InlineData("x.html", "application/octet-stream")]
    [InlineData("x.svg", "application/octet-stream")]
    [InlineData("x.xml", "application/octet-stream")]
    [InlineData("x.xhtml", "application/octet-stream")]
    [InlineData("x.js", "application/octet-stream")]
    [InlineData("x.pdf", "application/pdf")]
    [InlineData("x.png", "image/png")]
    public void El_tipo_de_contenido_sale_de_la_extension_y_bloquea_lo_ejecutable(string nombre, string esperado)
        => Assert.Equal(esperado, Documentos.TipoSeguro(nombre));

    [Theory]
    [InlineData("application/pdf", true)]
    [InlineData("image/jpeg", true)]
    [InlineData("text/plain", false)]
    [InlineData("application/octet-stream", false)]
    [InlineData("application/vnd.openxmlformats-officedocument.wordprocessingml.document", false)]
    public void Solo_pdf_e_imagenes_van_en_linea(string tipo, bool enLinea) => Assert.Equal(enLinea, Documentos.EnLineaSeguro(tipo));

    // ── Bomba ZIP ──

    [Fact]
    public async Task Un_docx_que_se_infla_no_se_carga_entero()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var s = zip.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open();
            var cabecera = Encoding.UTF8.GetBytes("<w:document xmlns:w=\"w\"><w:body><w:p><w:t>");
            s.Write(cabecera);
            var bloque = new byte[1024 * 1024]; Array.Fill(bloque, (byte)'a');
            for (var i = 0; i < 80; i++) s.Write(bloque); // 80 MB descomprimidos, unos pocos KB comprimidos
        }
        Assert.True(ms.Length < 1_000_000);
        var t = await Extraccion.ExtraerAsync(ms.ToArray(), "bomba.docx", new HerramientasOcr(null, null, 0), false, CancellationToken.None);
        Assert.True((t.Texto?.Length ?? 0) < 1_000_000);
    }

    [Fact]
    public void Leer_acotado_corta_al_pasar_el_tope()
    {
        Assert.Null(Extraccion.LeerAcotado(new MemoryStream(new byte[2000]), 1000));
        Assert.Equal(500, Extraccion.LeerAcotado(new MemoryStream(new byte[500]), 1000)!.Length);
    }

    // ── Lotes de digitalización confidenciales: solo la unidad, quien lo abrió o «ver confidenciales» ──

    private static readonly Guid UnidadA = Guid.NewGuid(), UnidadB = Guid.NewGuid(), Creador = Guid.NewGuid();
    private static Solicitante Sol(Guid? unidad, params string[] permisos) => new(Guid.NewGuid(), unidad, permisos.ToHashSet());

    [Fact]
    public void Un_lote_confidencial_no_se_ve_desde_otra_unidad()
    {
        Assert.False(Digitalizacion.Ve(Sol(UnidadB), NivelesAcceso.Confidencial, UnidadA, Creador));
        Assert.True(Digitalizacion.Ve(Sol(UnidadA), NivelesAcceso.Confidencial, UnidadA, Creador));
        Assert.True(Digitalizacion.Ve(Sol(UnidadB, Permisos.DocumentosConfidenciales), NivelesAcceso.Confidencial, UnidadA, Creador));
        Assert.True(Digitalizacion.Ve(new Solicitante(Creador, UnidadB, new HashSet<string>()), NivelesAcceso.Confidencial, UnidadA, Creador));
        Assert.True(Digitalizacion.Ve(Sol(UnidadB), NivelesAcceso.Interno, UnidadA, Creador));
        Assert.False(Digitalizacion.Ve(Sol(UnidadA), NivelesAcceso.Restringido, UnidadA, Creador)); // sin «restringidos»
    }

    // ── Portal ciudadano: topes por cuenta de códigos emitidos y fallidos ──

    [Fact]
    public void El_portal_no_emite_mas_de_tres_codigos_por_hora_ni_acepta_mas_de_diez_errores()
    {
        var cuenta = Guid.NewGuid();
        var ahora = DateTimeOffset.UtcNow;
        for (var i = 0; i < PortalCiudadanoApi.TopesCodigo.MaxEmitidos; i++) Assert.True(PortalCiudadanoApi.TopesCodigo.PuedeEmitir(cuenta, ahora));
        Assert.False(PortalCiudadanoApi.TopesCodigo.PuedeEmitir(cuenta, ahora));
        Assert.True(PortalCiudadanoApi.TopesCodigo.PuedeEmitir(cuenta, ahora.AddHours(1).AddMinutes(1)));

        var otra = Guid.NewGuid();
        for (var i = 0; i < PortalCiudadanoApi.TopesCodigo.MaxFallos; i++) PortalCiudadanoApi.TopesCodigo.Fallo(otra, ahora);
        Assert.False(PortalCiudadanoApi.TopesCodigo.PuedeIntentar(otra, ahora));
    }

    // ── MFA: un código TOTP no se acepta dos veces ──

    [Fact]
    public void Un_codigo_totp_no_se_puede_reutilizar()
    {
        var mfa = new ServicioMfa(DataProtectionProvider.Create("pruebas"), new ParametrosVacios(), new MemoryCache(new MemoryCacheOptions()));
        var secreto = mfa.NuevoSecreto();
        var codigo = new Totp(Base32Encoding.ToBytes(secreto)).ComputeTotp();
        var usuario = Guid.NewGuid();
        Assert.True(mfa.VerificarCodigo(secreto, codigo, usuario));
        Assert.False(mfa.VerificarCodigo(secreto, codigo, usuario));
        Assert.True(mfa.VerificarCodigo(secreto, codigo, Guid.NewGuid())); // otra persona, otro secreto en la práctica
    }

    // ── Contraseña temporal o MFA pendiente: solo perfil, autenticación y lo público ──

    [Theory]
    [InlineData("/api/perfil/contrasena", true)]
    [InlineData("/api/auth/yo", true)]
    [InlineData("/api/publico/configuracion", true)]
    [InlineData("/inicio", true)]
    [InlineData("/api/documentos", false)]
    [InlineData("/api/usuarios", false)]
    [InlineData("/api/perfilx", false)]
    public void Con_obligacion_pendiente_solo_se_permiten_algunas_rutas(string ruta, bool permitida)
        => Assert.Equal(permitida, ObligacionPendiente.Permitida(new PathString(ruta)));

    private sealed class ParametrosVacios : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult<string?>(null);
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }
}
