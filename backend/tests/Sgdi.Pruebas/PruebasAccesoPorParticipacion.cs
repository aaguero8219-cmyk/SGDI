using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Pruebas;

/// <summary>
/// Regla de acceso: solo quien tiene documentos.todos (el rol Administrador) ve todo; las jefaturas y asistentes
/// (documentos.unidad) ven lo de su unidad; los demás, solo aquello en que participaron o que se les compartió.
/// </summary>
public class PruebasAccesoPorParticipacion
{
    private static readonly Guid Unidad = Guid.NewGuid();
    private static readonly Guid Otra = Guid.NewGuid();
    private static readonly Guid Yo = Guid.NewGuid();

    private static Documento Doc(string codigo, Guid unidad, string nivel = NivelesAcceso.Interno, Guid? creador = null) => new()
    {
        Codigo = codigo, Titulo = codigo, TipoDocumental = "OFI", UnidadId = unidad, NivelAcceso = nivel, CreadoPor = creador ?? Guid.NewGuid(),
    };

    private static Documento[] Muestra()
    {
        var recibido = Doc("RECIBIDO", Otra);
        recibido.Distribuciones.Add(new Distribucion { UsuarioDestinoId = Yo, UnidadDestinoId = Unidad, Estado = EstadoDistribucion.Pendiente });
        var devuelto = Doc("DEVUELTO", Otra);
        devuelto.Distribuciones.Add(new Distribucion { UsuarioDestinoId = Yo, UnidadDestinoId = Unidad, Estado = EstadoDistribucion.Devuelta });
        var aMiCargo = Doc("EN-MI-EXPEDIENTE", Otra);
        aMiCargo.ExpedienteId = Guid.NewGuid();
        aMiCargo.Expediente = new Expediente { Codigo = "EXP-1", Titulo = "A mi cargo", ResponsableId = Yo };
        return
        [
            Doc("PUBLICO-AJENO", Otra, NivelesAcceso.Publico),
            Doc("INTERNO-DE-MI-UNIDAD", Unidad),
            Doc("MIO", Otra, creador: Yo),
            recibido, devuelto, aMiCargo,
            Doc("FIRMADO", Otra),
        ];
    }

    private static string[] Visibles(Guid[]? involucrados = null, params string[] permisos)
        => ControlAccesoDocumentos.Filtrar(Muestra().AsQueryable(),
                new Solicitante(Yo, Unidad, permisos.Append(Permisos.DocumentosVer).ToHashSet()) { Involucrados = involucrados ?? [] })
            .Select(d => d.Codigo).OrderBy(c => c).ToArray();

    [Fact]
    public void Un_colaborador_solo_ve_aquello_en_que_participo()
    {
        Assert.Equal(["EN-MI-EXPEDIENTE", "MIO", "RECIBIDO"], Visibles());
    }

    [Fact]
    public void Las_tareas_revisiones_y_firmas_cuentan_como_participacion()
    {
        var firmado = Muestra().Single(d => d.Codigo == "FIRMADO");
        var s = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer }) { Involucrados = [firmado.Id] };
        Assert.Single(ControlAccesoDocumentos.Filtrar(new[] { firmado }.AsQueryable(), s));
    }

    [Fact]
    public void La_jefatura_ve_ademas_todo_lo_de_su_unidad_pero_no_lo_de_otras()
    {
        var v = Visibles(null, Permisos.DocumentosUnidad);
        Assert.Contains("INTERNO-DE-MI-UNIDAD", v);
        Assert.DoesNotContain("PUBLICO-AJENO", v);
        Assert.DoesNotContain("FIRMADO", v);
    }

    [Fact]
    public void Solo_el_permiso_de_ver_todo_abre_todo()
    {
        Assert.Equal(Muestra().Length, Visibles(null, Permisos.DocumentosTodos).Length);
        // Ver confidenciales ya no amplía la consulta por sí solo.
        Assert.DoesNotContain("PUBLICO-AJENO", Visibles(null, Permisos.DocumentosConfidenciales));
    }

    [Fact]
    public void Solo_el_administrador_tiene_el_permiso_de_ver_todo()
    {
        var con = RolesSistema.Catalogo.Where(r => r.Permisos.Contains(Permisos.DocumentosTodos)).Select(r => r.Codigo).ToArray();
        Assert.Equal([RolesSistema.Administrador], con);
    }

    [Fact]
    public void Expedientes_los_propios_los_que_contienen_algo_suyo_y_con_jefatura_los_de_la_unidad()
    {
        var propio = new Expediente { Codigo = "PROPIO", Titulo = "x", UnidadId = Otra, ResponsableId = Yo };
        var conAlgoMio = new Expediente { Codigo = "CON-ALGO-MIO", Titulo = "x", UnidadId = Otra };
        conAlgoMio.Documentos.Add(Doc("D", Otra, creador: Yo));
        var deMiUnidad = new Expediente { Codigo = "DE-MI-UNIDAD", Titulo = "x", UnidadId = Unidad, NivelAcceso = NivelesAcceso.Interno };
        var ajeno = new Expediente { Codigo = "AJENO", Titulo = "x", UnidadId = Otra, NivelAcceso = NivelesAcceso.Publico };
        var todos = new[] { propio, conAlgoMio, deMiUnidad, ajeno };
        string[] Ver(params string[] p) => ControlAccesoDocumentos.Filtrar(todos.AsQueryable(), new Solicitante(Yo, Unidad, p.ToHashSet()))
            .Select(e => e.Codigo).OrderBy(c => c).ToArray();

        Assert.Equal(["CON-ALGO-MIO", "PROPIO"], Ver(Permisos.ExpedientesVer));
        Assert.Equal(["CON-ALGO-MIO", "DE-MI-UNIDAD", "PROPIO"], Ver(Permisos.ExpedientesVer, Permisos.DocumentosUnidad));
        Assert.Equal(4, Ver(Permisos.DocumentosTodos).Length);
    }
    [Fact]
    public void Con_varias_unidades_la_jefatura_ve_todo_lo_de_cada_una()
    {
        var s = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosUnidad }) { Unidades = [Unidad, Otra] };
        // Toda la muestra es de una de sus dos unidades.
        Assert.Equal(Muestra().Length, ControlAccesoDocumentos.Filtrar(Muestra().AsQueryable(), s).Count());
    }

    [Fact]
    public void Con_varias_unidades_un_colaborador_sigue_viendo_solo_lo_suyo()
    {
        var s = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer }) { Unidades = [Unidad, Otra] };
        Assert.Equal(["EN-MI-EXPEDIENTE", "MIO", "RECIBIDO"], ControlAccesoDocumentos.Filtrar(Muestra().AsQueryable(), s).Select(d => d.Codigo).OrderBy(c => c).ToArray());
    }

    [Fact]
    public void Lo_que_llega_a_cualquiera_de_sus_unidades_cuenta_para_la_jefatura()
    {
        var d = Doc("DIRIGIDO", Guid.NewGuid());
        d.UnidadesDestino.Add(Otra);
        var s = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosUnidad }) { Unidades = [Unidad, Otra] };
        Assert.Single(ControlAccesoDocumentos.Filtrar(new[] { d }.AsQueryable(), s));
        Assert.Empty(ControlAccesoDocumentos.Filtrar(new[] { d }.AsQueryable(), new Solicitante(Yo, Unidad, s.Permisos)));
    }

    [Fact]
    public void Sin_unidades_adicionales_cuenta_solo_la_principal()
    {
        Assert.Equal([Unidad], new Solicitante(Yo, Unidad, new HashSet<string>()).Unidades);
        Assert.Empty(new Solicitante(Yo, null, new HashSet<string>()).Unidades);
    }

    [Fact]
    public void Las_consultas_con_varias_unidades_se_traducen_a_PostgreSQL()
    {
        using var db = new Sgdi.Infraestructura.Datos.SgdiDbContext(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Sgdi.Infraestructura.Datos.SgdiDbContext>()
            .UseNpgsql("Host=localhost;Database=x").UseSnakeCaseNamingConvention().Options);
        var s = new Solicitante(Yo, Unidad, new HashSet<string> { Permisos.DocumentosVer, Permisos.DocumentosUnidad })
            { Unidades = [Unidad, Otra], Involucrados = [Guid.NewGuid()] };
        Assert.Contains("SELECT", Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToQueryString(ControlAccesoDocumentos.Filtrar(db.Documentos, s)));
        Assert.Contains("SELECT", Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToQueryString(ControlAccesoDocumentos.Filtrar(db.Expedientes, s)));
    }
}
