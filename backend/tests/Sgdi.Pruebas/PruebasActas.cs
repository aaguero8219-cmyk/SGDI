using Sgdi.Api.Funciones.Acuerdos;
using Sgdi.Dominio.Acuerdos;

namespace Sgdi.Pruebas;

/// <summary>
/// Sesiones y actas de órganos colegiados: quórum y mayorías (arts. 53 y 54 LGAP), voto de calidad (art. 49), firmeza por dos
/// tercios (art. 56.2), urgencia (art. 54.4), convocatoria (art. 52), aprobación del acta, firmantes (art. 56.3) y la redacción
/// en letras que pide la NTN-006.
/// </summary>
public sealed class PruebasActas
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(), E = Guid.NewGuid();

    private static VotoComputo V(Guid u, SentidoVotoSesion s, bool preside = false) => new(u, s, preside);

    // ── Quórum y mayorías ──

    [Theory]
    [InlineData(5, false, 3)]
    [InlineData(7, false, 4)]
    [InlineData(9, false, 5)]
    [InlineData(6, false, 4)]
    [InlineData(7, true, 3)]
    [InlineData(9, true, 3)]
    [InlineData(5, true, 2)]
    public void El_quorum_es_mayoria_absoluta_y_en_segunda_convocatoria_la_tercera_parte(int integrantes, bool segunda, int esperado)
        => Assert.Equal(esperado, ReglasActas.Quorum(integrantes, segunda));

    [Theory]
    [InlineData(5, 4)]
    [InlineData(7, 5)]
    [InlineData(9, 6)]
    [InlineData(6, 4)]
    public void Dos_tercios_de_la_totalidad_redondea_hacia_arriba(int integrantes, int esperado) => Assert.Equal(esperado, ReglasActas.DosTercios(integrantes));

    [Fact]
    public void Los_integrantes_fijados_por_ley_prevalecen_sobre_los_miembros_registrados()
    {
        Assert.Equal(7, ReglasActas.Integrantes(7, 5));
        Assert.Equal(5, ReglasActas.Integrantes(0, 5));
    }

    [Fact]
    public void Mayoria_absoluta_de_los_presentes_y_los_inhibidos_no_cuentan()
    {
        var r = ReglasActas.Computar([V(A, SentidoVotoSesion.AFavor), V(B, SentidoVotoSesion.AFavor), V(C, SentidoVotoSesion.EnContra), V(D, SentidoVotoSesion.Inhibido)], MayoriaRequerida.Absoluta, 7);
        Assert.Equal(ResultadoVotacion.Aprobada, r.Resultado);
        Assert.Equal(3, r.Base);
        Assert.Equal(1, r.Inhibidos);
        var rechazo = ReglasActas.Computar([V(A, SentidoVotoSesion.AFavor), V(B, SentidoVotoSesion.EnContra), V(C, SentidoVotoSesion.EnContra)], MayoriaRequerida.Absoluta, 7);
        Assert.Equal(ResultadoVotacion.Rechazada, rechazo.Resultado);
    }

    [Fact]
    public void En_empate_decide_el_voto_de_calidad_de_la_presidencia()
    {
        var aprueba = ReglasActas.Computar([V(A, SentidoVotoSesion.AFavor, preside: true), V(B, SentidoVotoSesion.AFavor), V(C, SentidoVotoSesion.EnContra), V(D, SentidoVotoSesion.EnContra)],
            MayoriaRequerida.Absoluta, 5);
        Assert.Equal(ResultadoVotacion.Aprobada, aprueba.Resultado);
        Assert.True(aprueba.VotoCalidad);
        var rechaza = ReglasActas.Computar([V(A, SentidoVotoSesion.EnContra, preside: true), V(B, SentidoVotoSesion.AFavor), V(C, SentidoVotoSesion.EnContra), V(D, SentidoVotoSesion.AFavor)],
            MayoriaRequerida.Absoluta, 5);
        Assert.Equal(ResultadoVotacion.Rechazada, rechaza.Resultado);
        Assert.True(rechaza.VotoCalidad);
    }

    [Fact]
    public void La_mayoria_calificada_se_cuenta_sobre_la_totalidad_de_los_integrantes()
    {
        // 4 a favor de 7 integrantes: mayoría de presentes, pero no dos tercios de la totalidad (5).
        var r = ReglasActas.Computar([V(A, SentidoVotoSesion.AFavor), V(B, SentidoVotoSesion.AFavor), V(C, SentidoVotoSesion.AFavor), V(D, SentidoVotoSesion.AFavor)], MayoriaRequerida.DosTerciosTotalidad, 7);
        Assert.Equal(ResultadoVotacion.Rechazada, r.Resultado);
        Assert.True(ReglasActas.FirmezaValida(5, 7));
        Assert.False(ReglasActas.FirmezaValida(4, 7));
    }

    [Fact]
    public void Todos_los_presentes_con_voto_votan_una_vez_y_la_inhibicion_se_justifica()
    {
        Guid[] presentes = [A, B, C];
        Assert.Null(ReglasActas.ErrorVotos(presentes, [(A, SentidoVotoSesion.AFavor, null), (B, SentidoVotoSesion.EnContra, "No comparto"), (C, SentidoVotoSesion.Inhibido, "Parentesco con el oferente")]));
        Assert.NotNull(ReglasActas.ErrorVotos(presentes, [(A, SentidoVotoSesion.AFavor, null), (B, SentidoVotoSesion.AFavor, null)]));
        Assert.NotNull(ReglasActas.ErrorVotos(presentes, [(A, SentidoVotoSesion.AFavor, null), (B, SentidoVotoSesion.AFavor, null), (C, SentidoVotoSesion.Inhibido, null)]));
        Assert.NotNull(ReglasActas.ErrorVotos(presentes, [(A, SentidoVotoSesion.AFavor, null), (A, SentidoVotoSesion.AFavor, null), (B, SentidoVotoSesion.AFavor, null), (C, SentidoVotoSesion.AFavor, null)]));
        Assert.NotNull(ReglasActas.ErrorVotos(presentes, [(A, SentidoVotoSesion.AFavor, null), (B, SentidoVotoSesion.AFavor, null), (C, SentidoVotoSesion.AFavor, null), (E, SentidoVotoSesion.AFavor, null)]));
        Assert.NotNull(ReglasActas.ErrorVotos([], []));
    }

    [Fact]
    public void Un_asunto_fuera_del_orden_del_dia_exige_dos_tercios_presentes_y_unanimidad()
    {
        Assert.Null(ReglasActas.ErrorUrgencia(5, 7, unanime: true));
        Assert.NotNull(ReglasActas.ErrorUrgencia(4, 7, unanime: true));
        Assert.NotNull(ReglasActas.ErrorUrgencia(6, 7, unanime: false));
    }

    // ── Convocatoria ──

    [Fact]
    public void La_extraordinaria_se_convoca_con_24_horas_y_la_ordinaria_no_requiere_convocatoria()
    {
        var inicio = new DateTimeOffset(2026, 12, 22, 14, 0, 0, TimeSpan.FromHours(-6));
        Assert.Null(ReglasActas.AdvertenciaConvocatoria(TipoSesionOrgano.Ordinaria, null, inicio, false));
        Assert.NotNull(ReglasActas.AdvertenciaConvocatoria(TipoSesionOrgano.Extraordinaria, null, inicio, false));
        Assert.NotNull(ReglasActas.AdvertenciaConvocatoria(TipoSesionOrgano.Extraordinaria, inicio.AddHours(-20), inicio, false));
        Assert.Null(ReglasActas.AdvertenciaConvocatoria(TipoSesionOrgano.Extraordinaria, inicio.AddHours(-25), inicio, false));
    }

    [Fact]
    public void Sin_convocatoria_en_regla_solo_se_sesiona_con_todos_y_dispensa_unanime()
    {
        const string adv = "Sin convocatoria.";
        Assert.Null(ReglasActas.ErrorInicio(null, 3, 5, false));
        Assert.NotNull(ReglasActas.ErrorInicio(adv, 4, 5, true));
        Assert.NotNull(ReglasActas.ErrorInicio(adv, 5, 5, false));
        Assert.Null(ReglasActas.ErrorInicio(adv, 5, 5, true));
    }

    // ── Aprobación y firmas ──

    private static SesionOrgano SesionDe(string numero, DateOnly fecha, int consecutivo, Guid? organo = null)
        => new() { Numero = numero, Fecha = fecha, Consecutivo = consecutivo, OrganoId = organo ?? Guid.Empty, Estado = EstadoSesionOrgano.Finalizada };

    [Fact]
    public void El_acta_se_aprueba_en_una_sesion_posterior_del_mismo_organo()
    {
        var organo = Guid.NewGuid();
        var anterior = SesionDe("001-2026", new DateOnly(2026, 12, 1), 1, organo);
        var siguiente = SesionDe("002-2026", new DateOnly(2026, 12, 8), 2, organo);
        Assert.Null(ReglasActas.ErrorAprobarActa(anterior, siguiente));
        Assert.NotNull(ReglasActas.ErrorAprobarActa(siguiente, anterior));
        Assert.NotNull(ReglasActas.ErrorAprobarActa(anterior, anterior));
        Assert.NotNull(ReglasActas.ErrorAprobarActa(anterior, SesionDe("005-2026", new DateOnly(2026, 12, 15), 5, Guid.NewGuid())));
        anterior.ActaAprobada = true;
        Assert.NotNull(ReglasActas.ErrorAprobarActa(anterior, siguiente));
        var sinQuorum = SesionDe("003-2026", new DateOnly(2026, 12, 3), 3, organo);
        sinQuorum.Estado = EstadoSesionOrgano.SinQuorum;
        Assert.NotNull(ReglasActas.ErrorAprobarActa(sinQuorum, siguiente));
    }

    [Fact]
    public void Firman_quien_preside_los_disidentes_y_la_secretaria_si_el_organo_lo_pide()
    {
        Assert.Equal(new[] { A, B }, ReglasActas.Firmantes(A, [B, A], [C], firmaSecretaria: false));
        Assert.Equal(new[] { A, B, C }, ReglasActas.Firmantes(A, [B], [C], firmaSecretaria: true));
        Assert.Equal(new[] { B }, ReglasActas.Firmantes(null, [B], [], firmaSecretaria: true));
    }

    [Fact]
    public void El_estado_efectivo_reconoce_las_actas_aprobadas_antes_del_modulo()
    {
        Assert.Equal(EstadoActaSesion.Aprobada, ReglasActas.EstadoEfectivo(EstadoActaSesion.SinIniciar, actaAprobada: true));
        Assert.Equal(EstadoActaSesion.Asentada, ReglasActas.EstadoEfectivo(EstadoActaSesion.Asentada, actaAprobada: true));
        Assert.Equal(EstadoActaSesion.EnRevision, ReglasActas.EstadoEfectivo(EstadoActaSesion.EnRevision, actaAprobada: false));
    }

    // ── Numeración y redacción (NTN-006) ──

    [Fact]
    public void La_sesion_se_numera_con_tres_digitos_y_el_anio()
    {
        Assert.Equal("001-2026", ReglasActas.NumeroSesion(1, 2026));
        Assert.Equal("045-2026", ReglasActas.NumeroSesion(45, 2026));
        var s = new SesionOrgano { Numero = "001-2026", Tipo = TipoSesionOrgano.Extraordinaria, Fecha = new DateOnly(2026, 1, 5), Consecutivo = 1 };
        Assert.Equal("SESIÓN EXTRAORDINARIA JD-001-2026", ReglasActas.TituloActa("JD", s));
        Assert.Equal("uno-dos mil veintiséis", ReglasActas.NumeroSesionEnLetras(s));
    }

    [Fact]
    public void Dos_acuerdos_en_el_mismo_articulo_se_distinguen()
    {
        Assert.Equal("5", ReglasActas.ArticuloAcuerdo("5", 0));
        Assert.Equal("5.2", ReglasActas.ArticuloAcuerdo("5", 1));
        Assert.Equal("JD-5.2-001-2026", ReglasAcuerdo.Numero("JD", ReglasActas.ArticuloAcuerdo("5", 1), "001-2026", new DateOnly(2026, 3, 1)));
    }

    [Theory]
    [InlineData(1, "I")]
    [InlineData(4, "IV")]
    [InlineData(9, "IX")]
    [InlineData(14, "XIV")]
    [InlineData(40, "XL")]
    public void Los_capitulos_van_en_romanos(int n, string esperado) => Assert.Equal(esperado, ReglasActas.Romano(n));

    [Theory]
    [InlineData(0, "cero")]
    [InlineData(16, "dieciséis")]
    [InlineData(21, "veintiuno")]
    [InlineData(35, "treinta y cinco")]
    [InlineData(100, "cien")]
    [InlineData(101, "ciento uno")]
    [InlineData(999, "novecientos noventa y nueve")]
    [InlineData(1000, "mil")]
    [InlineData(2026, "dos mil veintiséis")]
    [InlineData(21000, "veintiún mil")]
    [InlineData(31500, "treinta y un mil quinientos")]
    public void Los_numeros_se_escriben_en_letras(int n, string esperado) => Assert.Equal(esperado, ReglasActas.EnLetras(n));

    [Fact]
    public void Fecha_y_hora_en_letras()
    {
        Assert.Equal("veinte de diciembre de dos mil veintiséis", ReglasActas.FechaEnLetras(new DateOnly(2026, 12, 20)));
        Assert.Equal("primero de setiembre de dos mil veintiséis", ReglasActas.FechaEnLetras(new DateOnly(2026, 9, 1)));
        Assert.Equal("catorce horas con treinta minutos", ReglasActas.HoraEnLetras(new TimeOnly(14, 30)));
        Assert.Equal("veintiuna horas con veintiún minutos", ReglasActas.HoraEnLetras(new TimeOnly(21, 21)));
        Assert.Equal("una hora con un minuto", ReglasActas.HoraEnLetras(new TimeOnly(1, 1)));
        Assert.Equal("nueve horas", ReglasActas.HoraEnLetras(new TimeOnly(9, 0)));
    }

    // ── Documentos ──

    [Fact]
    public void El_texto_de_la_votacion_nombra_a_los_votantes()
    {
        var v = new VotacionActa(TipoVotacion.Acuerdo, "Compra", "Aprobar la compra.", null, 1, "JD-5-001-2026", ResultadoVotacion.Aprobada, 3, 1, 0, false, true,
            [new("Ana Mora", SentidoVotoSesion.AFavor, null), new("Luis Soto", SentidoVotoSesion.AFavor, null), new("Eva Ruiz", SentidoVotoSesion.AFavor, null), new("Juan Vega", SentidoVotoSesion.EnContra, "Falta estudio")]);
        var t = DocumentosActas.TextoVotacion(v);
        Assert.Contains("tres votos a favor (Ana Mora, Luis Soto, Eva Ruiz)", t);
        Assert.Contains("uno en contra (Juan Vega)", t);
        var unanime = DocumentosActas.TextoVotacion(v with { EnContra = 0, Votos = v.Votos.Take(3).ToList() });
        Assert.Contains("unanimidad de los tres miembros", unanime);
    }

    [Fact]
    public void El_acta_y_los_documentos_del_libro_se_generan_en_pdf()
    {
        var marca = new MarcaActa("Institución de prueba", "#1e4fd8", "San José");
        var s = new SesionOrgano
        {
            Numero = "001-2026", Consecutivo = 1, Tipo = TipoSesionOrgano.Ordinaria, Fecha = new DateOnly(2026, 12, 15), HoraInicio = new TimeOnly(14, 5), HoraFin = new TimeOnly(16, 40),
            Modalidad = ModalidadSesion.Hibrida, Lugar = "Sala de sesiones", Estado = EstadoSesionOrgano.Finalizada, QuorumRequerido = 3, NotaCorreccion = "En el artículo 3 léase «2027».",
        };
        var votacion = new VotacionActa(TipoVotacion.Acuerdo, "Presupuesto", "Aprobar el presupuesto ordinario 2027.", "Que la ley exige aprobarlo.", 1, "JD-3-001-2026",
            ResultadoVotacion.Aprobada, 3, 1, 1, false, true,
            [new("Ana Mora", SentidoVotoSesion.AFavor, null), new("Luis Soto", SentidoVotoSesion.AFavor, null), new("Eva Ruiz", SentidoVotoSesion.AFavor, "Con la salvedad del rubro 3"),
             new("Juan Vega", SentidoVotoSesion.EnContra, "No se analizaron las alternativas"), new("Rita Paz", SentidoVotoSesion.Inhibido, "Parentesco con un proveedor")]);
        var datos = new DatosActa(marca, "Junta Directiva", "JD", s, ModalidadActa.TranscripcionLiteral, 5,
            [new("Ana Mora", "Presidenta", TipoAsistente.Miembro, EstadoAsistencia.Presente, null, ModalidadSesion.Presencial, null, null, null, true),
             new("Juan Vega", "Director", TipoAsistente.Miembro, EstadoAsistencia.Presente, null, ModalidadSesion.Virtual, "Liberia, Guanacaste", null, new TimeOnly(16, 0), true),
             new("Marta Gil", "Directora", TipoAsistente.Miembro, EstadoAsistencia.AusenteJustificado, "Incapacidad", ModalidadSesion.Presencial, null, null, null, true),
             new("Pedro León", "Asesor legal", TipoAsistente.Invitado, EstadoAsistencia.Presente, null, ModalidadSesion.Presencial, null, null, null, false)],
            [new(1, "1", "Aprobación del orden del día", null, TipoPuntoSesion.AprobacionOrdenDelDia, null, EstadoPunto.Conocido, false, null, [], []),
             new(3, "3", "Presupuesto ordinario 2027", "Propuesta de la Gerencia.", TipoPuntoSesion.Resolucion, "Gerencia General", EstadoPunto.Conocido, false,
                "Se expone la propuesta.", [new("Ana Mora", "Abrimos la discusión.", "00:10:02")], [votacion])],
            [new("Ana Mora", "Presidencia"), new("Juan Vega", "Voto disidente")], Borrador: true);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Acta(datos), 0, 4));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Acta(datos with { Borrador = false }), 0, 4));
        var libro = new LibroActas { Tomo = 1, Anio = 2026, Estado = EstadoLibro.Abierto, AperturaEn = DateTimeOffset.UtcNow };
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.RazonApertura(marca, "Junta Directiva", libro, "Auditora Interna", null), 0, 4));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Indice(marca, "Junta Directiva", libro,
            [new(1, "Acta de la sesión ordinaria JD-001-2026", s.Fecha, "DOC-1", 2, new string('a', 64), DateTimeOffset.UtcNow, true)], DateTimeOffset.UtcNow), 0, 4));
        // Índice con un asiento anulado y sus razones, y las razones de corrección y de anulación (NTN-006 5.3.7).
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Indice(marca, "Junta Directiva", libro,
            [new(1, "Acta de la sesión ordinaria JD-001-2026", s.Fecha, "DOC-1", 2, new string('a', 64), DateTimeOffset.UtcNow, true, Anulado: true),
             new(2, "Acta de la sesión ordinaria JD-001-2026", s.Fecha, "DOC-1", 3, new string('b', 64), DateTimeOffset.UtcNow, true)], DateTimeOffset.UtcNow,
            [new(1, TipoNotaAsiento.Anulacion, "Se asentó la versión anterior a la firma de la disidencia.", DateTimeOffset.UtcNow, "DOC-9")]), 0, 4));
        foreach (var tipo in (TipoNotaAsiento[])[TipoNotaAsiento.Correccion, TipoNotaAsiento.Anulacion])
            Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.RazonNota(marca, "Junta Directiva", libro, 1, "Acta JD-001-2026", new string('a', 64), tipo,
                "El acuerdo 3 consigna una fecha equivocada.", DateTimeOffset.UtcNow, "Auditora Interna"), 0, 4));
        // Reposición del tomo (asiento 0) y su índice repuesto, con el vencimiento del sello de preservación de cada acta.
        List<AsientoIndice> repuestos = [new(1, "Acta JD-001-2026", s.Fecha, "DOC-1", 2, new string('a', 64), DateTimeOffset.UtcNow, true, SelloVence: DateTimeOffset.UtcNow.AddYears(3)),
            new(2, "Acta JD-002-2026", s.Fecha, "DOC-2", 2, new string('b', 64), DateTimeOffset.UtcNow, null)];
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.RazonReposicion(marca, "Junta Directiva", libro, repuestos,
            "Se dañó el almacenamiento principal.", DateTimeOffset.UtcNow, "Auditora Interna", "IDX-JD-2026-T001-R202612211200"), 0, 4));
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Indice(marca, "Junta Directiva", libro, repuestos, DateTimeOffset.UtcNow,
            [new(0, TipoNotaAsiento.Reposicion, "Se dañó el almacenamiento principal.", DateTimeOffset.UtcNow, null)], "JD", repuesto: true), 0, 4));
        List<string> convocados = ["Ana Mora, Presidenta"];
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(DocumentosActas.Convocatoria(marca, "Junta Directiva", "JD", s, datos.Puntos, convocados,
            "Secretaria", DateTimeOffset.UtcNow, null, null, null), 0, 4));
    }
}
