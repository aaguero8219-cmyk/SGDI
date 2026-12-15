using System.Text.Json.Nodes;
using Sgdi.Api.Funciones;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Pruebas;

/// <summary>
/// Explorador de la unidad: jefatura y administrativos ven todo lo de su propia unidad (en cualquier nivel), y las
/// condiciones dinámicas se traducen en filtros correctos (o se rechazan con una explicación).
/// </summary>
public class PruebasExploradorUnidad
{
    private static readonly Guid MiUnidad = Guid.NewGuid();
    private static readonly Guid Otra = Guid.NewGuid();
    private static readonly DateOnly Hoy = new(2026, 12, 14);

    private static Documento Doc(string codigo, Guid unidad, string nivel, string tipo = "OFI", string? titulo = null) => new()
    {
        Codigo = codigo, Titulo = titulo ?? codigo, TipoDocumental = tipo, UnidadId = unidad, NivelAcceso = nivel, CreadoPor = Guid.NewGuid(),
    };

    private static readonly Documento[] Todos =
    [
        Doc("PUB", Otra, NivelesAcceso.Publico),
        Doc("CON-MIA", MiUnidad, NivelesAcceso.Confidencial),
        Doc("RES-MIA", MiUnidad, NivelesAcceso.Restringido),
        Doc("CON-OTRA", Otra, NivelesAcceso.Confidencial),
        Doc("RES-OTRA", Otra, NivelesAcceso.Restringido),
    ];

    private static string[] Visibles(params string[] permisos)
        => ControlAccesoDocumentos.Filtrar(Todos.AsQueryable(), new Solicitante(Guid.NewGuid(), MiUnidad, permisos.ToHashSet()))
            .Select(d => d.Codigo).OrderBy(c => c).ToArray();

    [Fact]
    public void Con_el_permiso_de_unidad_ve_todo_lo_de_su_unidad_en_cualquier_nivel()
    {
        Assert.Equal(["CON-MIA", "PUB", "RES-MIA"], Visibles(Permisos.DocumentosVer, Permisos.DocumentosUnidad));
        // Sin él, los restringidos de su unidad siguen exigiendo documentos.restringidos.
        Assert.Equal(["CON-MIA", "PUB"], Visibles(Permisos.DocumentosVer));
    }

    [Fact]
    public void El_permiso_de_unidad_no_abre_otras_unidades_ni_gana_a_una_negacion()
    {
        Assert.DoesNotContain("CON-OTRA", Visibles(Permisos.DocumentosVer, Permisos.DocumentosUnidad));
        var negado = Doc("NEG", MiUnidad, NivelesAcceso.Confidencial);
        negado.Permisos.Add(new PermisoRecurso { Negado = true, UnidadId = MiUnidad, Nivel = NivelPermiso.Ver });
        var s = new Solicitante(Guid.NewGuid(), MiUnidad, new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosUnidad });
        Assert.Empty(ControlAccesoDocumentos.Filtrar(new[] { negado }.AsQueryable(), s));
    }

    [Fact]
    public void Jefatura_y_administrativo_de_unidad_tienen_el_permiso()
    {
        Assert.Contains(Permisos.DocumentosUnidad, RolesSistema.Catalogo.Single(r => r.Codigo == RolesSistema.Jefatura).Permisos);
        var adm = RolesSistema.Catalogo.Single(r => r.Codigo == RolesSistema.AdministrativoUnidad);
        Assert.Contains(Permisos.DocumentosUnidad, adm.Permisos);
        Assert.DoesNotContain(Permisos.DocumentosFirmar, adm.Permisos);
        Assert.DoesNotContain(Permisos.DocumentosRevisar, adm.Permisos);
    }

    // ───────────── Condiciones ─────────────

    private static readonly Documento[] Muestra =
    [
        new() { Codigo = "D1", Titulo = "Oficio de presupuesto 2027", TipoDocumental = "OFI", Remitente = "Ministerio de Hacienda", EsCorrespondencia = true,
            FechaDocumento = new(2026, 12, 10), CreadoEn = new(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), UnidadesDestino = [MiUnidad], DatosCompletos = true },
        new() { Codigo = "D2", Titulo = "Informe trimestral", TipoDocumental = "INF", EsCorrespondencia = false, FechaDocumento = new(2026, 11, 3),
            CreadoEn = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero), ExpedienteId = Guid.NewGuid(), DatosCompletos = true },
        new() { Codigo = "D3", Titulo = "Memorando de vacaciones", TipoDocumental = "MEM", EsCorrespondencia = null, FechaDocumento = null,
            CreadoEn = new(2025, 6, 1, 9, 0, 0, TimeSpan.Zero), NumeroOficial = "DTI-MEM-0007-2025", Estado = EstadoDocumento.Anulado },
    ];

    private static CondicionFiltro C(string campo, string operador, string? valor = null, string? valor2 = null, string[]? Valores = null)
        => new(campo, operador, valor, valor2, Valores);

    private static string[] Aplicar(params CondicionFiltro[] cs)
    {
        IEnumerable<Documento> q = Muestra;
        foreach (var c in cs)
        {
            var (p, error) = ExploradorUnidadApi.Predicado(c, Hoy, npg: false);
            Assert.Null(error);
            q = q.Where(p!.Compile());
        }
        return q.Select(d => d.Codigo).ToArray();
    }

    [Fact]
    public void Las_condiciones_de_texto_ignoran_mayusculas_y_buscan_en_codigo_y_numero_oficial()
    {
        Assert.Equal(["D1"], Aplicar(C("titulo", "contiene", "PRESUPUESTO")));
        Assert.Equal(["D2", "D3"], Aplicar(C("remitente", "no_contiene", "hacienda")));
        Assert.Equal(["D3"], Aplicar(C("codigo", "contiene", "mem-0007")));
        Assert.Equal(["D2", "D3"], Aplicar(C("remitente", "vacio")));
        Assert.Equal(["D3"], Aplicar(C("titulo", "empieza", "memo")));
    }

    [Fact]
    public void Las_listas_las_fechas_y_los_si_no_filtran_como_se_espera()
    {
        Assert.Equal(["D1", "D3"], Aplicar(C("tipo", "uno_de", Valores: ["OFI", "MEM"])));
        Assert.Equal(["D2", "D3"], Aplicar(C("tipo", "no_es", "OFI")));
        Assert.Equal(["D1"], Aplicar(C("fecha", "este_mes")));
        Assert.Equal(["D1", "D2"], Aplicar(C("fecha", "ultimos_dias", "60")));
        Assert.Equal(["D2"], Aplicar(C("fecha", "entre", "2026-11-30", "2026-11-01")));
        Assert.Equal(["D3"], Aplicar(C("fecha", "vacio")));
        Assert.Equal(["D3"], Aplicar(C("registrado", "antes", "2026-01-01")));
        Assert.Equal(["D1"], Aplicar(C("correspondencia", "es", "si")));
        Assert.Equal(["D3"], Aplicar(C("correspondencia", "vacio")));
        Assert.Equal(["D2"], Aplicar(C("en_expediente", "es", "si")));
        Assert.Equal(["D3"], Aplicar(C("estado", "es", "Anulado")));
        Assert.Equal(["D1"], Aplicar(C("unidad_destino", "es", MiUnidad.ToString())));
    }

    [Theory]
    [InlineData("inventado", "es", "x")]
    [InlineData("titulo", "antes", "x")]
    [InlineData("titulo", "contiene", null)]
    [InlineData("fecha", "es", "14/12/2026")]
    [InlineData("fecha", "ultimos_dias", "0")]
    [InlineData("estado", "es", "Borrado")]
    [InlineData("correspondencia", "es", "quizas")]
    public void Una_condicion_invalida_se_rechaza_con_explicacion(string campo, string operador, string? valor)
    {
        var (p, error) = ExploradorUnidadApi.Predicado(new(campo, operador, valor), Hoy, npg: false);
        Assert.Null(p);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Todo_campo_del_catalogo_declara_operadores_que_se_pueden_traducir()
    {
        foreach (var campo in ExploradorUnidadApi.CatalogoCampos)
        foreach (var op in campo.Operadores)
        {
            var valor = campo.Tipo switch { "fecha" => op == "ultimos_dias" ? "7" : "2026-12-01", "si_no" => "si", "lista" => campo.Codigo switch
            {
                "estado" => "Registrado", "fase" => "Gestion", "unidad" or "unidad_destino" => MiUnidad.ToString(), _ => "OFI",
            }, _ => "x" };
            var (p, error) = ExploradorUnidadApi.Predicado(new(campo.Codigo, op, valor, "2026-12-14", [valor]), Hoy, npg: false);
            Assert.True(p is not null, $"{campo.Codigo} {op}: {error}");
            _ = Muestra.Where(p!.Compile()).ToList();
        }
    }

    [Fact]
    public void Lo_que_propone_la_IA_se_valida_contra_los_catalogos()
    {
        var opciones = new Dictionary<string, List<OpcionFiltro>>
        {
            ["tipo"] = [new("OFI", "Oficio"), new("MEM", "Memorando")],
            ["unidad"] = [new(MiUnidad.ToString(), "Finanzas")],
            ["nivel"] = [new("INT", "Uso interno"), new("CON", "Confidencial")],
        };
        var j = JsonNode.Parse("""
            { "condiciones": [
                { "campo": "tipo", "operador": "es", "valor": "OFI" },
                { "campo": "tipo", "operador": "es", "valor": "CARTA" },
                { "campo": "fecha", "operador": "ultimos_dias", "valor": 30 },
                { "campo": "unidad_destino", "operador": "es", "valor": "finanzas" },
                { "campo": "remitente", "operador": "contiene", "valor": "Hacienda" },
                { "campo": "inventado", "operador": "es", "valor": "x" },
                "no es un objeto"
              ],
              "combinar": "todas", "ambito": "recibidos", "texto": "  ", "orden": "aleatorio",
              "explicacion": "Oficios recibidos de Hacienda en los últimos 30 días." }
            """)!.AsObject();
        var r = ExploradorUnidadApi.InterpretarIa(j, opciones, Hoy);
        Assert.Equal(["tipo", "fecha", "unidad_destino", "remitente"], r.Condiciones.Select(c => c.Campo));
        Assert.Equal("30", r.Condiciones[1].Valor);
        // El nombre de la unidad se traduce a su identificador.
        Assert.Equal(MiUnidad.ToString(), r.Condiciones[2].Valor);
        Assert.Equal(3, r.Descartadas);
        Assert.Equal("recibidos", r.Ambito);
        Assert.Null(r.Texto);
        Assert.Null(r.Orden);
        Assert.Equal("todas", r.Combinar);
    }
}
