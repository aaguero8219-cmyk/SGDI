using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record NivelDto(Guid? Id, [Required, MaxLength(80)] string Nombre, bool AdmiteDocumentos);
public sealed record NodoProductorDto(Guid Id, DimensionProductor Dimension, Guid NivelId, string Nivel, string Codigo, string Nombre, string? Descripcion, Guid? PadreId,
    Guid? UnidadId, string? Unidad, Guid? ResponsableId, string? Responsable, DateOnly? VigenteDesde, DateOnly? VigenteHasta, bool Activo, bool Vigente,
    bool AdmiteDocumentos, string Ruta, int Expedientes, int Documentos, IReadOnlyList<string> Series);
public sealed record SolicitudNodoProductor(DimensionProductor Dimension, Guid NivelId, [Required, MaxLength(40)] string Codigo, [Required, MaxLength(200)] string Nombre,
    [MaxLength(1000)] string? Descripcion, Guid? PadreId, Guid? UnidadId, Guid? ResponsableId, DateOnly? VigenteDesde);
public sealed record SolicitudCerrarNodo(DateOnly? Fecha, [Required, MinLength(10), MaxLength(500)] string Motivo);
public sealed record SolicitudAsignar([Required] string Tipo, [Required] IReadOnlyList<Guid> Ids, Guid? AreaProductoraId, Guid? ProcesoProductorId);
public sealed record OpcionNodo(Guid Id, string Codigo, string Ruta, IReadOnlyList<string>? Series = null);

/// <summary>
/// Estructura archivística parametrizable: la orgánica (áreas productoras) y la de procesos, con sus niveles, vigencia y
/// series; y la regla de que todo documento y expediente esté ligado a su productor según el modelo que elige la organización.
/// </summary>
public static class EstructuraApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/estructura").WithTags("Estructura archivística");
        g.MapGet("/", Obtener).RequierePermiso(Permisos.ExpedientesVer);
        g.MapGet("/opciones", Opciones).RequireAuthorization();
        // Área productora de una persona (la de su unidad): el área de un documento sale de su remitente principal.
        g.MapGet("/area-de-persona/{id:guid}", async (Guid id, SgdiDbContext db, ServicioProductor productor, CancellationToken ct) =>
            Results.Ok(new { areaId = await productor.AreaDeUnidadAsync(await db.Usuarios.AsNoTracking().Where(u => u.Id == id).Select(u => u.UnidadId).FirstOrDefaultAsync(ct), ct) }))
            .RequireAuthorization();
        // Áreas de varias personas (remitentes), en orden: cada una con la ruta del área de su unidad.
        g.MapGet("/areas-de-personas", async (string? ids, SgdiDbContext db, ServicioProductor productor, CancellationToken ct) =>
        {
            var lista = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).Take(20).ToList();
            var unidades = await db.Usuarios.AsNoTracking().Where(u => lista.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.UnidadId, ct);
            var rutas = await productor.ResumenesAsync(ct);
            var r = new List<object>();
            foreach (var p in lista)
            {
                var area = await productor.AreaDeUnidadAsync(unidades.GetValueOrDefault(p), ct);
                r.Add(new { personaId = p, areaId = area, area = area is { } a && rutas.TryGetValue(a, out var x) ? x.Ruta : null });
            }
            return Results.Ok(r);
        }).RequireAuthorization();
        g.MapPut("/niveles/{dimension}", GuardarNiveles).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPost("/nodos", Crear).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPut("/nodos/{id:guid}", Editar).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPost("/nodos/{id:guid}/cerrar", Cerrar).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPut("/nodos/{id:guid}/series", Series).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapGet("/pendientes", Pendientes).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPost("/asignar", Asignar).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapGet("/personas", Personas).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapGet("/plantilla", Plantilla).RequierePermiso(Permisos.EstructuraGestionar);
        g.MapPost("/importar", Importar).RequierePermiso(Permisos.EstructuraGestionar).DisableAntiforgery();
    }

    /// <summary>Personas activas que pueden ser responsables de un área o proceso.</summary>
    private static async Task<IResult> Personas(SgdiDbContext db, CancellationToken ct)
        => Results.Ok(await db.Usuarios.AsNoTracking().Where(u => u.Activo).OrderBy(u => u.NombreCompleto)
            .Select(u => new { u.Id, Nombre = u.NombreCompleto, u.Cargo, Unidad = u.Unidad != null ? u.Unidad.Nombre : null }).ToListAsync(ct));

    private const string EncabezadoCsv = "dimension;codigo;nombre;nivel;padre;unidad;responsable;descripcion;vigente_desde";

    private static IResult Plantilla()
    {
        var csv = EncabezadoCsv + "\n" +
            "organica;FONDO;Fondo documental de la empresa;Fondo;;;;;\n" +
            "organica;ADM;Dirección Administrativa;Sección;FONDO;;;Administra recursos;2026-01-01\n" +
            "organica;ADM-TES;Tesorería;Subsección;ADM;;;;\n" +
            "procesos;MP-01;Gestión administrativa;Macroproceso;;;;;\n" +
            "procesos;P-01;Contratación;Proceso;MP-01;;;Adquisición de bienes y servicios;\n";
        return Results.File(new System.Text.UTF8Encoding(true).GetPreamble().Concat(System.Text.Encoding.UTF8.GetBytes(csv)).ToArray(), "text/csv", "plantilla-estructura.csv");
    }

    private sealed record FilaNodo(int Fila, DimensionProductor Dimension, string Codigo, string Nombre, NivelEstructura Nivel, string? Padre, Guid? Unidad, Guid? Responsable,
        string? Descripcion, DateOnly? Desde);

    /// <summary>
    /// Carga masiva de la estructura desde CSV (UTF-8, «;» o «,»). Crea los nodos nuevos y actualiza los existentes por código;
    /// con <c>simular=true</c> solo valida y devuelve los errores por fila. Todo o nada.
    /// </summary>
    private static async Task<IResult> Importar(HttpRequest req, SgdiDbContext db, IRegistroBitacora bitacora, ServicioProductor productor, CancellationToken ct, bool simular = true)
    {
        if (!req.HasFormContentType) return Respuestas.Error("Envíe el archivo como formulario multipart.");
        var archivo = (await req.ReadFormAsync(ct)).Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte el archivo CSV.");
        if (archivo.Length > 2 * 1024 * 1024) return Respuestas.Validacion("archivo", "El archivo supera 2 MB.");
        List<Dictionary<string, string>> tabla;
        using (var r = new StreamReader(archivo.OpenReadStream(), System.Text.Encoding.UTF8, true)) tabla = Csv.Leer(r);
        var errores = new List<object>();
        void Error(int fila, string? codigo, string m) => errores.Add(new { fila, codigo, mensaje = m });
        if (tabla.Count == 0) Error(0, null, "El archivo no trae filas (use la plantilla).");
        if (tabla.Count > 2000) Error(0, null, "Máximo 2000 filas por archivo.");

        var niveles = await db.NivelesEstructura.ToListAsync(ct);
        var unidades = await db.Unidades.AsNoTracking().ToDictionaryAsync(u => u.Codigo, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo).ToDictionaryAsync(u => u.NombreUsuario, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        var existentes = await db.NodosProductores.Include(n => n.Nivel).ToListAsync(ct);
        var filas = new List<FilaNodo>();
        var vistos = new HashSet<(DimensionProductor, string)>();
        for (var i = 0; i < Math.Min(tabla.Count, 2000); i++)
        {
            var f = tabla[i]; var n = i + 2;
            var codigo = f.GetValueOrDefault("codigo", "").Trim().ToUpperInvariant();
            DimensionProductor dim;
            switch (f.GetValueOrDefault("dimension", "").Trim().ToLowerInvariant())
            {
                case "organica" or "orgánica" or "area" or "área": dim = DimensionProductor.Organica; break;
                case "procesos" or "proceso": dim = DimensionProductor.Procesos; break;
                default: Error(n, codigo, "Dimensión: use organica o procesos."); continue;
            }
            if (codigo.Length is 0 or > 40) { Error(n, codigo, "Falta el código (máximo 40 caracteres)."); continue; }
            if (!vistos.Add((dim, codigo))) { Error(n, codigo, "Código repetido en el archivo."); continue; }
            var nombre = f.GetValueOrDefault("nombre", "").Trim();
            if (nombre.Length is 0 or > 200) Error(n, codigo, "Falta el nombre (máximo 200 caracteres).");
            var nivel = niveles.FirstOrDefault(x => x.Dimension == dim && string.Equals(x.Nombre, f.GetValueOrDefault("nivel", "").Trim(), StringComparison.OrdinalIgnoreCase));
            if (nivel is null) { Error(n, codigo, $"El nivel «{f.GetValueOrDefault("nivel")}» no existe en esa estructura."); continue; }
            Guid? unidad = null;
            if (f.GetValueOrDefault("unidad") is { Length: > 0 } cu)
            {
                if (dim == DimensionProductor.Procesos) Error(n, codigo, "La unidad se liga solo en la estructura orgánica.");
                else if (unidades.TryGetValue(cu.Trim(), out var u)) unidad = u; else Error(n, codigo, $"La unidad «{cu}» no existe.");
            }
            Guid? resp = null;
            if (f.GetValueOrDefault("responsable") is { Length: > 0 } ru) { if (usuarios.TryGetValue(ru.Trim(), out var u)) resp = u; else Error(n, codigo, $"El responsable «{ru}» no existe o está inactivo."); }
            DateOnly? desde = null;
            if (f.GetValueOrDefault("vigente_desde") is { Length: > 0 } fd)
            {
                if (DateOnly.TryParseExact(fd.Trim(), "yyyy-MM-dd", out var d)) desde = d; else Error(n, codigo, "vigente_desde: use AAAA-MM-DD.");
            }
            var padre = f.GetValueOrDefault("padre", "").Trim().ToUpperInvariant();
            var desc = f.GetValueOrDefault("descripcion", "").Trim();
            filas.Add(new FilaNodo(n, dim, codigo, nombre, nivel, padre.Length == 0 ? null : padre, unidad, resp, desc.Length == 0 ? null : desc[..Math.Min(desc.Length, 1000)], desde));
        }

        // Jerarquía: el padre está en el archivo o ya existe, va en un nivel superior y no hay ciclos.
        int? OrdenDe(DimensionProductor d, string codigo) =>
            filas.FirstOrDefault(x => x.Dimension == d && x.Codigo == codigo)?.Nivel.Orden ?? existentes.FirstOrDefault(x => x.Dimension == d && x.Codigo == codigo)?.Nivel?.Orden;
        string? PadreDe(DimensionProductor d, string codigo)
        {
            if (filas.FirstOrDefault(x => x.Dimension == d && x.Codigo == codigo) is { } fx) return fx.Padre;
            var e = existentes.FirstOrDefault(x => x.Dimension == d && x.Codigo == codigo);
            return e?.PadreId is { } pid ? existentes.FirstOrDefault(x => x.Id == pid)?.Codigo : null;
        }
        foreach (var f in filas)
        {
            if (f.Padre is null)
            {
                if (niveles.Any(x => x.Dimension == f.Dimension && x.Orden < f.Nivel.Orden)) Error(f.Fila, f.Codigo, "Indique el padre: solo el primer nivel va en la raíz.");
                continue;
            }
            if (OrdenDe(f.Dimension, f.Padre) is not { } op) { Error(f.Fila, f.Codigo, $"El padre «{f.Padre}» no está en el archivo ni en la estructura."); continue; }
            if (op >= f.Nivel.Orden) Error(f.Fila, f.Codigo, "El padre debe estar en un nivel superior.");
            var x = f.Padre;
            for (var k = 0; x is not null && k < 20; k++, x = PadreDe(f.Dimension, x))
                if (x == f.Codigo) { Error(f.Fila, f.Codigo, "La jerarquía forma un ciclo."); break; }
        }

        int nuevos = filas.Count(f => !existentes.Any(e => e.Dimension == f.Dimension && e.Codigo == f.Codigo)), actualizados = filas.Count - nuevos;
        if (errores.Count > 0 || simular)
            return Results.Ok(new { simulacion = true, nuevos, actualizados, totalErrores = errores.Count, errores = errores.Take(500) });

        var porCodigo = existentes.ToDictionary(e => (e.Dimension, e.Codigo));
        foreach (var f in filas)
        {
            if (!porCodigo.TryGetValue((f.Dimension, f.Codigo), out var e))
            {
                e = new NodoProductor { Dimension = f.Dimension, Codigo = f.Codigo, Nombre = f.Nombre, VigenteDesde = f.Desde ?? DateOnly.FromDateTime(DateTime.UtcNow) };
                db.NodosProductores.Add(e);
                porCodigo[(f.Dimension, f.Codigo)] = e;
            }
            e.Nombre = f.Nombre; e.NivelId = f.Nivel.Id; e.Descripcion = f.Descripcion ?? e.Descripcion;
            e.UnidadId = f.Unidad ?? e.UnidadId; e.ResponsableId = f.Responsable ?? e.ResponsableId; e.VigenteDesde = f.Desde ?? e.VigenteDesde;
        }
        foreach (var f in filas) porCodigo[(f.Dimension, f.Codigo)].PadreId = f.Padre is null ? null : porCodigo[(f.Dimension, f.Padre)].Id;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "estructura.importacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Carga masiva de la estructura archivística: {nuevos} nodo(s) nuevo(s) y {actualizados} actualizado(s) desde «{Path.GetFileName(archivo.FileName)}».",
            Detalle: new { nuevos, actualizados }), ct);
        return Results.Ok(new { simulacion = false, nuevos, actualizados, totalErrores = 0, errores = Array.Empty<object>() });
    }

    private static bool Vigente(NodoProductor n, DateOnly hoy) => n.Activo && (n.VigenteHasta is null || n.VigenteHasta >= hoy);

    private static async Task<IResult> Obtener(DimensionProductor? dimension, SgdiDbContext db, ServicioProductor productor, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var niveles = await db.NivelesEstructura.AsNoTracking().Where(n => dimension == null || n.Dimension == dimension).OrderBy(n => n.Dimension).ThenBy(n => n.Orden).ToListAsync(ct);
        var nodos = await db.NodosProductores.AsNoTracking().Include(n => n.Nivel).Include(n => n.Unidad).Where(n => dimension == null || n.Dimension == dimension)
            .OrderBy(n => n.Orden).ThenBy(n => n.Codigo).ToListAsync(ct);
        var rutas = await productor.ResumenesAsync(ct);
        var expArea = await db.Expedientes.AsNoTracking().Where(e => e.AreaProductoraId != null).GroupBy(e => e.AreaProductoraId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var expProc = await db.Expedientes.AsNoTracking().Where(e => e.ProcesoProductorId != null).GroupBy(e => e.ProcesoProductorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var docArea = await db.Documentos.AsNoTracking().Where(e => e.AreaProductoraId != null).GroupBy(e => e.AreaProductoraId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var docProc = await db.Documentos.AsNoTracking().Where(e => e.ProcesoProductorId != null).GroupBy(e => e.ProcesoProductorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var series = await db.SeriesProductores.AsNoTracking().Select(s => new { s.NodoId, s.Serie!.Codigo }).ToListAsync(ct);
        var responsables = await db.Usuarios.AsNoTracking().Where(u => nodos.Select(n => n.ResponsableId).Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        return Results.Ok(new
        {
            modelo = await productor.ModeloAsync(ct),
            niveles = niveles.Select(n => new { n.Id, n.Dimension, n.Orden, n.Nombre, n.AdmiteDocumentos }),
            nodos = nodos.Select(n => new NodoProductorDto(n.Id, n.Dimension, n.NivelId, n.Nivel!.Nombre, n.Codigo, n.Nombre, n.Descripcion, n.PadreId, n.UnidadId, n.Unidad?.Nombre,
                n.ResponsableId, n.ResponsableId is { } r && responsables.TryGetValue(r, out var rn) ? rn : null, n.VigenteDesde, n.VigenteHasta, n.Activo, Vigente(n, hoy),
                n.Nivel.AdmiteDocumentos, rutas[n.Id].Ruta,
                expArea.GetValueOrDefault(n.Id) + expProc.GetValueOrDefault(n.Id), docArea.GetValueOrDefault(n.Id) + docProc.GetValueOrDefault(n.Id),
                series.Where(s => s.NodoId == n.Id).Select(s => s.Codigo).ToList())),
        });
    }

    /// <summary>Opciones para los formularios: modelo vigente, áreas y procesos utilizables y el área sugerida para la persona.</summary>
    private static async Task<IResult> Opciones(HttpContext http, SgdiDbContext db, ServicioProductor productor, IServicioParametros parametros, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(DateTime.UtcNow);
        var rutas = await productor.ResumenesAsync(ct);
        var utiles = await db.NodosProductores.AsNoTracking().Where(n => n.Activo && (n.VigenteHasta == null || n.VigenteHasta >= hoy) && n.Nivel!.AdmiteDocumentos)
            .Select(n => new { n.Id, n.Dimension, n.Codigo }).ToListAsync(ct);
        var series = (await db.SeriesProductores.AsNoTracking().Select(s => new { s.NodoId, s.Serie!.Codigo }).ToListAsync(ct))
            .GroupBy(s => s.NodoId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(x => x.Codigo).Order().ToList());
        OpcionNodo[] De(DimensionProductor d) => utiles.Where(n => n.Dimension == d)
            .Select(n => new OpcionNodo(n.Id, n.Codigo, rutas[n.Id].Ruta, series.GetValueOrDefault(n.Id))).OrderBy(o => o.Ruta).ToArray();
        var unidad = await db.Usuarios.AsNoTracking().Where(u => u.Id == http.User.IdObligatorio()).Select(u => u.UnidadId).FirstOrDefaultAsync(ct);
        return Results.Ok(new { modelo = await productor.ModeloAsync(ct), areas = De(DimensionProductor.Organica), procesos = De(DimensionProductor.Procesos),
            areaSugerida = await productor.AreaDeUnidadAsync(unidad, ct),
            validarSerie = await parametros.BooleanoAsync(ClavesParametro.ValidarSerieProductor, false, ct) });
    }

    private static async Task<IResult> GuardarNiveles(DimensionProductor dimension, IReadOnlyList<NivelDto> niveles, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (niveles.Count is 0 or > 8) return Respuestas.Validacion("niveles", "Defina entre 1 y 8 niveles.");
        if (!niveles.Any(n => n.AdmiteDocumentos)) return Respuestas.Validacion("niveles", "Al menos un nivel debe admitir documentos.");
        if (niveles.Any(n => string.IsNullOrWhiteSpace(n.Nombre))) return Respuestas.Validacion("niveles", "Cada nivel necesita un nombre.");
        var actuales = await db.NivelesEstructura.Where(n => n.Dimension == dimension).ToListAsync(ct);
        var quitar = actuales.Where(a => niveles.All(n => n.Id != a.Id)).ToList();
        foreach (var q in quitar)
            if (await db.NodosProductores.AnyAsync(n => n.NivelId == q.Id, ct)) return Respuestas.Validacion("niveles", $"El nivel «{q.Nombre}» tiene nodos: muévalos antes de quitarlo.");
        db.NivelesEstructura.RemoveRange(quitar);
        // El orden se reescribe en dos pasos para no chocar con el índice único (dimensión, orden).
        foreach (var a in actuales) a.Orden += 100;
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < niveles.Count; i++)
        {
            var n = niveles[i];
            var e = n.Id is { } id ? actuales.FirstOrDefault(a => a.Id == id) : null;
            if (e is null) db.NivelesEstructura.Add(e = new NivelEstructura { Dimension = dimension, Nombre = n.Nombre.Trim() });
            e.Nombre = n.Nombre.Trim();
            e.Orden = i + 1;
            e.AdmiteDocumentos = n.AdmiteDocumentos;
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "estructura.niveles", Severidad: SeveridadEvento.Media,
            Descripcion: $"Niveles de la estructura {(dimension == DimensionProductor.Organica ? "orgánica" : "por procesos")}: {string.Join(" › ", niveles.Select(n => n.Nombre))}."), ct);
        return Results.NoContent();
    }

    private static async Task<IResult?> ValidarNodoAsync(SolicitudNodoProductor s, Guid? id, SgdiDbContext db, CancellationToken ct)
    {
        var nivel = await db.NivelesEstructura.AsNoTracking().FirstOrDefaultAsync(n => n.Id == s.NivelId && n.Dimension == s.Dimension, ct);
        if (nivel is null) return Respuestas.Validacion("nivelId", "El nivel no pertenece a esta estructura.");
        if (await db.NodosProductores.AnyAsync(n => n.Dimension == s.Dimension && n.Codigo == s.Codigo.Trim() && n.Id != id, ct)) return Respuestas.Validacion("codigo", "Ya existe un nodo con ese código.");
        if (s.PadreId is { } pid)
        {
            var padre = await db.NodosProductores.AsNoTracking().Include(n => n.Nivel).FirstOrDefaultAsync(n => n.Id == pid, ct);
            if (padre is null || padre.Dimension != s.Dimension) return Respuestas.Validacion("padreId", "El nodo superior no pertenece a esta estructura.");
            if (padre.Nivel!.Orden >= nivel.Orden) return Respuestas.Validacion("nivelId", $"Debajo de un «{padre.Nivel.Nombre}» va un nivel inferior.");
            // Sin ciclos: el padre no puede ser el mismo nodo ni uno de sus descendientes.
            for (Guid? x = pid; x is { } v && id is not null; x = await db.NodosProductores.Where(n => n.Id == v).Select(n => n.PadreId).FirstOrDefaultAsync(ct))
                if (v == id) return Respuestas.Validacion("padreId", "Un nodo no puede quedar debajo de sí mismo.");
        }
        else if (await db.NivelesEstructura.AnyAsync(n => n.Dimension == s.Dimension && n.Orden < nivel.Orden, ct))
            return Respuestas.Validacion("padreId", "Indique el nodo superior: solo el primer nivel va en la raíz.");
        if (s.Dimension == DimensionProductor.Procesos && s.UnidadId is not null) return Respuestas.Validacion("unidadId", "La unidad administrativa se liga solo en la estructura orgánica.");
        if (s.ResponsableId is { } rid && !await db.Usuarios.AnyAsync(u => u.Id == rid && u.Activo, ct)) return Respuestas.Validacion("responsableId", "La persona responsable no existe o está inactiva.");
        return null;
    }

    private static async Task<IResult> Crear(SolicitudNodoProductor s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarNodoAsync(s, null, db, ct) is { } e) return e;
        var n = new NodoProductor
        {
            Dimension = s.Dimension, NivelId = s.NivelId, Codigo = s.Codigo.Trim(), Nombre = s.Nombre.Trim(), Descripcion = s.Descripcion?.Trim(), PadreId = s.PadreId,
            UnidadId = s.UnidadId, ResponsableId = s.ResponsableId, VigenteDesde = s.VigenteDesde ?? DateOnly.FromDateTime(DateTime.UtcNow),
        };
        db.NodosProductores.Add(n);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "estructura.nodo", Descripcion: $"Alta de «{n.Codigo} {n.Nombre}» en la estructura {Nombre(n.Dimension)}.",
            EntidadTipo: "NodoProductor", EntidadId: n.Id.ToString()), ct);
        return Results.Ok(new { n.Id });
    }

    private static string Nombre(DimensionProductor d) => d == DimensionProductor.Organica ? "orgánica" : "por procesos";

    private static async Task<IResult> Editar(Guid id, SolicitudNodoProductor s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var n = await db.NodosProductores.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El nodo");
        if (n.Dimension != s.Dimension) return Respuestas.Validacion("dimension", "Un nodo no cambia de estructura.");
        if (await ValidarNodoAsync(s, id, db, ct) is { } e) return e;
        n.NivelId = s.NivelId; n.Codigo = s.Codigo.Trim(); n.Nombre = s.Nombre.Trim(); n.Descripcion = s.Descripcion?.Trim(); n.PadreId = s.PadreId;
        n.UnidadId = s.UnidadId; n.ResponsableId = s.ResponsableId; n.VigenteDesde = s.VigenteDesde ?? n.VigenteDesde;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "estructura.nodo", Descripcion: $"Cambio de «{n.Codigo} {n.Nombre}».",
            EntidadTipo: "NodoProductor", EntidadId: n.Id.ToString()), ct);
        return Results.NoContent();
    }

    /// <summary>Cierra la vigencia de un nodo (reestructuración). Lo ya producido conserva su productor; lo nuevo ya no puede usarlo.</summary>
    private static async Task<IResult> Cerrar(Guid id, SolicitudCerrarNodo s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var n = await db.NodosProductores.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("El nodo");
        var fecha = s.Fecha ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var hijos = await db.NodosProductores.AnyAsync(x => x.PadreId == id && x.Activo && (x.VigenteHasta == null || x.VigenteHasta > fecha), ct);
        if (hijos) return Respuestas.Error("Tiene nodos vigentes debajo: ciérrelos o muévalos primero.", 409);
        var abiertos = await db.Expedientes.CountAsync(e => (e.AreaProductoraId == id || e.ProcesoProductorId == id) && e.Estado == Dominio.Documentos.EstadoExpediente.Abierto, ct);
        n.VigenteHasta = fecha;
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, "estructura.cierre", Severidad: SeveridadEvento.Media,
            Descripcion: $"Cierre de «{n.Codigo} {n.Nombre}» al {fecha:yyyy-MM-dd}. Motivo: {s.Motivo.Trim()}", EntidadTipo: "NodoProductor", EntidadId: n.Id.ToString()), ct);
        return Results.Ok(new { expedientesAbiertos = abiertos });
    }

    private static async Task<IResult> Series(Guid id, IReadOnlyList<Guid> series, SgdiDbContext db, CancellationToken ct)
    {
        if (!await db.NodosProductores.AnyAsync(n => n.Id == id, ct)) return Respuestas.NoEncontrado("El nodo");
        var validas = await db.Clasificacion.Where(c => series.Contains(c.Id) && c.Tipo != TipoNodoClasificacion.Seccion).Select(c => c.Id).ToListAsync(ct);
        if (validas.Count != series.Distinct().Count()) return Respuestas.Validacion("series", "Elija series o subseries del cuadro de clasificación.");
        await db.SeriesProductores.Where(s => s.NodoId == id).ExecuteDeleteAsync(ct);
        foreach (var s in validas) db.SeriesProductores.Add(new SerieProductor { NodoId = id, SerieId = s });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    /// <summary>Expedientes y documentos sueltos que no cumplen el modelo (por ejemplo, tras cambiarlo o al migrar).</summary>
    private static async Task<IResult> Pendientes(SgdiDbContext db, ServicioProductor productor, CancellationToken ct)
    {
        var modelo = await productor.ModeloAsync(ct);
        var area = ModelosProductor.ExigeArea(modelo);
        var proc = ModelosProductor.ExigeProceso(modelo);
        var cualquiera = modelo == ModelosProductor.Cualquiera;
        var exps = db.Expedientes.AsNoTracking().Where(e => e.Fase != FaseArchivo.Eliminado &&
            ((area && e.AreaProductoraId == null) || (proc && e.ProcesoProductorId == null) || (cualquiera && e.AreaProductoraId == null && e.ProcesoProductorId == null)));
        var docs = db.Documentos.AsNoTracking().Where(d => d.ExpedienteId == null && d.Estado != Dominio.Documentos.EstadoDocumento.Eliminado &&
            ((area && d.AreaProductoraId == null) || (proc && d.ProcesoProductorId == null) || (cualquiera && d.AreaProductoraId == null && d.ProcesoProductorId == null)));
        return Results.Ok(new
        {
            modelo,
            totalExpedientes = await exps.CountAsync(ct),
            totalDocumentos = await docs.CountAsync(ct),
            expedientes = await exps.OrderBy(e => e.Codigo).Take(200).Select(e => new { e.Id, e.Codigo, e.Titulo, Unidad = e.Unidad != null ? e.Unidad.Nombre : null, e.AreaProductoraId, e.ProcesoProductorId }).ToListAsync(ct),
            documentos = await docs.OrderBy(d => d.Codigo).Take(200).Select(d => new { d.Id, d.Codigo, d.Titulo, Unidad = d.Unidad != null ? d.Unidad.Nombre : null, d.AreaProductoraId, d.ProcesoProductorId }).ToListAsync(ct),
        });
    }

    /// <summary>Asigna productor a varios expedientes o documentos sueltos; los documentos de un expediente lo heredan.</summary>
    private static async Task<IResult> Asignar(SolicitudAsignar s, SgdiDbContext db, ServicioProductor productor, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (s.Ids.Count is 0 or > 500) return Respuestas.Validacion("ids", "Elija entre 1 y 500 registros.");
        if (s.AreaProductoraId is null && s.ProcesoProductorId is null) return Respuestas.Validacion("areaProductoraId", "Indique el área o el proceso.");
        // Al asignar en bloque solo se exige que lo indicado sea válido; cada registro conserva lo que ya tenía en la otra dimensión.
        var r = await productor.ValidarNodosAsync(s.AreaProductoraId, s.ProcesoProductorId, ct);
        if (!r.Ok) return Respuestas.Validacion(r.Campo!, r.Error!);
        int n;
        if (s.Tipo == "Expediente")
        {
            var q = db.Expedientes.Where(e => s.Ids.Contains(e.Id));
            if (s.AreaProductoraId is { } a) await q.ExecuteUpdateAsync(u => u.SetProperty(e => e.AreaProductoraId, a), ct);
            if (s.ProcesoProductorId is { } p) await q.ExecuteUpdateAsync(u => u.SetProperty(e => e.ProcesoProductorId, p), ct);
            var docs = db.Documentos.Where(d => d.ExpedienteId != null && s.Ids.Contains(d.ExpedienteId.Value));
            if (s.AreaProductoraId is { } a2) await docs.ExecuteUpdateAsync(u => u.SetProperty(d => d.AreaProductoraId, a2), ct);
            if (s.ProcesoProductorId is { } p2) await docs.ExecuteUpdateAsync(u => u.SetProperty(d => d.ProcesoProductorId, p2), ct);
            n = await q.CountAsync(ct);
        }
        else if (s.Tipo == "Documento")
        {
            var q = db.Documentos.Where(d => s.Ids.Contains(d.Id) && d.ExpedienteId == null);
            if (s.AreaProductoraId is { } a) await q.ExecuteUpdateAsync(u => u.SetProperty(d => d.AreaProductoraId, a), ct);
            if (s.ProcesoProductorId is { } p) await q.ExecuteUpdateAsync(u => u.SetProperty(d => d.ProcesoProductorId, p), ct);
            n = await q.CountAsync(ct);
        }
        else return Respuestas.Validacion("tipo", "Use Expediente o Documento.");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "estructura.asignacion", Severidad: SeveridadEvento.Media,
            Descripcion: $"Asignación de productor a {n} {(s.Tipo == "Expediente" ? "expediente(s) y sus documentos" : "documento(s) suelto(s)")}.", Detalle: new { s.Tipo, s.Ids, s.AreaProductoraId, s.ProcesoProductorId }), ct);
        return Results.Ok(new { asignados = n });
    }
}
