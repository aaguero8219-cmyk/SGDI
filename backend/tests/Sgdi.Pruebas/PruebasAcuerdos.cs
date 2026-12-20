using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Notificaciones;

namespace Sgdi.Pruebas;

/// <summary>Control de acuerdos: numeración, firmeza, estados, plazos en días hábiles, semáforo, ámbito de visibilidad e importación con IA.</summary>
public sealed class PruebasAcuerdos
{
    private static SgdiDbContext Db() => new(new DbContextOptionsBuilder<SgdiDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static readonly Feriado[] Feriados = [new() { Nombre = "Día de la Anexión", Fecha = new DateOnly(2026, 7, 25), Anual = true }, new() { Nombre = "Navidad", Fecha = new DateOnly(2026, 12, 25), Anual = true }];

    // ── Numeración ──

    [Theory]
    [InlineData("CM", "45", "12-2026", "CM-45-12-2026")]
    [InlineData("jd", " 3 ", "41", "JD-3-41-2026")]
    [InlineData("CM", "4.1", "12/2026", "CM-4.1-12-2026")]
    [InlineData("CM", "4 bis", "7", "CM-4BIS-7-2026")]
    public void El_numero_es_organo_articulo_sesion_anio(string organo, string articulo, string sesion, string esperado)
        => Assert.Equal(esperado, ReglasAcuerdo.Numero(organo, articulo, sesion, new DateOnly(2026, 3, 10)));

    // ── Firmeza y estados ──

    [Theory]
    [InlineData(AprobacionAcuerdo.Ordinaria, TipoAcuerdo.Ejecucion, EstadoAcuerdo.PendienteFirmeza)]
    [InlineData(AprobacionAcuerdo.Definitiva, TipoAcuerdo.Ejecucion, EstadoAcuerdo.EnFirme)]
    [InlineData(AprobacionAcuerdo.DispensaTramite, TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.EnFirme)]
    [InlineData(AprobacionAcuerdo.Definitiva, TipoAcuerdo.Informativo, EstadoAcuerdo.Archivado)]
    [InlineData(AprobacionAcuerdo.Definitiva, TipoAcuerdo.TrasladoComision, EstadoAcuerdo.Archivado)]
    public void El_estado_al_registrar_depende_de_la_firmeza_y_el_tipo(AprobacionAcuerdo ap, TipoAcuerdo tipo, EstadoAcuerdo esperado)
        => Assert.Equal(esperado, ReglasAcuerdo.EstadoAlRegistrar(tipo, ap));

    [Fact]
    public void Pendiente_de_firmeza_solo_se_comunica_con_justificacion()
    {
        Assert.NotNull(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.PendienteFirmeza, TipoAcuerdo.Ejecucion, true, null));
        Assert.Null(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.PendienteFirmeza, TipoAcuerdo.Ejecucion, true, "Urgencia por emergencia vial"));
        Assert.Null(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.EnFirme, TipoAcuerdo.Ejecucion, true, null));
    }

    [Fact]
    public void No_se_comunica_sin_responsable_ni_dos_veces_ni_si_no_genera_tareas()
    {
        Assert.NotNull(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.EnFirme, TipoAcuerdo.Ejecucion, false, null));
        Assert.NotNull(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.PorIniciar, TipoAcuerdo.Ejecucion, true, null));
        Assert.NotNull(ReglasAcuerdo.ErrorComunicar(EstadoAcuerdo.EnFirme, TipoAcuerdo.Informativo, true, null));
    }

    [Fact]
    public void El_avance_mueve_el_estado_y_finalizar_pasa_a_validacion()
    {
        Assert.Equal(EstadoAcuerdo.EnProceso, ReglasAcuerdo.TrasAvance(EstadoAcuerdo.PorIniciar, 10, false));
        Assert.Equal(EstadoAcuerdo.PorIniciar, ReglasAcuerdo.TrasAvance(EstadoAcuerdo.PorIniciar, 0, false));
        Assert.Equal(EstadoAcuerdo.EnValidacion, ReglasAcuerdo.TrasAvance(EstadoAcuerdo.EnProceso, 100, true));
        Assert.Equal(EstadoAcuerdo.Cumplido, ReglasAcuerdo.TrasValidacion(true));
        Assert.Equal(EstadoAcuerdo.EnProceso, ReglasAcuerdo.TrasValidacion(false));
    }

    [Theory]
    [InlineData(EstadoAcuerdo.EnValidacion)]
    [InlineData(EstadoAcuerdo.Cumplido)]
    [InlineData(EstadoAcuerdo.PendienteFirmeza)]
    [InlineData(EstadoAcuerdo.Archivado)]
    public void Solo_se_registra_avance_en_curso(EstadoAcuerdo e) => Assert.NotNull(ReglasAcuerdo.ErrorAvance(e, 50));

    // ── Plazos y semáforo ──

    [Fact]
    public void El_plazo_en_dias_habiles_salta_fines_de_semana_y_feriados()
    {
        // Comunicado el miércoles 23/12/2026: 3 días hábiles → jue 24, (25 feriado), lun 28, mar 29.
        Assert.Equal(new DateOnly(2026, 12, 29), ReglasAcuerdo.Vencimiento(PlazoAcuerdo.DiasHabiles, 3, null, new DateOnly(2026, 12, 23), Feriados));
        Assert.Equal(new DateOnly(2027, 1, 15), ReglasAcuerdo.Vencimiento(PlazoAcuerdo.FechaFija, null, new DateOnly(2027, 1, 15), new DateOnly(2026, 12, 23), Feriados));
        Assert.Null(ReglasAcuerdo.Vencimiento(PlazoAcuerdo.SinPlazo, 10, null, new DateOnly(2026, 12, 23), Feriados));
    }

    [Fact]
    public void El_semaforo_es_rojo_vencido_ambar_a_cinco_dias_habiles_y_verde_si_no()
    {
        var hoy = new DateOnly(2026, 12, 14); // lunes
        Assert.Equal("rojo", ReglasAcuerdo.Semaforo(EstadoAcuerdo.EnProceso, hoy.AddDays(-1), hoy, Feriados));
        Assert.Equal("ambar", ReglasAcuerdo.Semaforo(EstadoAcuerdo.EnProceso, new DateOnly(2026, 12, 21), hoy, Feriados)); // 5 hábiles
        Assert.Equal("verde", ReglasAcuerdo.Semaforo(EstadoAcuerdo.PorIniciar, new DateOnly(2026, 12, 23), hoy, Feriados)); // 7 hábiles
        Assert.Null(ReglasAcuerdo.Semaforo(EstadoAcuerdo.Cumplido, hoy.AddDays(-1), hoy, Feriados));
        Assert.Equal(0, ReglasAcuerdo.DiasAtraso(EstadoAcuerdo.Cumplido, hoy.AddDays(-10), hoy, Feriados));
        Assert.Equal(5, ReglasAcuerdo.DiasAtraso(EstadoAcuerdo.EnProceso, new DateOnly(2026, 12, 7), hoy, Feriados));
    }

    [Fact]
    public void Cumplido_a_tiempo_compara_con_el_vencimiento_original()
    {
        var vence = new DateOnly(2026, 12, 10);
        Assert.True(ReglasAcuerdo.CumplidoATiempo(new DateTimeOffset(2026, 12, 10, 15, 0, 0, TimeSpan.Zero), vence));
        Assert.False(ReglasAcuerdo.CumplidoATiempo(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero), vence));
        Assert.True(ReglasAcuerdo.CumplidoATiempo(new DateTimeOffset(2026, 12, 11, 15, 0, 0, TimeSpan.Zero), null));
    }

    // ── Permisos y ámbito ──

    [Fact]
    public void Los_permisos_del_modulo_estan_en_el_catalogo_y_la_secretaria_registra()
    {
        foreach (var p in new[] { Permisos.AcuerdosVer, Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar, Permisos.AcuerdosAuditar })
            Assert.Contains(Permisos.Todos, d => d.Codigo == p);
        var sec = RolesSistema.Catalogo.Single(r => r.Codigo == RolesSistema.SecretariaOrgano);
        Assert.Contains(Permisos.AcuerdosRegistrar, sec.Permisos);
        Assert.DoesNotContain(Permisos.AcuerdosAdministrar, sec.Permisos);
        Assert.Contains(RolesSistema.Catalogo.Single(r => r.Codigo == RolesSistema.Auditor).Permisos, p => p == Permisos.AcuerdosAuditar);
    }

    [Fact]
    public void Hay_plantilla_para_cada_aviso_del_modulo()
    {
        foreach (var t in new[] { "acuerdo.asignado", "acuerdo.recordatorio", "acuerdo.por_vencer", "acuerdo.vencido", "acuerdo.escalado", "acuerdo.devuelto", "acuerdo.resumen" })
            Assert.Contains(CatalogoPlantillas.Todas, p => p.Tipo == t);
    }

    [Fact]
    public async Task Cada_persona_ve_solo_los_acuerdos_de_su_ambito()
    {
        await using var db = Db();
        var organo = Guid.NewGuid();
        var unidad = Guid.NewGuid();
        var responsable = Guid.NewGuid();
        Acuerdo Nuevo(string n, bool comunicado, string nivel = NivelesAcceso.Interno) => new()
        {
            Numero = n, OrganoId = organo, SesionId = Guid.NewGuid(), Articulo = "1", Titulo = n, Texto = "x", NivelAcceso = nivel,
            ComunicadoEn = comunicado ? DateTimeOffset.UtcNow : null, Estado = comunicado ? EstadoAcuerdo.PorIniciar : EstadoAcuerdo.EnFirme,
        };
        var comunicado = Nuevo("A-1", true);
        var sinComunicar = Nuevo("A-2", false);
        var confidencial = Nuevo("A-3", true, NivelesAcceso.Confidencial);
        db.Acuerdos.AddRange(comunicado, sinComunicar, confidencial);
        foreach (var a in new[] { comunicado, sinComunicar, confidencial })
            db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo { AcuerdoId = a.Id, UsuarioId = responsable, UnidadId = unidad, Principal = true });
        await db.SaveChangesAsync();
        var vacio = new HashSet<Guid>();

        async Task<string[]> Ve(AmbitoAcuerdos amb) => await amb.Filtrar(db.Acuerdos, db).OrderBy(a => a.Numero).Select(a => a.Numero).ToArrayAsync();

        Assert.Equal(["A-1", "A-2", "A-3"], await Ve(new AmbitoAcuerdos(Guid.NewGuid(), null, false, false, false, false, new HashSet<Guid> { organo }, vacio)));
        Assert.Equal(["A-1", "A-3"], await Ve(new AmbitoAcuerdos(responsable, unidad, false, false, false, false, vacio, vacio)));
        Assert.Equal(["A-1"], await Ve(new AmbitoAcuerdos(Guid.NewGuid(), unidad, false, false, false, true, vacio, vacio)));
        Assert.Empty(await Ve(new AmbitoAcuerdos(Guid.NewGuid(), Guid.NewGuid(), false, false, false, true, vacio, vacio)));
        Assert.Equal(3, (await Ve(new AmbitoAcuerdos(Guid.NewGuid(), null, false, true, false, false, vacio, vacio))).Length);
    }

    [Fact]
    public void La_secretaria_solo_actua_en_su_organo()
    {
        var organo = Guid.NewGuid();
        var amb = new AmbitoAcuerdos(Guid.NewGuid(), null, false, false, true, false, new HashSet<Guid> { organo }, new HashSet<Guid> { organo });
        Assert.True(amb.EsSecretaria(organo));
        Assert.False(amb.EsSecretaria(Guid.NewGuid()));
        Assert.False((amb with { Registra = false }).EsSecretaria(organo));
        Assert.True(new AmbitoAcuerdos(Guid.NewGuid(), null, true, false, false, false, new HashSet<Guid>(), new HashSet<Guid>()).EsSecretaria(Guid.NewGuid()));
    }

    // ── Importación con IA ──

    [Fact]
    public void La_respuesta_de_la_ia_se_valida_y_normaliza()
    {
        var finanzas = new ActasIaApi.UnidadRef(Guid.NewGuid(), "FIN", "Finanzas");
        var jose = new ActasIaApi.Persona(Guid.NewGuid(), "José Chaves Ulate", finanzas.Id);
        var j = JsonNode.Parse("""
        {"sesion": {"numero": "12-2026", "tipo": "Ordinaria", "fecha": "2026-03-10"},
         "acuerdos": [
           {"articulo": "4", "titulo": "Plan de cobro", "texto": "Se acuerda que Finanzas presente un plan de cobro.", "tipo": "ejecucion", "unidad_sugerida": "finanzas",
            "responsable_sugerido": "Jose Chaves Ulate", "plazo_dias": 10, "firme": true, "votacion": "5 a favor", "confianza": 1.7, "cita": "Se acuerda que Finanzas"},
           {"articulo": "5", "titulo": "Correspondencia", "texto": "Se toma nota.", "tipo": "informativo", "responsable_sugerido": "José Chaves Ulate", "plazo_dias": 9999, "firme": "sí"},
           {"articulo": "6", "titulo": "Sin texto"},
           "basura",
           {"texto": "Se acuerda trasladar a la comisión de obras.", "tipo": "desconocido", "confianza": "alta"}
         ]}
        """)!.AsObject();
        var r = ActasIaApi.Interpretar(j, Guid.NewGuid(), [finanzas], [jose]);
        Assert.Equal("12-2026", r.SesionNumero);
        Assert.Equal("ordinaria", r.SesionTipo);
        Assert.Equal(new DateOnly(2026, 3, 10), r.SesionFecha);
        Assert.Equal(3, r.Borradores.Count);
        Assert.Equal(2, r.Descartados);
        var a = r.Borradores[0];
        Assert.Equal((finanzas.Id, jose.Id, 10, true, 1.0), (a.UnidadSugeridaId!.Value, a.ResponsableId!.Value, a.PlazoDias!.Value, a.Firme, a.Confianza));
        var b = r.Borradores[1];
        Assert.Equal(TipoAcuerdo.Informativo, b.Tipo);
        Assert.Null(b.ResponsableId); // los informativos no llevan responsable
        Assert.Null(b.PlazoDias);
        Assert.False(b.Firme);
        var c = r.Borradores[2];
        Assert.Equal(TipoAcuerdo.Ejecucion, c.Tipo);
        Assert.Equal(0.5, c.Confianza);
        Assert.Null(c.Articulo);
        Assert.StartsWith("Se acuerda trasladar", c.Titulo);
    }

    [Fact]
    public void Una_respuesta_sin_acuerdos_no_crea_borradores()
    {
        var r = ActasIaApi.Interpretar(JsonNode.Parse("""{"acuerdos": "no"}""")!.AsObject(), Guid.NewGuid(), [], []);
        Assert.Empty(r.Borradores);
        Assert.Null(r.SesionFecha);
    }

    // ── Indicadores y documentos ──

    private static AcuerdosApi.Fila Fila(EstadoAcuerdo e, bool atrasado = false, string? semaforo = null, string unidad = "Finanzas", DateTimeOffset? cumplido = null, DateOnly? vence = null)
        => new(Guid.NewGuid(), "JD-1-1-2026", Guid.NewGuid(), "JD", "1", new DateOnly(2026, 1, 1), "1", "t", TipoAcuerdo.Ejecucion, null, e, true, 0, vence, vence, "INT", 0,
            new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero), cumplido, "x", null, unidad, null, atrasado, atrasado ? 2 : 0, semaforo, false);

    [Fact]
    public void Los_indicadores_cuentan_cumplimiento_y_puntualidad()
    {
        var vence = new DateOnly(2026, 1, 20);
        var filas = new[]
        {
            Fila(EstadoAcuerdo.Cumplido, cumplido: new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero), vence: vence),
            Fila(EstadoAcuerdo.Cumplido, cumplido: new DateTimeOffset(2026, 1, 25, 0, 0, 0, TimeSpan.Zero), vence: vence),
            Fila(EstadoAcuerdo.EnProceso, atrasado: true, semaforo: "rojo", unidad: "Operaciones"),
            Fila(EstadoAcuerdo.PorIniciar, semaforo: "ambar"),
            Fila(EstadoAcuerdo.EnValidacion),
        };
        var i = IndicadoresAcuerdosApi.Calcular(filas);
        Assert.Equal((5, 2, 1, 1, 3, 1, 1, 1), (i.ConTareas, i.Cumplidos, i.ATiempo, i.FueraDePlazo, i.EnCurso, i.Vencidos, i.PorVencer, i.EnValidacion));
        Assert.Equal(40, i.PorcentajeCumplimiento);
        Assert.Equal(i.EnCurso, i.PorOrgano.Sum(g => g.EnCurso));
        Assert.Equal(50, i.PorcentajeATiempo);
        Assert.Equal("Operaciones", i.PorUnidad[0].Nombre);
    }

    [Fact]
    public void El_oficio_de_comunicacion_y_el_informe_se_generan()
    {
        Inicializacion.Iniciar();
        var sesion = new SesionOrgano { Numero = "12-2026", Fecha = new DateOnly(2026, 3, 10) };
        var a = new Acuerdo { Numero = "JD-4-12-2026", Articulo = "4", Titulo = "Plan de cobro", Texto = "Se acuerda…", Firme = true, VenceEn = new DateOnly(2026, 3, 24), VotosFavor = 5, VotosContra = 1 };
        var pdf = ServicioAcuerdos.Oficio("Empresa", "#1e4fd8", "Junta Directiva", sesion, a, [("José Chaves", "Finanzas", true)], "Daniel Quirós", DateTimeOffset.UtcNow, "ABC123", null);
        Assert.Equal("%PDF"u8.ToArray(), pdf[..4]);
        var filas = new[] { Fila(EstadoAcuerdo.EnProceso, atrasado: true) };
        var inf = IndicadoresAcuerdosApi.Pdf("Empresa", "#1e4fd8", new DateOnly(2026, 3, 30), null, null, filas, IndicadoresAcuerdosApi.Calcular(filas));
        Assert.Equal("%PDF"u8.ToArray(), inf[..4]);
    }

    [Fact]
    public void Los_avisos_no_revelan_el_titulo_de_un_acuerdo_confidencial()
    {
        Assert.DoesNotContain("Secreto", ServicioAcuerdos.TituloSeguro(new Acuerdo { Numero = "x", Articulo = "1", Titulo = "Secreto", Texto = "x", NivelAcceso = NivelesAcceso.Confidencial }));
        Assert.Contains("Plan", ServicioAcuerdos.TituloSeguro(new Acuerdo { Numero = "x", Articulo = "1", Titulo = "Plan", Texto = "x", NivelAcceso = NivelesAcceso.Interno }));
    }
}
