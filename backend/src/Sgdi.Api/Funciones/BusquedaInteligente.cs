using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record ConsultaInteligente(string Pregunta, bool Responder = false, string? Ambito = null, int Tamano = 20);

/// <summary>Cómo entendió la IA la pregunta (se muestra para que la persona vea y corrija los filtros).</summary>
public sealed record Interpretacion(string Terminos, string Ambito, IReadOnlyList<string> TiposDocumentales, DateOnly? Desde, DateOnly? Hasta, string? Remitente,
    string? Serie, bool PorIa);

public sealed record ResultadoInteligente(string Tipo, Guid Id, string Codigo, string Titulo, string NivelAcceso, string Estado, string? Detalle, string? Fragmento,
    IReadOnlyList<string> Fuentes, double Puntaje, DateTimeOffset CreadoEn, int? VersionNumero, string? Expediente);

public sealed record Cita(int Numero, string Tipo, Guid Id, string Codigo, string Titulo);

public sealed record RespuestaInteligente(Interpretacion Interpretacion, IReadOnlyList<ResultadoInteligente> Resultados, string? Respuesta, IReadOnlyList<Cita> Citas,
    bool Semantica, string? Aviso);

/// <summary>
/// Búsqueda inteligente de documentos y expedientes. Une tres formas de buscar y las ordena con fusión por rangos recíprocos:
/// <list type="bullet">
/// <item>Texto completo del contenido (diccionario español, con «frases», -exclusiones y o).</item>
/// <item>Metadatos: código, título, asunto, remitente, destinatario y palabras clave (también de confidenciales y restringidos).</item>
/// <item>Significado: los pasajes más parecidos a la pregunta con Azure OpenAI, aunque no compartan palabras.</item>
/// </list>
/// Antes, la IA interpreta la pregunta en lenguaje natural («contratos de limpieza del 2025 enviados por la Proveeduría»)
/// y la convierte en términos y filtros. Si se pide, redacta una respuesta citando los documentos encontrados.
/// Todo pasa por el control de acceso. A la IA solo va la pregunta y, para la respuesta, pasajes de documentos públicos o
/// de uso interno que la persona puede ver.
/// </summary>
public static class BusquedaInteligente
{
    private const int K = 60;
    private const int Candidatos = 60;

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapPost("/api/ia/consultar", Consultar).WithTags("Inteligencia artificial").RequierePermiso(Permisos.DocumentosVer);

    private static async Task<IResult> Consultar(ConsultaInteligente c, HttpContext http, ClienteIa ia, IndiceVectorial indice, SgdiDbContext db,
        ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, TimeProvider reloj, IServicioParametros parametros, CancellationToken ct)
    {
        var pregunta = (c.Pregunta ?? "").Trim();
        if (pregunta.Length < 3) return Respuestas.Validacion("pregunta", "Escriba al menos tres caracteres.");
        if (pregunta.Length > 500) pregunta = pregunta[..500];
        var tamano = Math.Clamp(c.Tamano, 5, 50);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        string? aviso = null;

        // 1. Interpretar la pregunta.
        var interp = new Interpretacion(pregunta, Ambito(c.Ambito), [], null, null, null, null, false);
        if (ia.Configurado)
        {
            try { interp = await InterpretarAsync(ia, db, pregunta, interp.Ambito, c.Ambito is not null, reloj, parametros, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { aviso = "No se pudo interpretar la pregunta con la IA; se buscó el texto tal cual."; }
        }
        var conExpedientes = interp.Ambito != "documentos" && sol.Permisos.Contains(Permisos.ExpedientesVer);
        var conDocumentos = interp.Ambito != "expedientes";

        // 2. Universo visible con los filtros.
        var docs = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Estado == EstadoDocumento.Registrado);
        var tiposFiltro = interp.TiposDocumentales.ToList();
        if (tiposFiltro.Count > 0) docs = docs.Where(d => tiposFiltro.Contains(d.TipoDocumental));
        if (interp.Desde is { } desde) docs = docs.Where(d => (d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)) >= desde);
        if (interp.Hasta is { } hasta) docs = docs.Where(d => (d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)) <= hasta);
        if (interp.Remitente is { Length: > 0 } rem) docs = docs.Where(d => d.Remitente != null && EF.Functions.ILike(d.Remitente, $"%{Escapar(rem)}%"));
        if (interp.Serie is { Length: > 0 } serie) docs = docs.Where(d => d.Serie == serie || (d.Expediente != null && d.Expediente.Serie == serie));
        var exps = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol);
        if (interp.Serie is { Length: > 0 } serieE) exps = exps.Where(e => e.Serie == serieE);
        if (interp.Desde is { } desdeE) exps = exps.Where(e => DateOnly.FromDateTime(e.CreadoEn.UtcDateTime) >= desdeE || (e.CerradoEn != null && DateOnly.FromDateTime(e.CerradoEn.Value.UtcDateTime) >= desdeE));
        if (interp.Hasta is { } hastaE) exps = exps.Where(e => DateOnly.FromDateTime(e.CreadoEn.UtcDateTime) <= hastaE);

        var npgsql = db.Database.IsNpgsql();
        var terminos = string.IsNullOrWhiteSpace(interp.Terminos) ? pregunta : interp.Terminos;
        var listas = new List<(string Fuente, double Peso, List<(string Tipo, Guid Id, string? Fragmento, int? Version)> Orden)>();

        // 3a. Texto completo del contenido.
        if (conDocumentos && npgsql)
        {
            var filas = await db.Contenidos.AsNoTracking()
                .Where(x => x.Estado == EstadoExtraccion.Extraido && x.Vector!.Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)))
                .Join(docs, x => x.DocumentoId, d => d.Id, (x, d) => new
                {
                    d.Id, x.VersionNumero,
                    Rango = x.Vector!.Rank(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)),
                    Fragmento = EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos).GetResultHeadline(x.Texto!, "MaxWords=35, MinWords=12, MaxFragments=2, FragmentDelimiter= … , StartSel=«, StopSel=»"),
                })
                .OrderByDescending(x => x.Rango).Take(Candidatos * 2).ToListAsync(ct);
            listas.Add(("texto", 1.0, filas.GroupBy(x => x.Id).Select(g => g.First()).Take(Candidatos).Select(x => ("Documento", x.Id, (string?)x.Fragmento, (int?)x.VersionNumero)).ToList()));
        }

        // 3b. Metadatos (documentos y expedientes).
        if (npgsql)
        {
            if (conDocumentos)
            {
                var filas = await docs.Select(d => new
                {
                    d.Id,
                    Rango = EF.Functions.ToTsVector(SgdiDbContext.ConfiguracionTexto, d.Codigo + " " + (d.NumeroOficial ?? "") + " " + d.Titulo + " " + (d.Asunto ?? "") + " " + (d.Remitente ?? "") + " " + (d.Destinatario ?? "") + " " + (d.PalabrasClave ?? ""))
                        .Rank(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)),
                    Coincide = EF.Functions.ToTsVector(SgdiDbContext.ConfiguracionTexto, d.Codigo + " " + (d.NumeroOficial ?? "") + " " + d.Titulo + " " + (d.Asunto ?? "") + " " + (d.Remitente ?? "") + " " + (d.Destinatario ?? "") + " " + (d.PalabrasClave ?? ""))
                        .Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)),
                }).Where(x => x.Coincide).OrderByDescending(x => x.Rango).Take(Candidatos).ToListAsync(ct);
                listas.Add(("metadatos", 1.2, filas.Select(x => ("Documento", x.Id, (string?)null, (int?)null)).ToList()));
            }
            if (conExpedientes)
            {
                var filas = await exps.Select(e => new
                {
                    e.Id,
                    Rango = EF.Functions.ToTsVector(SgdiDbContext.ConfiguracionTexto, e.Codigo + " " + e.Titulo + " " + (e.Descripcion ?? ""))
                        .Rank(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)),
                    Coincide = EF.Functions.ToTsVector(SgdiDbContext.ConfiguracionTexto, e.Codigo + " " + e.Titulo + " " + (e.Descripcion ?? ""))
                        .Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, terminos)),
                }).Where(x => x.Coincide).OrderByDescending(x => x.Rango).Take(Candidatos).ToListAsync(ct);
                listas.Add(("metadatos", 1.2, filas.Select(x => ("Expediente", x.Id, (string?)null, (int?)null)).ToList()));
            }
        }
        else
        {
            // Sin PostgreSQL (pruebas): coincidencia simple en título y asunto.
            var t = terminos.ToLowerInvariant();
            if (conDocumentos)
                listas.Add(("metadatos", 1.2, (await docs.Where(d => d.Titulo.ToLower().Contains(t) || (d.Asunto != null && d.Asunto.ToLower().Contains(t))).Take(Candidatos).Select(d => d.Id).ToListAsync(ct))
                    .Select(id => ("Documento", id, (string?)null, (int?)null)).ToList()));
            if (conExpedientes)
                listas.Add(("metadatos", 1.2, (await exps.Where(e => e.Titulo.ToLower().Contains(t)).Take(Candidatos).Select(e => e.Id).ToListAsync(ct))
                    .Select(id => ("Expediente", id, (string?)null, (int?)null)).ToList()));
        }

        // 3c. Significado.
        var semantica = ia.BusquedaSemantica;
        var pasajes = new Dictionary<Guid, (string Texto, int Version)>();
        if (semantica)
        {
            try
            {
                var vector = (await ia.IncrustarAsync([pregunta], ct))[0];
                var cercanos = await indice.BuscarAsync(vector, IndexadorSemantico.Modelo(ia), 400, ct);
                var idsDoc = cercanos.Where(x => x.EntidadTipo == FragmentoSemantico.Documento).Select(x => x.EntidadId).Distinct().ToList();
                var idsExp = cercanos.Where(x => x.EntidadTipo == FragmentoSemantico.Expediente).Select(x => x.EntidadId).Distinct().ToList();
                var docsVisibles = conDocumentos ? (await docs.Where(d => idsDoc.Contains(d.Id)).Select(d => d.Id).ToListAsync(ct)).ToHashSet() : [];
                var expsVisibles = conExpedientes ? (await exps.Where(e => idsExp.Contains(e.Id)).Select(e => e.Id).ToListAsync(ct)).ToHashSet() : [];
                // Un puntaje mínimo evita que lo poco parecido entre solo por estar en la lista.
                var mejores = cercanos.Where(x => x.Puntaje >= 0.2f && (x.EntidadTipo == FragmentoSemantico.Documento ? docsVisibles.Contains(x.EntidadId) : expsVisibles.Contains(x.EntidadId)))
                    .GroupBy(x => (x.EntidadTipo, x.EntidadId)).Select(g => g.First()).Take(Candidatos).ToList();
                var idsFrag = mejores.Where(x => x.EntidadTipo == FragmentoSemantico.Documento).Select(x => x.FragmentoId).ToList();
                foreach (var f in await db.FragmentosSemanticos.AsNoTracking().Where(f => idsFrag.Contains(f.Id)).Select(f => new { f.EntidadId, f.Texto, f.VersionNumero }).ToListAsync(ct))
                    pasajes[f.EntidadId] = (f.Texto, f.VersionNumero);
                listas.Add(("significado", 1.0, mejores.Select(x => (x.EntidadTipo, x.EntidadId,
                    pasajes.TryGetValue(x.EntidadId, out var p) ? Recortar(p.Texto, 320) : null, pasajes.TryGetValue(x.EntidadId, out var p2) ? (int?)p2.Version : null)).ToList()));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                semantica = false;
                aviso = (aviso is null ? "" : aviso + " ") + "La búsqueda por significado no respondió; se muestran solo coincidencias de texto.";
            }
        }

        // 4. Fusión por rangos recíprocos.
        var puntos = new Dictionary<(string, Guid), (double Puntaje, HashSet<string> Fuentes, string? Fragmento, int? Version)>();
        foreach (var (fuente, peso, orden) in listas)
            for (var i = 0; i < orden.Count; i++)
            {
                var (tipo, id, fragmento, version) = orden[i];
                var clave = (tipo, id);
                var actual = puntos.TryGetValue(clave, out var a) ? a : (0d, new HashSet<string>(), null, null);
                actual.Fuentes.Add(fuente);
                // El fragmento resaltado del texto completo tiene prioridad sobre el pasaje por significado.
                puntos[clave] = (actual.Puntaje + peso / (K + i + 1), actual.Fuentes, actual.Fragmento ?? fragmento, actual.Version ?? version);
            }
        var orden_ = puntos.OrderByDescending(x => x.Value.Puntaje).Take(tamano).ToList();

        // 5. Datos para mostrar.
        var idsD = orden_.Where(x => x.Key.Item1 == "Documento").Select(x => x.Key.Item2).ToList();
        var idsE = orden_.Where(x => x.Key.Item1 == "Expediente").Select(x => x.Key.Item2).ToList();
        var datosD = await db.Documentos.AsNoTracking().Where(d => idsD.Contains(d.Id))
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.NivelAcceso, d.Estado, d.TipoDocumental, d.FechaDocumento, d.CreadoEn, d.Asunto,
                Expediente = d.Expediente != null ? d.Expediente.Codigo : null })
            .ToDictionaryAsync(d => d.Id, ct);
        var datosE = await db.Expedientes.AsNoTracking().Where(e => idsE.Contains(e.Id))
            .Select(e => new { e.Id, e.Codigo, e.Titulo, e.NivelAcceso, e.Estado, e.Descripcion, e.CreadoEn, Documentos = e.Documentos.Count })
            .ToDictionaryAsync(e => e.Id, ct);
        var maximo = orden_.Count > 0 ? orden_[0].Value.Puntaje : 1;
        var resultados = new List<ResultadoInteligente>();
        foreach (var (clave, v) in orden_)
        {
            var puntaje = Math.Round(v.Puntaje / maximo, 3);
            if (clave.Item1 == "Documento" && datosD.TryGetValue(clave.Item2, out var d))
                resultados.Add(new("Documento", d.Id, d.Codigo, d.Titulo, d.NivelAcceso, d.Estado.ToString(), d.TipoDocumental, v.Fragmento ?? Recortar(d.Asunto, 240), v.Fuentes.Order().ToList(),
                    puntaje, d.CreadoEn, v.Version, d.Expediente));
            else if (clave.Item1 == "Expediente" && datosE.TryGetValue(clave.Item2, out var e))
                resultados.Add(new("Expediente", e.Id, e.Codigo, e.Titulo, e.NivelAcceso, e.Estado.ToString(), $"{e.Documentos} documento(s)", Recortar(e.Descripcion, 240), v.Fuentes.Order().ToList(),
                    puntaje, e.CreadoEn, null, null));
        }

        // 6. Respuesta redactada, citando las fuentes (solo con pasajes de documentos públicos o de uso interno).
        string? respuesta = null;
        var citas = new List<Cita>();
        if (c.Responder && ia.Configurado && resultados.Count > 0)
        {
            var fuentes = new StringBuilder();
            var n = 0;
            foreach (var r in resultados.Where(r => PoliticaIa.Permitido(r.NivelAcceso)).Take(6))
            {
                var texto = r.Tipo == "Documento" && pasajes.TryGetValue(r.Id, out var p) ? p.Texto : r.Fragmento;
                if (string.IsNullOrWhiteSpace(texto) && r.Tipo == "Documento")
                    texto = await db.Contenidos.AsNoTracking().Where(x => x.DocumentoId == r.Id && x.Estado == EstadoExtraccion.Extraido).OrderByDescending(x => x.VersionNumero)
                        .Select(x => x.Texto).FirstOrDefaultAsync(ct);
                n++;
                citas.Add(new Cita(n, r.Tipo, r.Id, r.Codigo, r.Titulo));
                fuentes.Append($"[{n}] {r.Tipo} {r.Codigo} — {r.Titulo}\n{Recortar(texto, 1500)}\n\n");
            }
            if (n > 0)
            {
                try
                {
                    var j = await ia.JsonAsync("""
                        Eres el asistente de búsqueda de un archivo institucional. Responde la PREGUNTA en español usando solo las FUENTES numeradas.
                        Cita cada afirmación con el número de su fuente entre corchetes, por ejemplo [2]. Si las fuentes no alcanzan para responder,
                        dilo con claridad y sugiere qué buscar. No inventes datos. Devuelve un JSON con: respuesta (hasta 150 palabras) y
                        usadas (lista de los números de las fuentes que citaste).
                        """, $"PREGUNTA: {pregunta}\n\nFUENTES:\n{fuentes}", ct, 700);
                    respuesta = j["respuesta"]?.ToString();
                    var usadas = j["usadas"] is JsonArray u ? u.Select(x => int.TryParse(x?.ToString(), out var i) ? i : 0).ToHashSet() : null;
                    if (usadas is { Count: > 0 }) citas = citas.Where(x => usadas.Contains(x.Numero)).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    aviso = (aviso is null ? "" : aviso + " ") + "No se pudo redactar la respuesta con la IA.";
                    citas.Clear();
                }
            }
            else aviso = (aviso is null ? "" : aviso + " ") + "No hay resultados públicos o de uso interno para redactar una respuesta: la IA no recibe documentos confidenciales ni restringidos.";
        }

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.consulta",
            Descripcion: $"Búsqueda inteligente «{Recortar(pregunta, 80)}»: {resultados.Count} resultado(s){(respuesta is null ? "" : $", respuesta con {citas.Count} cita(s)")}.",
            Detalle: new { interp.Terminos, interp.Ambito, interp.TiposDocumentales, interp.Desde, interp.Hasta, interp.Serie, porIa = interp.PorIa, semantica, modelo = ia.ModeloChat }), ct);
        return Results.Ok(new RespuestaInteligente(interp, resultados, respuesta, citas, semantica, aviso));
    }

    private static string Ambito(string? a) => a is "documentos" or "expedientes" ? a : "todo";

    private static async Task<Interpretacion> InterpretarAsync(ClienteIa ia, SgdiDbContext db, string pregunta, string ambito, bool ambitoFijo, TimeProvider reloj,
        IServicioParametros parametros, CancellationToken ct)
    {
        var tipos = await db.Catalogos.AsNoTracking().Where(x => x.Catalogo == "tipo_documental" && x.Activo).Select(x => new { x.Codigo, x.Nombre }).ToListAsync(ct);
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != TipoNodoClasificacion.Seccion).OrderBy(n => n.Codigo)
            .Select(n => new { n.Codigo, n.Nombre }).Take(300).ToListAsync(ct);
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }
        var hoy = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(reloj.GetUtcNow(), zona).DateTime);
        var instrucciones = new StringBuilder($$"""
            Convierte una pregunta de búsqueda de un archivo institucional en términos y filtros. Hoy es {{hoy:yyyy-MM-dd}}.
            Devuelve un JSON con:
            - terminos: palabras clave para un buscador de texto completo en español (sintaxis web: "frase exacta", -excluir, or). Quita
              palabras vacías y lo que ya quedó como filtro (fechas, tipo, remitente). Agrega sinónimos útiles con or.
            - ambito: "documentos", "expedientes" o "todo".
            - tiposDocumentales: lista de códigos de la lista de tipos, solo si la pregunta pide un tipo concreto.
            - desde y hasta: fechas AAAA-MM-DD si la pregunta limita el periodo («del 2025», «el mes pasado»), si no null.
            - remitente: quién envía o emite, si la pregunta lo dice; si no null.
            - serie: código del cuadro de clasificación, solo si la pregunta lo indica claramente; si no null.
            """);
        instrucciones.Append("\nTipos documentales: ").AppendJoin("; ", tipos.Select(t => $"{t.Codigo}={t.Nombre}"));
        instrucciones.Append("\nCuadro de clasificación: ").AppendJoin("; ", series.Select(s => $"{s.Codigo}={s.Nombre}"));
        var j = await ia.JsonAsync(instrucciones.ToString(), pregunta, ct, 400);
        string? T(string k, int max) => j[k] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? (s.Length > max ? s[..max] : s.Trim()) : null;
        DateOnly? F(string k) => DateOnly.TryParseExact(T(k, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? f : null;
        var codigos = tipos.Select(t => t.Codigo).ToHashSet();
        var tiposPedidos = j["tiposDocumentales"] is JsonArray a ? a.Select(x => x?.ToString() ?? "").Where(codigos.Contains).Distinct().ToList() : [];
        var serie = T("serie", 60);
        return new Interpretacion(T("terminos", 300) ?? pregunta, ambitoFijo ? ambito : Ambito(T("ambito", 20)), tiposPedidos, F("desde"), F("hasta"), T("remitente", 120),
            series.Any(s => s.Codigo == serie) ? serie : null, true);
    }

    private static string Escapar(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static string? Recortar(string? t, int n) => t is null ? null : t.Length <= n ? t : t[..n] + "…";
}
