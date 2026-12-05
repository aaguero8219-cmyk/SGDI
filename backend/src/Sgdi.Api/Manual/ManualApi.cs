using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Ia;

namespace Sgdi.Api.Manual;

public sealed record SeccionManual(string Clave, string Titulo, string Pregunta, string Resumen, string[] Pasos, string[]? Notas, string? Ruta, string Etiquetas);
public sealed record CapituloManual(string Clave, string Titulo, string Icono, string? Permiso, string Resumen, SeccionManual[] Secciones);
public sealed record LeccionManual(string Clave, string Titulo, string Resumen, string Guion, string[] Secciones, string? Ruta);
public sealed record RecorridoManual(string Clave, string Titulo, string Para, string Icono, string? Permiso, LeccionManual[] Lecciones);
public sealed record ContenidoManual(int Version, CapituloManual[] Capitulos, RecorridoManual[] Recorridos);

public sealed record MensajeManual([MaxLength(10)] string Rol, [MaxLength(2000)] string Texto);
public sealed record PreguntaManual([Required, MinLength(2), MaxLength(500)] string Pregunta, [MaxLength(8)] MensajeManual[]? Historial);
public sealed record FuenteManual(string Capitulo, string Clave, string Titulo, string? Ruta);
public sealed record RespuestaManual(string Respuesta, IReadOnlyList<FuenteManual> Fuentes, bool ConIa);

/// <summary>
/// Manual interactivo: una sola fuente (manual.json) para la pantalla /manual, los recorridos narrados (avatar y voz de
/// Azure, pregrabados en /manual/videos y /manual/audio) y la asistente que responde preguntas. Cada persona ve solo los
/// capítulos y recorridos de lo que sus permisos le dejan hacer. La asistente usa la IA configurada en Integraciones; sin
/// ella, responde con las secciones del manual que mejor coinciden.
/// </summary>
public static class ManualApi
{
    private static readonly Lazy<ContenidoManual> Datos = new(Cargar);
    public static ContenidoManual Contenido => Datos.Value;

    private static ContenidoManual Cargar()
    {
        using var s = typeof(ManualApi).Assembly.GetManifestResourceStream("Sgdi.Api.Manual.manual.json")
            ?? throw new InvalidOperationException("Falta el recurso manual.json.");
        return JsonSerializer.Deserialize<ContenidoManual>(s, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidOperationException("manual.json no es válido.");
    }

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/manual").WithTags("Manual").RequireAuthorization();
        g.MapGet("/", Obtener);
        g.MapPost("/preguntar", Preguntar)
            .RequireRateLimiting("manual");
    }

    // ───────────── Reglas puras (con pruebas) ─────────────

    /// <summary>«a|b»: basta uno de los permisos. Vacío: todos.</summary>
    public static bool Permitido(string? permiso, IReadOnlySet<string> permisos)
        => string.IsNullOrWhiteSpace(permiso) || permiso.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Any(permisos.Contains);

    public static IEnumerable<CapituloManual> Capitulos(IReadOnlySet<string> permisos) => Contenido.Capitulos.Where(c => Permitido(c.Permiso, permisos));
    public static IEnumerable<RecorridoManual> Recorridos(IReadOnlySet<string> permisos) => Contenido.Recorridos.Where(r => Permitido(r.Permiso, permisos));

    public static string SinTildes(string t)
    {
        var n = t.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(n.Length);
        foreach (var c in n)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }

    private static readonly HashSet<string> Vacias =
    [
        "como", "que", "para", "por", "con", "una", "uno", "los", "las", "del", "sus", "mis", "este", "esta", "esto", "puedo", "hago", "hacer",
        "donde", "cuando", "cual", "quien", "hay", "tengo", "quiero", "necesito", "debo", "sistema", "sgdi", "favor", "ayuda", "pasos",
    ];

    public static string[] Palabras(string t)
        => SinTildes(t).Split(Separadores, StringSplitOptions.RemoveEmptyEntries).Where(p => p.Length >= 3 && !Vacias.Contains(p)).Distinct().ToArray();

    private static readonly char[] Separadores = [' ', ',', '.', ';', ':', '¿', '?', '¡', '!', '(', ')', '"', '«', '»', '/', '-', '\n', '\r', '\t'];

    /// <summary>Las secciones que mejor coinciden con la pregunta (título y etiquetas pesan más que los pasos).</summary>
    public static IReadOnlyList<(CapituloManual Capitulo, SeccionManual Seccion)> Buscar(string pregunta, IEnumerable<CapituloManual> capitulos, int cuantas = 4)
    {
        var palabras = Palabras(pregunta);
        if (palabras.Length == 0) return [];
        static bool Tiene(string texto, string p) => texto.Contains(p, StringComparison.Ordinal)
            || p.Length >= 5 && texto.Contains(p[..^1], StringComparison.Ordinal); // plurales simples: «expedientes» ≈ «expediente»
        return capitulos.SelectMany(c => c.Secciones.Select(s =>
            {
                var cabeza = SinTildes($"{s.Titulo} {s.Pregunta}");
                var etiquetas = SinTildes(s.Etiquetas);
                var cuerpo = SinTildes($"{s.Resumen} {string.Join(' ', s.Pasos)} {string.Join(' ', s.Notas ?? [])}");
                var puntos = palabras.Sum(p => (Tiene(cabeza, p) ? 3 : 0) + (Tiene(etiquetas, p) ? 2 : 0) + (Tiene(cuerpo, p) ? 1 : 0));
                return (Capitulo: c, Seccion: s, Puntos: puntos);
            }))
            .Where(x => x.Puntos > 0).OrderByDescending(x => x.Puntos).Take(cuantas).Select(x => (x.Capitulo, x.Seccion)).ToList();
    }

    public static string Texto(CapituloManual c, SeccionManual s)
    {
        var b = new StringBuilder();
        b.AppendLine($"[{s.Clave}] {c.Titulo} › {s.Titulo}");
        b.AppendLine(s.Resumen);
        for (var i = 0; i < s.Pasos.Length; i++) b.AppendLine($"{i + 1}. {s.Pasos[i]}");
        foreach (var n in s.Notas ?? []) b.AppendLine($"Nota: {n}");
        if (s.Ruta is not null) b.AppendLine($"Pantalla: {s.Ruta}");
        return b.ToString();
    }

    // ───────────── Endpoints ─────────────

    private static async Task<IReadOnlySet<string>> PermisosAsync(HttpContext http, ControlAccesoDocumentos acceso, CancellationToken ct)
        => (await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct)).Permisos;

    private static async Task<IResult> Obtener(HttpContext http, ControlAccesoDocumentos acceso, ClienteIa ia, IConfiguration config, CancellationToken ct)
    {
        var permisos = await PermisosAsync(http, acceso, ct);
        var videos = config.GetValue("Manual:Videos", true);
        return Results.Ok(new
        {
            asistente = new { conIa = ia.Configurado },
            capitulos = Capitulos(permisos),
            recorridos = Recorridos(permisos).Select(r => new
            {
                r.Clave, r.Titulo, r.Para, r.Icono,
                lecciones = r.Lecciones.Select(l => new
                {
                    l.Clave, l.Titulo, l.Resumen, l.Guion, l.Secciones, l.Ruta,
                    video = videos ? $"/manual/videos/{r.Clave}-{l.Clave}.mp4" : null,
                    audio = $"/manual/audio/{r.Clave}-{l.Clave}.mp3",
                }),
            }),
        });
    }

    private const string Instrucciones = """
        Eres la asistente del manual de SGDI, un sistema de gestión documental. Respondes en español, tratando de «usted»,
        con tono cordial y claro. Responde SOLO con la información de las SECCIONES DEL MANUAL que vienen en los datos; si no
        alcanzan para responder, dilo con sinceridad y sugiere preguntar a la persona administradora del sistema. No inventes
        pantallas, botones ni reglas. Cuando sean pasos, dalos como lista numerada breve. Si la persona pide algo que no es
        sobre el uso de SGDI, explica amablemente que solo ayudas con el manual. No pidas ni repitas contraseñas, PIN ni claves.
        Devuelve un objeto JSON: {"respuesta": "texto en Markdown simple (negritas y listas)", "secciones": ["clave", ...]}
        con las claves de las secciones que usaste (las que aparecen entre corchetes).
        """;

    private static async Task<IResult> Preguntar(PreguntaManual p, HttpContext http, ControlAccesoDocumentos acceso, ClienteIa ia, IRegistroBitacora bitacora,
        ILogger<RespuestaManual> log, CancellationToken ct)
    {
        var permisos = await PermisosAsync(http, acceso, ct);
        var capitulos = Capitulos(permisos).ToList();
        // La pregunta anterior de la persona ayuda a entender seguimientos como «¿y cómo lo cierro?».
        var anterior = p.Historial?.LastOrDefault(m => m.Rol == "usuario")?.Texto;
        var encontradas = Buscar(p.Pregunta, capitulos);
        if (encontradas.Count == 0 && anterior is not null) encontradas = Buscar($"{anterior} {p.Pregunta}", capitulos);
        var fuentes = encontradas.Select(x => new FuenteManual(x.Capitulo.Titulo, x.Seccion.Clave, x.Seccion.Titulo, x.Seccion.Ruta)).ToList();

        if (ia.Configurado)
        {
            var datos = new StringBuilder("SECCIONES DEL MANUAL\n\n");
            var contexto = encontradas.Count > 0 ? encontradas : capitulos.SelectMany(c => c.Secciones.Take(1).Select(s => (c, s))).ToList();
            foreach (var (c, s) in contexto) datos.AppendLine(Texto(c, s));
            datos.AppendLine("ÍNDICE DE TEMAS DISPONIBLES: " + string.Join("; ", capitulos.SelectMany(c => c.Secciones.Select(s => s.Titulo))));
            foreach (var m in (p.Historial ?? []).TakeLast(6))
                datos.AppendLine($"\n{(m.Rol == "usuario" ? "PERSONA" : "ASISTENTE")} (antes): {Recortar(m.Texto, 600)}");
            datos.AppendLine($"\nPREGUNTA DE LA PERSONA: {p.Pregunta}");
            try
            {
                var j = await ia.JsonAsync(Instrucciones, datos.ToString(), ct, 900);
                var respuesta = j["respuesta"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(respuesta))
                {
                    var usadas = (j["secciones"] as JsonArray)?.Select(x => x?.GetValue<string>()).Where(x => x is not null).ToHashSet() ?? [];
                    var citadas = capitulos.SelectMany(c => c.Secciones.Where(s => usadas.Contains(s.Clave)).Select(s => new FuenteManual(c.Titulo, s.Clave, s.Titulo, s.Ruta))).ToList();
                    await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "ia.manual",
                        Descripcion: $"Pregunta al manual con IA ({p.Pregunta.Length} caracteres).", Detalle: new { modelo = ia.ModeloChat, secciones = usadas }), ct);
                    return Results.Ok(new RespuestaManual(respuesta.Trim(), citadas.Count > 0 ? citadas : fuentes, true));
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or TaskCanceledException)
            {
                // Si la IA falla, la persona igual recibe las secciones del manual.
                log.LogWarning("La asistente del manual no pudo usar la IA: {Error}", ex.Message);
            }
        }
        return Results.Ok(new RespuestaManual(SinIa(encontradas), fuentes, false));
    }

    /// <summary>Respuesta sin IA: la sección que mejor coincide, con sus pasos, y las demás como «vea también».</summary>
    public static string SinIa(IReadOnlyList<(CapituloManual Capitulo, SeccionManual Seccion)> encontradas)
    {
        if (encontradas.Count == 0)
            return "No encontré ese tema en el manual. Pruebe con otras palabras (por ejemplo, «registrar documento», «firmar» o «expediente») o revise los capítulos.";
        var (c, s) = encontradas[0];
        var b = new StringBuilder($"**{s.Titulo}** ({c.Titulo})\n\n{s.Resumen}\n\n");
        for (var i = 0; i < s.Pasos.Length; i++) b.AppendLine($"{i + 1}. {s.Pasos[i]}");
        if (encontradas.Count > 1) b.Append("\nVea también: ").Append(string.Join(", ", encontradas.Skip(1).Select(x => $"«{x.Seccion.Titulo}»"))).Append('.');
        return b.ToString().Trim();
    }

    private static string Recortar(string t, int max) => t.Length <= max ? t : t[..max];
}
