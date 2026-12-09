using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Pruebas;

public sealed class PruebasAccesoPorTipo
{
    private static readonly Guid Finanzas = Guid.NewGuid();
    private static readonly Guid Legal = Guid.NewGuid();
    private static readonly Guid MiUnidad = Guid.NewGuid();

    private static Documento Doc(string codigo, string tipo, Guid unidad, string nivel = NivelesAcceso.Confidencial)
        => new() { Codigo = codigo, Titulo = codigo, TipoDocumental = tipo, UnidadId = unidad, NivelAcceso = nivel, CreadoPor = Guid.NewGuid() };

    private static readonly Documento[] Documentos =
    [
        Doc("OFI-FIN", "OFI", Finanzas), Doc("OFI-LEG", "OFI", Legal), Doc("MEM-FIN", "MEM", Finanzas),
        Doc("OFI-FIN-R", "OFI", Finanzas, NivelesAcceso.Restringido),
    ];

    private static Solicitante Persona(params AccesoPorTipo[] porTipo)
        => new(Guid.NewGuid(), MiUnidad, new HashSet<string> { Permisos.DocumentosVer }, [], [], DateTimeOffset.UtcNow, porTipo);

    private static string[] Visibles(Solicitante s)
        => ControlAccesoDocumentos.Filtrar(Documentos.AsQueryable(), s).Select(d => d.Codigo).OrderBy(c => c).ToArray();

    [Fact]
    public void SinReglasNoVeLosConfidencialesDeOtrasUnidades()
        => Assert.Empty(Visibles(Persona()));

    [Fact]
    public void ReglaDeUnaUnidadSoloAbreEseTipoEnEsaUnidad()
        => Assert.Equal(["OFI-FIN"], Visibles(Persona(new AccesoPorTipo("OFI", Finanzas, NivelPermiso.Ver))));

    [Fact]
    public void ReglaSinUnidadAbreElTipoEnTodasLasUnidades()
        => Assert.Equal(["OFI-FIN", "OFI-LEG"], Visibles(Persona(new AccesoPorTipo("OFI", null, NivelPermiso.Descargar))));

    [Fact]
    public void LosRestringidosSiguenExigiendoSuPermiso()
    {
        var s = Persona(new AccesoPorTipo("OFI", Finanzas, NivelPermiso.Ver));
        var conPermiso = s with { Permisos = new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosRestringidos } };
        Assert.DoesNotContain("OFI-FIN-R", Visibles(s));
        Assert.Contains("OFI-FIN-R", Visibles(conPermiso));
    }

    [Fact]
    public void LaNegacionExplicitaGana()
    {
        var s = Persona(new AccesoPorTipo("MEM", Finanzas, NivelPermiso.Editar));
        var negado = Doc("MEM-NEG", "MEM", Finanzas);
        negado.Permisos.Add(new PermisoRecurso { UsuarioId = s.UsuarioId, Negado = true, Nivel = NivelPermiso.Ninguno });
        Assert.Empty(ControlAccesoDocumentos.Filtrar(new[] { negado }.AsQueryable(), s));
    }

    [Fact]
    public void ElNivelEsElMayorDeLasReglasQueAlcanzan()
    {
        var s = Persona(new AccesoPorTipo("OFI", null, NivelPermiso.Ver), new AccesoPorTipo("OFI", Finanzas, NivelPermiso.Editar));
        var nivel = ControlAccesoDocumentos.Combinar(false, false, false, false, s.PorTipoDe("OFI", Finanzas).Select(a => (a.Nivel, false)), false);
        Assert.Equal(NivelPermiso.Editar, nivel);
        Assert.Equal(NivelPermiso.Ver, ControlAccesoDocumentos.Combinar(false, false, false, false, s.PorTipoDe("OFI", Legal).Select(a => (a.Nivel, false)), false));
    }
}
