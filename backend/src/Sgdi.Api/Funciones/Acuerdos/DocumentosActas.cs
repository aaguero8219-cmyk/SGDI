using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Acuerdos;

namespace Sgdi.Api.Funciones.Acuerdos;

public sealed record MarcaActa(string Empresa, string Color, string? Lugar);

public sealed record AsistenteActa(string Nombre, string? Cargo, TipoAsistente Tipo, EstadoAsistencia Estado, string? Justificacion, ModalidadSesion Modalidad,
    string? Ubicacion, TimeOnly? Ingreso, TimeOnly? Salida, bool ConVoto);

public sealed record VotoActa(string Nombre, SentidoVotoSesion Sentido, string? Razonamiento);

public sealed record VotacionActa(TipoVotacion Tipo, string Objeto, string? Texto, string? Considerandos, int? NumeroEnActa, string? NumeroAcuerdo,
    ResultadoVotacion Resultado, int AFavor, int EnContra, int Inhibidos, bool VotoCalidad, bool Firme, IReadOnlyList<VotoActa> Votos);

public sealed record IntervencionActa(string Orador, string Texto, string? Marca);

public sealed record PuntoActa(int Capitulo, string Numero, string Titulo, string? Descripcion, TipoPuntoSesion Tipo, string? Expositor, EstadoPunto Estado, bool Urgente,
    string? Deliberacion, IReadOnlyList<IntervencionActa> Intervenciones, IReadOnlyList<VotacionActa> Votaciones);

public sealed record FirmanteActa(string Nombre, string Calidad);

public sealed record DatosActa(MarcaActa Marca, string Organo, string CodigoOrgano, SesionOrgano Sesion, ModalidadActa Modalidad, int Integrantes,
    IReadOnlyList<AsistenteActa> Asistentes, IReadOnlyList<PuntoActa> Puntos, IReadOnlyList<FirmanteActa> Firmantes, bool Borrador,
    IReadOnlyList<GrabacionActa>? Grabaciones = null);

/// <summary>Grabación de la sesión que respalda el acta (LGAP art. 56, reformado por la Ley 10053): documento, archivo y huella.</summary>
public sealed record GrabacionActa(string Documento, string Archivo, string Huella);

public sealed record AsientoIndice(int Numero, string Titulo, DateOnly Fecha, string Documento, int Version, string Huella, DateTimeOffset Asentado, bool? Integro, bool Anulado = false,
    DateTimeOffset? SelloVence = null);

/// <summary>Razón de corrección o de anulación de un asiento, para el índice.</summary>
public sealed record NotaIndice(int Asiento, TipoNotaAsiento Tipo, string Texto, DateTimeOffset Fecha, string? Documento);

/// <summary>
/// Documentos PDF de las sesiones: acta (NTN-006), convocatoria, certificación de acuerdos, razones de apertura y de cierre del
/// libro de actas e índice electrónico del tomo. Texto oscuro sobre blanco, tamaño 12 en el acta y folio en cada página.
/// </summary>
internal static class DocumentosActas
{
    private static readonly TimeSpan Cr = TimeSpan.FromHours(-6);
    private const string Tenue = "#6b7280";
    private const string Linea = "#e5e7eb";

    private static string Hora(DateTimeOffset f) => f.ToOffset(Cr).ToString("dd/MM/yyyy HH:mm", ReglasActas.Cr);

    private static void Membrete(IContainer c, MarcaActa m, string organo, string? marca)
        => c.PaddingBottom(10).Column(col =>
        {
            col.Item().Row(r =>
            {
                r.RelativeItem().Column(k =>
                {
                    if (m.Empresa.Length > 0) k.Item().Text(m.Empresa).FontSize(12).Bold().FontColor(m.Color);
                    k.Item().Text(organo).FontSize(10).SemiBold();
                });
                r.ConstantItem(150).AlignRight().Column(k =>
                {
                    k.Item().AlignRight().Text(t => { t.Span("Folio ").FontSize(9).FontColor(Tenue); t.CurrentPageNumber().FontSize(9).FontColor(Tenue); });
                    if (marca is not null) k.Item().AlignRight().Text(marca).FontSize(9).Bold().FontColor("#b91c1c");
                });
            });
            col.Item().PaddingTop(5).LineHorizontal(1.1f).LineColor(m.Color);
        });

    private static void Pie(IContainer c, string referencia)
        => c.AlignCenter().Text(t =>
        {
            t.DefaultTextStyle(s => s.FontSize(8).FontColor("#9ca3af"));
            t.Span($"{referencia} · página "); t.CurrentPageNumber(); t.Span(" de "); t.TotalPages();
        });

    // ── Acta ──

    private static string Capitulo(int n, IEnumerable<PuntoActa> puntos) => n switch
    {
        1 => "APROBACIÓN DEL ORDEN DEL DÍA",
        2 => "APROBACIÓN DE ACTAS",
        _ => (puntos.FirstOrDefault()?.Tipo switch
        {
            TipoPuntoSesion.Correspondencia => "CORRESPONDENCIA",
            TipoPuntoSesion.Informe => "INFORMES",
            TipoPuntoSesion.Resolucion => "ASUNTOS PARA RESOLVER",
            TipoPuntoSesion.Mocion => "MOCIONES",
            TipoPuntoSesion.AsuntosVarios => "ASUNTOS VARIOS",
            TipoPuntoSesion.AprobacionActas => "APROBACIÓN DE ACTAS",
            TipoPuntoSesion.AprobacionOrdenDelDia => "APROBACIÓN DEL ORDEN DEL DÍA",
            _ => "ASUNTOS",
        }),
    };

    private static string Nombres(IEnumerable<VotoActa> v) => string.Join(", ", v.Select(x => x.Nombre));

    /// <summary>«aprobado por unanimidad de los cinco miembros presentes» o «por cuatro votos a favor (…) y uno en contra (…)».</summary>
    internal static string TextoVotacion(VotacionActa v)
    {
        var favor = v.Votos.Where(x => x.Sentido == SentidoVotoSesion.AFavor).ToList();
        var contra = v.Votos.Where(x => x.Sentido == SentidoVotoSesion.EnContra).ToList();
        var r = v.Resultado == ResultadoVotacion.Aprobada ? "Aprobado" : "Rechazado";
        string detalle;
        if (contra.Count == 0 && favor.Count > 0)
            detalle = $"por unanimidad de {(favor.Count == 1 ? "el miembro" : $"los {ReglasActas.EnLetras(favor.Count)} miembros")} con voto presentes ({Nombres(favor)})";
        else if (favor.Count == 0 && contra.Count > 0)
            detalle = $"con {ReglasActas.EnLetras(contra.Count)} {(contra.Count == 1 ? "voto" : "votos")} en contra ({Nombres(contra)})";
        else
            detalle = $"por {ReglasActas.EnLetras(favor.Count)} {(favor.Count == 1 ? "voto" : "votos")} a favor ({Nombres(favor)}) y {ReglasActas.EnLetras(contra.Count)} en contra ({Nombres(contra)})";
        var calidad = v.VotoCalidad ? ", con el voto de calidad de la Presidencia (art. 49 LGAP)" : "";
        return $"{r} {detalle}{calidad}.";
    }

    // ── Texto del acta: lo comparten el PDF y el documento de Word ──

    internal enum EstiloTramo { Normal, Negrita, Seminegrita, Cursiva }

    internal sealed record TramoActa(string Texto, EstiloTramo Estilo = EstiloTramo.Normal);

    /// <summary>Párrafo del acta: espacio antes y sangría en puntos.</summary>
    internal sealed record BloqueActa(IReadOnlyList<TramoActa> Tramos, float Antes = 0, float Sangria = 0, bool Centrado = false, float Tamano = 12);

    private static BloqueActa P(string texto, EstiloTramo estilo = EstiloTramo.Normal, float antes = 0, float sangria = 0) => new([new(texto, estilo)], antes, sangria);

    private static BloqueActa P(float antes, params TramoActa[] tramos) => new(tramos, antes);

    /// <summary>
    /// Del título al cierre de la sesión y la nota de corrección (NTN-006 5.2.4): sin membrete ni firmas. El Word del acta se genera
    /// sin la nota: se agrega al convertirlo a PDF, porque se consigna después de aprobada, cuando el Word ya no se edita.
    /// </summary>
    internal static List<BloqueActa> TextoActa(DatosActa d, bool conNota = true)
    {
        var s = d.Sesion;
        var r = new List<BloqueActa>();
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        var presentes = d.Asistentes.Where(a => a.Tipo == TipoAsistente.Miembro && a.Estado == EstadoAsistencia.Presente).ToList();
        var conVoto = presentes.Count(a => a.ConVoto);
        r.Add(new([new(ReglasActas.TituloActa(d.CodigoOrgano, s), EstiloTramo.Negrita)], Centrado: true, Tamano: 13));
        var lugar = s.Modalidad == ModalidadSesion.Virtual
            ? $"de forma virtual{(string.IsNullOrWhiteSpace(s.EnlaceVirtual) ? "" : " mediante la plataforma institucional")}"
            : s.Modalidad == ModalidadSesion.Hibrida ? $"de forma híbrida, en {s.Lugar ?? "la sede institucional"} y por medios telemáticos"
            : $"de forma presencial en {s.Lugar ?? "la sede institucional"}";
        var hora = s.HoraInicio ?? s.HoraConvocada;
        r.Add(P($"Acta de la sesión {tipo} número {ReglasActas.NumeroSesionEnLetras(s)} del {d.Organo}, celebrada {lugar}"
            + (hora is { } h ? $", a las {ReglasActas.HoraEnLetras(h)} del {ReglasActas.FechaEnLetras(s.Fecha)}" : $", el {ReglasActas.FechaEnLetras(s.Fecha)}")
            + (s.SegundaConvocatoria ? ", en segunda convocatoria." : ".")));

        // Registro de asistencia (NTN-006 5.2.4.2).
        void Grupo(string encabezado, IReadOnlyList<AsistenteActa> lista, Func<AsistenteActa, string> linea)
        {
            if (lista.Count == 0) return;
            r.Add(P(encabezado, EstiloTramo.Negrita, antes: 4));
            foreach (var a in lista) r.Add(P(linea(a), sangria: 14));
        }
        string Remoto(AsistenteActa a) => a.Modalidad == ModalidadSesion.Virtual
            ? $", por medios telemáticos{(string.IsNullOrWhiteSpace(a.Ubicacion) ? "" : $" desde {a.Ubicacion}")}" : "";
        string Horas(AsistenteActa a) => (a.Ingreso, a.Salida) switch
        {
            ({ } i, { } o) => $" (ingresa a las {i:HH\\:mm}, se retira a las {o:HH\\:mm})",
            ({ } i, null) when hora is { } h0 && i > h0 => $" (ingresa a las {i:HH\\:mm})",
            (null, { } o) => $" (se retira a las {o:HH\\:mm})",
            _ => "",
        };
        string Persona(AsistenteActa a) => $"{a.Nombre}{(string.IsNullOrWhiteSpace(a.Cargo) ? "" : $", {a.Cargo}")}";
        Grupo("MIEMBROS PRESENTES:", presentes, a => Persona(a) + (a.ConVoto ? "" : " (con voz, sin voto)") + Remoto(a) + Horas(a));
        Grupo("MIEMBROS AUSENTES CON JUSTIFICACIÓN:", d.Asistentes.Where(a => a.Tipo == TipoAsistente.Miembro && a.Estado == EstadoAsistencia.AusenteJustificado).ToList(),
            a => Persona(a) + (string.IsNullOrWhiteSpace(a.Justificacion) ? "" : $": {a.Justificacion}"));
        Grupo("MIEMBROS AUSENTES SIN JUSTIFICACIÓN:", d.Asistentes.Where(a => a.Tipo == TipoAsistente.Miembro && a.Estado == EstadoAsistencia.AusenteSinJustificar).ToList(), Persona);
        Grupo("INVITADOS:", d.Asistentes.Where(a => a.Tipo == TipoAsistente.Invitado && a.Estado == EstadoAsistencia.Presente).ToList(), a => Persona(a) + Remoto(a) + Horas(a));
        Grupo("FUNCIONARIOS:", d.Asistentes.Where(a => a.Tipo == TipoAsistente.Funcionario && a.Estado == EstadoAsistencia.Presente).ToList(), a => Persona(a) + Remoto(a) + Horas(a));
        if (s.Estado == EstadoSesionOrgano.SinQuorum)
            r.Add(P($"Transcurrido el plazo legal, no se alcanzó el quórum de {ReglasActas.EnLetras(s.QuorumRequerido)} miembros con voto (art. 53 LGAP): " +
                "la sesión no se celebra y se levanta esta constancia.", antes: 6));
        else if (s.QuorumRequerido > 0)
            r.Add(P($"Se comprueba el quórum: {ReglasActas.EnLetras(conVoto)} de los {ReglasActas.EnLetras(d.Integrantes)} integrantes con voto presentes " +
                $"(se requieren {ReglasActas.EnLetras(s.QuorumRequerido)}{(s.SegundaConvocatoria ? ", segunda convocatoria" : "")}).", antes: 6));

        // Cuerpo: capítulos en romanos y artículos (NTN-006 5.2.4.3).
        foreach (var cap in d.Puntos.Where(x => x.Estado != EstadoPunto.Retirado).GroupBy(x => x.Capitulo).OrderBy(g => g.Key))
        {
            r.Add(P($"CAPÍTULO {ReglasActas.Romano(cap.Key)}. {Capitulo(cap.Key, cap)}", EstiloTramo.Negrita, antes: 10));
            foreach (var pt in cap)
            {
                var encabezado = new List<TramoActa> { new($"ARTÍCULO {pt.Numero.ToUpper(ReglasActas.Cr)}. ", EstiloTramo.Negrita), new(pt.Titulo, EstiloTramo.Negrita) };
                if (pt.Urgente) encabezado.Add(new(" (asunto incluido por urgencia, art. 54.4 LGAP)", EstiloTramo.Cursiva));
                r.Add(new(encabezado, 6));
                if (!string.IsNullOrWhiteSpace(pt.Expositor)) r.Add(P($"Presenta: {pt.Expositor}."));
                if (!string.IsNullOrWhiteSpace(pt.Descripcion)) r.Add(P(pt.Descripcion!));
                if (pt.Estado == EstadoPunto.Pospuesto) r.Add(P("Se pospone el conocimiento de este asunto para una próxima sesión.", EstiloTramo.Cursiva));
                if (!string.IsNullOrWhiteSpace(pt.Deliberacion)) r.Add(P(pt.Deliberacion!));
                foreach (var i in pt.Intervenciones) r.Add(P(0, new($"{i.Orador}: ", EstiloTramo.Seminegrita), new(i.Texto)));
                foreach (var v in pt.Votaciones)
                {
                    if (v.Tipo == TipoVotacion.Acuerdo && v.Resultado == ResultadoVotacion.Aprobada)
                    {
                        if (!string.IsNullOrWhiteSpace(v.Considerandos))
                        {
                            r.Add(P("CONSIDERANDO:", EstiloTramo.Negrita, antes: 4));
                            r.Add(P(v.Considerandos!));
                            r.Add(P("POR TANTO, SE ACUERDA:", EstiloTramo.Negrita));
                        }
                        r.Add(P(4, new($"ACUERDO {v.NumeroEnActa}. ", EstiloTramo.Negrita), new(v.Texto ?? v.Objeto)));
                    }
                    else if (v.Tipo == TipoVotacion.Acuerdo)
                        r.Add(P($"Se somete a votación la propuesta «{v.Objeto}»{(string.IsNullOrWhiteSpace(v.Texto) ? "" : $": {v.Texto}")}", antes: 4));
                    else
                        r.Add(P($"Se somete a votación: {v.Objeto}.", antes: 4));
                    r.Add(P(0, new("Votación: ", EstiloTramo.Seminegrita), new(TextoVotacion(v))));
                    foreach (var x in v.Votos.Where(x => x.Sentido == SentidoVotoSesion.Inhibido))
                        r.Add(P($"Se inhibe de votar {x.Nombre}: {x.Razonamiento}."));
                    foreach (var x in v.Votos.Where(x => x.Sentido == SentidoVotoSesion.EnContra && !string.IsNullOrWhiteSpace(x.Razonamiento)))
                        r.Add(P(0, new($"Voto salvado de {x.Nombre} (art. 57 LGAP): ", EstiloTramo.Seminegrita), new(x.Razonamiento!)));
                    foreach (var x in v.Votos.Where(x => x.Sentido == SentidoVotoSesion.AFavor && !string.IsNullOrWhiteSpace(x.Razonamiento)))
                        r.Add(P(0, new($"Voto razonado de {x.Nombre}: ", EstiloTramo.Seminegrita), new(x.Razonamiento!)));
                    if (v.Firme && v.Resultado == ResultadoVotacion.Aprobada) r.Add(P("ACUERDO FIRME.", EstiloTramo.Negrita));
                }
            }
        }

        if (s.Estado != EstadoSesionOrgano.SinQuorum)
            r.Add(P(s.HoraFin is { } horaFin
                ? $"Sin más asuntos que tratar, se levanta la sesión a las {ReglasActas.HoraEnLetras(horaFin)}."
                : "Sin más asuntos que tratar, se levanta la sesión.", antes: 10));
        // Constancia de la grabación (LGAP art. 56): identifica el respaldo y su huella, para comprobar su integridad.
        if (d.Grabaciones is { Count: > 0 } gs)
            r.Add(P(6, new("Constancia de grabación: ", EstiloTramo.Negrita),
                new($"la sesión se grabó y su respaldo íntegro consta en {string.Join("; ", gs.Select(g => $"{g.Documento} ({g.Archivo}, huella SHA-256 {g.Huella.ToLowerInvariant()})"))}.")));
        if (conNota && !string.IsNullOrWhiteSpace(s.NotaCorreccion))
            r.Add(P(6, new("Nota de corrección: ", EstiloTramo.Negrita), new(s.NotaCorreccion!)));
        return r;
    }

    /// <summary>Interlineado exacto del acta (NTN-006: 12 pt con 23 pt de interlineado). Cada renglón del texto ocupa exactamente esta altura.</summary>
    internal const float Renglon = 23f;

    /// <summary>Tope de renglones numerados (unas 130 páginas); la capa de números se recorta donde termina el texto.</summary>
    private const int MaximoRenglones = 4000;

    /// <summary>Ancho del margen donde van los números de renglón (a la izquierda del texto, sin quitarle ancho).</summary>
    private const float MargenNumeros = 1f;

    public static byte[] Acta(DatosActa d) => ActaDocumento(d).GeneratePdf();

    internal static IDocument ActaDocumento(DatosActa d)
    {
        var s = d.Sesion;
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.MarginTop(2, Unit.Centimetre); p.MarginBottom(2, Unit.Centimetre);
            p.MarginLeft(2.5f - MargenNumeros, Unit.Centimetre); p.MarginRight(2.5f, Unit.Centimetre);
            // NTN-006 recomienda letra de 12 puntos con interlineado exacto de 23 puntos.
            p.DefaultTextStyle(t => t.FontSize(12).LineHeight(Renglon / 12f).FontColor("#111827"));
            p.Header().PaddingLeft(MargenNumeros, Unit.Centimetre).Element(c => Membrete(c, d.Marca, d.Organo, d.Borrador ? "BORRADOR — SIN APROBAR" : null));
            p.Content().Column(c =>
            {
                // Renglones numerados de forma continua en el margen: el texto va en una rejilla exacta de 23 pt (sin espacios intermedios
                // que no sean renglones completos), para que cada número quede a la altura de su renglón y no se pueda intercalar texto.
                c.Item().Layers(capas =>
                {
                    capas.Layer().Width(MargenNumeros, Unit.Centimetre).Column(n =>
                    {
                        for (var i = 1; i <= MaximoRenglones; i++)
                            n.Item().Height(Renglon).PaddingRight(8).AlignRight().AlignBottom().PaddingBottom(5.5f)
                                .Text(i.ToString(ReglasActas.Cr)).FontSize(7.5f).LineHeight(1).FontColor(Tenue);
                    });
                    capas.PrimaryLayer().PaddingLeft(MargenNumeros, Unit.Centimetre).Column(cuerpo =>
                    {
                        foreach (var b in TextoActa(d))
                        {
                            var item = cuerpo.Item();
                            // El espacio antes de un bloque es siempre un renglón entero (en blanco y numerado).
                            if (b.Antes > 0) item = item.PaddingTop(Renglon);
                            if (b.Sangria > 0) item = item.PaddingLeft(b.Sangria);
                            if (b.Centrado) item = item.AlignCenter();
                            item.Text(t =>
                            {
                                foreach (var x in b.Tramos)
                                {
                                    var sp = t.Span(x.Texto);
                                    if (b.Tamano != 12) sp.FontSize(b.Tamano).LineHeight(Renglon / b.Tamano);
                                    if (x.Estilo == EstiloTramo.Negrita) sp.Bold();
                                    else if (x.Estilo == EstiloTramo.Seminegrita) sp.SemiBold();
                                    else if (x.Estilo == EstiloTramo.Cursiva) sp.Italic();
                                }
                            });
                        }
                    });
                });

                // Firmas: Presidencia y disidentes (art. 56.3 LGAP); la Secretaría si el órgano lo exige. Van fuera de la numeración.
                c.Item().PaddingLeft(MargenNumeros, Unit.Centimetre).PaddingTop(30).Column(fx =>
                {
                    fx.Spacing(26);
                    foreach (var par in d.Firmantes.Chunk(2))
                        fx.Item().ShowEntire().Row(r =>
                        {
                            foreach (var f in par)
                            {
                                r.RelativeItem().Column(k =>
                                {
                                    k.Item().LineHorizontal(0.6f);
                                    k.Item().Text(f.Nombre).FontSize(10.5f).SemiBold();
                                    k.Item().Text(f.Calidad).FontSize(9.5f).FontColor(Tenue);
                                });
                                r.ConstantItem(30);
                            }
                            if (par.Length == 1) r.RelativeItem();
                        });
                });
                if (d.Borrador)
                    c.Item().PaddingLeft(MargenNumeros, Unit.Centimetre).PaddingTop(16)
                        .Text("Borrador para revisión de los miembros: no surte efectos hasta su aprobación por el órgano (art. 56.2 LGAP).")
                        .FontSize(9).Italic().FontColor(Tenue);
            });
            p.Footer().PaddingLeft(MargenNumeros, Unit.Centimetre).Element(c => Pie(c, $"Acta {d.CodigoOrgano}-{s.Numero}"));
        })).WithMetadata(new DocumentMetadata { Title = $"Acta {d.CodigoOrgano}-{s.Numero}", Author = d.Marca.Empresa, Subject = d.Organo });
    }

    // ── Convocatoria ──

    public static byte[] Convocatoria(MarcaActa m, string organo, string codigo, SesionOrgano s, IReadOnlyList<PuntoActa> puntos, IReadOnlyList<string> convocados,
        string emisor, DateTimeOffset fecha, string? mensaje, string? codigoVerif, string? url)
    {
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).LineHeight(1.35f).FontColor("#1f2937"));
            p.Header().Element(c => Membrete(c, m, organo, null));
            p.Content().Column(c =>
            {
                c.Spacing(9);
                c.Item().Text($"Convocatoria a la sesión {tipo} {codigo}-{s.Numero}").FontSize(14).SemiBold();
                c.Item().Text($"{m.Lugar ?? "San José"}, {fecha.ToOffset(Cr):dd/MM/yyyy}");
                c.Item().Text(t => { t.Span("Para: ").SemiBold(); t.Span(string.Join("; ", convocados)); });
                c.Item().Text($"Por instrucción de la Presidencia, se convoca a la sesión {tipo} del {organo} que se celebrará el {ReglasActas.FechaEnLetras(s.Fecha)}" +
                    (s.HoraConvocada is { } h ? $" a las {h:HH\\:mm} horas" : "") + $", de forma {ReglasActas.Nombre(s.Modalidad)}" +
                    (s.Modalidad != ModalidadSesion.Virtual && !string.IsNullOrWhiteSpace(s.Lugar) ? $" en {s.Lugar}" : "") + ".");
                if (s.Modalidad != ModalidadSesion.Presencial)
                    c.Item().Text("Quien participe por medios telemáticos debe mantener audio y video activos durante toda la sesión e indicar desde dónde se conecta " +
                        "(art. 52.5 y 53.3 LGAP). El enlace de conexión se comunica por el sistema a cada miembro.").FontSize(9.5f).FontColor(Tenue);
                if (!string.IsNullOrWhiteSpace(mensaje)) c.Item().Text(mensaje!);
                c.Item().PaddingTop(4).Text("ORDEN DEL DÍA").Bold();
                foreach (var cap in puntos.Where(x => x.Estado != EstadoPunto.Retirado).GroupBy(x => x.Capitulo).OrderBy(g => g.Key))
                {
                    c.Item().Text($"Capítulo {ReglasActas.Romano(cap.Key)}. {Capitulo(cap.Key, cap).ToLower(ReglasActas.Cr)}").SemiBold();
                    foreach (var pt in cap)
                        c.Item().PaddingLeft(14).Text(t =>
                        {
                            t.Span($"{pt.Numero}. ").SemiBold(); t.Span(pt.Titulo);
                            if (!string.IsNullOrWhiteSpace(pt.Expositor)) t.Span($" — presenta {pt.Expositor}").FontColor(Tenue);
                        });
                }
                if (s.Tipo == TipoSesionOrgano.Extraordinaria)
                    c.Item().PaddingTop(4).Text("En la sesión extraordinaria solo se conocen los asuntos de este orden del día (art. 52 LGAP).").FontSize(9.5f).FontColor(Tenue);
                c.Item().Text("Los documentos de cada punto están disponibles en el sistema, en la ficha de la sesión.").FontSize(9.5f).FontColor(Tenue);
                c.Item().PaddingTop(22).Text(t => { t.Line(emisor).SemiBold(); t.Line($"Secretaría · {organo}"); });
                if (codigoVerif is not null)
                    c.Item().PaddingTop(8).Text($"Sello electrónico del sistema. Código de verificación: {codigoVerif}{(url is null ? "" : $" · {url}")}").FontSize(8).FontColor(Tenue);
            });
            p.Footer().Element(c => Pie(c, $"Convocatoria {codigo}-{s.Numero}"));
        })).WithMetadata(new DocumentMetadata { Title = $"Convocatoria {codigo}-{s.Numero}", Author = m.Empresa }).GeneratePdf();
    }

    // ── Certificación de un acuerdo ──

    public static byte[] Certificacion(MarcaActa m, string organo, SesionOrgano s, Acuerdo a, VotacionActa? votacion, bool actaAprobada, string? destino,
        string emisor, DateTimeOffset fecha, string? codigoVerif, string? url)
    {
        var tipo = s.Tipo == TipoSesionOrgano.Ordinaria ? "ordinaria" : "extraordinaria";
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.4f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(11).LineHeight(1.45f).FontColor("#1f2937"));
            p.Header().Element(c => Membrete(c, m, organo, null));
            p.Content().Column(c =>
            {
                c.Spacing(10);
                c.Item().AlignCenter().Text("CERTIFICACIÓN").FontSize(15).Bold();
                c.Item().Text($"Quien suscribe, en calidad de Secretaría del {organo}, CERTIFICA: que en el artículo {a.Articulo} de la sesión {tipo} " +
                    $"número {s.Numero}, celebrada el {ReglasActas.FechaEnLetras(s.Fecha)}, se tomó el acuerdo {a.Numero}, que literalmente dice:");
                c.Item().Background("#f6f8fb").Padding(12).Column(k =>
                {
                    k.Item().Text(a.Titulo).SemiBold();
                    if (!string.IsNullOrWhiteSpace(a.Considerandos)) { k.Item().PaddingTop(4).Text("Considerando:").SemiBold(); k.Item().Text(a.Considerandos!); k.Item().Text("Por tanto, se acuerda:").SemiBold(); }
                    k.Item().PaddingTop(4).Text(a.Texto);
                });
                if (votacion is not null) c.Item().Text($"Votación: {TextoVotacion(votacion)}");
                else if (a.VotosFavor is not null || a.VotosContra is not null)
                    c.Item().Text($"Votación: {a.VotosFavor ?? 0} a favor, {a.VotosContra ?? 0} en contra{(a.VotantesContra is null ? "" : $" ({a.VotantesContra})")}.");
                var firmeza = a.Firme
                    ? (a.Aprobacion == AprobacionAcuerdo.Ordinaria ? "El acuerdo se encuentra en firme por la aprobación del acta respectiva." : "Acuerdo declarado firme en la misma sesión (art. 56.2 LGAP).")
                    : "El acuerdo no se encuentra en firme: el acta de la sesión está pendiente de aprobación (art. 56.2 LGAP).";
                c.Item().Text(firmeza).SemiBold();
                c.Item().Text(actaAprobada ? "El acta de la sesión se encuentra aprobada." : "El acta de la sesión aún no ha sido aprobada.");
                if (a.Version > 1) c.Item().Text($"Texto vigente (versión {a.Version}), tras corrección de error material.").FontSize(9.5f).FontColor(Tenue);
                c.Item().Text($"Se extiende la presente certificación{(string.IsNullOrWhiteSpace(destino) ? "" : $" a solicitud de {destino}")}, en {m.Lugar ?? "San José"}, " +
                    $"a las {ReglasActas.HoraEnLetras(TimeOnly.FromDateTime(fecha.ToOffset(Cr).DateTime))} del {ReglasActas.FechaEnLetras(DateOnly.FromDateTime(fecha.ToOffset(Cr).DateTime))}.");
                c.Item().PaddingTop(30).Text(t => { t.Line(emisor).SemiBold(); t.Line($"Secretaría · {organo}"); });
                if (codigoVerif is not null)
                    c.Item().PaddingTop(8).Text($"Sello electrónico del sistema. Código de verificación: {codigoVerif}{(url is null ? "" : $" · {url}")}").FontSize(8).FontColor(Tenue);
            });
            p.Footer().Element(c => Pie(c, $"Certificación del acuerdo {a.Numero}"));
        })).WithMetadata(new DocumentMetadata { Title = $"Certificación del acuerdo {a.Numero}", Author = m.Empresa }).GeneratePdf();
    }

    // ── Libro de actas: razones de apertura y cierre, índice electrónico ──

    public static byte[] RazonApertura(MarcaActa m, string organo, LibroActas l, string auditor, string? observaciones)
        => Razon(m, organo, l, "RAZÓN DE APERTURA",
            $"La Auditoría Interna, en ejercicio de la competencia que le asigna el artículo 22, inciso e), de la Ley General de Control Interno (n.° 8292), " +
            $"autoriza mediante esta razón de apertura el TOMO {ReglasActas.EnLetras(l.Tomo).ToUpper(ReglasActas.Cr)} ({l.Tomo}) del libro de actas electrónico del {organo}, " +
            $"correspondiente al año {l.Anio}, que se llevará en el sistema de gestión documental con las actas firmadas digitalmente conforme a la Ley de Certificados, " +
            "Firmas Digitales y Documentos Electrónicos (n.° 8454). Cada acta se asienta con su número consecutivo y su huella digital SHA-256, que sustituyen la foliación; " +
            "al cierre del tomo se emite el índice electrónico (NTN-006).",
            l.AperturaEn, auditor, observaciones);

    public static byte[] RazonCierre(MarcaActa m, string organo, LibroActas l, int asientos, string? huellaIndice, string auditor, string? observaciones)
        => Razon(m, organo, l, "RAZÓN DE CIERRE",
            $"La Auditoría Interna hace constar el cierre del TOMO {ReglasActas.EnLetras(l.Tomo).ToUpper(ReglasActas.Cr)} ({l.Tomo}) del libro de actas electrónico del {organo}, " +
            $"abierto el {l.AperturaEn.ToOffset(Cr):dd/MM/yyyy}, con {ReglasActas.EnLetras(asientos)} ({asientos}) {(asientos == 1 ? "acta asentada" : "actas asentadas")}. " +
            "La integridad de cada acta se verificó contra la huella registrada al asentarla y se emite el índice electrónico del tomo" +
            (huellaIndice is null ? "." : $", cuya huella SHA-256 es {huellaIndice}."),
            l.CierreEn ?? DateTimeOffset.UtcNow, auditor, observaciones);

    /// <summary>Razón de corrección o de anulación de un asiento (NTN-006 5.3.7): no altera el acta asentada ni su huella.</summary>
    public static byte[] RazonNota(MarcaActa m, string organo, LibroActas l, int asiento, string titulo, string huella, TipoNotaAsiento tipo, string texto, DateTimeOffset fecha,
        string auditor)
        => Razon(m, organo, l, tipo == TipoNotaAsiento.Anulacion ? "RAZÓN DE ANULACIÓN" : "RAZÓN DE CORRECCIÓN",
            $"La Auditoría Interna hace constar, sobre el ASIENTO {ReglasActas.EnLetras(asiento).ToUpper(ReglasActas.Cr)} ({asiento}) del tomo {l.Tomo} del libro de actas electrónico " +
            $"del {organo}, correspondiente a «{titulo}» (huella SHA-256 {huella}), " +
            (tipo == TipoNotaAsiento.Anulacion
                ? "que dicho asiento queda ANULADO por el motivo que se indica. El asiento permanece en el índice del tomo con la marca de anulación y el acta queda pendiente de asentarse nuevamente. "
                : "la corrección que se indica, sin que se altere el acta asentada ni su huella. ") +
            $"{(tipo == TipoNotaAsiento.Anulacion ? "Motivo" : "Corrección")}: {texto}",
            fecha, auditor, null);

    /// <summary>
    /// Razón de reposición del tomo (modelo del libro en papel: no hay norma nacional para el formato electrónico). Consigna el motivo,
    /// el resultado de verificar cada asiento y qué actas se dan por repuestas desde respaldo o quedan sin reponer.
    /// </summary>
    public static byte[] RazonReposicion(MarcaActa m, string organo, LibroActas l, IReadOnlyList<AsientoIndice> asientos, string texto, DateTimeOffset fecha, string auditor,
        string identificadorIndice)
    {
        var vigentes = asientos.Where(a => !a.Anulado).ToList();
        string Lista(IEnumerable<AsientoIndice> xs) => string.Join(", ", xs.Select(a => a.Numero.ToString(ReglasActas.Cr)));
        var integros = vigentes.Where(a => a.Integro == true).ToList();
        var danados = vigentes.Where(a => a.Integro != true).ToList();
        var detalle = $"Verificación practicada al {Hora(fecha)}: {vigentes.Count} acta(s) vigente(s) en el tomo; {integros.Count} conservan su huella SHA-256" +
            (integros.Count > 0 ? $" (asientos {Lista(integros)})" : "") + "; " +
            (danados.Count == 0 ? "ninguna presenta daño." : $"{danados.Count} no pudieron leerse o no conservan su huella (asientos {Lista(danados)}) y quedan SIN REPONER hasta que se restituyan desde el respaldo y se verifiquen de nuevo.") +
            $" El índice repuesto se identifica como {identificadorIndice}.";
        return Razon(m, organo, l, "RAZÓN DE REPOSICIÓN",
            $"La Auditoría Interna hace constar la REPOSICIÓN del tomo {l.Tomo} del libro de actas electrónico del {organo}, correspondiente al año {l.Anio}, " +
            $"por el motivo que se indica. Motivo: {texto} {detalle}",
            fecha, auditor, null);
    }

    private static byte[] Razon(MarcaActa m, string organo, LibroActas l, string titulo, string cuerpo, DateTimeOffset fecha, string auditor, string? observaciones)
        => Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.4f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(11.5f).LineHeight(1.5f).FontColor("#1f2937"));
            p.Header().Element(c => Membrete(c, m, organo, null));
            p.Content().Column(c =>
            {
                c.Spacing(12);
                c.Item().AlignCenter().Text(titulo).FontSize(15).Bold();
                c.Item().AlignCenter().Text($"Libro de actas electrónico · Tomo {l.Tomo} · {l.Anio}").FontColor(Tenue);
                c.Item().Text(cuerpo);
                if (!string.IsNullOrWhiteSpace(observaciones)) c.Item().Text(t => { t.Span("Observaciones: ").SemiBold(); t.Span(observaciones!); });
                c.Item().Text($"Dado en {m.Lugar ?? "San José"}, el {ReglasActas.FechaEnLetras(DateOnly.FromDateTime(fecha.ToOffset(Cr).DateTime))}.");
                c.Item().PaddingTop(40).Text(t => { t.Line(auditor).SemiBold(); t.Line("Auditoría Interna"); });
                c.Item().PaddingTop(6).Text("Este documento debe firmarse digitalmente por la Auditoría Interna para surtir efecto.").FontSize(8.5f).FontColor(Tenue);
            });
            p.Footer().Element(c => Pie(c, $"{titulo.ToLower(ReglasActas.Cr)} · tomo {l.Tomo}"));
        })).WithMetadata(new DocumentMetadata { Title = $"{titulo} — Tomo {l.Tomo}", Author = m.Empresa }).GeneratePdf();

    /// <summary>
    /// Índice electrónico (NTN-006 5.2.2.1.1): fondo y subfondo, fechas de apertura y cierre, número de asiento, título,
    /// huella y su verificación. Sustituye la foliación del libro en papel.
    /// </summary>
    public static byte[] Indice(MarcaActa m, string organo, LibroActas l, IReadOnlyList<AsientoIndice> asientos, DateTimeOffset emitido, IReadOnlyList<NotaIndice>? notas = null,
        string? codigoOrgano = null, bool repuesto = false)
        => IndiceCon(m, organo, l, asientos, emitido, notas, IdentificadorIndice(codigoOrgano, l, emitido, repuesto));

    /// <summary>
    /// Identificador único del índice (NTN-006 5.2.2.1.1): órgano, año y tomo. El índice parcial de un tomo abierto lleva además
    /// la fecha y hora de emisión, porque cambia con cada asiento; el de cierre es único y definitivo. El índice repuesto lleva «-R» y su fecha.
    /// </summary>
    public static string IdentificadorIndice(string? codigoOrgano, LibroActas l, DateTimeOffset emitido, bool repuesto = false)
    {
        var baseId = $"IDX-{(string.IsNullOrWhiteSpace(codigoOrgano) ? "LA" : codigoOrgano.Trim().ToUpperInvariant())}-{l.Anio}-T{l.Tomo.ToString("000", ReglasActas.Cr)}";
        var sello = emitido.ToOffset(Cr).ToString("yyyyMMddHHmm", ReglasActas.Cr);
        return repuesto ? $"{baseId}-R{sello}" : l.Estado == EstadoLibro.Abierto ? $"{baseId}-P{sello}" : baseId;
    }

    private static byte[] IndiceCon(MarcaActa m, string organo, LibroActas l, IReadOnlyList<AsientoIndice> asientos, DateTimeOffset emitido, IReadOnlyList<NotaIndice>? notas,
        string identificador)
        => Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter.Landscape());
            p.Margin(1.6f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(9).FontColor("#1f2937"));
            p.Header().Element(c => Membrete(c, m, organo, System.Text.RegularExpressions.Regex.IsMatch(identificador, @"-R\d{12}$") ? "ÍNDICE REPUESTO"
                : l.Estado == EstadoLibro.Abierto ? "TOMO ABIERTO — ÍNDICE PARCIAL" : null));
            p.Content().Column(c =>
            {
                c.Spacing(8);
                c.Item().Text($"Índice electrónico del libro de actas · Tomo {l.Tomo} ({l.Anio})").FontSize(13).SemiBold();
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(130); cd.RelativeColumn(); });
                    void Fila(string et, string v)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor(Linea).PaddingVertical(3).Text(et).FontColor(Tenue);
                        t.Cell().BorderBottom(0.5f).BorderColor(Linea).PaddingVertical(3).Text(v);
                    }
                    Fila("Identificador", identificador);
                    Fila("Fondo", m.Empresa.Length > 0 ? m.Empresa : "—");
                    Fila("Subfondo", organo);
                    Fila("Apertura", Hora(l.AperturaEn));
                    Fila("Cierre", l.CierreEn is { } ci ? Hora(ci) : "Tomo abierto");
                    Fila("Asientos", asientos.Count.ToString(ReglasActas.Cr) + (asientos.Count(a => a.Anulado) is var an and > 0 ? $" ({an} anulado{(an == 1 ? "" : "s")})" : ""));
                    Fila("Función resumen", "SHA-256 (FIPS 180-4), calculada sobre cada versión asentada");
                    var vigentes = asientos.Where(a => !a.Anulado).ToList();
                    Fila("Verificación", vigentes.Count == 0 ? "Sin actas que verificar" : vigentes.All(a => a.Integro is null) ? "Sin verificar"
                        : $"{Hora(emitido)}: {vigentes.Count(a => a.Integro == true)} íntegra(s), {vigentes.Count(a => a.Integro == false)} alterada(s), {vigentes.Count(a => a.Integro is null)} sin leer");
                    Fila("Emitido", Hora(emitido));
                });
                c.Item().PaddingTop(4).Table(t =>
                {
                    t.ColumnsDefinition(cd => { cd.ConstantColumn(42); cd.RelativeColumn(4); cd.ConstantColumn(58); cd.ConstantColumn(80); cd.RelativeColumn(5); cd.ConstantColumn(64); cd.ConstantColumn(64); });
                    t.Header(h =>
                    {
                        foreach (var e in (string[])["Asiento", "Título del documento", "Sesión", "Documento", "Huella SHA-256", "Verificación", "Sello hasta"])
                            h.Cell().BorderBottom(1).BorderColor(m.Color).PaddingVertical(4).Text(e).SemiBold();
                    });
                    foreach (var a in asientos)
                    {
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(a.Numero.ToString("000", ReglasActas.Cr));
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).PaddingRight(4).Text(t2 =>
                        {
                            t2.Span(a.Titulo);
                            if (a.Anulado) t2.Span(" — ASIENTO ANULADO").SemiBold().FontColor("#b91c1c");
                        });
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(a.Fecha.ToString("dd/MM/yyyy", ReglasActas.Cr));
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text($"{a.Documento} v{a.Version}");
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(a.Huella).FontSize(7);
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(a.Integro switch { true => "Íntegra", false => "ALTERADA", null => "Sin verificar" })
                            .FontColor(a.Integro == false ? "#b91c1c" : "#1f2937");
                        t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(a.SelloVence is { } sv ? sv.ToOffset(Cr).ToString("dd/MM/yyyy", ReglasActas.Cr) : "—");
                    }
                });
                if (asientos.Count == 0) c.Item().Text("El tomo no tiene actas asentadas.").Italic().FontColor(Tenue);
                if (notas is { Count: > 0 })
                {
                    c.Item().PaddingTop(8).Text("Razones de corrección, anulación y reposición").SemiBold();
                    c.Item().Table(t =>
                    {
                        t.ColumnsDefinition(cd => { cd.ConstantColumn(42); cd.ConstantColumn(80); cd.ConstantColumn(64); cd.RelativeColumn(); cd.ConstantColumn(80); });
                        t.Header(h =>
                        {
                            foreach (var e in (string[])["Asiento", "Tipo", "Fecha", "Texto", "Documento"])
                                h.Cell().BorderBottom(1).BorderColor(m.Color).PaddingVertical(4).Text(e).SemiBold();
                        });
                        foreach (var n in notas)
                        {
                            t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(n.Asiento == 0 ? "Tomo" : n.Asiento.ToString("000", ReglasActas.Cr));
                            t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(n.Tipo switch
                            {
                                TipoNotaAsiento.Anulacion => "Anulación", TipoNotaAsiento.Reposicion => "Reposición", _ => "Corrección",
                            });
                            t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(n.Fecha.ToOffset(Cr).ToString("dd/MM/yyyy", ReglasActas.Cr));
                            t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).PaddingRight(4).Text(n.Texto);
                            t.Cell().BorderBottom(0.4f).BorderColor(Linea).PaddingVertical(3).Text(n.Documento ?? "—");
                        }
                    });
                }
                c.Item().PaddingTop(6).Text("La huella de cada acta se calcula sobre la versión firmada asentada. Cualquier cambio en el archivo produce una huella distinta. " +
                        "El resellado de preservación (B-LTA) agrega versiones nuevas del documento sin modificar la versión asentada; «Sello hasta» indica cuándo vence su último sello de tiempo.")
                    .FontSize(8).FontColor(Tenue);
            });
            p.Footer().Element(c => Pie(c, $"Índice electrónico · tomo {l.Tomo}"));
        })).WithMetadata(new DocumentMetadata { Title = $"Índice electrónico — Tomo {l.Tomo}", Subject = identificador, Author = m.Empresa }).GeneratePdf();
}
