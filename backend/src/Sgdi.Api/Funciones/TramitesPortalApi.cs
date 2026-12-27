using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>Campo propio de un trámite. Tipo: texto, parrafo, numero, fecha o seleccion.</summary>
public sealed record CampoTramite(string Clave, string Etiqueta, string Tipo, bool Obligatorio, IReadOnlyList<string>? Opciones = null, string? Ayuda = null);

public sealed record TramitePortalDto(Guid Id, string Codigo, string Nombre, string? Descripcion, string? Requisitos, IReadOnlyList<CampoTramite> Campos,
    IReadOnlyList<string> DocumentosObligatorios, Guid? UnidadId, string? Unidad, int PlazoDias, bool Activo, int Orden, int Presentadas = 0);

public sealed record SolicitudTramitePortal([Required, MaxLength(60)] string Codigo, [Required, MaxLength(200)] string Nombre, [MaxLength(2000)] string? Descripcion,
    [MaxLength(4000)] string? Requisitos, IReadOnlyList<CampoTramite>? Campos, IReadOnlyList<string>? DocumentosObligatorios, Guid? UnidadId,
    [Range(1, 120)] int PlazoDias, bool Activo = true, [Range(0, 999)] int Orden = 0);

/// <summary>
/// Catálogo de trámites del portal. Lo mantiene quien gestiona las solicitudes; el portal muestra los activos y cada uno se
/// presenta como una solicitud con sus campos propios, sus documentos obligatorios, la unidad que lo atiende y su plazo.
/// </summary>
public static partial class TramitesPortalApi
{
    public const int MaxCampos = 20;
    public const int MaxDocumentos = 5;
    public static readonly string[] TiposCampo = ["texto", "parrafo", "numero", "fecha", "seleccion"];

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/tramites-portal").WithTags("Portal ciudadano").RequierePermiso(Permisos.SolicitudesGestionar);
        g.MapGet("/", Listar);
        g.MapPost("/", Crear);
        g.MapPut("/{id:guid}", Actualizar);
        g.MapDelete("/{id:guid}", Borrar);
        app.MapGet("/api/ciudadano/tramites", Publicos).WithTags("Portal ciudadano").AllowAnonymous();
    }

    public static IReadOnlyList<CampoTramite> LeerCampos(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<CampoTramite>>(json, JsonSerializerOptions.Web) ?? []; } catch (JsonException) { return []; }
    }

    private static TramitePortalDto Dto(TramitePortal t, string? unidad, int presentadas = 0) => new(t.Id, t.Codigo, t.Nombre, t.Descripcion, t.Requisitos,
        LeerCampos(t.Campos), t.DocumentosObligatorios, t.UnidadId, unidad, t.PlazoDias, t.Activo, t.Orden, presentadas);

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct)
    {
        var lista = await db.TramitesPortal.AsNoTracking().OrderBy(t => t.Orden).ThenBy(t => t.Nombre)
            .Select(t => new { T = t, Unidad = t.Unidad != null ? t.Unidad.Nombre : null, N = db.Solicitudes.Count(s => s.TramiteId == t.Id) }).ToListAsync(ct);
        return Results.Ok(lista.Select(x => Dto(x.T, x.Unidad, x.N)));
    }

    private static async Task<IResult> Publicos(SgdiDbContext db, CancellationToken ct)
    {
        var lista = await db.TramitesPortal.AsNoTracking().Where(t => t.Activo).OrderBy(t => t.Orden).ThenBy(t => t.Nombre)
            .Select(t => new { T = t, Unidad = t.Unidad != null ? t.Unidad.Nombre : null }).ToListAsync(ct);
        return Results.Ok(lista.Select(x => Dto(x.T, x.Unidad)));
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,59}$")]
    private static partial Regex CodigoValido();

    /// <summary>Normaliza y valida el trámite. Devuelve los errores por campo (vacío si está bien).</summary>
    public static Dictionary<string, string[]> Validar(SolicitudTramitePortal s, out List<CampoTramite> campos, out List<string> documentos)
    {
        var e = new Dictionary<string, string[]>();
        campos = [];
        documentos = (s.DocumentosObligatorios ?? []).Select(d => d.Trim()).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (!CodigoValido().IsMatch(s.Codigo.Trim().ToLowerInvariant())) e["codigo"] = ["Use de 2 a 60 letras minúsculas, números, guion o guion bajo."];
        if (string.IsNullOrWhiteSpace(s.Nombre)) e["nombre"] = ["Póngale un nombre al trámite."];
        if (documentos.Count > MaxDocumentos) e["documentosObligatorios"] = [$"Pida como máximo {MaxDocumentos} documentos."];
        if (documentos.Any(d => d.Length > 150)) e["documentosObligatorios"] = ["Cada documento debe tener como máximo 150 caracteres."];
        var lista = s.Campos ?? [];
        if (lista.Count > MaxCampos) { e["campos"] = [$"Use como máximo {MaxCampos} campos."]; return e; }
        var claves = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < lista.Count; i++)
        {
            var c = lista[i];
            var etiqueta = (c.Etiqueta ?? "").Trim();
            var tipo = (c.Tipo ?? "").Trim().ToLowerInvariant();
            var clave = string.IsNullOrWhiteSpace(c.Clave) ? Clave(etiqueta) : Clave(c.Clave);
            if (etiqueta.Length is 0 or > 120) { e[$"campos[{i}]"] = ["Cada campo necesita una etiqueta de hasta 120 caracteres."]; continue; }
            if (!TiposCampo.Contains(tipo)) { e[$"campos[{i}]"] = [$"Tipo de campo no válido en «{etiqueta}»."]; continue; }
            if (clave.Length == 0 || !claves.Add(clave)) { e[$"campos[{i}]"] = [$"Hay dos campos con el mismo nombre («{etiqueta}»)."]; continue; }
            var opciones = (c.Opciones ?? []).Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().Take(30).ToList();
            if (tipo == "seleccion" && opciones.Count < 2) { e[$"campos[{i}]"] = [$"«{etiqueta}» necesita al menos dos opciones."]; continue; }
            campos.Add(new CampoTramite(clave, etiqueta, tipo, c.Obligatorio, tipo == "seleccion" ? opciones : null, string.IsNullOrWhiteSpace(c.Ayuda) ? null : c.Ayuda.Trim()[..Math.Min(300, c.Ayuda.Trim().Length)]));
        }
        return e;
    }

    private static string Clave(string texto)
    {
        var sb = new StringBuilder();
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            var l = char.ToLowerInvariant(ch);
            if (char.IsAsciiLetterOrDigit(l)) sb.Append(l);
            else if (sb.Length > 0 && sb[^1] != '_') sb.Append('_');
        }
        return sb.ToString().Trim('_') is { Length: > 40 } largo ? largo[..40] : sb.ToString().Trim('_');
    }

    /// <summary>
    /// Revisa lo que la persona llenó contra los campos del trámite. Devuelve los errores (clave → mensaje), los datos limpios
    /// y el texto que se agrega al detalle de la solicitud para quien la atiende.
    /// </summary>
    public static (Dictionary<string, string[]> Errores, Dictionary<string, string> Datos, string Texto) RevisarDatos(TramitePortal t, IReadOnlyDictionary<string, string?>? datos)
    {
        var errores = new Dictionary<string, string[]>();
        var limpios = new Dictionary<string, string>();
        var sb = new StringBuilder($"Datos del trámite «{t.Nombre}»:");
        foreach (var c in LeerCampos(t.Campos))
        {
            var v = datos is not null && datos.TryGetValue(c.Clave, out var x) ? x?.Trim() ?? "" : "";
            if (v.Length == 0)
            {
                if (c.Obligatorio) errores[$"datos.{c.Clave}"] = [$"Complete «{c.Etiqueta}»."];
                continue;
            }
            var max = c.Tipo == "parrafo" ? 4000 : 300;
            if (v.Length > max) { errores[$"datos.{c.Clave}"] = [$"«{c.Etiqueta}» admite hasta {max} caracteres."]; continue; }
            switch (c.Tipo)
            {
                case "numero" when !decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out _):
                    errores[$"datos.{c.Clave}"] = [$"«{c.Etiqueta}» debe ser un número."]; continue;
                case "fecha" when !DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _):
                    errores[$"datos.{c.Clave}"] = [$"«{c.Etiqueta}» debe ser una fecha."]; continue;
                case "seleccion" when !(c.Opciones ?? []).Contains(v):
                    errores[$"datos.{c.Clave}"] = [$"Elija una opción válida en «{c.Etiqueta}»."]; continue;
            }
            limpios[c.Clave] = v;
            var mostrado = c.Tipo == "fecha" ? DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : v;
            sb.Append('\n').Append("- ").Append(c.Etiqueta).Append(": ").Append(mostrado);
        }
        if (t.DocumentosObligatorios.Count > 0)
            sb.Append("\nDocumentos requeridos por el trámite: ").Append(string.Join("; ", t.DocumentosObligatorios)).Append('.');
        return (errores, limpios, sb.ToString());
    }

    private static async Task<IResult> Crear(SolicitudTramitePortal s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var e = Validar(s, out var campos, out var documentos);
        if (e.Count > 0) return Results.ValidationProblem(e, title: "Hay datos por corregir.");
        var codigo = s.Codigo.Trim().ToLowerInvariant();
        if (await db.TramitesPortal.AnyAsync(t => t.Codigo == codigo, ct)) return Respuestas.Validacion("codigo", "Ya existe un trámite con ese código.");
        if (s.UnidadId is { } u && !await db.Unidades.AnyAsync(x => x.Id == u && x.Activa, ct)) return Respuestas.Validacion("unidadId", "Elija una unidad activa.");
        var t = new TramitePortal
        {
            Codigo = codigo, Nombre = s.Nombre.Trim(), Descripcion = Limpio(s.Descripcion), Requisitos = Limpio(s.Requisitos),
            Campos = JsonSerializer.Serialize(campos, JsonSerializerOptions.Web), DocumentosObligatorios = documentos, UnidadId = s.UnidadId,
            PlazoDias = s.PlazoDias, Activo = s.Activo, Orden = s.Orden, CreadoEn = reloj.GetUtcNow(),
        };
        db.TramitesPortal.Add(t);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "tramite_portal.alta", Descripcion: $"Trámite del portal «{t.Nombre}» ({t.Codigo}).",
            EntidadTipo: "TramitePortal", EntidadId: t.Id.ToString()), ct);
        return Results.Created($"/api/tramites-portal/{t.Id}", new { t.Id });
    }

    private static async Task<IResult> Actualizar(Guid id, SolicitudTramitePortal s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var t = await db.TramitesPortal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return Respuestas.NoEncontrado("El trámite");
        var e = Validar(s, out var campos, out var documentos);
        if (e.Count > 0) return Results.ValidationProblem(e, title: "Hay datos por corregir.");
        var codigo = s.Codigo.Trim().ToLowerInvariant();
        if (await db.TramitesPortal.AnyAsync(x => x.Codigo == codigo && x.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe un trámite con ese código.");
        if (s.UnidadId is { } u && u != t.UnidadId && !await db.Unidades.AnyAsync(x => x.Id == u && x.Activa, ct)) return Respuestas.Validacion("unidadId", "Elija una unidad activa.");
        t.Codigo = codigo; t.Nombre = s.Nombre.Trim(); t.Descripcion = Limpio(s.Descripcion); t.Requisitos = Limpio(s.Requisitos);
        t.Campos = JsonSerializer.Serialize(campos, JsonSerializerOptions.Web); t.DocumentosObligatorios = documentos; t.UnidadId = s.UnidadId;
        t.PlazoDias = s.PlazoDias; t.Activo = s.Activo; t.Orden = s.Orden; t.ModificadoEn = reloj.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "tramite_portal.cambio", Descripcion: $"Trámite del portal «{t.Nombre}» actualizado.",
            EntidadTipo: "TramitePortal", EntidadId: t.Id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Si ya se presentó alguna vez solo se desactiva, para no perder de qué trámite viene cada solicitud.</summary>
    private static async Task<IResult> Borrar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var t = await db.TramitesPortal.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return Respuestas.NoEncontrado("El trámite");
        var usado = await db.Solicitudes.AnyAsync(s => s.TramiteId == id, ct);
        if (usado) t.Activo = false; else db.TramitesPortal.Remove(t);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, usado ? "tramite_portal.desactivado" : "tramite_portal.baja",
            Descripcion: $"Trámite del portal «{t.Nombre}» {(usado ? "desactivado (tiene solicitudes)" : "eliminado")}.", EntidadTipo: "TramitePortal", EntidadId: t.Id.ToString()), ct);
        return Results.Ok(new { desactivado = usado });
    }

    private static string? Limpio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
