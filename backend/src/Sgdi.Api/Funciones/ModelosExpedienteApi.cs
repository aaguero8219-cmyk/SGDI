using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record ModeloExpedienteDto(Guid Id, string Nombre, string? Descripcion, string? Serie, string NivelAcceso, IReadOnlyList<RequisitoModelo> Requisitos, bool Activo, int Expedientes);
public sealed record SolicitudModeloExpediente([Required, MaxLength(150)] string Nombre, [MaxLength(1000)] string? Descripcion, [MaxLength(60)] string? Serie,
    [Required, MaxLength(10)] string NivelAcceso, List<RequisitoModelo>? Requisitos, bool Activo = true);
public sealed record EstadoRequisito(string Nombre, string TipoDocumental, string? TipoNombre, bool Obligatorio, int Cantidad, IReadOnlyList<string> Documentos, bool Cumple);
public sealed record RequisitosExpediente(Guid? ModeloId, string? Modelo, IReadOnlyList<EstadoRequisito> Requisitos, int FaltanObligatorios, int Total);
public sealed record SolicitudModeloDeExpediente(Guid? ModeloId);

/// <summary>
/// Expedientes modelo: estructura y documentos obligatorios por tipo de trámite. El expediente que se abre con un modelo
/// muestra la lista de lo que ya tiene y de lo que le falta (por tipo documental).
/// </summary>
public static class ModelosExpedienteApi
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static IReadOnlyList<RequisitoModelo> Requisitos(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<RequisitoModelo>>(json, Json) ?? []; }
        catch (JsonException) { return []; }
    }

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/modelos-expediente").WithTags("Expedientes").RequireAuthorization();
        g.MapGet("", Listar).RequierePermiso(Permisos.ExpedientesVer);
        g.MapPost("", Crear).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapPut("/{id:guid}", Editar).RequierePermiso(Permisos.ClasificacionGestionar);
        g.MapDelete("/{id:guid}", Borrar).RequierePermiso(Permisos.ClasificacionGestionar);
        app.MapGet("/api/expedientes/{id:guid}/requisitos", Revisar).WithTags("Expedientes").RequireAuthorization().RequierePermiso(Permisos.ExpedientesVer);
        app.MapPut("/api/expedientes/{id:guid}/modelo", Asignar).WithTags("Expedientes").RequireAuthorization().RequierePermiso(Permisos.ExpedientesGestionar);
    }

    private static async Task<IResult> Listar(SgdiDbContext db, CancellationToken ct, bool todos = false)
    {
        var q = db.ModelosExpediente.AsNoTracking();
        if (!todos) q = q.Where(m => m.Activo);
        var lista = await q.OrderBy(m => m.Nombre).Select(m => new { m, Usos = db.Expedientes.Count(e => e.ModeloId == m.Id) }).ToListAsync(ct);
        return Results.Ok(lista.Select(x => new ModeloExpedienteDto(x.m.Id, x.m.Nombre, x.m.Descripcion, x.m.Serie, x.m.NivelAcceso, Requisitos(x.m.Requisitos), x.m.Activo, x.Usos)));
    }

    private static async Task<IResult?> ValidarAsync(SolicitudModeloExpediente s, SgdiDbContext db, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(s.Nombre)) return Respuestas.Validacion("nombre", "Póngale nombre al modelo.");
        if (!await db.Catalogos.AnyAsync(c => c.Catalogo == "nivel_acceso" && c.Codigo == s.NivelAcceso && c.Activo, ct))
            return Respuestas.Validacion("nivelAcceso", "Nivel de acceso no válido.");
        if (s.Serie is { Length: > 0 } serie && !await db.Clasificacion.AnyAsync(n => n.Codigo == serie && n.Activo && n.Tipo != TipoNodoClasificacion.Seccion, ct))
            return Respuestas.Validacion("serie", "Elija una serie o subserie activa del cuadro de clasificación.");
        var req = s.Requisitos ?? [];
        if (req.Count > 60) return Respuestas.Validacion("requisitos", "Hasta 60 documentos por modelo.");
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").Select(c => c.Codigo).ToListAsync(ct);
        foreach (var r in req)
        {
            if (string.IsNullOrWhiteSpace(r.Nombre) || r.Nombre.Length > 150) return Respuestas.Validacion("requisitos", "Cada documento necesita un nombre (hasta 150 caracteres).");
            if (!tipos.Contains(r.TipoDocumental)) return Respuestas.Validacion("requisitos", $"«{r.Nombre}»: elija un tipo documental válido.");
        }
        return null;
    }

    private static string Serializar(List<RequisitoModelo>? r)
        => JsonSerializer.Serialize((r ?? []).Select(x => x with { Nombre = x.Nombre.Trim() }).ToList(), Json);

    private static async Task<IResult> Crear(SolicitudModeloExpediente s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (await ValidarAsync(s, db, ct) is { } error) return error;
        if (await db.ModelosExpediente.CountAsync(ct) >= 200) return Respuestas.Error("Ya hay 200 modelos. Desactive o borre los que no se usan.", 409);
        var m = new ModeloExpediente { Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), Serie = string.IsNullOrWhiteSpace(s.Serie) ? null : s.Serie,
            NivelAcceso = s.NivelAcceso, Requisitos = Serializar(s.Requisitos), Activo = s.Activo, CreadoEn = reloj.GetUtcNow() };
        db.ModelosExpediente.Add(m);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "modelo_expediente.creado", Descripcion: $"Expediente modelo «{m.Nombre}».",
            EntidadTipo: "ModeloExpediente", EntidadId: m.Id.ToString()), ct);
        return Results.Ok(new ModeloExpedienteDto(m.Id, m.Nombre, m.Descripcion, m.Serie, m.NivelAcceso, Requisitos(m.Requisitos), m.Activo, 0));
    }

    private static async Task<IResult> Editar(Guid id, SolicitudModeloExpediente s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var m = await db.ModelosExpediente.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Respuestas.NoEncontrado("El modelo");
        if (await ValidarAsync(s, db, ct) is { } error) return error;
        m.Nombre = s.Nombre.Trim(); m.Descripcion = s.Descripcion?.Trim(); m.Serie = string.IsNullOrWhiteSpace(s.Serie) ? null : s.Serie;
        m.NivelAcceso = s.NivelAcceso; m.Requisitos = Serializar(s.Requisitos); m.Activo = s.Activo;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "modelo_expediente.editado", Descripcion: $"Expediente modelo «{m.Nombre}».",
            EntidadTipo: "ModeloExpediente", EntidadId: m.Id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Borrar(Guid id, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var m = await db.ModelosExpediente.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return Respuestas.NoEncontrado("El modelo");
        // Con expedientes que lo usan solo se desactiva: su lista de requisitos sigue sirviendo.
        if (await db.Expedientes.AnyAsync(e => e.ModeloId == id, ct)) m.Activo = false;
        else db.ModelosExpediente.Remove(m);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "modelo_expediente.borrado", Descripcion: $"Expediente modelo «{m.Nombre}» ({(m.Activo ? "borrado" : "desactivado")}).",
            EntidadTipo: "ModeloExpediente", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Compara lo que pide el modelo con los documentos vigentes del expediente (por tipo documental).</summary>
    public static RequisitosExpediente Evaluar(Guid? modeloId, string? modelo, IReadOnlyList<RequisitoModelo> requisitos,
        IReadOnlyList<(string Tipo, string Codigo, bool Visible)> documentos, IReadOnlyDictionary<string, string> tipos)
    {
        // Si el modelo pide dos veces el mismo tipo, cada requisito consume un documento distinto, en orden.
        var usados = new Dictionary<string, int>();
        var lista = new List<EstadoRequisito>();
        foreach (var r in requisitos)
        {
            var delTipo = documentos.Where(d => d.Tipo == r.TipoDocumental).ToList();
            var ya = usados.GetValueOrDefault(r.TipoDocumental);
            var disponible = delTipo.Skip(ya).ToList();
            var cumple = disponible.Count > 0;
            if (cumple) usados[r.TipoDocumental] = ya + 1;
            lista.Add(new EstadoRequisito(r.Nombre, r.TipoDocumental, tipos.GetValueOrDefault(r.TipoDocumental), r.Obligatorio, delTipo.Count,
                delTipo.Where(d => d.Visible).Select(d => d.Codigo).Take(5).ToList(), cumple));
        }
        return new RequisitosExpediente(modeloId, modelo, lista, lista.Count(x => x.Obligatorio && !x.Cumple), lista.Count);
    }

    private static async Task<IResult> Revisar(Guid id, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(x => x.Id == id).Select(x => new { x.Id, x.ModeloId }).FirstOrDefaultAsync(ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        if (e.ModeloId is null) return Results.Ok(new RequisitosExpediente(null, null, [], 0, 0));
        var m = await db.ModelosExpediente.AsNoTracking().FirstAsync(x => x.Id == e.ModeloId, ct);
        var docs = await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == id && d.Estado == EstadoDocumento.Registrado)
            .OrderBy(d => d.CreadoEn).Select(d => new { d.Id, d.TipoDocumental, Codigo = d.NumeroOficial ?? d.Codigo }).ToListAsync(ct);
        var ids = docs.Select(d => d.Id).ToList();
        var visibles = (await ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking().Where(d => ids.Contains(d.Id)), sol).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);
        return Results.Ok(Evaluar(m.Id, m.Nombre, Requisitos(m.Requisitos), docs.Select(d => (d.TipoDocumental, d.Codigo, visibles.Contains(d.Id))).ToList(), tipos));
    }

    private static async Task<IResult> Asignar(Guid id, SolicitudModeloDeExpediente s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        IRegistroBitacora bitacora, CancellationToken ct)
    {
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var e = await ControlAccesoDocumentos.Filtrar(db.Expedientes, sol).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (e is null) return await Documentos.NoVisibleAsync(bitacora, "Expediente", id, ct);
        var nivel = await acceso.NivelExpedienteAsync(sol.SinPrestamos(), id, ct);
        if (nivel < NivelPermiso.Editar) return await Documentos.NivelInsuficienteAsync(bitacora, "Expediente", id, nivel, NivelPermiso.Editar, ct);
        if (s.ModeloId is { } m && !await db.ModelosExpediente.AnyAsync(x => x.Id == m && x.Activo, ct)) return Respuestas.Validacion("modeloId", "Ese modelo no existe o está inactivo.");
        e.ModeloId = s.ModeloId;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "expediente.modelo", Descripcion: $"Modelo del expediente {e.Codigo} {(s.ModeloId is null ? "quitado" : "asignado")}.",
            EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }
}
