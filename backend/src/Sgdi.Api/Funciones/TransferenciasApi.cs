using System.ComponentModel.DataAnnotations;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudCronograma([Range(2000, 2100)] int Anio, Guid AreaId, DateOnly FechaProgramada, [MaxLength(1000)] string? Observaciones);
public sealed record SolicitudVincularActa(Guid ActaId);
public sealed record ItemRecepcion(Guid ExpedienteId, bool Recibido, [MaxLength(500)] string? Observacion);
public sealed record SolicitudRecepcion([MaxLength(2000)] string? Observaciones, IReadOnlyList<ItemRecepcion> Items);
public sealed record DatoRemision(DateOnly? Desde, DateOnly? Hasta, int Documentos, int Folios, string Soporte, string? Ubicacion);

/// <summary>
/// Transferencias al archivo central: cronograma anual por área productora, lista de remisión de cada acta (PDF y CSV) y
/// recepción con cotejo; e inventarios documentales por productor y guía del fondo.
/// </summary>
public static class Transferencias
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        var t = app.MapGroup("/api/transferencias").WithTags("Transferencias");
        t.MapGet("/cronograma", Cronograma).RequierePermiso(Permisos.DisposicionGestionar);
        t.MapPost("/cronograma", Programar).RequierePermiso(Permisos.DisposicionGestionar);
        t.MapPut("/cronograma/{id:guid}", Reprogramar).RequierePermiso(Permisos.DisposicionGestionar);
        t.MapDelete("/cronograma/{id:guid}", Quitar).RequierePermiso(Permisos.DisposicionGestionar);
        t.MapPost("/cronograma/{id:guid}/acta", Vincular).RequierePermiso(Permisos.DisposicionGestionar);
        t.MapGet("/actas/{id:guid}/remision", Remision).RequiereAlgunPermiso(Permisos.DisposicionGestionar, Permisos.DisposicionAprobar);
        t.MapPost("/actas/{id:guid}/recepcion", Recibir).RequierePermiso(Permisos.DisposicionGestionar);

        var i = app.MapGroup("/api/inventarios").WithTags("Inventarios");
        i.MapGet("/productor", InventarioProductor).RequierePermiso(Permisos.ExpedientesVer);
        i.MapGet("/guia", Guia).RequierePermiso(Permisos.ExpedientesVer);
    }

    /// <summary>Datos de inventario de cada expediente: fechas extremas, documentos, folios, soporte y ubicación física.</summary>
    internal static async Task<Dictionary<Guid, DatoRemision>> DatosRemisionAsync(SgdiDbContext db, IReadOnlyCollection<Guid> expedientes, CancellationToken ct)
    {
        if (expedientes.Count == 0) return [];
        var exps = await db.Expedientes.AsNoTracking().Where(e => expedientes.Contains(e.Id))
            .Select(e => new { e.Id, e.CreadoEn, e.CerradoEn, e.TieneFisico, e.UbicacionId }).ToListAsync(ct);
        var docs = await db.Documentos.AsNoTracking().Where(d => d.ExpedienteId != null && expedientes.Contains(d.ExpedienteId.Value) && d.Estado != EstadoDocumento.Eliminado && d.TipoDocumental != "IDX")
            .Select(d => new { Exp = d.ExpedienteId!.Value, d.FechaDocumento, d.CreadoEn, d.Soporte, Paginas = d.Versiones.OrderByDescending(v => v.Numero).Select(v => v.Paginas).FirstOrDefault() })
            .ToListAsync(ct);
        var ubicaciones = exps.Any(e => e.UbicacionId != null) ? await db.Ubicaciones.AsNoTracking().ToDictionaryAsync(u => u.Id, ct) : null;
        return exps.ToDictionary(e => e.Id, e =>
        {
            var propios = docs.Where(d => d.Exp == e.Id).ToList();
            var fechas = propios.Select(d => d.FechaDocumento ?? DateOnly.FromDateTime(d.CreadoEn.UtcDateTime)).ToList();
            var electronicos = propios.Any(d => d.Soporte != "PAP");
            var soporte = e.TieneFisico ? (electronicos ? "Híbrido" : "Papel") : "Electrónico";
            return new DatoRemision(
                fechas.Count > 0 ? fechas.Min() : DateOnly.FromDateTime(e.CreadoEn.UtcDateTime),
                fechas.Count > 0 ? fechas.Max() : e.CerradoEn is { } c ? DateOnly.FromDateTime(c.UtcDateTime) : null,
                propios.Count, propios.Sum(d => d.Paginas ?? 1), soporte,
                ubicaciones is null ? null : ArchivoFisico.Ruta(e.UbicacionId, ubicaciones));
        });
    }

    // ───────────── Cronograma ─────────────

    private static async Task<IResult> Cronograma(SgdiDbContext db, ServicioProductor productor, TimeProvider reloj, CancellationToken ct, int? anio = null)
    {
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var a = anio ?? hoy.Year;
        var rutas = await productor.ResumenesAsync(ct);
        var filas = await db.CronogramasTransferencia.AsNoTracking().Where(c => c.Anio == a).OrderBy(c => c.FechaProgramada)
            .Select(c => new { c.Id, c.Anio, c.AreaId, c.FechaProgramada, c.Observaciones, c.ActaId, Acta = c.Acta != null ? c.Acta.Codigo : null, EstadoActa = c.Acta != null ? (EstadoActa?)c.Acta.Estado : null, Recibida = c.Acta != null && c.Acta.RecibidoEn != null })
            .ToListAsync(ct);
        // Expedientes listos para transferir por área: cerrados en gestión, sin bloqueo y con el plazo de gestión vencido.
        var series = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(s => s.Codigo, ct);
        var cerrados = await db.Expedientes.AsNoTracking().Where(e => e.Fase == FaseArchivo.Gestion && e.Estado == EstadoExpediente.Cerrado && !e.BloqueoLegal && e.AreaProductoraId != null).ToListAsync(ct);
        var ahora = reloj.GetUtcNow();
        var listos = cerrados.Where(e => Retencion.VenceGestion(e, e.Serie is null ? null : series.GetValueOrDefault(e.Serie)) is { } v && v <= ahora)
            .GroupBy(e => e.AreaProductoraId!.Value).ToDictionary(g => g.Key, g => g.Count());
        return Results.Ok(filas.Select(c => new
        {
            c.Id, c.Anio, c.AreaId, Area = rutas.TryGetValue(c.AreaId, out var r) ? r.Ruta : null, Codigo = rutas.TryGetValue(c.AreaId, out var r2) ? r2.Codigo : null,
            c.FechaProgramada, c.Observaciones, c.ActaId, c.Acta, c.Recibida,
            Estado = c.EstadoActa == EstadoActa.Ejecutada ? (c.Recibida ? "Recibida" : "Transferida") : c.ActaId is not null ? "En curso" : c.FechaProgramada < hoy ? "Atrasada" : "Programada",
            Listos = listos.GetValueOrDefault(c.AreaId),
        }));
    }

    private static async Task<IResult?> ValidarAreaAsync(Guid areaId, SgdiDbContext db, CancellationToken ct)
        => await db.NodosProductores.AnyAsync(n => n.Id == areaId && n.Dimension == DimensionProductor.Organica && n.Activo, ct)
            ? null : Respuestas.Validacion("areaId", "Elija un área de la estructura orgánica.");

    private static async Task<IResult> Programar(SolicitudCronograma s, SgdiDbContext db, IRegistroBitacora bitacora, CancellationToken ct)
    {
        if (await ValidarAreaAsync(s.AreaId, db, ct) is { } e) return e;
        if (s.FechaProgramada.Year != s.Anio) return Respuestas.Validacion("fechaProgramada", "La fecha debe caer en el año del cronograma.");
        if (await db.CronogramasTransferencia.AnyAsync(c => c.Anio == s.Anio && c.AreaId == s.AreaId && c.ActaId == null, ct))
            return Respuestas.Validacion("areaId", "El área ya tiene una transferencia pendiente en ese año.");
        var c = new CronogramaTransferencia { Anio = s.Anio, AreaId = s.AreaId, FechaProgramada = s.FechaProgramada, Observaciones = s.Observaciones?.Trim() };
        db.CronogramasTransferencia.Add(c);
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "transferencia.programada", Descripcion: $"Transferencia programada para {s.FechaProgramada:yyyy-MM-dd}.",
            EntidadTipo: "CronogramaTransferencia", EntidadId: c.Id.ToString()), ct);
        return Results.Ok(new { c.Id });
    }

    private static async Task<IResult> Reprogramar(Guid id, SolicitudCronograma s, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.CronogramasTransferencia.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("La transferencia programada");
        if (await ValidarAreaAsync(s.AreaId, db, ct) is { } e) return e;
        if (s.FechaProgramada.Year != s.Anio) return Respuestas.Validacion("fechaProgramada", "La fecha debe caer en el año del cronograma.");
        c.Anio = s.Anio; c.AreaId = s.AreaId; c.FechaProgramada = s.FechaProgramada; c.Observaciones = s.Observaciones?.Trim();
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Quitar(Guid id, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.CronogramasTransferencia.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("La transferencia programada");
        if (c.ActaId is not null) return Respuestas.Error("Ya tiene un acta: no se quita del cronograma.", 409);
        db.CronogramasTransferencia.Remove(c);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Vincular(Guid id, SolicitudVincularActa s, SgdiDbContext db, CancellationToken ct)
    {
        var c = await db.CronogramasTransferencia.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (c is null) return Respuestas.NoEncontrado("La transferencia programada");
        if (!await db.Actas.AnyAsync(a => a.Id == s.ActaId && a.Tipo == TipoActa.Transferencia && a.Estado != EstadoActa.Rechazada, ct))
            return Respuestas.Validacion("actaId", "Elija un acta de transferencia vigente.");
        c.ActaId = s.ActaId;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    // ───────────── Lista de remisión y recepción ─────────────

    private static async Task<IResult> Remision(Guid id, SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, HttpContext http, CancellationToken ct, string formato = "pdf")
    {
        var a = await db.Actas.AsNoTracking().Include(x => x.Expedientes).Include(x => x.Documentos).Include(x => x.Creador).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El acta");
        var filas = a.Expedientes.OrderBy(e => e.Codigo).Select(e => new FilaInventario(e.Codigo, e.Titulo, e.Serie, e.Productor, e.FechaInicial, e.FechaFinal, e.Documentos, e.Folios,
                e.Soporte, e.Ubicacion, e.Recibido == false ? $"no recibido: {e.ObservacionRecepcion}" : e.ObservacionRecepcion))
            .Concat(a.Documentos.OrderBy(d => d.Codigo).Select(d => new FilaInventario(d.Codigo, d.Titulo, null, d.Productor, null, null, 1, null, "Electrónico", null, "documento suelto")))
            .ToList();
        var titulo = a.Tipo switch { TipoActa.Transferencia => "Lista de remisión al archivo central", TipoActa.Conservacion => "Lista de remisión al archivo histórico", _ => "Inventario del acta de eliminación" };
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "transferencia.remision", Descripcion: $"Descarga de la lista de remisión de {a.Codigo} ({formato}).",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString()), ct);
        if (formato == "csv") return Csv(filas, $"remision-{a.Codigo}.csv");
        var recibio = a.RecibidoPor is { } r ? await db.Usuarios.AsNoTracking().Where(u => u.Id == r).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) : null;
        var encabezado = new List<DatoEncabezado>
        {
            new("Acta", a.Codigo), new("Estado", a.Estado.ToString()), new("Propuso", a.Creador?.NombreCompleto ?? "—"),
        };
        if (a.Acuerdo is not null) encabezado.Add(new("Acuerdo", a.Acuerdo));
        if (a.EjecutadoEn is { } ej) encabezado.Add(new("Ejecutada", ej.ToString("yyyy-MM-dd")));
        if (a.RecibidoEn is { } re) encabezado.Add(new("Recibida", $"{re:yyyy-MM-dd} por {recibio}"));
        if (a.AvalNumero is not null) encabezado.Add(new("Aval", $"{a.AvalEntidad}, resolución {a.AvalNumero} del {a.AvalFecha:yyyy-MM-dd}"));
        var pdf = GeneradoresArchivo.Inventario(new DatosInventario(
            await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            titulo, a.Codigo, encabezado, filas, DateTimeOffset.UtcNow, await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC",
            await NombreAsync(db, http.User.IdObligatorio(), ct), ["Entrega (archivo de gestión)", "Recibe (archivo central)"]));
        return Results.File(pdf, "application/pdf", $"remision-{a.Codigo}.pdf");
    }

    private static async Task<string> NombreAsync(SgdiDbContext db, Guid id, CancellationToken ct)
        => await db.Usuarios.AsNoTracking().Where(u => u.Id == id).Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "—";

    private static IResult Csv(IEnumerable<FilaInventario> filas, string nombre)
    {
        var sb = new StringBuilder("Código;Título;Serie;Productor;Fecha inicial;Fecha final;Documentos;Folios;Soporte;Ubicación;Observación\r\n");
        foreach (var f in filas)
            sb.Append(string.Join(';', CsvSeguro.Celda(f.Codigo), CsvSeguro.Celda(f.Titulo), CsvSeguro.Celda(f.Serie), CsvSeguro.Celda(f.Productor),
                f.Desde?.ToString("yyyy-MM-dd") ?? "", f.Hasta?.ToString("yyyy-MM-dd") ?? "", f.Documentos, f.Folios?.ToString() ?? "",
                CsvSeguro.Celda(f.Soporte), CsvSeguro.Celda(f.Ubicacion), CsvSeguro.Celda(f.Observacion))).Append("\r\n");
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", nombre);
    }

    /// <summary>
    /// Recepción en el archivo central: coteja la lista de remisión de una transferencia ejecutada, expediente por expediente.
    /// Lo que no se recibe queda anotado (con su observación) en el acta y en la bitácora.
    /// </summary>
    private static async Task<IResult> Recibir(Guid id, SolicitudRecepcion s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var a = await db.Actas.Include(x => x.Expedientes).FirstOrDefaultAsync(x => x.Id == id, ct);
        if (a is null) return Respuestas.NoEncontrado("El acta");
        if (a.Tipo is not (TipoActa.Transferencia or TipoActa.Conservacion) || a.Estado != EstadoActa.Ejecutada)
            return Respuestas.Error("Solo se recibe una transferencia ya ejecutada.", 409);
        if (a.RecibidoEn is not null) return Respuestas.Error("La transferencia ya se recibió.", 409);
        var items = s.Items.ToDictionary(i => i.ExpedienteId);
        if (a.Expedientes.Any(e => !items.ContainsKey(e.ExpedienteId))) return Respuestas.Validacion("items", "Coteje todos los expedientes de la lista de remisión.");
        if (s.Items.Any(i => !i.Recibido && string.IsNullOrWhiteSpace(i.Observacion))) return Respuestas.Validacion("items", "Anote la observación de lo que no se recibió.");
        foreach (var e in a.Expedientes) { e.Recibido = items[e.ExpedienteId].Recibido; e.ObservacionRecepcion = items[e.ExpedienteId].Observacion?.Trim(); }
        a.RecibidoPor = http.User.IdObligatorio(); a.RecibidoEn = reloj.GetUtcNow(); a.ObservacionesRecepcion = s.Observaciones?.Trim();
        await db.SaveChangesAsync(ct);
        var faltan = a.Expedientes.Where(e => e.Recibido == false).Select(e => e.Codigo).ToList();
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "transferencia.recepcion", Severidad: faltan.Count > 0 ? SeveridadEvento.Alta : SeveridadEvento.Info,
            Descripcion: faltan.Count > 0 ? $"Recepción de {a.Codigo} con diferencias: no se recibieron {string.Join(", ", faltan)}." : $"Recepción conforme de {a.Codigo} ({a.Expedientes.Count} expediente(s)).",
            EntidadTipo: "ActaDisposicion", EntidadId: id.ToString()), ct);
        return Results.Ok(new { recibidos = a.Expedientes.Count - faltan.Count, faltantes = faltan });
    }

    // ───────────── Inventarios y guía del fondo ─────────────

    /// <summary>Inventario documental de un área o proceso (con lo que está debajo): solo lo que la persona puede ver.</summary>
    private static async Task<IResult> InventarioProductor(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioProductor productor, IServicioParametros parametros,
        IRegistroBitacora bitacora, CancellationToken ct, Guid? area = null, Guid? proceso = null, FaseArchivo? fase = null, string formato = "pdf")
    {
        if (area is null && proceso is null) return Respuestas.Validacion("area", "Indique el área o el proceso.");
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var q = ControlAccesoDocumentos.Filtrar(db.Expedientes.AsNoTracking(), sol).Where(e => e.Fase != FaseArchivo.Eliminado);
        if (area is { } a) { var ids = await productor.ConDescendientesAsync(a, ct); q = q.Where(e => e.AreaProductoraId != null && ids.Contains(e.AreaProductoraId.Value)); }
        if (proceso is { } p) { var ids = await productor.ConDescendientesAsync(p, ct); q = q.Where(e => e.ProcesoProductorId != null && ids.Contains(e.ProcesoProductorId.Value)); }
        if (fase is not null) q = q.Where(e => e.Fase == fase);
        var exps = await q.OrderBy(e => e.Codigo).Take(20000).Select(e => new
        {
            e.Id, e.Codigo, e.Titulo, e.Serie,
            Productor = (e.AreaProductora != null ? e.AreaProductora.Codigo + " · " + e.AreaProductora.Nombre : "") + (e.ProcesoProductor != null ? " / " + e.ProcesoProductor.Codigo : ""),
        }).ToListAsync(ct);
        var datos = await DatosRemisionAsync(db, exps.Select(e => e.Id).ToList(), ct);
        var filas = exps.Select(e => datos.TryGetValue(e.Id, out var d)
            ? new FilaInventario(e.Codigo, e.Titulo, e.Serie, e.Productor, d.Desde, d.Hasta, d.Documentos, d.Folios, d.Soporte, d.Ubicacion)
            : new FilaInventario(e.Codigo, e.Titulo, e.Serie, e.Productor, null, null, 0, null, null, null)).ToList();
        var rutas = await productor.ResumenesAsync(ct);
        var nombre = string.Join(" / ", new[] { area, proceso }.Where(x => x is not null).Select(x => rutas.TryGetValue(x!.Value, out var r) ? r.Ruta : "?"));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "inventario.productor", Descripcion: $"Inventario documental de {nombre} ({filas.Count} expediente(s), {formato})."), ct);
        if (formato == "csv") return Csv(filas, "inventario.csv");
        var encabezado = new List<DatoEncabezado> { new("Productor", nombre) };
        if (fase is not null) encabezado.Add(new("Archivo", fase.ToString()!));
        var pdf = GeneradoresArchivo.Inventario(new DatosInventario(
            await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            "Inventario documental", "Inventario", encabezado, filas, DateTimeOffset.UtcNow, await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC",
            await NombreAsync(db, sol.UsuarioId, ct), []));
        return Results.File(pdf, "application/pdf", "inventario.pdf");
    }

    /// <summary>Guía del fondo: cada área y proceso con sus series, volumen, fechas extremas y fases (solo cifras, sin títulos).</summary>
    private static async Task<IResult> Guia(SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var hoy = DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime);
        var nodos = await db.NodosProductores.AsNoTracking().Include(n => n.Nivel).OrderBy(n => n.Dimension).ThenBy(n => n.Orden).ThenBy(n => n.Codigo).ToListAsync(ct);
        // Todo se agrega en la base (por área y por proceso): no se cargan los expedientes a memoria.
        var vivos = db.Expedientes.AsNoTracking().Where(e => e.Fase != FaseArchivo.Eliminado);
        var docsVivos = db.Documentos.AsNoTracking().Where(d => d.ExpedienteId != null && d.Expediente!.Fase != FaseArchivo.Eliminado);
        async Task<Dictionary<Guid, (int N, DateTimeOffset Desde, DateTimeOffset Hasta)>> TotalesAsync(bool area)
            => (area
                ? await vivos.Where(e => e.AreaProductoraId != null).GroupBy(e => e.AreaProductoraId!.Value)
                    .Select(g => new { g.Key, N = g.Count(), Desde = g.Min(e => e.CreadoEn), Hasta = g.Max(e => e.CerradoEn ?? e.CreadoEn) }).ToListAsync(ct)
                : await vivos.Where(e => e.ProcesoProductorId != null).GroupBy(e => e.ProcesoProductorId!.Value)
                    .Select(g => new { g.Key, N = g.Count(), Desde = g.Min(e => e.CreadoEn), Hasta = g.Max(e => e.CerradoEn ?? e.CreadoEn) }).ToListAsync(ct))
                .ToDictionary(x => x.Key, x => (x.N, x.Desde, x.Hasta));
        async Task<Dictionary<Guid, int>> DocsAsync(bool area)
            => area
                ? await docsVivos.Where(d => d.Expediente!.AreaProductoraId != null).GroupBy(d => d.Expediente!.AreaProductoraId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct)
                : await docsVivos.Where(d => d.Expediente!.ProcesoProductorId != null).GroupBy(d => d.Expediente!.ProcesoProductorId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        async Task<ILookup<Guid, (FaseArchivo Fase, int N)>> FasesAsync(bool area)
            => (area
                ? await vivos.Where(e => e.AreaProductoraId != null).GroupBy(e => new { Nodo = e.AreaProductoraId!.Value, e.Fase }).Select(g => new { g.Key.Nodo, g.Key.Fase, N = g.Count() }).ToListAsync(ct)
                : await vivos.Where(e => e.ProcesoProductorId != null).GroupBy(e => new { Nodo = e.ProcesoProductorId!.Value, e.Fase }).Select(g => new { g.Key.Nodo, g.Key.Fase, N = g.Count() }).ToListAsync(ct))
                .ToLookup(x => x.Nodo, x => (x.Fase, x.N));
        async Task<ILookup<Guid, string>> SeriesUsadasAsync(bool area)
            => (area
                ? await vivos.Where(e => e.AreaProductoraId != null && e.Serie != null).Select(e => new { Nodo = e.AreaProductoraId!.Value, Serie = e.Serie! }).Distinct().ToListAsync(ct)
                : await vivos.Where(e => e.ProcesoProductorId != null && e.Serie != null).Select(e => new { Nodo = e.ProcesoProductorId!.Value, Serie = e.Serie! }).Distinct().ToListAsync(ct))
                .ToLookup(x => x.Nodo, x => x.Serie);
        var totales = (await TotalesAsync(true)).Concat(await TotalesAsync(false)).ToDictionary(x => x.Key, x => x.Value);
        var docsNodo = (await DocsAsync(true)).Concat(await DocsAsync(false)).ToDictionary(x => x.Key, x => x.Value);
        var fasesArea = await FasesAsync(true);
        var fasesProceso = await FasesAsync(false);
        var usadasArea = await SeriesUsadasAsync(true);
        var usadasProceso = await SeriesUsadasAsync(false);
        var totalExps = await vivos.CountAsync(ct);
        var totalDocs = await docsVivos.CountAsync(ct);
        var desde = totalExps > 0 ? await vivos.MinAsync(e => e.CreadoEn, ct) : (DateTimeOffset?)null;
        var hasta = totalExps > 0 ? await vivos.MaxAsync(e => e.CerradoEn ?? e.CreadoEn, ct) : (DateTimeOffset?)null;
        var nombresSerie = await db.Clasificacion.AsNoTracking().ToDictionaryAsync(s => s.Codigo, s => s.Nombre, ct);
        var seriesNodo = (await db.SeriesProductores.AsNoTracking().Select(s => new { s.NodoId, s.Serie!.Codigo }).ToListAsync(ct))
            .GroupBy(s => s.NodoId).ToDictionary(g => g.Key, g => g.Select(x => x.Codigo).ToHashSet());
        var porId = nodos.ToDictionary(n => n.Id);
        var hijos = nodos.Where(n => n.PadreId is not null).ToLookup(n => n.PadreId!.Value);
        int Nivel(NodoProductor n) { var k = 0; for (var p = n.PadreId; p is { } v && porId.TryGetValue(v, out var x) && k < 12; p = x.PadreId) k++; return k; }
        // Orden de árbol: cada nodo seguido de sus hijos.
        var orden = new List<NodoProductor>();
        void Agregar(NodoProductor n) { orden.Add(n); foreach (var h in hijos[n.Id]) Agregar(h); }
        foreach (var r in nodos.Where(n => n.PadreId is null || !porId.ContainsKey(n.PadreId.Value))) Agregar(r);
        string F(FaseArchivo f) => f switch { FaseArchivo.Gestion => "gestión", FaseArchivo.Central => "central", _ => "histórico" };
        DateOnly? Dia(DateTimeOffset? d) => d is { } v ? DateOnly.FromDateTime(v.UtcDateTime) : null;
        var lista = orden.Select(n =>
        {
            var organica = n.Dimension == DimensionProductor.Organica;
            var tot = totales.TryGetValue(n.Id, out var x) ? x : (N: 0, Desde: default(DateTimeOffset), Hasta: default(DateTimeOffset));
            var fases = (organica ? fasesArea : fasesProceso)[n.Id].OrderBy(f => f.Fase).ToList();
            var series = (seriesNodo.GetValueOrDefault(n.Id) ?? []).Concat((organica ? usadasArea : usadasProceso)[n.Id]).Distinct().Order()
                .Select(c => nombresSerie.TryGetValue(c, out var nom) ? $"{c} {nom}" : c).ToList();
            return new NodoGuia(Nivel(n), n.Codigo, n.Nombre, organica ? "Estructura orgánica" : "Estructura por procesos", n.Descripcion, series,
                tot.N, docsNodo.GetValueOrDefault(n.Id),
                tot.N > 0 ? Dia(tot.Desde) : null, tot.N > 0 ? Dia(tot.Hasta) : null,
                tot.N == 0 ? "sin expedientes" : string.Join(", ", fases.Select(f => $"{f.N} en {F(f.Fase)}")),
                n.Activo && (n.VigenteHasta is null || n.VigenteHasta >= hoy));
        }).ToList();
        var pdf = GeneradoresArchivo.Guia(new DatosGuia(
            await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            DateTimeOffset.UtcNow, await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC", lista, totalExps, totalDocs, Dia(desde), Dia(hasta)));
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "inventario.guia", Descripcion: "Descarga de la guía del fondo."), ct);
        return Results.File(pdf, "application/pdf", "guia-del-fondo.pdf");
    }
}
