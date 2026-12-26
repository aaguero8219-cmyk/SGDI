using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record CampoTipoDocumentalDto(Guid Id, string TipoDocumental, string Clave, string Etiqueta, TipoCampoDocumental Tipo, bool Obligatorio,
    IReadOnlyList<string> Opciones, string? Ayuda, int Orden, bool Activo, int Usos = 0);
public sealed record SolicitudCampoTipoDocumental([Required, MaxLength(60)] string TipoDocumental, [MaxLength(40)] string? Clave, [Required, MaxLength(100)] string Etiqueta,
    TipoCampoDocumental Tipo, bool Obligatorio, IReadOnlyList<string>? Opciones, [MaxLength(300)] string? Ayuda, int Orden = 0, bool Activo = true);
public sealed record ValorCampoDto(string Clave, string Etiqueta, TipoCampoDocumental Tipo, bool Obligatorio, IReadOnlyList<string> Opciones, string? Ayuda, string? Valor);
public sealed record MetadatosDocumentoDto(string TipoDocumental, bool PuedeEditar, IReadOnlyList<ValorCampoDto> Campos, IReadOnlyList<ValorCampoDto> Anteriores);
public sealed record SolicitudMetadatos(IReadOnlyDictionary<string, string?>? Valores);
public sealed record ResultadoBusquedaMetadato(Guid Id, string Codigo, string Titulo, string TipoDocumental, DateOnly? FechaDocumento, string? Expediente,
    IReadOnlyDictionary<string, string> Valores);

/// <summary>
/// Campos propios por tipo documental (metadatos): la administración define qué datos lleva cada tipo (n.º de factura, monto,
/// proveedor…); se piden al registrar, se ven y editan en la ficha y sirven para buscar, también por rango.
/// </summary>
public static partial class MetadatosApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/campos-tipo-documental").WithTags("Parametrización").RequireAuthorization();
        g.MapGet("", Listar);
        g.MapPost("", Crear).RequierePermiso(Permisos.ParametrosGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ParametrosGestionar);
        g.MapDelete("/{id:guid}", Eliminar).RequierePermiso(Permisos.ParametrosGestionar);
        app.MapGet("/api/documentos/{id:guid}/metadatos", DelDocumento).WithTags("Documentos").RequierePermiso(Permisos.DocumentosVer);
        app.MapPut("/api/documentos/{id:guid}/metadatos", Guardar).WithTags("Documentos").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/metadatos/buscar", Buscar).WithTags("Búsqueda").RequierePermiso(Permisos.DocumentosVer);
    }

    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$")]
    private static partial Regex ClaveValida();

    public static IReadOnlyList<string> Opciones(string? s) => (s ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    /// <summary>Clave a partir de la etiqueta: «N.º de factura» → «n_de_factura».</summary>
    public static string ClaveDe(string etiqueta)
    {
        var sin = new string(etiqueta.Normalize(System.Text.NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()).ToLowerInvariant();
        var clave = Regex.Replace(sin, "[^a-z0-9]+", "_").Trim('_');
        if (clave.Length == 0 || !char.IsLetter(clave[0])) clave = "campo_" + clave;
        return clave.Length > 40 ? clave[..40].TrimEnd('_') : clave;
    }

    private static CampoTipoDocumentalDto Dto(CampoTipoDocumental c, int usos = 0)
        => new(c.Id, c.TipoDocumental, c.Clave, c.Etiqueta, c.Tipo, c.Obligatorio, Opciones(c.Opciones), c.Ayuda, c.Orden, c.Activo, usos);

    /// <summary>
    /// Valida y normaliza los valores contra los campos del tipo. Con <paramref name="estricto"/>, un obligatorio vacío es error
    /// (la API de registro externo y la migración no lo exigen). Claves desconocidas se ignoran.
    /// </summary>
    public static (List<ValorMetadato> Valores, Dictionary<string, string[]> Errores) Normalizar(IReadOnlyList<CampoTipoDocumental> campos,
        IReadOnlyDictionary<string, string?>? valores, bool estricto)
    {
        var lista = new List<ValorMetadato>();
        var errores = new Dictionary<string, string[]>();
        foreach (var c in campos.Where(c => c.Activo))
        {
            var crudo = valores is not null && valores.TryGetValue(c.Clave, out var v) ? v?.Trim() : null;
            if (string.IsNullOrEmpty(crudo))
            {
                if (estricto && c.Obligatorio) errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}» es obligatorio para este tipo documental."];
                continue;
            }
            if (crudo.Length > 500) { errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}» admite hasta 500 caracteres."]; continue; }
            switch (c.Tipo)
            {
                case TipoCampoDocumental.Numero:
                    var texto = crudo.Replace(" ", "").Replace("₡", "").Replace("$", "");
                    // Acepta 1.234,56 / 1,234.56 / 1234.56 / 1234,56.
                    if (texto.Contains(',') && texto.Contains('.')) texto = texto.LastIndexOf(',') > texto.LastIndexOf('.') ? texto.Replace(".", "").Replace(',', '.') : texto.Replace(",", "");
                    else if (texto.Contains(',')) texto = texto.Replace(',', '.');
                    if (!decimal.TryParse(texto, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) || Math.Abs(n) > 9_999_999_999_999_999m)
                    { errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}» debe ser un número."]; continue; }
                    lista.Add(new ValorMetadato { Clave = c.Clave, Valor = n.ToString(CultureInfo.InvariantCulture), Numero = n });
                    break;
                case TipoCampoDocumental.Fecha:
                    if (!DateOnly.TryParseExact(crudo, ["yyyy-MM-dd", "dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var f))
                    { errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}» debe ser una fecha."]; continue; }
                    lista.Add(new ValorMetadato { Clave = c.Clave, Valor = f.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Fecha = f });
                    break;
                case TipoCampoDocumental.SiNo:
                    var si = crudo.ToLowerInvariant() is "si" or "sí" or "true" or "1";
                    var no = crudo.ToLowerInvariant() is "no" or "false" or "0";
                    if (!si && !no) { errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}» debe ser sí o no."]; continue; }
                    lista.Add(new ValorMetadato { Clave = c.Clave, Valor = si ? "si" : "no" });
                    break;
                case TipoCampoDocumental.Lista:
                    var opcion = Opciones(c.Opciones).FirstOrDefault(o => o.Equals(crudo, StringComparison.OrdinalIgnoreCase));
                    if (opcion is null) { errores[$"metadatos.{c.Clave}"] = [$"«{c.Etiqueta}»: elija una de las opciones."]; continue; }
                    lista.Add(new ValorMetadato { Clave = c.Clave, Valor = opcion });
                    break;
                default:
                    lista.Add(new ValorMetadato { Clave = c.Clave, Valor = crudo });
                    break;
            }
        }
        return (lista, errores);
    }

    internal static Task<List<CampoTipoDocumental>> CamposAsync(SgdiDbContext db, string tipo, CancellationToken ct)
        => db.CamposTipoDocumental.AsNoTracking().Where(c => c.TipoDocumental == tipo && c.Activo).OrderBy(c => c.Orden).ThenBy(c => c.Etiqueta).ToListAsync(ct);

    /// <summary>Validación para el registro de un documento: devuelve los valores listos para guardar o el error.</summary>
    internal static async Task<(List<ValorMetadato>? Valores, IResult? Error)> ValidarRegistroAsync(SgdiDbContext db, string tipo,
        IReadOnlyDictionary<string, string?>? valores, bool estricto, CancellationToken ct)
    {
        var campos = await CamposAsync(db, tipo, ct);
        if (campos.Count == 0) return ([], null);
        var (lista, errores) = Normalizar(campos, valores, estricto);
        return errores.Count > 0 ? (null, Results.ValidationProblem(errores, title: "Hay datos por corregir.")) : (lista, null);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, string? tipo = null, bool todos = false)
    {
        var q = db.CamposTipoDocumental.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tipo)) q = q.Where(c => c.TipoDocumental == tipo);
        if (!todos) q = q.Where(c => c.Activo);
        var campos = await q.OrderBy(c => c.TipoDocumental).ThenBy(c => c.Orden).ThenBy(c => c.Etiqueta).ToListAsync(ct);
        var usos = !todos ? [] : await db.ValoresMetadato.AsNoTracking()
            .Join(db.Documentos.AsNoTracking(), v => v.DocumentoId, d => d.Id, (v, d) => new { d.TipoDocumental, v.Clave })
            .GroupBy(x => new { x.TipoDocumental, x.Clave }).Select(g => new { g.Key.TipoDocumental, g.Key.Clave, N = g.Count() }).ToListAsync(ct);
        return Results.Ok(campos.Select(c => Dto(c, usos.FirstOrDefault(u => u.TipoDocumental == c.TipoDocumental && u.Clave == c.Clave)?.N ?? 0)));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudCampoTipoDocumental s, SgdiDbContext db, Guid? id, CancellationToken ct)
    {
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "tipo_documental" && c.Codigo == s.TipoDocumental, ct))
            return Respuestas.Validacion("tipoDocumental", "Tipo documental no válido.");
        var clave = string.IsNullOrWhiteSpace(s.Clave) ? ClaveDe(s.Etiqueta) : s.Clave.Trim();
        if (!ClaveValida().IsMatch(clave)) return Respuestas.Validacion("clave", "La clave lleva minúsculas, números y guion bajo, y empieza con letra.");
        if (await db.CamposTipoDocumental.AnyAsync(c => c.TipoDocumental == s.TipoDocumental && c.Clave == clave && c.Id != id, ct))
            return Respuestas.Validacion("clave", "Ese tipo documental ya tiene un campo con esa clave.");
        if (s.Tipo == TipoCampoDocumental.Lista)
        {
            var opciones = (s.Opciones ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).ToList();
            if (opciones.Count < 2) return Respuestas.Validacion("opciones", "Una lista necesita al menos dos opciones.");
            if (opciones.Count > 100 || opciones.Any(o => o.Trim().Length > 100)) return Respuestas.Validacion("opciones", "Hasta 100 opciones de 100 caracteres.");
        }
        return null;
    }

    private static string? Unir(SolicitudCampoTipoDocumental s) => s.Tipo == TipoCampoDocumental.Lista
        ? string.Join('\n', (s.Opciones ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).Select(o => o.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)) : null;

    private static async Task<IResult> Crear(SolicitudCampoTipoDocumental s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, null, ct) is { } error) return error;
        var c = new CampoTipoDocumental
        {
            TipoDocumental = s.TipoDocumental, Clave = string.IsNullOrWhiteSpace(s.Clave) ? ClaveDe(s.Etiqueta) : s.Clave.Trim(), Etiqueta = s.Etiqueta.Trim(),
            Tipo = s.Tipo, Obligatorio = s.Obligatorio, Opciones = Unir(s), Ayuda = string.IsNullOrWhiteSpace(s.Ayuda) ? null : s.Ayuda.Trim(), Orden = s.Orden, Activo = s.Activo,
        };
        db.CamposTipoDocumental.Add(c);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "metadatos.campo_creado",
            Descripcion: $"Campo «{c.Etiqueta}» ({c.Tipo}) para el tipo documental {c.TipoDocumental}.", EntidadTipo: "CampoTipoDocumental", EntidadId: c.Id.ToString()), ct);
        return Results.Created($"/api/campos-tipo-documental/{c.Id}", Dto(c));
    }

    private static async Task<IResult> Editar(Guid id, SolicitudCampoTipoDocumental s, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.CamposTipoDocumental.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El campo");
        // La clave, el tipo documental y el tipo de dato no cambian si ya hay valores: se perderían o quedarían sin sentido.
        var usado = await db.ValoresMetadato.AnyAsync(v => v.Clave == c.Clave && db.Documentos.Any(d => d.Id == v.DocumentoId && d.TipoDocumental == c.TipoDocumental), ct);
        var clave = string.IsNullOrWhiteSpace(s.Clave) ? c.Clave : s.Clave.Trim();
        if (usado && (clave != c.Clave || s.TipoDocumental != c.TipoDocumental || s.Tipo != c.Tipo))
            return Respuestas.Error("El campo ya tiene valores: no se le cambia la clave, el tipo documental ni el tipo de dato. Desactívelo y cree otro.", 409);
        if (await ValidarAsync(s with { Clave = clave }, db, id, ct) is { } error) return error;
        c.TipoDocumental = s.TipoDocumental; c.Clave = clave; c.Etiqueta = s.Etiqueta.Trim(); c.Tipo = s.Tipo; c.Obligatorio = s.Obligatorio;
        c.Opciones = Unir(s); c.Ayuda = string.IsNullOrWhiteSpace(s.Ayuda) ? null : s.Ayuda.Trim(); c.Orden = s.Orden; c.Activo = s.Activo;
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(c));
    }

    private static async Task<IResult> Eliminar(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.CamposTipoDocumental.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("El campo");
        var usado = await db.ValoresMetadato.AnyAsync(v => v.Clave == c.Clave && db.Documentos.Any(d => d.Id == v.DocumentoId && d.TipoDocumental == c.TipoDocumental), ct);
        if (usado) c.Activo = false; else db.CamposTipoDocumental.Remove(c);
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { desactivado = usado });
    }

    private static async Task<IResult> DelDocumento(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Id == id).Select(d => new { d.TipoDocumental, d.Estado }).FirstOrDefaultAsync(ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol, id, ct);
        var campos = await db.CamposTipoDocumental.AsNoTracking().Where(c => c.TipoDocumental == doc.TipoDocumental).OrderBy(c => c.Orden).ThenBy(c => c.Etiqueta).ToListAsync(ct);
        var valores = await db.ValoresMetadato.AsNoTracking().Where(v => v.DocumentoId == id).ToDictionaryAsync(v => v.Clave, v => v.Valor, ct);
        var vigentes = campos.Where(c => c.Activo || valores.ContainsKey(c.Clave))
            .Select(c => new ValorCampoDto(c.Clave, c.Etiqueta, c.Tipo, c.Obligatorio && c.Activo, Opciones(c.Opciones), c.Ayuda, valores.GetValueOrDefault(c.Clave))).ToList();
        // Valores de campos que ya no son del tipo (cambió el tipo documental): se muestran para no perderlos.
        var claves = campos.Select(c => c.Clave).ToHashSet();
        var anteriores = valores.Where(v => !claves.Contains(v.Key))
            .Select(v => new ValorCampoDto(v.Key, v.Key.Replace('_', ' '), TipoCampoDocumental.Texto, false, [], null, v.Value)).ToList();
        return Results.Ok(new MetadatosDocumentoDto(doc.TipoDocumental, nivel >= NivelPermiso.Editar && doc.Estado == EstadoDocumento.Registrado, vigentes, anteriores));
    }

    private static async Task<IResult> Guardar(Guid id, SolicitudMetadatos s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var doc = await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.Id == id).Select(d => new { d.Codigo, d.TipoDocumental, d.Estado }).FirstOrDefaultAsync(ct);
        if (doc is null) return await Documentos.NoVisibleAsync(bitacora, "Documento", id, ct);
        var nivel = await acceso.NivelDocumentoAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Documento", id, nivel, NivelPermiso.Editar, ct);
        if (doc.Estado != EstadoDocumento.Registrado) return Respuestas.Error("Solo se editan los datos de documentos vigentes.", 409);
        var campos = await CamposAsync(db, doc.TipoDocumental, ct);
        var (nuevos, errores) = Normalizar(campos, s.Valores, true);
        if (errores.Count > 0) return Results.ValidationProblem(errores, title: "Hay datos por corregir.");
        var claves = campos.Select(c => c.Clave).ToHashSet();
        var actuales = await db.ValoresMetadato.Where(v => v.DocumentoId == id && claves.Contains(v.Clave)).ToListAsync(ct);
        var antes = actuales.ToDictionary(v => v.Clave, v => v.Valor);
        db.ValoresMetadato.RemoveRange(actuales);
        foreach (var v in nuevos) { v.DocumentoId = id; db.ValoresMetadato.Add(v); }
        await db.SaveChangesAsync(ct);
        var despues = nuevos.ToDictionary(v => v.Clave, v => v.Valor);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "documento.metadatos", Descripcion: $"Datos del tipo documental de {doc.Codigo}.",
            EntidadTipo: "Documento", EntidadId: id.ToString(), Detalle: new { antes, despues }), ct);
        return Results.NoContent();
    }

    /// <summary>Documentos visibles con un valor (texto: contiene; número y fecha: igual o por rango).</summary>
    private static async Task<IResult> Buscar(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct,
        string? tipo = null, string? clave = null, string? valor = null, string? desde = null, string? hasta = null)
    {
        if (string.IsNullOrWhiteSpace(tipo)) return Respuestas.Validacion("tipo", "Elija el tipo documental.");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var docs = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol).Where(d => d.TipoDocumental == tipo && d.Estado != EstadoDocumento.Eliminado);
        CampoTipoDocumental? campo = null;
        if (!string.IsNullOrWhiteSpace(clave))
        {
            campo = await db.CamposTipoDocumental.AsNoTracking().FirstOrDefaultAsync(c => c.TipoDocumental == tipo && c.Clave == clave, ct);
            if (campo is null) return Respuestas.NoEncontrado("El campo");
        }
        // Sin campo: el texto en cualquiera de los campos del tipo; sin texto, los documentos del tipo que tengan algún dato.
        var claves = db.CamposTipoDocumental.AsNoTracking().Where(c => c.TipoDocumental == tipo).Select(c => c.Clave);
        var vals = campo is null ? db.ValoresMetadato.AsNoTracking().Where(v => claves.Contains(v.Clave)) : db.ValoresMetadato.AsNoTracking().Where(v => v.Clave == clave);
        vals = FiltrarValores(vals, campo, valor, desde, hasta);
        var lista = await docs.Where(d => vals.Any(v => v.DocumentoId == d.Id)).OrderByDescending(d => d.CreadoEn).Take(200)
            .Select(d => new { d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, Expediente = d.Expediente != null ? d.Expediente.Codigo : null }).ToListAsync(ct);
        var ids = lista.Select(d => d.Id).ToList();
        var todos = await db.ValoresMetadato.AsNoTracking().Where(v => ids.Contains(v.DocumentoId)).ToListAsync(ct);
        return Results.Ok(lista.Select(d => new ResultadoBusquedaMetadato(d.Id, d.Codigo, d.Titulo, d.TipoDocumental, d.FechaDocumento, d.Expediente,
            todos.Where(v => v.DocumentoId == d.Id).ToDictionary(v => v.Clave, v => v.Valor))));
    }

    /// <summary>Valores que cumplen el filtro según el tipo de dato: igual o rango en números y fechas, contiene en texto, igual en listas y sí/no.</summary>
    public static IQueryable<ValorMetadato> FiltrarValores(IQueryable<ValorMetadato> vals, CampoTipoDocumental? campo, string? valor, string? desde, string? hasta)
    {
        switch (campo?.Tipo ?? TipoCampoDocumental.Texto)
        {
            case TipoCampoDocumental.Numero:
                decimal? N(string? t) => Normalizar([campo!], new Dictionary<string, string?> { [campo!.Clave] = t }, false).Valores.FirstOrDefault()?.Numero;
                if (N(valor) is { } igual) vals = vals.Where(v => v.Numero == igual);
                if (N(desde) is { } dn) vals = vals.Where(v => v.Numero >= dn);
                if (N(hasta) is { } hn) vals = vals.Where(v => v.Numero <= hn);
                break;
            case TipoCampoDocumental.Fecha:
                DateOnly? F(string? t) => Normalizar([campo!], new Dictionary<string, string?> { [campo!.Clave] = t }, false).Valores.FirstOrDefault()?.Fecha;
                if (F(valor) is { } fi) vals = vals.Where(v => v.Fecha == fi);
                if (F(desde) is { } fd) vals = vals.Where(v => v.Fecha >= fd);
                if (F(hasta) is { } fh) vals = vals.Where(v => v.Fecha <= fh);
                break;
            case TipoCampoDocumental.Texto:
                if (!string.IsNullOrWhiteSpace(valor)) { var t = valor.Trim().ToLower(); vals = vals.Where(v => v.Valor.ToLower().Contains(t)); }
                break;
            default:
                if (!string.IsNullOrWhiteSpace(valor)) { var t = valor.Trim().ToLower(); vals = vals.Where(v => v.Valor.ToLower() == t || (t == "sí" && v.Valor == "si")); }
                break;
        }
        return vals;
    }
}
