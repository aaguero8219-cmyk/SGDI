using System.Globalization;
using System.Net;
using System.Net.Mail;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.FirmaDigital;
using Sgdi.Infraestructura.Notificaciones;
using Sgdi.Infraestructura.Oficina;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Api.Funciones;

/// <summary>
/// Plantillas «de formulario»: datos propios de cada tipo documental, armado del documento (plantilla de Word + datos +
/// cuerpo con formato) y envío a los destinos una vez firmado.
/// </summary>
public static partial class RedaccionFormulario
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static readonly string[] TiposCampo = ["Texto", "TextoLargo", "Fecha", "Numero", "Lista"];
    /// <summary>Variables del sistema que un dato propio no puede ocupar.</summary>
    private static readonly HashSet<string> Reservadas =
        [.. VariablesPlantilla.Disponibles.Select(v => v.Nombre), CuerpoHtml.Variable, DocumentoWord.VariableFirma];
    public const int MaximoHtml = 2_000_000;

    [GeneratedRegex(@"^[a-z][a-z_]{1,39}$")]
    private static partial Regex ClaveValida();

    public static List<T> Lista<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, Json) ?? []; } catch (JsonException) { return []; }
    }

    public static Dictionary<string, string?> Valores(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, string?>>(json, Json) ?? []; } catch (JsonException) { return []; }
    }

    public static string? AJson<T>(T? valor) => valor is null ? null : JsonSerializer.Serialize(valor, Json);

    /// <summary>Revisa los datos que define la plantilla: clave única con letras minúsculas y guion bajo, tipo conocido, opciones en las listas.</summary>
    public static IResult? ValidarDefinicion(IReadOnlyList<CampoPlantilla>? campos)
    {
        if (campos is null || campos.Count == 0) return null;
        if (campos.Count > 30) return Respuestas.Validacion("campos", "Una plantilla admite hasta 30 datos.");
        var vistas = new HashSet<string>();
        foreach (var c in campos)
        {
            if (string.IsNullOrWhiteSpace(c.Etiqueta) || c.Etiqueta.Length > 80) return Respuestas.Validacion("campos", "Cada dato necesita un nombre de hasta 80 caracteres.");
            if (!ClaveValida().IsMatch(c.Clave ?? "")) return Respuestas.Validacion("campos", $"«{c.Etiqueta}»: la variable debe tener solo letras minúsculas sin tildes y guion bajo (2 a 40).");
            if (Reservadas.Contains(c.Clave!)) return Respuestas.Validacion("campos", $"«{{{{{c.Clave}}}}}» la usa el sistema; elija otro nombre de variable.");
            if (!vistas.Add(c.Clave!)) return Respuestas.Validacion("campos", $"La variable «{{{{{c.Clave}}}}}» está repetida.");
            if (!TiposCampo.Contains(c.Tipo)) return Respuestas.Validacion("campos", $"«{c.Etiqueta}»: tipo de dato no válido.");
            if (c.Tipo == "Lista" && (c.Opciones is null || c.Opciones.Count(o => !string.IsNullOrWhiteSpace(o)) < 2))
                return Respuestas.Validacion("campos", $"«{c.Etiqueta}»: una lista necesita al menos dos opciones.");
            if (c.Opciones is { Count: > 50 } || c.Opciones?.Any(o => o.Length > 200) == true) return Respuestas.Validacion("campos", $"«{c.Etiqueta}»: hasta 50 opciones de 200 caracteres.");
            if (c.Ayuda is { Length: > 300 }) return Respuestas.Validacion("campos", $"«{c.Etiqueta}»: la ayuda admite hasta 300 caracteres.");
        }
        return null;
    }

    /// <summary>
    /// Datos que se piden al redactar: primero los del tipo documental (los mismos del registro, que quedan para buscar) y luego los
    /// propios de la plantilla que no repiten una variable del tipo.
    /// </summary>
    public static List<CampoPlantilla> Unir(IReadOnlyList<CampoTipoDocumental> delTipo, IReadOnlyList<CampoPlantilla> propios)
    {
        var r = delTipo.Where(c => c.Activo && !Reservadas.Contains(c.Clave)).Select(DelTipo).ToList();
        var claves = r.Select(c => c.Clave).ToHashSet(StringComparer.OrdinalIgnoreCase);
        r.AddRange(propios.Where(c => claves.Add(c.Clave)));
        return r;
    }

    /// <summary>Un campo del tipo documental como dato del formulario (sí/no se ofrece como lista de dos opciones).</summary>
    public static CampoPlantilla DelTipo(CampoTipoDocumental c) => c.Tipo switch
    {
        TipoCampoDocumental.Numero => new(c.Clave, c.Etiqueta, "Numero", c.Obligatorio, c.Ayuda),
        TipoCampoDocumental.Fecha => new(c.Clave, c.Etiqueta, "Fecha", c.Obligatorio, c.Ayuda),
        TipoCampoDocumental.Lista => new(c.Clave, c.Etiqueta, "Lista", c.Obligatorio, c.Ayuda, MetadatosApi.Opciones(c.Opciones)),
        TipoCampoDocumental.SiNo => new(c.Clave, c.Etiqueta, "Lista", c.Obligatorio, c.Ayuda, ["Sí", "No"]),
        _ => new(c.Clave, c.Etiqueta, "Texto", c.Obligatorio, c.Ayuda),
    };

    /// <summary>Los datos de un borrador: los del tipo documental y los propios de su plantilla.</summary>
    public static async Task<List<CampoPlantilla>> CamposDeAsync(Borrador b, SgdiDbContext db, CancellationToken ct)
    {
        var propios = b.PlantillaId is { } pid ? Lista<CampoPlantilla>(await db.Plantillas.Where(p => p.Id == pid).Select(p => p.Campos).FirstOrDefaultAsync(ct)) : [];
        return Unir(await MetadatosApi.CamposAsync(db, b.TipoDocumental, ct), propios);
    }

    public static List<CampoPlantilla> Normalizar(IReadOnlyList<CampoPlantilla>? campos) => campos is null ? [] : [.. campos.Select(c => c with
    {
        Etiqueta = c.Etiqueta.Trim(), Clave = c.Clave.Trim(), Ayuda = string.IsNullOrWhiteSpace(c.Ayuda) ? null : c.Ayuda.Trim(),
        Opciones = c.Tipo == "Lista" ? [.. (c.Opciones ?? []).Select(o => o.Trim()).Where(o => o.Length > 0).Distinct()] : null,
    })];

    /// <summary>Valores de los datos: solo los que define la plantilla, con el formato de su tipo. Lo vacío se permite en el borrador.</summary>
    public static (Dictionary<string, string?> Valores, IResult? Error) ValidarValores(IReadOnlyList<CampoPlantilla> defs, IReadOnlyDictionary<string, string?>? valores)
    {
        var r = new Dictionary<string, string?>();
        foreach (var c in defs)
        {
            var v = valores is not null && valores.TryGetValue(c.Clave, out var x) ? x?.Trim() : null;
            if (string.IsNullOrEmpty(v)) { r[c.Clave] = null; continue; }
            var error = c.Tipo switch
            {
                "Texto" when v.Length > 500 => "admite hasta 500 caracteres",
                "TextoLargo" when v.Length > 4000 => "admite hasta 4000 caracteres",
                "Fecha" when !DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) => "no es una fecha válida",
                "Numero" when !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _) => "no es un número válido",
                "Lista" when c.Opciones?.Contains(v) != true => "no es una de las opciones",
                _ => null,
            };
            if (error is not null) return (r, Respuestas.Validacion($"campos.{c.Clave}", $"{c.Etiqueta}: {error}."));
            r[c.Clave] = v;
        }
        return (r, null);
    }

    /// <summary>Lo que falta para enviar a revisión o emitir: datos obligatorios vacíos y el cuerpo.</summary>
    public static List<string> Faltantes(IReadOnlyList<CampoPlantilla> defs, IReadOnlyDictionary<string, string?> valores, string? cuerpoTexto, string? titulo = null)
    {
        var r = new List<string>();
        if (titulo is not null && string.IsNullOrWhiteSpace(titulo)) r.Add("Título o asunto");
        r.AddRange(defs.Where(c => c.Obligatorio && (!valores.TryGetValue(c.Clave, out var v) || string.IsNullOrWhiteSpace(v))).Select(c => c.Etiqueta));
        if (string.IsNullOrWhiteSpace(cuerpoTexto)) r.Add("Cuerpo del documento");
        return r;
    }

    /// <summary>Cómo se ve el valor en el documento: la fecha en letras, el número con separadores.</summary>
    public static string Visible(CampoPlantilla c, string v) => c.Tipo switch
    {
        "Fecha" when DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            => f.ToString("d 'de' MMMM 'de' yyyy", new CultureInfo("es-CR")),
        "Numero" when decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) => n.ToString("#,##0.##", new CultureInfo("es-CR")),
        _ => v,
    };

    /// <summary>Cuerpo de texto de una plantilla de formulario sin documento de Word: los datos y el lugar del cuerpo.</summary>
    public static string CuerpoBase(IReadOnlyList<CampoPlantilla> campos)
        => string.Concat(campos.Select(c => $"**{c.Etiqueta}:** {{{{{c.Clave}}}}}\n\n")) + "{{" + CuerpoHtml.Variable + "}}";

    /// <summary>
    /// Arma el .docx: la plantilla (copiada al crear el borrador), sin las líneas de datos opcionales vacíos, con los
    /// datos y variables completados y el cuerpo con formato en su lugar. <paramref name="extra"/> lleva lo de la emisión.
    /// </summary>
    public static async Task<byte[]> ArmarAsync(Borrador b, IReadOnlyList<CampoPlantilla> defs, Dictionary<string, string?> variables,
        IReadOnlyDictionary<string, string?>? extra, ServicioAlmacenamiento almacenamiento, CancellationToken ct)
    {
        var valores = Valores(b.Campos);
        var vacias = defs.Where(c => string.IsNullOrWhiteSpace(valores.GetValueOrDefault(c.Clave))).Select(c => c.Clave).ToList();
        if (string.IsNullOrWhiteSpace(b.Destinatario)) vacias.Add("destinatario");
        if (string.IsNullOrWhiteSpace(b.Asunto)) vacias.Add("asunto");
        var original = await almacenamiento.LeerArchivoAsync(b.Docx!, ct);
        // Datos llenados que el diseño no ubica: van solos al inicio del cuerpo, para que no se pierdan del documento.
        var enDiseno = DocumentoWord.Variables(original).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sueltos = SinUbicar(defs, valores, enDiseno);
        var docx = DocumentoWord.QuitarLineasVacias(original, vacias);
        var todo = new Dictionary<string, string?>(variables);
        foreach (var c in defs) todo[c.Clave] = valores.GetValueOrDefault(c.Clave) is { Length: > 0 } v ? Visible(c, v) : "";
        // Los destinatarios llegan ya en bloques (nombre, abajo el área) en las variables; si no, el texto tal cual.
        todo["destinatario"] = variables.GetValueOrDefault("destinatario") ?? b.Destinatario ?? "";
        todo["asunto"] = b.Asunto ?? "";
        if (extra is not null) foreach (var (k, v) in extra) todo[k] = v;
        docx = DocumentoWord.Aplicar(docx, todo);
        // El cuerpo va al final: lo que la persona escribió nunca se toma como variable.
        return b.CuerpoWord is { } cw
            ? CuerpoWord.Insertar(docx, await almacenamiento.LeerArchivoAsync(cw, ct))
            : CuerpoHtml.Insertar(docx, sueltos + b.CuerpoHtml);
    }

    /// <summary>Párrafos «Dato: valor» de los datos con valor cuya variable no está en el diseño de la plantilla.</summary>
    public static string SinUbicar(IReadOnlyList<CampoPlantilla> defs, IReadOnlyDictionary<string, string?> valores, IReadOnlySet<string> enDiseno)
        => string.Concat(defs.Where(c => !enDiseno.Contains(c.Clave) && valores.GetValueOrDefault(c.Clave) is { Length: > 0 })
            .Select(c => $"<p><strong>{WebUtility.HtmlEncode(c.Etiqueta)}:</strong> {WebUtility.HtmlEncode(Visible(c, valores[c.Clave]!))}</p>"));

    /// <summary>Texto para el PDF sin editor de oficina: los datos y el cuerpo.</summary>
    public static string TextoPlano(Borrador b, IReadOnlyList<CampoPlantilla> defs)
    {
        var valores = Valores(b.Campos);
        var lineas = defs.Where(c => valores.GetValueOrDefault(c.Clave) is { Length: > 0 })
            .Select(c => $"**{c.Etiqueta}:** {Visible(c, valores[c.Clave]!)}").ToList();
        return (lineas.Count > 0 ? string.Join("\n", lineas) + "\n\n" : "") + (b.CuerpoWord is not null ? b.Cuerpo : CuerpoHtml.Texto(b.CuerpoHtml));
    }

    public static IResult? ValidarEnvio(IReadOnlyList<DestinoEnvio>? destinos, IReadOnlyList<CorreoEnvio>? correos, string nivelAcceso)
    {
        if (destinos is { Count: > 50 }) return Respuestas.Validacion("destinos", "Hasta 50 destinos internos.");
        if (destinos?.Any(d => d.Tipo is not ("Tramite" or "Copia")) == true) return Respuestas.Validacion("destinos", "Tipo de envío no válido.");
        if (destinos?.Any(d => d.Instruccion is { Length: > 1000 }) == true) return Respuestas.Validacion("destinos", "La instrucción admite hasta 1000 caracteres.");
        if (destinos?.GroupBy(d => (d.UnidadId, d.UsuarioId)).Any(g => g.Count() > 1) == true) return Respuestas.Validacion("destinos", "Hay destinos repetidos.");
        if (correos is { Count: > 30 }) return Respuestas.Validacion("correos", "Hasta 30 destinatarios por correo.");
        foreach (var c in correos ?? [])
            if (string.IsNullOrWhiteSpace(c.Nombre) || c.Nombre.Length > 200 || !MailAddress.TryCreate(c.Correo?.Trim(), out var m) || m.Address != c.Correo!.Trim())
                return Respuestas.Validacion("correos", $"Revise el destinatario «{c.Nombre}» <{c.Correo}>.");
        if (correos is { Count: > 0 } && nivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido)
            return Respuestas.Validacion("correos", "Un documento confidencial o restringido no se envía por correo: distribúyalo dentro del sistema.");
        return null;
    }

    /// <summary>Remitentes del borrador, en orden: los elegidos o, en los de antes, quien firma (o el autor).</summary>
    public static List<Guid> RemitentesDe(Borrador b)
    {
        var lista = Lista<Guid>(b.Remitentes);
        return lista.Count > 0 ? lista : [b.FirmanteId ?? b.AutorId];
    }

    /// <summary>De los remitentes, quiénes ya firmaron digitalmente el documento (agente, firma remota o RÚBRICA).</summary>
    public static async Task<List<Guid>> FirmaronDigitalAsync(SgdiDbContext db, Guid documentoId, IReadOnlyList<Guid> remitentes, CancellationToken ct)
    {
        var ids = await db.Usuarios.AsNoTracking().Where(u => remitentes.Contains(u.Id)).Select(u => new { u.Id, u.Identificacion }).ToListAsync(ct);
        var firmaron = new List<Guid>();
        foreach (var r in remitentes)
            if (await FirmasPrevias.YaFirmoAsync(db, documentoId, r, ids.FirstOrDefault(x => x.Id == r)?.Identificacion, ct) || await FirmoSuplenteAsync(db, documentoId, r, ct)) firmaron.Add(r);
        return firmaron;
    }

    /// <summary>¿Lo firmó digitalmente, durante su suplencia con firma, quien suplía al remitente?</summary>
    private static async Task<bool> FirmoSuplenteAsync(SgdiDbContext db, Guid documentoId, Guid titular, CancellationToken ct)
    {
        var delegaciones = await db.Delegaciones.AsNoTracking().Where(d => d.TitularId == titular && d.Firma).Select(d => new { d.SuplenteId, d.Desde, d.Hasta, d.RevocadaEn }).ToListAsync(ct);
        if (delegaciones.Count == 0) return false;
        var suplentes = delegaciones.Select(d => d.SuplenteId).Distinct().ToList();
        var firmas = (await db.FirmasCertificadas.AsNoTracking().Where(f => f.DocumentoId == documentoId && suplentes.Contains(f.FirmanteId)).Select(f => new { Quien = f.FirmanteId, En = f.FirmadoEn }).ToListAsync(ct))
            .Concat(await db.FirmasRubrica.AsNoTracking().Where(f => f.DocumentoId == documentoId && suplentes.Contains(f.UsuarioId) && f.Estado == EstadoFirmaRubrica.Completada)
                .Select(f => new { Quien = f.UsuarioId, En = f.ResueltaEn ?? f.CreadoEn }).ToListAsync(ct));
        // Cuenta solo si firmó mientras la suplencia con firma estaba vigente.
        return firmas.Any(f => delegaciones.Any(d => d.SuplenteId == f.Quien && (d.RevocadaEn == null || d.RevocadaEn > f.En)
            && d.Desde <= Suplencias.Dia(f.En) && Suplencias.Dia(f.En) <= d.Hasta));
    }

    /// <summary>¿Lo firmaron digitalmente todos sus remitentes? Hasta entonces no sale a sus destinos.</summary>
    public static async Task<bool> FirmadoPorTodosAsync(SgdiDbContext db, Borrador b, Guid documentoId, CancellationToken ct)
    {
        var remitentes = RemitentesDe(b);
        return (await FirmaronDigitalAsync(db, documentoId, remitentes, ct)).Count == remitentes.Count;
    }

    /// <summary>
    /// Cuerpo inicial (HTML) desde una plantilla de texto completo: su texto con las variables completadas, sin las líneas
    /// del encabezado (consecutivo, fecha, remitente, destinatario, asunto), que ya las pone el documento.
    /// </summary>
    public static string CuerpoDesdeModelo(string modelo, IReadOnlyDictionary<string, string?> variables)
    {
        string[] encabezado = ["consecutivo", "numero", "fecha", "fecha_emision", "lugar", "remitente", "destinatario", "asunto", "codigo_registro"];
        var lineas = modelo.Replace("\r\n", "\n").Split('\n')
            .Where(l => !encabezado.Any(v => l.Contains("{{" + v + "}}", StringComparison.OrdinalIgnoreCase)));
        var texto = VariablesPlantilla.Aplicar(string.Join("\n", lineas), variables.ToDictionary()).Trim();
        var html = new System.Text.StringBuilder();
        foreach (var parrafo in System.Text.RegularExpressions.Regex.Split(texto, @"\n\s*\n").Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var filas = parrafo.Split('\n').Select(f => f.TrimEnd()).ToList();
            if (filas.All(f => f.StartsWith("- ")))
                html.Append("<ul>").Append(string.Concat(filas.Select(f => $"<li>{Negritas(f[2..])}</li>"))).Append("</ul>");
            else
                html.Append("<p>").Append(string.Join("<br>", filas.Select(Negritas))).Append("</p>");
        }
        return CuerpoHtml.Depurar(html.ToString());

        // Solo se escapan los caracteres de HTML: las tildes y la ñ quedan tal cual, como las deja el editor.
        static string Negritas(string t) => System.Text.RegularExpressions.Regex.Replace(
            t.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;"), @"\*\*(.+?)\*\*", "<strong>$1</strong>");
    }

    /// <summary>¿El documento ya tiene una firma digital certificada (con el agente o con RÚBRICA)?</summary>
    public static async Task<bool> FirmadoDigitalmenteAsync(SgdiDbContext db, Guid documentoId, CancellationToken ct)
        => await db.FirmasCertificadas.AnyAsync(f => f.DocumentoId == documentoId, ct)
           || await db.FirmasRubrica.AnyAsync(f => f.DocumentoId == documentoId && f.Estado == EstadoFirmaRubrica.Completada, ct);

    /// <summary>
    /// Firma en orden: el primer remitente que todavía no firmó (null si ya firmaron todos o el documento no exige orden).
    /// Quien no es remitente (por ejemplo, alguien que suple) no queda sujeto al orden.
    /// </summary>
    public static async Task<(Borrador? Borrador, Guid? Siguiente)> TurnoAsync(SgdiDbContext db, Guid documentoId, CancellationToken ct)
    {
        var b = await db.Borradores.AsNoTracking().Where(x => x.DocumentoId == documentoId && x.FirmaEnOrden).FirstOrDefaultAsync(ct);
        if (b is null) return (null, null);
        var remitentes = RemitentesDe(b);
        var firmaron = await FirmaronDigitalAsync(db, documentoId, remitentes, ct);
        return (b, remitentes.Cast<Guid?>().FirstOrDefault(r => !firmaron.Contains(r!.Value)));
    }

    /// <summary>409 si el documento se firma en orden y a esta persona todavía no le toca; null si puede firmar.</summary>
    public static async Task<IResult?> ValidarTurnoAsync(SgdiDbContext db, Guid documentoId, Guid yo, CancellationToken ct)
    {
        var (b, siguiente) = await TurnoAsync(db, documentoId, ct);
        if (b is null || siguiente is not { } s || s == yo || !RemitentesDe(b).Contains(yo)) return null;
        var nombre = await db.Usuarios.AsNoTracking().Where(u => u.Id == s).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "otra persona";
        return Respuestas.Error($"Este documento se firma en orden: antes debe firmarlo {nombre}. Le llegará un aviso cuando sea su turno.", 409);
    }

    /// <summary>Al completarse una firma digital: aprueba el acta de un órgano si corresponde y, si el documento salió de un borrador con envío pendiente, lo envía.</summary>
    public static async Task TrasFirmaAsync(Guid documentoId, IServiceProvider sp, CancellationToken ct)
    {
        // Si es el acta de una sesión de un órgano colegiado, puede dar firmeza a sus acuerdos.
        try { await sp.GetRequiredService<Acuerdos.ServicioAcuerdos>().ActaFirmadaAsync(documentoId, ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("Sgdi.Acuerdos").LogError(ex, "No se pudo revisar el acta {Documento} después de la firma.", documentoId);
        }
        try
        {
            var db = sp.GetRequiredService<SgdiDbContext>();
            // Firma en orden: se avisa a quien le toca ahora.
            if (await TurnoAsync(db, documentoId, ct) is ({ } bo, { } siguiente))
            {
                var codigo = await db.Documentos.AsNoTracking().Where(d => d.Id == documentoId).Select(d => d.NumeroOficial ?? d.Codigo).FirstAsync(ct);
                await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([siguiente], new Aviso("borrador.firma", $"Su turno de firmar: {codigo}",
                    $"«{bo.Titulo}» se firma en orden y ya firmaron quienes iban antes que usted.", $"/redactar/{bo.Id}"), null, ct);
            }
            await CerrarAvisosFirmaAsync(db, documentoId, ct);
            var b = await db.Borradores.AsNoTracking().Where(x => x.DocumentoId == documentoId && x.CuerpoHtml != null && x.EnviadoDestinosEn == null).FirstOrDefaultAsync(ct);
            // Con varios remitentes, sale cuando firma el último.
            if (b is null || !await FirmadoPorTodosAsync(db, b, documentoId, ct)) return;
            await DespacharAsync(b.Id, b.FirmanteId ?? b.AutorId, sp, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sp.GetRequiredService<ILoggerFactory>().CreateLogger("Sgdi.Redaccion").LogError(ex, "No se pudo enviar el documento {Documento} después de la firma.", documentoId);
        }
    }

    /// <summary>Los avisos «falta su firma» de quienes ya firmaron quedan leídos: el pendiente está resuelto.</summary>
    public static async Task CerrarAvisosFirmaAsync(SgdiDbContext db, Guid documentoId, CancellationToken ct)
    {
        var b = await db.Borradores.AsNoTracking().Where(x => x.DocumentoId == documentoId).FirstOrDefaultAsync(ct);
        if (b is null) return;
        var firmaron = await FirmaronDigitalAsync(db, documentoId, RemitentesDe(b), ct);
        if (firmaron.Count == 0) return;
        var enlace = $"/redactar/{b.Id}";
        var ahora = DateTimeOffset.UtcNow;
        foreach (var n in await db.Notificaciones.Where(n => n.Tipo == "borrador.firma" && n.Enlace == enlace && !n.Leida && firmaron.Contains(n.UsuarioId)).ToListAsync(ct))
        { n.Leida = true; n.LeidaEn = ahora; }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Envía el documento emitido a sus destinos: distribución interna (bandeja de la unidad o de la persona) y correo
    /// con el PDF firmado a los externos. Lo que ya salió bien no se repite; lo que falló se reintenta.
    /// </summary>
    public static async Task<(List<ResultadoEnvio> Resultados, string? Error)> DespacharAsync(Guid borradorId, Guid actor, IServiceProvider sp, CancellationToken ct)
    {
        var db = sp.GetRequiredService<SgdiDbContext>();
        var reloj = sp.GetRequiredService<TimeProvider>();
        var b = await db.Borradores.FirstOrDefaultAsync(x => x.Id == borradorId, ct);
        if (b is null || b.DocumentoId is not { } docId || b.Estado != EstadoBorrador.Emitido) return ([], "El documento todavía no se ha emitido.");
        if (b.RequiereFirma && !await FirmadoPorTodosAsync(db, b, docId, ct)) return ([], "Falta la firma digital de los remitentes: se envía cuando todos lo hayan firmado.");
        var doc = await db.Documentos.AsNoTracking().Where(d => d.Id == docId).Select(d => new { d.Codigo, d.NumeroOficial, d.Titulo, d.NivelAcceso, d.Estado }).FirstAsync(ct);
        if (doc.Estado != EstadoDocumento.Registrado) return ([], "El documento ya no está vigente.");
        var numeroDoc = doc.NumeroOficial ?? doc.Codigo;
        var reservado = doc.NivelAcceso is NivelesAcceso.Confidencial or NivelesAcceso.Restringido;

        await SumarDestinatariosAsync(db, b, ct);

        // PDF firmado y textos del correo: se preparan una sola vez, solo si hay a quién enviarlo.
        var proveedor = sp.GetRequiredService<IProveedorCorreo>();
        (AdjuntoCorreo Adjunto, string Empresa, string Verificar)? anexo = null;
        async Task<(AdjuntoCorreo Adjunto, string Empresa, string Verificar)> AnexoAsync()
        {
            if (anexo is { } listo) return listo;
            var v = await db.Versiones.AsNoTracking().Where(x => x.DocumentoId == docId && x.DestruidaEn == null).OrderByDescending(x => x.Numero).FirstAsync(ct);
            var adj = new AdjuntoCorreo(v.NombreArchivo, v.TipoContenido, await sp.GetRequiredService<VersionesFirmadas>().LeerAsync(v, ct));
            var parametros = sp.GetRequiredService<IServicioParametros>();
            var emp = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "SGDI";
            var url = await parametros.TextoAsync(ClavesParametro.UrlVerificacion, ct);
            var ver = string.IsNullOrWhiteSpace(url) ? "Puede comprobar su autenticidad con el código de verificación que trae al pie."
                : $"Puede comprobar su autenticidad en {url.TrimEnd('/')}/verificar con el código de verificación que trae al pie.";
            anexo = (adj, emp, ver);
            return anexo.Value;
        }

        var previos = Lista<ResultadoEnvio>(b.Envio);
        var hechos = previos.Where(r => r.Ok).Select(r => r.Clave).ToHashSet();
        var nuevos = new List<ResultadoEnvio>();
        var ahora = reloj.GetUtcNow();

        // Internos: distribución a la bandeja de la unidad o de la persona.
        var destinos = Lista<DestinoEnvio>(b.Destinos).Where(d => !hechos.Contains(ClaveInterna(d))).ToList();
        var distribuidas = new List<Dominio.Archivo.Distribucion>();
        if (destinos.Count > 0)
        {
            var unidades = destinos.Select(d => d.UnidadId).ToArray();
            var usuarios = destinos.Where(d => d.UsuarioId is not null).Select(d => d.UsuarioId!.Value).ToArray();
            var u1 = await db.Unidades.AsNoTracking().Where(u => unidades.Contains(u.Id)).Select(u => new { u.Id, u.Nombre, u.Activa }).ToListAsync(ct);
            var p1 = await db.Usuarios.AsNoTracking().Where(u => usuarios.Contains(u.Id)).Select(u => new { u.Id, u.NombreCompleto, u.Correo, u.UnidadId, u.Activo }).ToListAsync(ct);
            var ya = await db.Distribuciones.AsNoTracking().Where(x => x.DocumentoId == docId && x.Estado != EstadoDistribucion.Devuelta)
                .Select(x => new { x.UnidadDestinoId, x.UsuarioDestinoId }).ToListAsync(ct);
            foreach (var d in destinos)
            {
                var unidad = u1.FirstOrDefault(u => u.Id == d.UnidadId);
                var persona = d.UsuarioId is { } uid ? p1.FirstOrDefault(p => p.Id == uid) : null;
                var nombre = persona is not null ? $"{persona.NombreCompleto} ({unidad?.Nombre})" : unidad?.Nombre ?? "Unidad";
                string? error = unidad is not { Activa: true } ? "La unidad no existe o está inactiva."
                    : d.UsuarioId is not null && persona is not { Activo: true } ? "La persona no existe o está inactiva."
                    : persona is not null && persona.UnidadId != d.UnidadId ? "La persona ya no pertenece a esa unidad." : null;
                if (error is null && !ya.Any(y => y.UnidadDestinoId == d.UnidadId && y.UsuarioDestinoId == d.UsuarioId))
                {
                    var tipo = d.Tipo == "Tramite" ? TipoDistribucion.Tramite : TipoDistribucion.Copia;
                    distribuidas.Add(new Dominio.Archivo.Distribucion
                    {
                        DocumentoId = docId, UnidadDestinoId = d.UnidadId, UsuarioDestinoId = d.UsuarioId, Tipo = tipo, Instruccion = d.Instruccion?.Trim(), EnviadoPor = actor,
                    });
                }
                nuevos.Add(new ResultadoEnvio(ClaveInterna(d), nombre, "Interno", error is null, error ?? (d.Tipo == "Tramite" ? "Para trámite" : "Copia para conocimiento"), ahora));
            }
            db.Distribuciones.AddRange(distribuidas);
            await db.SaveChangesAsync(ct);
            var avisos = sp.GetRequiredService<ServicioNotificaciones>();
            var etiqueta = reservado ? numeroDoc : $"{numeroDoc} «{doc.Titulo}»";
            foreach (var n in distribuidas)
                await avisos.ADestinoAsync(n.UnidadDestinoId, n.UsuarioDestinoId, AvisosBandeja.Recibida(etiqueta, n.Tipo, n.Instruccion, n.FechaLimite, null), actor, ct);
        }

        // Correo directo a cada persona destinataria: con el PDF adjunto, o solo el aviso si el documento es confidencial o restringido.
            // Sin servidor de correo, la persona lo recibe igual en su bandeja y no se cuenta como envío pendiente.
        var aPersonas = Lista<DestinoEnvio>(b.Destinos).Where(d => d.UsuarioId is not null && !hechos.Contains($"correo-interno:{d.UsuarioId}")
            && (hechos.Contains(ClaveInterna(d)) || nuevos.Any(r => r.Clave == ClaveInterna(d) && r.Ok))).DistinctBy(d => d.UsuarioId).ToList();
        if (proveedor.Configurado && aPersonas.Count > 0)
        {
            var ids = aPersonas.Select(d => d.UsuarioId!.Value).ToArray();
            var gente = await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id) && u.Activo).Select(u => new { u.Id, u.NombreCompleto, u.Correo }).ToListAsync(ct);
            foreach (var d in aPersonas)
                {
                    var persona = gente.FirstOrDefault(p => p.Id == d.UsuarioId);
                    var clave = $"correo-interno:{d.UsuarioId}";
                    if (persona is null || string.IsNullOrWhiteSpace(persona.Correo)) continue;
                    string? error = null;
                    try
                    {
                        var (adjunto, empresa, verificar) = await AnexoAsync();
                        string E(string s) => WebUtility.HtmlEncode(s);
                        var tramite = d.Tipo == "Tramite" ? "para su trámite" : "para su conocimiento";
                        var html = reservado
                            ? $"<p>Estimado(a) {E(persona.NombreCompleto)}:</p><p>Se le remitió {tramite} el documento <b>{E(numeroDoc)}</b>. Por su nivel de acceso no se adjunta: " +
                              $"consúltelo en su bandeja del sistema.</p><p>Atentamente,<br>{E(empresa)}</p>"
                            : $"<p>Estimado(a) {E(persona.NombreCompleto)}:</p><p>Se le remite {tramite} el documento <b>{E(numeroDoc)}</b> «{E(doc.Titulo)}»" +
                              $"{(b.RequiereFirma ? ", firmado digitalmente" : "")}. Lo encontrará adjunto en PDF y también en su bandeja del sistema.</p>" +
                              $"{(d.Instruccion is { Length: > 0 } ins ? $"<p>Instrucción: {E(ins)}</p>" : "")}<p>{E(verificar)}</p><p>Atentamente,<br>{E(empresa)}</p>";
                        var texto = reservado
                            ? $"Estimado(a) {persona.NombreCompleto}:\n\nSe le remitió {tramite} el documento {numeroDoc}. Por su nivel de acceso no se adjunta: consúltelo en su bandeja del sistema.\n\nAtentamente,\n{empresa}"
                            : $"Estimado(a) {persona.NombreCompleto}:\n\nSe le remite {tramite} el documento {numeroDoc} «{doc.Titulo}»{(b.RequiereFirma ? ", firmado digitalmente" : "")}. " +
                              $"Lo encontrará adjunto en PDF y también en su bandeja del sistema.\n\n{verificar}\n\nAtentamente,\n{empresa}";
                        await proveedor.EnviarAsync(new MensajeCorreo(persona.Correo.Trim(), persona.NombreCompleto, reservado ? $"{numeroDoc}: documento remitido" : $"{numeroDoc}: {doc.Titulo}",
                            html, texto, reservado ? [] : [adjunto], IdExterno: IdEnvio(docId, clave), Etiquetas: ["sgdi", "documento.envio"]), empresa, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        error = $"No se pudo enviar el correo: {ex.Message}";
                    }
                    nuevos.Add(new ResultadoEnvio(clave, $"{persona.NombreCompleto} <{persona.Correo}>", "Correo", error is null,
                        error ?? (reservado ? "Aviso por correo (sin adjunto por su nivel de acceso)" : "Enviado por correo con el PDF adjunto"), ahora));
                }
        }

        // Externos: correo con el PDF firmado.
        var correos = Lista<CorreoEnvio>(b.Correos).Where(c => !hechos.Contains(ClaveCorreo(c))).ToList();
        if (correos.Count > 0)
        {
            string? motivo = reservado ? "Un documento confidencial o restringido no se envía por correo."
                : !proveedor.Configurado ? "El servicio de correo no está configurado (Correo:InnovaSoft o Correo:Smtp)." : null;
            foreach (var c in correos)
            {
                string? error = motivo;
                if (error is null)
                {
                    try
                    {
                        var (adjunto, empresa, verificar) = await AnexoAsync();
                        string E(string s) => WebUtility.HtmlEncode(s);
                        var html = $"<p>Estimado(a) {E(c.Nombre)}:</p><p>Se le remite el documento <b>{E(numeroDoc)}</b> «{E(doc.Titulo)}»" +
                                   $"{(b.RequiereFirma ? ", firmado digitalmente" : "")}. Lo encontrará adjunto en PDF.</p><p>{E(verificar)}</p><p>Atentamente,<br>{E(empresa)}</p>";
                        var texto = $"Estimado(a) {c.Nombre}:\n\nSe le remite el documento {numeroDoc} «{doc.Titulo}»{(b.RequiereFirma ? ", firmado digitalmente" : "")}. " +
                                    $"Lo encontrará adjunto en PDF.\n\n{verificar}\n\nAtentamente,\n{empresa}";
                        await proveedor.EnviarAsync(new MensajeCorreo(c.Correo.Trim(), c.Nombre.Trim(), $"{numeroDoc}: {doc.Titulo}", html, texto, [adjunto],
                            IdExterno: IdEnvio(docId, ClaveCorreo(c)), Etiquetas: ["sgdi", "documento.envio"]), empresa, ct);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        error = $"No se pudo enviar: {ex.Message}";
                    }
                }
                nuevos.Add(new ResultadoEnvio(ClaveCorreo(c), $"{c.Nombre} <{c.Correo}>", "Correo", error is null, error ?? "Enviado con el PDF adjunto", ahora));
            }
        }

        var claves = nuevos.Select(n => n.Clave).ToHashSet();
        var todos = previos.Where(p => !claves.Contains(p.Clave)).Concat(nuevos).ToList();
        b.Envio = AJson(todos);
        if (todos.All(r => r.Ok)) b.EnviadoDestinosEn = ahora;
        await db.SaveChangesAsync(ct);
        if (nuevos.Count > 0)
        {
            var bien = nuevos.Count(n => n.Ok);
            await sp.GetRequiredService<IRegistroBitacora>().RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.envio",
                bien == nuevos.Count ? ResultadoEvento.Exito : ResultadoEvento.Fallo,
                Descripcion: $"Envío de {numeroDoc} a {bien} de {nuevos.Count} destino(s).", EntidadTipo: "Documento", EntidadId: docId.ToString(),
                Detalle: nuevos.Select(n => new { n.Destino, n.Via, n.Ok, n.Detalle })), ct);
            if (bien < nuevos.Count)
                await sp.GetRequiredService<ServicioNotificaciones>().AUsuariosAsync([b.AutorId, actor], new Aviso("documento.envio_fallido",
                    $"{numeroDoc}: {nuevos.Count - bien} envío(s) sin completar", "Revise los destinos en el borrador y reintente el envío.", $"/redactar/{b.Id}"), null, ct);
        }
        return (todos, null);
    }

    /// <summary>
    /// Las personas destinatarias del oficio se agregan solas como destinos de su unidad (el documento queda asociado
    /// a esas unidades y les llega a la bandeja y al correo); los entes externos del catálogo con correo, a los correos.
    /// No guarda: lo hace quien llama. Se puede repetir sin duplicar.
    /// </summary>
    public static async Task SumarDestinatariosAsync(SgdiDbContext db, Borrador b, CancellationToken ct)
    {
        var listaDestinos = Lista<DestinoEnvio>(b.Destinos);
        var listaCorreos = Lista<CorreoEnvio>(b.Correos);
        var cambio = false;
        foreach (var r in await Destinatarios.ResolverAsync(db, b.Destinatario, ct))
        {
            if (r is { Tipo: "interno", UsuarioId: { } uid, UnidadId: { } unid } && !listaDestinos.Any(d => d.UsuarioId == uid))
            {
                listaDestinos.Add(new DestinoEnvio(unid, uid, "Tramite", null));
                cambio = true;
            }
            else if (r is { Tipo: "externo", Correo: { } correo } && !listaCorreos.Any(c => c.Correo.Trim().Equals(correo, StringComparison.OrdinalIgnoreCase)))
            {
                listaCorreos.Add(new CorreoEnvio(r.Nombre, correo));
                cambio = true;
            }
        }
        if (!cambio) return;
        b.Destinos = AJson(listaDestinos);
        b.Correos = AJson(listaCorreos);
    }

    private static string ClaveInterna(DestinoEnvio d) => $"interno:{d.UnidadId}:{d.UsuarioId}";
    /// <summary>Clave de idempotencia del envío de un documento a un destino: si se reintenta, el servicio de correo no lo duplica.</summary>
    private static string IdEnvio(Guid docId, string clave) =>
        $"sgdi-doc-{docId:N}-{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(clave)))[..16].ToLowerInvariant()}";

    private static string ClaveCorreo(CorreoEnvio c) => $"correo:{c.Correo.Trim().ToLowerInvariant()}";
}
