using Sgdi.Dominio.Documentos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Pruebas;

public sealed class PruebasAccesos
{
    private static NivelPermiso N(bool visible = false, bool propietario = false, bool unidad = false, bool restringidoSinPermiso = false, bool gestionaTodos = false,
        params (NivelPermiso, bool)[] explicitos)
        => ControlAccesoDocumentos.Combinar(visible, propietario, unidad, restringidoSinPermiso, explicitos, gestionaTodos);

    [Fact] public void Sin_relacion_ni_permisos_no_hay_acceso() => Assert.Equal(NivelPermiso.Ninguno, N());
    [Fact] public void Visible_por_su_nivel_de_acceso_permite_descargar() => Assert.Equal(NivelPermiso.Descargar, N(visible: true));
    [Fact] public void La_unidad_duena_edita() => Assert.Equal(NivelPermiso.Editar, N(visible: true, unidad: true));
    [Fact] public void Quien_lo_creo_administra() => Assert.Equal(NivelPermiso.Administrar, N(visible: true, propietario: true));

    [Fact]
    public void Un_permiso_explicito_eleva_pero_no_rebaja()
    {
        Assert.Equal(NivelPermiso.Editar, N(visible: true, explicitos: (NivelPermiso.Editar, false)));
        Assert.Equal(NivelPermiso.Descargar, N(visible: true, explicitos: (NivelPermiso.Ver, false)));
        Assert.Equal(NivelPermiso.Ver, N(explicitos: (NivelPermiso.Ver, false)));
    }

    [Fact]
    public void Se_toma_el_mayor_de_varios_permisos() => Assert.Equal(NivelPermiso.Administrar, N(explicitos: [(NivelPermiso.Ver, false), (NivelPermiso.Administrar, false), (NivelPermiso.Editar, false)]));

    [Fact]
    public void La_negacion_gana_siempre()
    {
        Assert.Equal(NivelPermiso.Ninguno, N(visible: true, unidad: true, explicitos: (NivelPermiso.Ninguno, true)));
        Assert.Equal(NivelPermiso.Ninguno, N(visible: true, gestionaTodos: true, explicitos: [(NivelPermiso.Administrar, false), (NivelPermiso.Ninguno, true)]));
    }

    [Fact]
    public void Un_restringido_sin_su_permiso_ignora_permisos_y_propiedad()
        => Assert.Equal(NivelPermiso.Ninguno, N(propietario: true, unidad: true, restringidoSinPermiso: true, explicitos: (NivelPermiso.Administrar, false)));

    [Fact]
    public void Quien_gestiona_todos_administra_solo_lo_que_puede_ver()
    {
        Assert.Equal(NivelPermiso.Administrar, N(visible: true, gestionaTodos: true));
        Assert.Equal(NivelPermiso.Ninguno, N(gestionaTodos: true));
    }
}
