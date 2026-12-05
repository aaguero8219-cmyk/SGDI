using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Pruebas;

/// <summary>Repositorios fuera de línea, búsqueda por pasajes y la entrega de RÚBRICA.</summary>
public sealed class PruebasRepositoriosYRubrica
{
    // ───────────── Ventana nocturna ─────────────

    [Theory]
    [InlineData(1, 1, 5, true)]
    [InlineData(4, 1, 5, true)]
    [InlineData(5, 1, 5, false)]
    [InlineData(0, 1, 5, false)]
    [InlineData(23, 22, 4, true)]
    [InlineData(2, 22, 4, true)]
    [InlineData(12, 22, 4, false)]
    [InlineData(15, 3, 3, true)]
    public void La_ventana_admite_cruzar_la_medianoche(int hora, int inicio, int fin, bool dentro)
        => Assert.Equal(dentro, SincronizadorReplicas.EnVentana(hora, inicio, fin));

    // ───────────── Lectura desde la copia ─────────────

    private sealed class Memoria(string codigo) : IProveedorAlmacenamiento
    {
        public readonly Dictionary<string, byte[]> Objetos = [];
        public bool Caido { get; set; }
        public string Codigo => codigo;
        public string Nombre => codigo;
        public bool Configurado => true;

        public async Task GuardarAsync(string ubicacion, Stream contenido, long largo, CancellationToken ct)
        {
            if (Objetos.ContainsKey(ubicacion)) throw new IOException("El archivo ya existe.");
            using var ms = new MemoryStream();
            await contenido.CopyToAsync(ms, ct);
            Objetos[ubicacion] = ms.ToArray();
        }

        public Task<Stream> AbrirAsync(string ubicacion, CancellationToken ct)
            => Caido || !Objetos.TryGetValue(ubicacion, out var b) ? throw new FileNotFoundException(ubicacion) : Task.FromResult<Stream>(new MemoryStream(b));

        public Task EliminarAsync(string ubicacion, CancellationToken ct) { Objetos.Remove(ubicacion); return Task.CompletedTask; }
        public Task<EstadoProveedor> ProbarAsync(CancellationToken ct) => Task.FromResult(new EstadoProveedor(codigo, codigo, true, !Caido, "", 0));
    }

    private sealed class Parametros(Dictionary<string, string> valores) : IServicioParametros
    {
        public Task<IReadOnlyDictionary<string, Parametro>> TodosAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyDictionary<string, Parametro>>(new Dictionary<string, Parametro>());
        public Task<string?> TextoAsync(string clave, CancellationToken ct = default) => Task.FromResult(valores.GetValueOrDefault(clave));
        public Task<int> EnteroAsync(string clave, int porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public Task<bool> BooleanoAsync(string clave, bool porDefecto, CancellationToken ct = default) => Task.FromResult(porDefecto);
        public void Invalidar() { }
    }

    private static CifradoEnvolvente Cifrado() => new(new KekConfigurada(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Almacenamiento:Claves:Activa"] = "k1", ["Almacenamiento:Claves:Lista:k1"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
    }).Build()));

    [Fact]
    public async Task Si_el_principal_falla_se_lee_la_copia_y_al_destruir_se_borran_las_copias()
    {
        var principal = new Memoria("s3");
        var secundario = new Memoria("azure_blob");
        var parametros = new Parametros(new()
        {
            [ClavesParametro.ProveedorPredeterminado] = "s3", [ClavesParametro.RepositorioSecundario] = "azure_blob", [ClavesParametro.RepositorioTerciario] = "azure_blob",
        });
        var alm = new ServicioAlmacenamiento([principal, secundario], Cifrado(), parametros, TimeProvider.System);
        var contenido = Encoding.UTF8.GetBytes("acta de la sesión ordinaria");
        var g = await alm.GuardarAsync(new MemoryStream(contenido), NivelesAcceso.Interno, default);
        Assert.Equal("s3", g.Proveedor);

        // Los respaldos no se repiten aunque el terciario sea el mismo repositorio.
        Assert.Single(await alm.RespaldosAsync(default));

        // La copia es el mismo objeto cifrado, en la misma ubicación.
        secundario.Objetos[g.Ubicacion] = principal.Objetos[g.Ubicacion];
        var v = new VersionDocumento
        {
            DocumentoId = Guid.NewGuid(), Numero = 1, NombreArchivo = "a.txt", TipoContenido = "text/plain", Proveedor = g.Proveedor, Ubicacion = g.Ubicacion,
            DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, HuellaSha256 = g.Cifrado.HuellaSha256, Tamano = g.Cifrado.Tamano,
        };
        principal.Caido = true;
        using (var salida = new MemoryStream())
        {
            Assert.Equal(g.Cifrado.HuellaSha256, await alm.LeerAsync(v, salida, default));
            Assert.Equal(contenido, salida.ToArray());
        }
        // La verificación de integridad no usa la copia: tiene que ver que el principal falló.
        await Assert.ThrowsAsync<FileNotFoundException>(() => alm.LeerAsync(v, new MemoryStream(), default, usarReplicas: false));

        principal.Caido = false;
        await alm.DestruirAsync(v, default);
        Assert.Empty(principal.Objetos);
        Assert.Empty(secundario.Objetos);
    }

    // ───────────── Pasajes para la búsqueda por significado ─────────────

    [Fact]
    public void El_texto_se_parte_en_pasajes_que_se_solapan_sin_perder_nada()
    {
        var oraciones = Enumerable.Range(1, 120).Select(i => $"La oración número {i} habla del expediente de compras y del contrato {i}.").ToList();
        var texto = string.Join(" ", oraciones);
        var pasajes = IndexadorSemantico.Pasajes(texto);
        Assert.True(pasajes.Count > 3);
        Assert.All(pasajes, p => Assert.InRange(p.Length, 1, IndexadorSemantico.Pasaje));
        // Cada oración aparece entera en algún pasaje (los cortes caen en fin de oración y hay solape).
        Assert.All(oraciones, o => Assert.Contains(pasajes, p => p.Contains(o)));
        Assert.StartsWith("La oración número 1 ", pasajes[0]);
        Assert.EndsWith("contrato 120.", pasajes[^1]);
    }

    [Fact]
    public void Los_pasajes_tienen_un_maximo_y_el_texto_vacio_no_da_pasajes()
    {
        Assert.Empty(IndexadorSemantico.Pasajes(null));
        Assert.Empty(IndexadorSemantico.Pasajes("   \n "));
        Assert.Equal(IndexadorSemantico.MaxPasajes, IndexadorSemantico.Pasajes(new string('a', 200_000)).Count);
    }

    // ───────────── Entrega de RÚBRICA ─────────────

    private static ClienteRubrica Rubrica(string? secreto, string? url = null) => new(new HttpClient(), new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Rubrica:SecretoAvisos"] = secreto, ["Rubrica:Url"] = url }).Build());

    [Fact]
    public void El_hmac_de_la_entrega_se_calcula_sobre_los_bytes_crudos_del_resumen()
    {
        var resumen = Encoding.UTF8.GetBytes("""{"eventoId":"8c1f","codigo":"RUB-2026-000123","estado":"Completado","documentos":[]}""");
        var firma = "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes("secreto-de-avisos"), resumen));
        var r = Rubrica("secreto-de-avisos");
        Assert.True(r.AvisoAutentico(resumen, firma));
        // Otro secreto, el resumen tocado, sin prefijo o sin cabecera: no.
        Assert.False(Rubrica("otro").AvisoAutentico(resumen, firma));
        Assert.False(r.AvisoAutentico([.. resumen, (byte)' '], firma));
        Assert.False(r.AvisoAutentico(resumen, firma["sha256=".Length..]));
        Assert.False(r.AvisoAutentico(resumen, null));
        Assert.False(Rubrica(null).AvisoAutentico(resumen, firma));
    }

    [Fact]
    public void El_dominio_de_rubrica_es_parametrizable()
    {
        Assert.Equal("https://firma.crinnovasoft.com", Rubrica(null).Url);
        Assert.Equal("https://firma.crinnovasoft.com/", Rubrica(null).Emisor);
        Assert.Equal("https://rubrica.otra.org", Rubrica(null, "https://rubrica.otra.org/").Url);
    }

    [Fact]
    public void El_resumen_de_rubrica_se_lee_igual_en_la_consulta_y_en_la_entrega()
    {
        var j = System.Text.Json.Nodes.JsonNode.Parse("""
            {"codigo":"RUB-2026-000123","referenciaExterna":"sgdi-abc","estado":"Completado",
             "documentos":[{"orden":1,"nombreArchivo":"oficio.pdf","estado":"Completada","motivoRechazo":null,"sha256":"9f86"}]}
            """)!.AsObject();
        var e = ClienteRubrica.LeerEstado(j);
        Assert.Equal("RUB-2026-000123", e.Codigo);
        Assert.Equal("Completado", e.Estado);
        var d = Assert.Single(e.Documentos);
        Assert.Equal((1, "Completada", "9f86"), (d.Orden, d.Estado, d.Sha256));
    }
}
