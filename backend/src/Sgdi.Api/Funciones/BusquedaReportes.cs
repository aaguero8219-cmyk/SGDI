using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Busqueda;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones;

public sealed record ResultadoBusqueda(Guid DocumentoId, string Codigo, string Titulo, string TipoDocumental, string NivelAcceso, EstadoDocumento Estado,
    int VersionNumero, string Fragmento, float Relevancia, DateTimeOffset CreadoEn);
public sealed record SerieDato(string Clave, string Etiqueta, long Valor);
public sealed record FilaUnidad(string Unidad, int Pendientes, int Vencidas, int Atendidas, double? HorasPromedio);

/// <summary>Búsqueda en el contenido de los archivos (texto completo en español) y reportes agregados.</summary>
public static class BusquedaReportes
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/busqueda", Buscar).WithTags("Búsqueda").RequierePermiso(Permisos.DocumentosVer);
        app.MapGet("/api/busqueda/grupos", GruposBusqueda).WithTags("Búsqueda").RequierePermiso(Permisos.DocumentosVer);
        var r = app.MapGroup("/api/reportes").WithTags("Reportes");
        r.MapGet("/resumen", Resumen).RequierePermiso(Permisos.ReportesVer);
        r.MapGet("/exportar", Exportar).RequierePermiso(Permisos.ReportesVer);
    }

    /// <summary>
    /// Busca en el texto extraído con la sintaxis de buscadores web («frase exacta», -excluir, o). Se aplica el control de
    /// acceso de los documentos antes de devolver nada; el fragmento resalta las coincidencias con «».
    /// </summary>
    private static async Task<IResult> Buscar(string q, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora,
        Sgdi.Infraestructura.Archivo.ServicioProductor productor, [AsParameters] FiltroDocumentos f, CancellationToken ct, int pagina = 1, int tamano = 20)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Respuestas.Validacion("q", "Escriba al menos dos caracteres.");
        tamano = Math.Clamp(tamano, 5, 100);
        pagina = Math.Max(1, pagina);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        // Los mismos filtros de la lista de documentos (tipo, nivel, fechas, serie, área, proceso, grupo «sin…»), sin su texto.
        f.Texto = null;
        var visibles = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol), f, db, productor, ct);
        var texto = q.Trim();
        List<ResultadoBusqueda> lista;
        int total;
        if (db.Database.IsNpgsql())
        {
            var consulta = db.Contenidos.AsNoTracking()
                .Where(c => c.Estado == EstadoExtraccion.Extraido && c.Vector!.Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, texto)))
                .Join(visibles, c => c.DocumentoId, d => d.Id, (c, d) => new { c, d });
            total = await consulta.Select(x => x.d.Id).Distinct().CountAsync(ct);
            var filas = await consulta
                .Select(x => new
                {
                    x.d.Id, x.d.Codigo, x.d.Titulo, x.d.TipoDocumental, x.d.NivelAcceso, x.d.Estado, x.c.VersionNumero, x.d.CreadoEn,
                    Rango = x.c.Vector!.Rank(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, texto)),
                    Fragmento = EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, texto).GetResultHeadline(x.c.Texto!, "MaxWords=35, MinWords=12, MaxFragments=2, FragmentDelimiter= … , StartSel=«, StopSel=»"),
                })
                .OrderByDescending(x => x.Rango).Take(pagina * tamano * 3).ToListAsync(ct);
            // Un resultado por documento (su versión más relevante).
            lista = filas.GroupBy(x => x.Id).Select(g => g.First()).Skip((pagina - 1) * tamano).Take(tamano)
                .Select(x => new ResultadoBusqueda(x.Id, x.Codigo, x.Titulo, x.TipoDocumental, x.NivelAcceso, x.Estado, x.VersionNumero, x.Fragmento, x.Rango, x.CreadoEn)).ToList();
        }
        else
        {
            var filas = await db.Contenidos.AsNoTracking().Where(c => c.Texto != null && c.Texto.Contains(texto))
                .Join(visibles, c => c.DocumentoId, d => d.Id, (c, d) => new { c, d }).ToListAsync(ct);
            total = filas.Select(x => x.d.Id).Distinct().Count();
            lista = filas.GroupBy(x => x.d.Id).Select(g => g.First()).Skip((pagina - 1) * tamano).Take(tamano)
                .Select(x => new ResultadoBusqueda(x.d.Id, x.d.Codigo, x.d.Titulo, x.d.TipoDocumental, x.d.NivelAcceso, x.d.Estado, x.c.VersionNumero,
                    Recorte(x.c.Texto!, texto), 1, x.d.CreadoEn)).ToList();
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "busqueda.contenido", Descripcion: $"Búsqueda de contenido «{(texto.Length > 80 ? texto[..80] : texto)}»: {total} documentos."), ct);
        return Results.Ok(new Pagina<ResultadoBusqueda>(lista, total, pagina, tamano));
    }

    /// <summary>Documentos visibles cuyo contenido coincide con la búsqueda (para agruparlos).</summary>
    internal static IQueryable<Documento> ConContenido(IQueryable<Documento> visibles, SgdiDbContext db, string texto) => db.Database.IsNpgsql()
        ? visibles.Where(d => db.Contenidos.Any(c => c.DocumentoId == d.Id && c.Estado == EstadoExtraccion.Extraido
            && c.Vector!.Matches(EF.Functions.WebSearchToTsQuery(SgdiDbContext.ConfiguracionTexto, texto))))
        : visibles.Where(d => db.Contenidos.Any(c => c.DocumentoId == d.Id && c.Texto != null && c.Texto.Contains(texto)));

    /// <summary>Árbol de grupos (área, proceso o serie) de los resultados de una búsqueda dentro de los archivos.</summary>
    private static async Task<IResult> GruposBusqueda(HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        Sgdi.Infraestructura.Archivo.ServicioProductor productor, [AsParameters] FiltroDocumentos f, CancellationToken ct, string? q = null, string por = "area")
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Results.Ok(new VistaAgrupada(por, [], 0, 0));
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        f.Texto = null;
        var visibles = await ExploracionArchivo.FiltrarAsync(ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol), f, db, productor, ct, ExploracionArchivo.Omitir(por));
        return Results.Ok(await ExploracionArchivo.AgruparAsync(ConContenido(visibles, db, q.Trim()), db, por, ct));
    }

    private static string Recorte(string t, string q)
    {
        var i = t.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        var desde = Math.Max(0, i - 80);
        return t.Substring(desde, Math.Min(240, t.Length - desde));
    }

    public sealed record ResumenReportes(
        IReadOnlyList<SerieDato> DocumentosPorMes, IReadOnlyList<SerieDato> EmitidosPorMes, IReadOnlyList<SerieDato> PorTipo, IReadOnlyList<SerieDato> PorNivel, IReadOnlyList<SerieDato> PorUnidad,
        IReadOnlyList<SerieDato> ExpedientesPorFase, IReadOnlyList<SerieDato> Prestamos, IReadOnlyList<FilaUnidad> Distribucion, IReadOnlyList<SerieDato> Almacenamiento,
        IReadOnlyList<SerieDato> Bitacora, IReadOnlyList<SerieDato> Indexacion, int Documentos, int Expedientes, int Firmas, long Bytes,
        IReadOnlyList<FilaProductor>? Productores = null);

    /// <summary>Volumen por área o proceso productor (incluye lo que está debajo en la estructura) y expedientes por transferir.</summary>
    public sealed record FilaProductor(string Codigo, string Nombre, string Dimension, string Ruta, int Expedientes, int Abiertos, int Documentos, int PorTransferir);

    /// <summary>Indicadores agregados (solo conteos: no exponen títulos ni contenido).</summary>
    private static async Task<IResult> Resumen(SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct, int meses = 12)
        => Results.Ok(await CalcularAsync(db, reloj, Math.Clamp(meses, 1, 36), ct));

    private static async Task<ResumenReportes> CalcularAsync(SgdiDbContext db, TimeProvider reloj, int meses, CancellationToken ct)
    {
        var ahora = reloj.GetUtcNow();
        var inicio = new DateTimeOffset(ahora.Year, ahora.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-(meses - 1));
        var claves = Enumerable.Range(0, meses).Select(i => inicio.AddMonths(i)).ToList();
        string Mes(DateTimeOffset d) => d.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        string Etiqueta(DateTimeOffset d) => d.ToString("MMM yy", new CultureInfo("es-CR"));

        var docsMes = (await db.Documentos.AsNoTracking().Where(d => d.CreadoEn >= inicio).Select(d => d.CreadoEn).ToListAsync(ct))
            .GroupBy(d => Mes(d)).ToDictionary(g => g.Key, g => (long)g.Count());
        var firmasMes = (await db.Firmas.AsNoTracking().Where(f => f.FirmadoEn >= inicio && f.Calidad == "Firma").Select(f => f.FirmadoEn).ToListAsync(ct))
            .GroupBy(d => Mes(d)).ToDictionary(g => g.Key, g => (long)g.Count());

        var catalogo = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental" || c.Catalogo == "nivel_acceso")
            .ToDictionaryAsync(c => c.Catalogo + "/" + c.Codigo, c => c.Nombre, ct);
        var porTipo = await db.Documentos.AsNoTracking().GroupBy(d => d.TipoDocumental).Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);
        var porNivel = await db.Documentos.AsNoTracking().GroupBy(d => d.NivelAcceso).Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);
        var porUnidad = await db.Documentos.AsNoTracking().GroupBy(d => d.Unidad != null ? d.Unidad.Nombre : "Sin unidad").Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);
        var fases = await db.Expedientes.AsNoTracking().GroupBy(e => e.Fase).Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);

        var prestamos = await db.Prestamos.AsNoTracking().Select(p => new { p.Estado, p.Tipo, p.VenceEn }).ToListAsync(ct);
        var dist = await db.Distribuciones.AsNoTracking()
            .Select(x => new { Unidad = x.UnidadDestino!.Nombre, x.Estado, x.FechaLimite, x.CreadoEn, x.AtendidoEn }).ToListAsync(ct);
        var hoy = DateOnly.FromDateTime(ahora.UtcDateTime);
        var almacen = await db.Versiones.AsNoTracking().Where(v => v.DestruidaEn == null).GroupBy(v => v.Proveedor).Select(g => new { g.Key, B = g.Sum(v => v.Tamano) }).ToListAsync(ct);
        var desdeBit = ahora.AddDays(-30);
        var bit = await db.Bitacora.AsNoTracking().Where(e => e.Fecha >= desdeBit).GroupBy(e => e.Categoria).Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);
        var indexadas = await db.Contenidos.AsNoTracking().GroupBy(c => c.Estado).Select(g => new { g.Key, N = g.LongCount() }).ToListAsync(ct);
        var sinIndexar = await db.Versiones.AsNoTracking().LongCountAsync(v => v.DestruidaEn == null && !db.Contenidos.Any(c => c.VersionId == v.Id), ct);
        var productores = await PorProductorAsync(db, ahora, ct);

        string NombreFase(FaseArchivo f) => f switch { FaseArchivo.Gestion => "Gestión", FaseArchivo.Central => "Central", FaseArchivo.Historico => "Histórico", _ => "Eliminado" };
        return new ResumenReportes(
            claves.Select(k => new SerieDato(Mes(k), Etiqueta(k), docsMes.GetValueOrDefault(Mes(k)))).ToList(),
            claves.Select(k => new SerieDato(Mes(k), Etiqueta(k), firmasMes.GetValueOrDefault(Mes(k)))).ToList(),
            porTipo.OrderByDescending(x => x.N).Select(x => new SerieDato(x.Key, catalogo.GetValueOrDefault("tipo_documental/" + x.Key, x.Key), x.N)).ToList(),
            porNivel.OrderByDescending(x => x.N).Select(x => new SerieDato(x.Key, catalogo.GetValueOrDefault("nivel_acceso/" + x.Key, x.Key), x.N)).ToList(),
            porUnidad.OrderByDescending(x => x.N).Select(x => new SerieDato(x.Key, x.Key, x.N)).ToList(),
            fases.OrderBy(x => x.Key).Select(x => new SerieDato(x.Key.ToString(), NombreFase(x.Key), x.N)).ToList(),
            [
                new("solicitados", "Por aprobar", prestamos.Count(p => p.Estado == EstadoPrestamo.Solicitado)),
                new("vigentes", "Vigentes", prestamos.Count(p => (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital)) && !(p.VenceEn < ahora))),
                new("vencidos", "Vencidos", prestamos.Count(p => (p.Estado == EstadoPrestamo.Entregado || (p.Estado == EstadoPrestamo.Aprobado && p.Tipo == TipoPrestamo.Digital)) && p.VenceEn < ahora)),
                new("devueltos", "Devueltos", prestamos.Count(p => p.Estado == EstadoPrestamo.Devuelto)),
            ],
            dist.GroupBy(x => x.Unidad).Select(g => new FilaUnidad(g.Key,
                g.Count(x => x.Estado is EstadoDistribucion.Pendiente or EstadoDistribucion.Recibida),
                g.Count(x => x.Estado is EstadoDistribucion.Pendiente or EstadoDistribucion.Recibida && x.FechaLimite < hoy),
                g.Count(x => x.Estado == EstadoDistribucion.Atendida),
                Promedio(g.Where(x => x.Estado == EstadoDistribucion.Atendida && x.AtendidoEn != null).Select(x => (x.AtendidoEn!.Value - x.CreadoEn).TotalHours))))
                .OrderByDescending(f => f.Vencidas).ThenByDescending(f => f.Pendientes).ToList(),
            almacen.Select(x => new SerieDato(x.Key, x.Key, x.B)).ToList(),
            bit.OrderByDescending(x => x.N).Select(x => new SerieDato(x.Key, x.Key, x.N)).ToList(),
            [.. indexadas.Select(x => new SerieDato(x.Key.ToString(), x.Key.ToString(), x.N)), new SerieDato("Pendiente", "Pendiente", sinIndexar)],
            await db.Documentos.CountAsync(ct), await db.Expedientes.CountAsync(ct), await db.Firmas.CountAsync(ct), almacen.Sum(x => x.B), productores);
    }

    /// <summary>
    /// Totales por nodo de la estructura archivística, acumulando los de los nodos de abajo. «Por transferir»: expedientes cerrados
    /// en el archivo de gestión cuyo plazo según la tabla de retención ya venció.
    /// </summary>
    private static async Task<List<FilaProductor>> PorProductorAsync(SgdiDbContext db, DateTimeOffset ahora, CancellationToken ct)
    {
        var nodos = await db.NodosProductores.AsNoTracking().Where(n => n.Activo).Select(n => new { n.Id, n.Codigo, n.Nombre, n.Dimension, n.PadreId }).ToListAsync(ct);
        if (nodos.Count == 0) return [];
        // Todo se agrega en la base: no se cargan expedientes ni documentos a memoria, solo conteos por productor.
        var vivos = db.Expedientes.AsNoTracking().Where(e => e.Fase != FaseArchivo.Eliminado && (e.AreaProductoraId != null || e.ProcesoProductorId != null));
        var porEstado = await vivos.GroupBy(e => new { e.AreaProductoraId, e.ProcesoProductorId, Abierto = e.Estado == EstadoExpediente.Abierto })
            .Select(g => new { g.Key.AreaProductoraId, g.Key.ProcesoProductorId, g.Key.Abierto, N = g.Count() }).ToListAsync(ct);
        // Por transferir: cerrados en gestión, sin bloqueo, con el plazo de gestión vencido. Una consulta por cada plazo
        // distinto de la tabla (vence si el cierre fue hace al menos ese número de años).
        var plazos = (await db.Clasificacion.AsNoTracking().Where(s => s.Tipo != TipoNodoClasificacion.Seccion).Select(s => new { s.Codigo, s.PlazoGestionAnios }).ToListAsync(ct))
            .GroupBy(s => s.PlazoGestionAnios).ToList();
        var vencidos = new List<(Guid? Area, Guid? Proceso, int N)>();
        foreach (var grupo in plazos)
        {
            var codigos = grupo.Select(s => s.Codigo).ToList();
            var limite = ahora.AddYears(-grupo.Key);
            vencidos.AddRange((await vivos.Where(e => e.Estado == EstadoExpediente.Cerrado && e.Fase == FaseArchivo.Gestion && !e.BloqueoLegal
                    && e.Serie != null && codigos.Contains(e.Serie) && e.CerradoEn != null && e.CerradoEn <= limite)
                .GroupBy(e => new { e.AreaProductoraId, e.ProcesoProductorId }).Select(g => new { g.Key.AreaProductoraId, g.Key.ProcesoProductorId, N = g.Count() })
                .ToListAsync(ct)).Select(x => (x.AreaProductoraId, x.ProcesoProductorId, x.N)));
        }
        var docs = await db.Documentos.AsNoTracking().Where(d => d.Estado != EstadoDocumento.Eliminado && (d.AreaProductoraId != null || d.ProcesoProductorId != null))
            .GroupBy(d => new { d.AreaProductoraId, d.ProcesoProductorId }).Select(g => new { g.Key.AreaProductoraId, g.Key.ProcesoProductorId, N = g.Count() }).ToListAsync(ct);
        var porId = nodos.ToDictionary(n => n.Id);
        // Cada registro suma a su nodo y a todos los de arriba.
        IEnumerable<Guid> Arriba(Guid? id) { for (var k = 0; id is { } v && porId.TryGetValue(v, out var n) && k < 20; k++, id = n.PadreId) yield return v; }
        var t = nodos.ToDictionary(n => n.Id, _ => new int[4]);
        void Sumar(Guid? id, int i, int n) { foreach (var x in Arriba(id)) t[x][i] += n; }
        foreach (var g in porEstado)
            foreach (var id in new[] { g.AreaProductoraId, g.ProcesoProductorId })
            {
                Sumar(id, 0, g.N);
                if (g.Abierto) Sumar(id, 1, g.N);
            }
        foreach (var v in vencidos) { Sumar(v.Area, 3, v.N); Sumar(v.Proceso, 3, v.N); }
        foreach (var d in docs) { Sumar(d.AreaProductoraId, 2, d.N); Sumar(d.ProcesoProductorId, 2, d.N); }
        string Ruta(Guid id) => string.Join(" › ", Arriba(id).Reverse().Select(x => porId[x].Nombre));
        return nodos.Select(n => new FilaProductor(n.Codigo, n.Nombre, n.Dimension.ToString(), Ruta(n.Id), t[n.Id][0], t[n.Id][1], t[n.Id][2], t[n.Id][3]))
            .Where(f => f.Expedientes + f.Documentos > 0).OrderBy(f => f.Dimension).ThenBy(f => f.Ruta).ToList();
    }

    /// <summary>Exporta una sección del resumen en CSV (UTF-8 con BOM). La exportación queda en la bitácora.</summary>
    private static async Task<IResult> Exportar(string seccion, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct, int meses = 12)
    {
        var csv = await CsvAsync(seccion, db, reloj, meses, ct);
        if (csv is null) return Respuestas.Validacion("seccion", "Sección desconocida.");
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "reporte.exportacion", Descripcion: $"Exportación del reporte «{seccion}»."), ct);
        return Results.File(csv, "text/csv; charset=utf-8", $"reporte-{seccion}.csv");
    }

    internal static readonly string[] Secciones = ["documentos", "tipos", "niveles", "unidades", "fases", "prestamos", "distribucion", "productores"];

    /// <summary>Una sección del resumen en CSV (UTF-8 con BOM); null si la sección no existe.</summary>
    internal static async Task<byte[]?> CsvAsync(string seccion, SgdiDbContext db, TimeProvider reloj, int meses, CancellationToken ct)
    {
        if (!Secciones.Contains(seccion)) return null;
        var r = await CalcularAsync(db, reloj, Math.Clamp(meses, 1, 36), ct);
        var sb = new StringBuilder();
        void Series(string col, IReadOnlyList<SerieDato> s) { sb.Append($"Clave;{col};Valor\r\n"); foreach (var x in s) sb.Append($"{C(x.Clave)};{C(x.Etiqueta)};{x.Valor}\r\n"); }
        switch (seccion)
        {
            case "documentos":
                sb.Append("Mes;Registrados;Emitidos y firmados\r\n");
                for (var i = 0; i < r.DocumentosPorMes.Count; i++) sb.Append($"{r.DocumentosPorMes[i].Clave};{r.DocumentosPorMes[i].Valor};{r.EmitidosPorMes[i].Valor}\r\n");
                break;
            case "tipos": Series("Tipo documental", r.PorTipo); break;
            case "niveles": Series("Nivel de acceso", r.PorNivel); break;
            case "unidades": Series("Unidad", r.PorUnidad); break;
            case "fases": Series("Fase", r.ExpedientesPorFase); break;
            case "prestamos": Series("Estado", r.Prestamos); break;
            case "distribucion":
                sb.Append("Unidad;Pendientes;Vencidas;Atendidas;Horas promedio de atención\r\n");
                foreach (var f in r.Distribucion) sb.Append($"{C(f.Unidad)};{f.Pendientes};{f.Vencidas};{f.Atendidas};{f.HorasPromedio?.ToString(CultureInfo.InvariantCulture)}\r\n");
                break;
            case "productores":
                sb.Append("Estructura;Código;Área o proceso;Ruta;Expedientes;Abiertos;Documentos;Por transferir\r\n");
                foreach (var f in r.Productores ?? []) sb.Append($"{(f.Dimension == "Organica" ? "Orgánica" : "Procesos")};{C(f.Codigo)};{C(f.Nombre)};{C(f.Ruta)};{f.Expedientes};{f.Abiertos};{f.Documentos};{f.PorTransferir}\r\n");
                break;
            default: return null;
        }
        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    private static double? Promedio(IEnumerable<double> horas) => horas.Any() ? Math.Round(horas.Average(), 1) : null;

    private static string C(string v) => CsvSeguro.Celda(v);
}
