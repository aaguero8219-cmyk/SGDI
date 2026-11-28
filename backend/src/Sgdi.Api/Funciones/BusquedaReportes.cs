using System.Globalization;
using System.Text;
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
        var r = app.MapGroup("/api/reportes").WithTags("Reportes");
        r.MapGet("/resumen", Resumen).RequierePermiso(Permisos.ReportesVer);
        r.MapGet("/exportar", Exportar).RequierePermiso(Permisos.ReportesVer);
    }

    /// <summary>
    /// Busca en el texto extraído con la sintaxis de buscadores web («frase exacta», -excluir, o). Se aplica el control de
    /// acceso de los documentos antes de devolver nada; el fragmento resalta las coincidencias con «».
    /// </summary>
    private static async Task<IResult> Buscar(string q, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, IRegistroBitacora bitacora, CancellationToken ct,
        int pagina = 1, int tamano = 20)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Trim().Length < 2) return Respuestas.Validacion("q", "Escriba al menos dos caracteres.");
        tamano = Math.Clamp(tamano, 5, 100);
        pagina = Math.Max(1, pagina);
        var sol = await acceso.SolicitanteAsync(http.User.IdObligatorio(), ct);
        var visibles = ControlAccesoDocumentos.Filtrar(db.Documentos.AsNoTracking(), sol);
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

    private static string Recorte(string t, string q)
    {
        var i = t.IndexOf(q, StringComparison.OrdinalIgnoreCase);
        var desde = Math.Max(0, i - 80);
        return t.Substring(desde, Math.Min(240, t.Length - desde));
    }

    public sealed record ResumenReportes(
        IReadOnlyList<SerieDato> DocumentosPorMes, IReadOnlyList<SerieDato> EmitidosPorMes, IReadOnlyList<SerieDato> PorTipo, IReadOnlyList<SerieDato> PorNivel, IReadOnlyList<SerieDato> PorUnidad,
        IReadOnlyList<SerieDato> ExpedientesPorFase, IReadOnlyList<SerieDato> Prestamos, IReadOnlyList<FilaUnidad> Distribucion, IReadOnlyList<SerieDato> Almacenamiento,
        IReadOnlyList<SerieDato> Bitacora, IReadOnlyList<SerieDato> Indexacion, int Documentos, int Expedientes, int Firmas, long Bytes);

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
            await db.Documentos.CountAsync(ct), await db.Expedientes.CountAsync(ct), await db.Firmas.CountAsync(ct), almacen.Sum(x => x.B));
    }

    /// <summary>Exporta una sección del resumen en CSV (UTF-8 con BOM). La exportación queda en la bitácora.</summary>
    private static async Task<IResult> Exportar(string seccion, SgdiDbContext db, TimeProvider reloj, IRegistroBitacora bitacora, CancellationToken ct, int meses = 12)
    {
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
            default: return Respuestas.Validacion("seccion", "Sección desconocida.");
        }
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "reporte.exportacion", Descripcion: $"Exportación del reporte «{seccion}»."), ct);
        return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", $"reporte-{seccion}.csv");
    }

    private static double? Promedio(IEnumerable<double> horas) => horas.Any() ? Math.Round(horas.Average(), 1) : null;

    private static string C(string v) => v.Contains(';') || v.Contains('"') ? $"\"{v.Replace("\"", "\"\"")}\"" : v;
}
