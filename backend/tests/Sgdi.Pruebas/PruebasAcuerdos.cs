using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Api.Web;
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

    // ── Release 2: suspensión, firmeza por firma del acta, matriz de Excel y portal ──

    [Fact]
    public void Solo_se_suspende_lo_que_no_termino()
    {
        Assert.Null(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.EnProceso));
        Assert.Null(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.PendienteFirmeza));
        Assert.NotNull(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.Cumplido));
        Assert.NotNull(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.Archivado));
        Assert.NotNull(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.Suspendido));
        Assert.NotNull(ReglasAcuerdo.ErrorSuspender(EstadoAcuerdo.Borrador));
    }

    [Fact]
    public void La_suspension_congela_los_dias_habiles_que_quedaban()
    {
        // Miércoles 23/12/2026, vence el martes 29: quedan 3 hábiles (24, 28 y 29; el 25 es feriado).
        var dias = ReglasAcuerdo.DiasAlSuspender(new DateOnly(2026, 12, 29), new DateOnly(2026, 12, 23), Feriados);
        Assert.Equal(3, dias);
        // Se reactiva el lunes 4/1/2027: vence 3 hábiles después, el jueves 7.
        Assert.Equal(new DateOnly(2027, 1, 7), ReglasAcuerdo.VenceAlReactivar(dias, new DateOnly(2027, 1, 4), Feriados));
        // Si ya estaba vencido, se reactiva con vencimiento hoy; sin plazo, sigue sin plazo.
        Assert.Equal(0, ReglasAcuerdo.DiasAlSuspender(new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 23), Feriados));
        Assert.Equal(new DateOnly(2027, 1, 4), ReglasAcuerdo.VenceAlReactivar(0, new DateOnly(2027, 1, 4), Feriados));
        Assert.Null(ReglasAcuerdo.VenceAlReactivar(null, new DateOnly(2027, 1, 4), Feriados));
    }

    [Fact]
    public void El_acta_se_aprueba_cuando_firman_la_presidencia_y_la_secretaria()
    {
        Guid pres = Guid.NewGuid(), sec = Guid.NewGuid();
        Assert.False(ReglasAcuerdo.ActaFirmadaPorTodos([pres, sec], [pres]));
        Assert.True(ReglasAcuerdo.ActaFirmadaPorTodos([pres, sec], [sec, pres, Guid.NewGuid()]));
        // Un órgano sin Presidencia ni Secretaría registradas no aprueba actas por firma.
        Assert.False(ReglasAcuerdo.ActaFirmadaPorTodos([], [pres]));
    }

    [Theory]
    [InlineData("N.º de sesión", MatrizAcuerdosApi.Columna.Sesion)]
    [InlineData("Fecha de sesión", MatrizAcuerdosApi.Columna.Fecha)]
    [InlineData("Fecha límite", MatrizAcuerdosApi.Columna.Vence)]
    [InlineData("Plazo", MatrizAcuerdosApi.Columna.Vence)]
    [InlineData("Fecha de cumplimiento", MatrizAcuerdosApi.Columna.Cumplido)]
    [InlineData("Art.", MatrizAcuerdosApi.Columna.Articulo)]
    [InlineData("Asunto", MatrizAcuerdosApi.Columna.Titulo)]
    [InlineData("Texto del acuerdo", MatrizAcuerdosApi.Columna.Texto)]
    [InlineData("Unidad responsable", MatrizAcuerdosApi.Columna.Unidad)]
    [InlineData("Funcionario encargado", MatrizAcuerdosApi.Columna.Responsable)]
    [InlineData("% Avance", MatrizAcuerdosApi.Columna.Avance)]
    [InlineData("Nivel de acceso", MatrizAcuerdosApi.Columna.Nivel)]
    public void La_matriz_reconoce_los_encabezados_habituales(string encabezado, MatrizAcuerdosApi.Columna esperada)
        => Assert.Equal(esperada, MatrizAcuerdosApi.Reconocer(encabezado));

    [Theory]
    [InlineData("40", 40)]
    [InlineData("40 %", 40)]
    [InlineData("0.4", 40)]
    [InlineData("0,35", 35)]
    [InlineData("72", 70)]
    [InlineData("130", 100)]
    [InlineData("", 0)]
    [InlineData("mucho", 0)]
    public void El_avance_de_la_matriz_va_en_pasos_de_5(string texto, int esperado) => Assert.Equal(esperado, MatrizAcuerdosApi.AvanceDe(texto));

    [Fact]
    public void La_matriz_se_interpreta_fila_por_fila()
    {
        var jose = Guid.NewGuid();
        var ctx = new MatrizAcuerdosApi.ContextoMatriz("CM", [new(jose, "José Chaves Ulate", "jose.chaves", "jose@empresa.test", null)], [],
            new HashSet<string>(["CM-1-11-2026"], StringComparer.OrdinalIgnoreCase));
        IReadOnlyList<IReadOnlyList<string>> hoja =
        [
            ["Matriz de seguimiento de acuerdos 2026"],
            ["N.º de sesión", "Fecha de sesión", "Art.", "Asunto", "Texto del acuerdo", "Tipo", "Responsable", "Fecha límite", "Estado", "% Avance", "Fecha de cumplimiento", "Observaciones"],
            ["12-2026", "10/03/2026", "4", "Plan de cobro", "Se acuerda instruir a Finanzas.", "Ejecución", "José Chaves Ulate", "46126", "En proceso", "0.4", "", "x"],
            ["12-2026", "10/03/2026", "5", "", "Se da por recibido el informe.", "Informativo", "", "", "", "", "", ""],
            [],
            ["12-2026", "10/03/2026", "4", "Repetido", "Otra vez el 4.", "", "", "", "", "", "", ""],
            ["13-2026", "", "6", "Sin fecha", "Texto.", "", "Nadie Existe", "", "Cumplido", "", "2026-03-20", ""],
            ["13-2026", "2026-03-24", "7", "Por usuario", "Texto.", "", "jose.chaves", "", "Pendiente", "", "", ""],
            ["11-2026", "2026-02-10", "1", "Ya migrado", "Texto.", "", "", "", "Ejecutado", "", "", ""],
        ];
        var r = MatrizAcuerdosApi.Analizar(hoja, ctx);
        Assert.Null(r.Error);
        Assert.Contains("Observaciones", r.Ignoradas);
        Assert.Equal(6, r.Filas.Count);

        var plan = r.Filas[0];
        Assert.Equal("CM-4-12-2026", plan.Numero);
        Assert.Empty(plan.Errores);
        Assert.Equal((jose, 40, EstadoAcuerdo.EnProceso), (plan.Datos.ResponsableId!.Value, plan.Datos.Avance, plan.Datos.Estado));
        Assert.Equal((new DateOnly(2026, 3, 10), new DateOnly(2026, 4, 14)), (plan.Datos.Fecha!.Value, plan.Datos.Vence!.Value));
        Assert.Equal(3, plan.Datos.Fila);

        Assert.Equal(EstadoAcuerdo.Archivado, r.Filas[1].Datos.Estado);
        Assert.Equal("Se da por recibido el informe.", r.Filas[1].Datos.Titulo);
        Assert.Contains(r.Filas[2].Errores, e => e.Contains("se repite"));
        Assert.Contains(r.Filas[3].Errores, e => e.Contains("Falta la fecha"));
        Assert.Contains(r.Filas[3].Avisos, a => a.Contains("Nadie Existe"));
        Assert.Equal((jose, EstadoAcuerdo.PorIniciar), (r.Filas[4].Datos.ResponsableId!.Value, r.Filas[4].Datos.Estado));
        Assert.Contains(r.Filas[5].Errores, e => e.Contains("ya está registrado"));
    }

    [Fact]
    public void El_responsable_se_reconoce_por_nombre_parcial_si_no_hay_duda()
    {
        List<MatrizAcuerdosApi.PersonaMatriz> personas =
        [
            new(Guid.NewGuid(), "Andrea Salas Vargas", "andrea.salas", "a@e.test", null),
            new(Guid.NewGuid(), "Ana Rojas Méndez", "ana.rojas", "ar@e.test", null),
            new(Guid.NewGuid(), "Ana Rojas Quesada", "ana.rojasq", "aq@e.test", null),
        ];
        Assert.Equal("Andrea Salas Vargas", MatrizAcuerdosApi.BuscarPersona("andrea salas", personas)?.Nombre);
        Assert.Equal("Ana Rojas Méndez", MatrizAcuerdosApi.BuscarPersona("ANA ROJAS MENDEZ", personas)?.Nombre);
        Assert.Null(MatrizAcuerdosApi.BuscarPersona("Ana Rojas", personas));
        Assert.Null(MatrizAcuerdosApi.BuscarPersona("Andrea", personas));
        Assert.Equal("Ana Rojas Quesada", MatrizAcuerdosApi.BuscarPersona("ana.rojasq", personas)?.Nombre);
    }

    [Fact]
    public void Una_hoja_sin_encabezados_reconocibles_se_rechaza()
    {
        var ctx = new MatrizAcuerdosApi.ContextoMatriz("CM", [], [], new HashSet<string>());
        Assert.NotNull(MatrizAcuerdosApi.Analizar([["Nombre", "Teléfono"], ["Ana", "2222"]], ctx).Error);
        Assert.Contains("Artículo", MatrizAcuerdosApi.Analizar([["Sesión", "Título", "Texto"], ["1", "a", "b"]], ctx).Error);
    }

    [Fact]
    public void El_lector_de_xlsx_lee_lo_que_escribe_la_exportacion()
    {
        var bytes = HojaExcel.Crear([["Sesión", "Fecha", "Avance"], ["12-2026", "2026-03-10", "40"], ["Ñandú «á»", "", "x"]]);
        var hoja = HojaExcel.LeerXlsx(new MemoryStream(bytes));
        Assert.Equal("Sesión", hoja[0][0]);
        Assert.Equal(new DateOnly(2026, 3, 10), HojaExcel.FechaDe(hoja[1][1]));
        Assert.Equal("40", hoja[1][2]);
        Assert.Equal("Ñandú «á»", hoja[2][0]);
        Assert.Equal(new DateOnly(2026, 4, 14), HojaExcel.FechaDe("46126"));
        Assert.Null(HojaExcel.FechaDe("pronto"));
        Assert.Equal(27, HojaExcel.IndiceColumna("AB12"));
    }

    [Fact]
    public void El_portal_muestra_el_estado_en_palabras_de_la_ciudadania()
    {
        Assert.Equal("Vencido", PortalAcuerdosApi.EstadoPublico(EstadoAcuerdo.EnProceso, TipoAcuerdo.Ejecucion, atrasado: true));
        Assert.Equal("En ejecución", PortalAcuerdosApi.EstadoPublico(EstadoAcuerdo.PorIniciar, TipoAcuerdo.Ejecucion, atrasado: false));
        Assert.Equal("Trasladado a comisión", PortalAcuerdosApi.EstadoPublico(EstadoAcuerdo.Archivado, TipoAcuerdo.TrasladoComision, false));
        Assert.Equal("Suspendido", PortalAcuerdosApi.EstadoPublico(EstadoAcuerdo.Suspendido, TipoAcuerdo.Ejecucion, true));
        Assert.DoesNotContain(EstadoAcuerdo.PendienteFirmeza, PortalAcuerdosApi.Publicables);
        Assert.DoesNotContain(EstadoAcuerdo.Borrador, PortalAcuerdosApi.Publicables);
    }

    [Fact]
    public void La_puntualidad_no_cuenta_los_cumplidos_sin_fecha()
    {
        var vence = new DateOnly(2026, 1, 20);
        var i = IndicadoresAcuerdosApi.Calcular([Fila(EstadoAcuerdo.Cumplido, cumplido: new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero), vence: vence), Fila(EstadoAcuerdo.Cumplido)]);
        Assert.Equal((2, 1, 0, 100.0), (i.Cumplidos, i.ATiempo, i.FueraDePlazo, i.PorcentajeATiempo));
    }

    [Theory]
    // Acogido y se pide archivar: el acuerdo queda sin efecto.
    [InlineData(ResultadoRecurso.Acogido, true, true, true, false, EstadoAcuerdo.Suspendido, EfectoResolucion.Archivar)]
    [InlineData(ResultadoRecurso.AcogidoParcialmente, true, false, false, false, EstadoAcuerdo.EnProceso, EfectoResolucion.Archivar)]
    // Rechazado: si lo suspendió un recurso y no queda otro pendiente, se reactiva.
    [InlineData(ResultadoRecurso.Rechazado, false, true, true, false, EstadoAcuerdo.Suspendido, EfectoResolucion.Reactivar)]
    [InlineData(ResultadoRecurso.Acogido, false, true, true, false, EstadoAcuerdo.Suspendido, EfectoResolucion.Reactivar)]
    // Otro recurso suspensivo sigue pendiente: sigue suspendido.
    [InlineData(ResultadoRecurso.Rechazado, false, true, true, true, EstadoAcuerdo.Suspendido, EfectoResolucion.Ninguno)]
    // Suspendido a mano (no por un recurso), o recurso sin efecto suspensivo: no se toca.
    [InlineData(ResultadoRecurso.Rechazado, false, true, false, false, EstadoAcuerdo.Suspendido, EfectoResolucion.Ninguno)]
    [InlineData(ResultadoRecurso.Rechazado, false, false, true, false, EstadoAcuerdo.Suspendido, EfectoResolucion.Ninguno)]
    // Un cumplido no se archiva por un recurso posterior.
    [InlineData(ResultadoRecurso.Acogido, true, false, false, false, EstadoAcuerdo.Cumplido, EfectoResolucion.Ninguno)]
    public void La_resolucion_de_un_recurso_reactiva_o_archiva_segun_corresponda(ResultadoRecurso r, bool archivar, bool suspensivo, bool porRecurso, bool otros,
        EstadoAcuerdo estado, EfectoResolucion esperado)
        => Assert.Equal(esperado, ReglasAcuerdo.EfectoDeResolucion(r, archivar, suspensivo, porRecurso, otros, estado));

    [Fact]
    public void Un_recurso_rechazado_no_archiva_y_un_borrador_no_admite_recursos()
    {
        Assert.NotNull(ReglasAcuerdo.ErrorArchivarPorRecurso(ResultadoRecurso.Rechazado, true));
        Assert.Null(ReglasAcuerdo.ErrorArchivarPorRecurso(ResultadoRecurso.Rechazado, false));
        Assert.Null(ReglasAcuerdo.ErrorArchivarPorRecurso(ResultadoRecurso.Acogido, true));
        Assert.NotNull(ReglasAcuerdo.ErrorRecurso(EstadoAcuerdo.Borrador));
        Assert.Null(ReglasAcuerdo.ErrorRecurso(EstadoAcuerdo.Cumplido));
        Assert.Equal("extraordinario de revisión", ReglasAcuerdo.NombreRecurso(TipoRecurso.ExtraordinarioRevision));
    }

    [Fact]
    public void Revocar_o_derogar_archiva_el_anterior_y_exige_estar_en_firme()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        Assert.NotNull(ReglasAcuerdo.ErrorRelacion(TipoRelacionAcuerdo.Modifica, a, a, EstadoAcuerdo.EnFirme, true));
        Assert.NotNull(ReglasAcuerdo.ErrorRelacion(TipoRelacionAcuerdo.Modifica, a, b, EstadoAcuerdo.Borrador, false));
        Assert.NotNull(ReglasAcuerdo.ErrorRelacion(TipoRelacionAcuerdo.Revoca, a, b, EstadoAcuerdo.PendienteFirmeza, false));
        Assert.Null(ReglasAcuerdo.ErrorRelacion(TipoRelacionAcuerdo.Aclara, a, b, EstadoAcuerdo.PendienteFirmeza, false));
        Assert.Null(ReglasAcuerdo.ErrorRelacion(TipoRelacionAcuerdo.Deroga, a, b, EstadoAcuerdo.Archivado, true));

        Assert.Equal(EstadoAcuerdo.Archivado, ReglasAcuerdo.EstadoTrasRelacion(TipoRelacionAcuerdo.Revoca, EstadoAcuerdo.EnProceso));
        Assert.Equal(EstadoAcuerdo.Archivado, ReglasAcuerdo.EstadoTrasRelacion(TipoRelacionAcuerdo.Deroga, EstadoAcuerdo.Suspendido));
        Assert.Null(ReglasAcuerdo.EstadoTrasRelacion(TipoRelacionAcuerdo.Revoca, EstadoAcuerdo.Cumplido));
        Assert.Null(ReglasAcuerdo.EstadoTrasRelacion(TipoRelacionAcuerdo.Modifica, EstadoAcuerdo.EnProceso));
    }

    [Fact]
    public void La_correccion_es_para_acuerdos_ya_comunicados_y_el_traslado_directo_solo_en_la_misma_unidad()
    {
        Assert.NotNull(ReglasAcuerdo.ErrorCorreccion(EstadoAcuerdo.Borrador));
        Assert.NotNull(ReglasAcuerdo.ErrorCorreccion(EstadoAcuerdo.EnFirme));
        Assert.Null(ReglasAcuerdo.ErrorCorreccion(EstadoAcuerdo.EnProceso));
        Assert.Null(ReglasAcuerdo.ErrorCorreccion(EstadoAcuerdo.Cumplido));

        var u = Guid.NewGuid();
        Assert.True(ReglasAcuerdo.TrasladoDirecto(u, u));
        Assert.False(ReglasAcuerdo.TrasladoDirecto(u, Guid.NewGuid()));
        Assert.False(ReglasAcuerdo.TrasladoDirecto(null, null));
    }

    [Fact]
    public void La_hoja_de_seguimiento_ordena_por_acuerdo_y_fecha_en_hora_local()
    {
        var cr = TimeZoneInfo.CreateCustomTimeZone("CR", TimeSpan.FromHours(-6), "CR", "CR");
        var t = new DateTimeOffset(2026, 12, 18, 15, 30, 0, TimeSpan.Zero);
        var hoja = AuditoriaAcuerdosApi.HojaSeguimiento(
        [
            new("JD-2-40-2026", t.AddDays(1), "Ana", "Avance", "50 %"),
            new("JD-1-40-2026", t.AddDays(2), null, "Recordatorio", null),
            new("JD-2-40-2026", t, "Ana", "Avance", "10 %"),
        ], cr);
        Assert.Equal(4, hoja.Count);
        Assert.Equal("Número", hoja[0][0]);
        Assert.Equal(["JD-1-40-2026", "JD-2-40-2026", "JD-2-40-2026"], hoja.Skip(1).Select(f => f[0]));
        Assert.Equal("2026-12-18 09:30:00", hoja[2][1]);
        Assert.Equal("10 %", hoja[2][4]);
        Assert.Equal("", hoja[1][2]);
    }

    [Fact]
    public void El_libro_de_auditoria_lleva_varias_hojas()
    {
        IReadOnlyList<IReadOnlyList<string>> uno = [["Número"], ["JD-1-40-2026"]];
        IReadOnlyList<IReadOnlyList<string>> dos = [["Número", "Fecha"], ["JD-1-40-2026", "2026-12-18"]];
        var bytes = HojaExcel.CrearLibro([("Acuerdos", uno), ("Bitácora", dos)]);
        using var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var hojas = doc.WorkbookPart!.Workbook.Sheets!.Elements<DocumentFormat.OpenXml.Spreadsheet.Sheet>().Select(h => h.Name!.Value).ToList();
        Assert.Equal(["Acuerdos", "Bitácora"], hojas);
        Assert.Equal("JD-1-40-2026", HojaExcel.LeerXlsx(new MemoryStream(bytes))[1][0]);
    }

    // ── Release 3: seguimiento periódico, portal y orden del día ──

    [Fact]
    public void Los_informes_mensuales_caen_en_dia_habil()
    {
        var f = ReglasAcuerdo.FechasInformes(new DateOnly(2026, 10, 25), Periodicidad.Mensual, new DateOnly(2027, 1, 31), Feriados);
        // 25/12 es Navidad (viernes): pasa al lunes 28.
        Assert.Equal([new DateOnly(2026, 11, 25), new DateOnly(2026, 12, 28), new DateOnly(2027, 1, 25)], f);
        var t = ReglasAcuerdo.FechasInformes(new DateOnly(2026, 12, 20), Periodicidad.Trimestral, new DateOnly(2027, 12, 20), Feriados);
        Assert.Equal(4, t.Count);
        Assert.All(t, d => Assert.True(Sgdi.Infraestructura.Archivo.CalendarioHabil.EsHabil(d, Feriados)));
        Assert.Equal(new DateOnly(2027, 3, 22), t[0]); // 20/03/2027 es sábado
    }

    [Fact]
    public void Al_reactivar_los_informes_se_corren_y_caen_en_dia_habil()
    {
        // 10 días suspendido: del martes 15/12 al viernes 25/12 (Navidad) → lunes 28/12.
        Assert.Equal(new DateOnly(2026, 12, 28), ReglasAcuerdo.CorrerInforme(new DateOnly(2026, 12, 15), 10, Feriados));
        Assert.Equal(new DateOnly(2027, 1, 15), ReglasAcuerdo.CorrerInforme(new DateOnly(2027, 1, 15), 0, Feriados));
        Assert.Equal(new DateOnly(2027, 1, 15), ReglasAcuerdo.CorrerInforme(new DateOnly(2027, 1, 15), -3, Feriados));
    }

    [Fact]
    public void Los_informes_se_presentan_en_orden()
    {
        var informes = new[] { (1, EstadoInforme.Aceptado), (2, EstadoInforme.Devuelto), (3, EstadoInforme.Pendiente), (4, EstadoInforme.Pendiente) };
        Assert.Null(ReglasAcuerdo.ErrorOrdenInforme(2, informes));
        Assert.Equal("Primero presente el informe 2.", ReglasAcuerdo.ErrorOrdenInforme(4, informes));
        // Uno anterior en revisión no impide presentar el siguiente.
        Assert.Null(ReglasAcuerdo.ErrorOrdenInforme(3, [(1, EstadoInforme.Aceptado), (2, EstadoInforme.Presentado), (3, EstadoInforme.Pendiente)]));
    }

    [Fact]
    public void La_prorroga_de_un_informe_no_pasa_al_siguiente()
    {
        var siguiente = new DateOnly(2027, 2, 8);
        Assert.Null(ReglasAcuerdo.ErrorProrrogaInforme(new DateOnly(2027, 1, 20), siguiente));
        Assert.Contains("08/02/2027", ReglasAcuerdo.ErrorProrrogaInforme(siguiente, siguiente));
        Assert.Null(ReglasAcuerdo.ErrorProrrogaInforme(new DateOnly(2028, 1, 1), null));
    }

    [Fact]
    public void Programar_informes_exige_seguimiento_periodico_en_curso_y_un_fin_razonable()
    {
        var hoy = new DateOnly(2026, 12, 20);
        Assert.NotNull(ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.Ejecucion, EstadoAcuerdo.EnProceso, Periodicidad.Mensual, hoy, hoy.AddMonths(6)));
        Assert.NotNull(ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.Cumplido, Periodicidad.Mensual, hoy, hoy.AddMonths(6)));
        Assert.Contains("20/03/2027", ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.PorIniciar, Periodicidad.Trimestral, hoy, hoy.AddMonths(2)));
        Assert.NotNull(ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.EnProceso, Periodicidad.Anual, hoy, hoy.AddYears(11)));
        Assert.NotNull(ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.EnProceso, (Periodicidad)5, hoy, hoy.AddYears(1)));
        Assert.Null(ReglasAcuerdo.ErrorPeriodicidad(TipoAcuerdo.SeguimientoPeriodico, EstadoAcuerdo.EnProceso, Periodicidad.Mensual, hoy, hoy.AddMonths(6)));
    }

    [Fact]
    public void El_acuerdo_periodico_vence_con_el_proximo_informe_que_falta()
    {
        var d = new DateOnly(2027, 1, 10);
        Assert.Equal(d.AddMonths(1), ReglasAcuerdo.ProximoInforme(
            [(d, EstadoInforme.Aceptado), (d.AddMonths(1), EstadoInforme.Devuelto), (d.AddMonths(2), EstadoInforme.Pendiente), (d.AddDays(-5), EstadoInforme.Presentado)]));
        Assert.Null(ReglasAcuerdo.ProximoInforme([(d, EstadoInforme.Presentado), (d.AddMonths(1), EstadoInforme.Aceptado)]));
        Assert.Equal(25, ReglasAcuerdo.AvanceInformes(1, 4));
        Assert.Equal(0, ReglasAcuerdo.AvanceInformes(0, 0));
        Assert.False(ReglasAcuerdo.InformesCompletos([]));
        Assert.False(ReglasAcuerdo.InformesCompletos([EstadoInforme.Aceptado, EstadoInforme.Presentado]));
        Assert.True(ReglasAcuerdo.InformesCompletos([EstadoInforme.Aceptado, EstadoInforme.Aceptado]));
        Assert.Null(ReglasAcuerdo.ErrorPresentarInforme(EstadoInforme.Pendiente));
        Assert.Null(ReglasAcuerdo.ErrorPresentarInforme(EstadoInforme.Devuelto));
        Assert.NotNull(ReglasAcuerdo.ErrorPresentarInforme(EstadoInforme.Presentado));
        Assert.NotNull(ReglasAcuerdo.ErrorPresentarInforme(EstadoInforme.Aceptado));
    }

    [Fact]
    public void El_portal_no_publica_lo_retirado_y_solo_se_retira_una_vez()
    {
        Assert.True(ReglasAcuerdo.PublicableEnPortal(true, NivelesAcceso.Publico, true, EstadoAcuerdo.EnProceso, false));
        Assert.False(ReglasAcuerdo.PublicableEnPortal(true, NivelesAcceso.Publico, true, EstadoAcuerdo.EnProceso, true));
        Assert.False(ReglasAcuerdo.PublicableEnPortal(false, NivelesAcceso.Publico, true, EstadoAcuerdo.EnProceso, false));
        Assert.False(ReglasAcuerdo.PublicableEnPortal(true, NivelesAcceso.Interno, true, EstadoAcuerdo.EnProceso, false));
        Assert.False(ReglasAcuerdo.PublicableEnPortal(true, NivelesAcceso.Publico, false, EstadoAcuerdo.PendienteFirmeza, false));
        Assert.NotNull(ReglasAcuerdo.ErrorPortal(retirar: true, yaRetirado: true));
        Assert.NotNull(ReglasAcuerdo.ErrorPortal(retirar: false, yaRetirado: false));
        Assert.Null(ReglasAcuerdo.ErrorPortal(retirar: true, yaRetirado: false));
        Assert.Null(ReglasAcuerdo.ErrorPortal(retirar: false, yaRetirado: true));
    }

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(3, false, true)]
    [InlineData(0, false, true)]
    [InlineData(4, false, false)]
    [InlineData(-1, false, false)]
    [InlineData(1, true, false)]
    public void El_aviso_del_orden_del_dia_llega_una_vez_en_los_dias_previos(int diasParaLaSesion, bool yaAvisado, bool esperado)
    {
        var hoy = new DateOnly(2026, 12, 20);
        Assert.Equal(esperado, ReglasAcuerdo.AvisarOrdenDelDia(hoy.AddDays(diasParaLaSesion), hoy, yaAvisado));
    }

    [Fact]
    public async Task El_orden_del_dia_reune_los_puntos_de_seguimiento_del_organo()
    {
        await using var db = Db();
        var organo = Guid.NewGuid();
        var hoy = new DateOnly(2026, 12, 21);
        Acuerdo A(string n, EstadoAcuerdo e, DateOnly? vence, string nivel = NivelesAcceso.Interno, Guid? org = null)
        {
            var a = new Acuerdo { Numero = n, OrganoId = org ?? organo, SesionId = Guid.NewGuid(), Articulo = "1", Titulo = "Título " + n, Texto = "Texto", Estado = e, VenceEn = vence,
                NivelAcceso = nivel, Tipo = TipoAcuerdo.Ejecucion };
            db.Acuerdos.Add(a);
            return a;
        }
        A("JD-1", EstadoAcuerdo.EnProceso, hoy.AddDays(-3), NivelesAcceso.Confidencial);
        A("JD-2", EstadoAcuerdo.EnProceso, hoy.AddDays(5));
        var periodico = A("JD-3", EstadoAcuerdo.EnProceso, hoy.AddDays(-1));
        periodico.Periodicidad = Periodicidad.Mensual;
        db.InformesPeriodicos.AddRange(
            new InformePeriodico { AcuerdoId = periodico.Id, Numero = 1, Vence = hoy.AddDays(-30), Estado = EstadoInforme.Aceptado },
            new InformePeriodico { AcuerdoId = periodico.Id, Numero = 2, Vence = hoy.AddDays(-1) },
            new InformePeriodico { AcuerdoId = periodico.Id, Numero = 3, Vence = hoy.AddDays(29), Estado = EstadoInforme.Presentado, PresentadoEn = DateTimeOffset.UtcNow });
        A("JD-4", EstadoAcuerdo.EnValidacion, hoy.AddDays(2));
        var conProrroga = A("JD-5", EstadoAcuerdo.EnProceso, hoy.AddDays(4));
        db.ProrrogasAcuerdo.Add(new ProrrogaAcuerdo { AcuerdoId = conProrroga.Id, SolicitanteId = Guid.NewGuid(), FechaActual = hoy.AddDays(4), FechaPropuesta = hoy.AddDays(20), Motivo = "Falta el proveedor." });
        var suspendido = A("JD-6", EstadoAcuerdo.Suspendido, null);
        suspendido.MotivoSuspension = "Recurso en trámite.";
        db.RecursosAcuerdo.Add(new RecursoAcuerdo { AcuerdoId = suspendido.Id, Tipo = TipoRecurso.Revision, Fecha = hoy.AddDays(-4), Recurrente = "Un directivo", SuspendeEjecucion = true });
        A("JD-7", EstadoAcuerdo.Cumplido, hoy.AddDays(-40));
        A("CM-1", EstadoAcuerdo.EnProceso, hoy.AddDays(-9), org: Guid.NewGuid());
        await db.SaveChangesAsync();

        var p = await OrdenDelDiaAcuerdosApi.PuntosAsync(db, organo, hoy, Feriados, CancellationToken.None);

        Assert.Equal(["JD-1"], p.Where(x => x.Seccion == "Acuerdos vencidos").Select(x => x.Numero));
        Assert.Equal("(acceso restringido)", p.Single(x => x.Numero == "JD-1").Titulo);
        Assert.Contains("de atraso", p.Single(x => x.Numero == "JD-1").Detalle);
        var informes = p.Where(x => x.Seccion == "Informes periódicos").Select(x => x.Detalle).ToList();
        Assert.Equal(2, informes.Count);
        Assert.Contains(informes, d => d.StartsWith("Informe 2 venció", StringComparison.Ordinal));
        Assert.Contains(informes, d => d.StartsWith("Informe 3 presentado", StringComparison.Ordinal));
        Assert.Equal(["JD-4"], p.Where(x => x.Seccion == "Cumplimientos por validar").Select(x => x.Numero));
        Assert.Equal(["JD-5"], p.Where(x => x.Seccion == "Prórrogas por resolver").Select(x => x.Numero));
        Assert.Equal(["JD-6"], p.Where(x => x.Seccion == "Recursos en trámite").Select(x => x.Numero));
        Assert.Equal(["JD-6"], p.Where(x => x.Seccion == "Acuerdos suspendidos").Select(x => x.Numero));
        Assert.DoesNotContain(p, x => x.Numero is "JD-2" or "JD-7" or "CM-1");

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        var pdf = OrdenDelDiaAcuerdosApi.Pdf("Empresa", "#1e4fd8", new OrdenDelDiaAcuerdosApi.OrdenDelDia("Junta Directiva", new(Guid.NewGuid(), "43-2026", hoy.AddDays(2)), hoy, p));
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }
}
