using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;

namespace Sgdi.Api.Funciones;

public sealed record SolicitudDeclaratoria(bool Declarada, [MaxLength(80)] string? Numero, DateOnly? Fecha, [MaxLength(1000)] string? Observacion);

/// <summary>
/// Valoración documental y rendición de cuentas al ente rector: declaratorias de valor científico-cultural (por serie,
/// expediente o documento), inventario de datos personales e informe anual de desarrollo archivístico.
/// </summary>
public static class ValoracionApi
{
    public static void Mapear(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/clasificacion/{id:guid}/declaratoria", DeclaratoriaSerie).WithTags("Valoración").RequierePermiso(Permisos.ClasificacionGestionar);
        app.MapPost("/api/expedientes/{id:guid}/declaratoria", DeclaratoriaExpediente).WithTags("Valoración").RequierePermiso(Permisos.DisposicionGestionar);
        app.MapPost("/api/documentos/{id:guid}/declaratoria", DeclaratoriaDocumento).WithTags("Valoración").RequierePermiso(Permisos.DisposicionGestionar);
        app.MapGet("/api/inventarios/datos-personales", DatosPersonalesInventario).WithTags("Valoración")
            .RequiereAlgunPermiso(Permisos.ReportesVer, Permisos.ClasificacionGestionar, Permisos.SolicitudesGestionar);
        app.MapGet("/api/inventarios/informe-anual", InformeAnual).WithTags("Valoración").RequiereAlgunPermiso(Permisos.ReportesVer, Permisos.DisposicionGestionar);
    }

    private static IResult? Validar(SolicitudDeclaratoria s, TimeProvider reloj)
    {
        if (!s.Declarada) return null;
        if (string.IsNullOrWhiteSpace(s.Numero)) return Respuestas.Validacion("numero", "Indique el número de la resolución o del acuerdo.");
        if (s.Fecha is null) return Respuestas.Validacion("fecha", "Indique la fecha de la declaratoria.");
        if (s.Fecha > DateOnly.FromDateTime(reloj.GetUtcNow().UtcDateTime)) return Respuestas.Validacion("fecha", "La fecha no puede ser futura.");
        return null;
    }

    /// <summary>
    /// Declaratoria de una serie: rige la conservación permanente. Si la tabla decía eliminación o selección, se corrige y
    /// queda una versión nueva en el historial con la resolución. Levantarla no cambia la disposición (eso es una propuesta).
    /// </summary>
    private static async Task<IResult> DeclaratoriaSerie(Guid id, SolicitudDeclaratoria s, HttpContext http, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (Validar(s, reloj) is { } e) return e;
        var n = await db.Clasificacion.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (n is null) return Respuestas.NoEncontrado("La serie");
        if (!n.LlevaRetencion) return Respuestas.Error("La declaratoria se registra en una serie o subserie.", 409);
        var ahora = reloj.GetUtcNow();
        var cambio = false;
        if (s.Declarada)
        {
            n.DeclaratoriaValor = true; n.DeclaratoriaNumero = s.Numero!.Trim(); n.DeclaratoriaFecha = s.Fecha; n.DeclaratoriaObservacion = s.Observacion?.Trim();
            if (n.Disposicion != DisposicionFinal.Conservacion)
            {
                cambio = true;
                var ultima = await db.VersionesRetencion.Where(v => v.SerieId == n.Id).MaxAsync(v => (int?)v.Version, ct) ?? 0;
                if (ultima == 0)
                {
                    db.VersionesRetencion.Add(new VersionRetencion
                    {
                        SerieId = n.Id, Version = 1, PlazoGestionAnios = n.PlazoGestionAnios, PlazoCentralAnios = n.PlazoCentralAnios, Disposicion = n.Disposicion,
                        Justificacion = n.Justificacion, VigenteDesde = DateOnly.FromDateTime(n.CreadoEn.UtcDateTime), RegistradaEn = ahora,
                    });
                    ultima = 1;
                }
                n.Disposicion = DisposicionFinal.Conservacion;
                db.VersionesRetencion.Add(new VersionRetencion
                {
                    SerieId = n.Id, Version = ultima + 1, PlazoGestionAnios = n.PlazoGestionAnios, PlazoCentralAnios = n.PlazoCentralAnios, Disposicion = DisposicionFinal.Conservacion,
                    Justificacion = n.Justificacion, VigenteDesde = DateOnly.FromDateTime(ahora.UtcDateTime),
                    ResolucionExterna = $"Declaratoria de valor científico-cultural {n.DeclaratoriaNumero} del {s.Fecha:yyyy-MM-dd}",
                    RegistradaPor = http.User.IdObligatorio(), RegistradaEn = ahora,
                });
            }
        }
        else
        {
            if (!n.DeclaratoriaValor) return Respuestas.Error("La serie no tiene declaratoria.", 409);
            n.DeclaratoriaValor = false; n.DeclaratoriaObservacion = s.Observacion?.Trim();
        }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Configuracion, s.Declarada ? "valoracion.declaratoria" : "valoracion.declaratoria_levantada",
            Severidad: s.Declarada ? SeveridadEvento.Media : SeveridadEvento.Alta,
            Descripcion: s.Declarada
                ? $"Declaratoria de valor científico-cultural de la serie {n.Codigo} ({n.DeclaratoriaNumero} del {s.Fecha:yyyy-MM-dd}).{(cambio ? " La disposición pasa a conservación." : "")}"
                : $"Se levanta la declaratoria de la serie {n.Codigo}: {s.Observacion}",
            EntidadTipo: "NodoClasificacion", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeclaratoriaExpediente(Guid id, SolicitudDeclaratoria s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (Validar(s, reloj) is { } e) return e;
        var x = await db.Expedientes.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (x is null) return Respuestas.NoEncontrado("El expediente");
        if (x.Fase == FaseArchivo.Eliminado) return Respuestas.Error("El expediente ya fue eliminado.", 409);
        if (s.Declarada && await db.ActasExpedientes.AnyAsync(a => a.ExpedienteId == id && a.Acta!.Tipo == TipoActa.Eliminacion
                && (a.Acta.Estado == EstadoActa.PorAprobar || a.Acta.Estado == EstadoActa.Aprobada), ct))
            return Respuestas.Error("El expediente está en un acta de eliminación en curso: rechácela o quítelo de ella primero.", 409);
        if (!s.Declarada && !x.DeclaratoriaValor) return Respuestas.Error("El expediente no tiene declaratoria.", 409);
        x.DeclaratoriaValor = s.Declarada;
        if (s.Declarada) { x.DeclaratoriaNumero = s.Numero!.Trim(); x.DeclaratoriaFecha = s.Fecha; }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Declarada ? "valoracion.declaratoria" : "valoracion.declaratoria_levantada",
            Severidad: s.Declarada ? SeveridadEvento.Media : SeveridadEvento.Alta,
            Descripcion: s.Declarada ? $"Declaratoria de valor científico-cultural del expediente {x.Codigo} ({x.DeclaratoriaNumero} del {s.Fecha:yyyy-MM-dd})."
                : $"Se levanta la declaratoria del expediente {x.Codigo}: {s.Observacion}",
            EntidadTipo: "Expediente", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeclaratoriaDocumento(Guid id, SolicitudDeclaratoria s, SgdiDbContext db, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        if (Validar(s, reloj) is { } e) return e;
        var d = await db.Documentos.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (d is null) return Respuestas.NoEncontrado("El documento");
        if (d.ExpedienteId is not null) return Respuestas.Error("El documento pertenece a un expediente: la declaratoria se registra en el expediente.", 409);
        if (d.Fase == FaseArchivo.Eliminado) return Respuestas.Error("El documento ya fue eliminado.", 409);
        if (s.Declarada && await db.ActasDocumentos.AnyAsync(a => a.DocumentoId == id && a.Acta!.Tipo == TipoActa.Eliminacion
                && (a.Acta.Estado == EstadoActa.PorAprobar || a.Acta.Estado == EstadoActa.Aprobada), ct))
            return Respuestas.Error("El documento está en un acta de eliminación en curso: rechácela primero.", 409);
        if (!s.Declarada && !d.DeclaratoriaValor) return Respuestas.Error("El documento no tiene declaratoria.", 409);
        d.DeclaratoriaValor = s.Declarada;
        if (s.Declarada) { d.DeclaratoriaNumero = s.Numero!.Trim(); d.DeclaratoriaFecha = s.Fecha; }
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, s.Declarada ? "valoracion.declaratoria" : "valoracion.declaratoria_levantada",
            Severidad: s.Declarada ? SeveridadEvento.Media : SeveridadEvento.Alta,
            Descripcion: s.Declarada ? $"Declaratoria de valor científico-cultural del documento {d.Codigo} ({d.DeclaratoriaNumero} del {s.Fecha:yyyy-MM-dd})."
                : $"Se levanta la declaratoria del documento {d.Codigo}: {s.Observacion}",
            EntidadTipo: "Documento", EntidadId: id.ToString()), ct);
        return Results.NoContent();
    }

    // ───────────── Reportes ─────────────

    private static string N(int n) => n.ToString("N0", CultureInfo.GetCultureInfo("es-CR"));
    private static string Fecha(DateTimeOffset? f) => f?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
    private static string Fecha(DateOnly? f) => f?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

    private static string NombreDatos(DatosPersonales d) => d switch
    {
        DatosPersonales.Sensibles => "Sensibles",
        DatosPersonales.Personales => "Personales",
        _ => "Ninguno",
    };

    private static string NombreDisposicion(DisposicionFinal d) => d switch
    {
        DisposicionFinal.Eliminacion => "Eliminación",
        DisposicionFinal.Seleccion => "Selección",
        _ => "Conservación",
    };

    /// <summary>Entrega un reporte en PDF/A o en CSV (una tabla por sección).</summary>
    private static async Task<IResult> EntregarAsync(DatosReporte datos, string? formato, string nombre)
    {
        if (formato == "csv")
        {
            var sb = new StringBuilder();
            foreach (var e in datos.Encabezado) sb.Append(CsvSeguro.Celda(e.Etiqueta)).Append(';').Append(CsvSeguro.Celda(e.Valor)).Append("\r\n");
            foreach (var s in datos.Secciones)
            {
                sb.Append("\r\n").Append(CsvSeguro.Celda(s.Titulo)).Append("\r\n");
                if (s.Columnas.Count > 0) sb.Append(string.Join(';', s.Columnas.Select(CsvSeguro.Celda))).Append("\r\n");
                foreach (var f in s.Filas) sb.Append(string.Join(';', f.Select(CsvSeguro.Celda))).Append("\r\n");
            }
            return Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv; charset=utf-8", nombre + ".csv");
        }
        var pdf = await Task.Run(() => GeneradoresArchivo.Reporte(datos));
        return Results.File(pdf, "application/pdf", nombre + ".pdf");
    }

    private static async Task<(string Empresa, string Color, string Zona)> MarcaAsync(IServicioParametros p, CancellationToken ct)
        => (await p.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa", await p.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8",
            await p.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "UTC");

    /// <summary>
    /// Inventario de datos personales: las series que los contienen, con su nivel (personales o sensibles), quién las
    /// produce, cuántos expedientes y documentos hay, el acceso sugerido y la retención. Sirve de registro de tratamientos.
    /// </summary>
    private static async Task<IResult> DatosPersonalesInventario(SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj,
        CancellationToken ct, string? formato = null)
    {
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.DatosPersonales != DatosPersonales.Ninguno).OrderBy(n => n.Codigo).ToListAsync(ct);
        var codigos = series.Select(s => s.Codigo).ToList();
        var exps = await db.Expedientes.AsNoTracking().Where(e => e.Serie != null && codigos.Contains(e.Serie) && e.Fase != FaseArchivo.Eliminado)
            .GroupBy(e => e.Serie!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var docs = await db.Documentos.AsNoTracking().Where(d => d.Fase != FaseArchivo.Eliminado && d.Estado == EstadoDocumento.Registrado
                && (d.Serie != null && codigos.Contains(d.Serie) || d.Expediente != null && d.Expediente.Serie != null && codigos.Contains(d.Expediente.Serie)))
            .GroupBy(d => d.Serie ?? d.Expediente!.Serie!).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var ids = series.Select(s => s.Id).ToList();
        var productores = (await db.SeriesProductores.AsNoTracking().Where(s => ids.Contains(s.SerieId)).Select(s => new { s.SerieId, s.Nodo!.Codigo, s.Nodo.Nombre }).ToListAsync(ct))
            .GroupBy(s => s.SerieId).ToDictionary(g => g.Key, g => string.Join(", ", g.Select(x => $"{x.Codigo} {x.Nombre}").Order()));
        var niveles = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "nivel_acceso").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);
        var filas = series.Select(s => (IReadOnlyList<string>)
        [
            s.Codigo, s.Nombre, NombreDatos(s.DatosPersonales), productores.GetValueOrDefault(s.Id) ?? "—", niveles.GetValueOrDefault(s.NivelAccesoSugerido) ?? s.NivelAccesoSugerido,
            $"{s.PlazoGestionAnios} + {s.PlazoCentralAnios} años", NombreDisposicion(s.Disposicion), N(exps.GetValueOrDefault(s.Codigo)), N(docs.GetValueOrDefault(s.Codigo)),
        ]).ToList();
        var (empresa, color, zona) = await MarcaAsync(parametros, ct);
        var datos = new DatosReporte(empresa, color, "Inventario de datos personales", "Datos personales", reloj.GetUtcNow(), zona,
            [
                new("Series con datos personales", N(series.Count(s => s.DatosPersonales == DatosPersonales.Personales))),
                new("Series con datos sensibles", N(series.Count(s => s.DatosPersonales == DatosPersonales.Sensibles))),
                new("Expedientes vigentes", N(exps.Values.Sum())),
                new("Documentos vigentes", N(docs.Values.Sum())),
            ],
            [new SeccionReporte("Series que contienen datos personales",
                "Datos sensibles: los que revelan origen racial o étnico, opiniones políticas, convicciones religiosas o espirituales, condición socioeconómica, información biomédica o genética, vida y orientación sexual, entre otros.",
                ["Código", "Serie", "Datos", "Productores", "Acceso sugerido", "Retención", "Disposición", "Expedientes", "Documentos"], filas)]);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "inventario.datos_personales", Descripcion: $"Inventario de datos personales ({series.Count} series)."), ct);
        return await EntregarAsync(datos, formato, "inventario-datos-personales");
    }

    /// <summary>
    /// Informe anual de desarrollo archivístico: producción, estado del fondo, tablas de plazos y declaratorias,
    /// transferencias, eliminaciones y conservaciones, comité, préstamos, digitalización y solicitudes de información.
    /// </summary>
    private static async Task<IResult> InformeAnual(SgdiDbContext db, IServicioParametros parametros, IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct,
        int? anio = null, string? formato = null)
    {
        var ahora = reloj.GetUtcNow();
        var a = anio ?? ahora.Year - 1;
        if (a < 2000 || a > ahora.Year) return Respuestas.Validacion("anio", $"Indique un año entre 2000 y {ahora.Year}.");
        var desde = new DateTimeOffset(a, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var hasta = desde.AddYears(1);
        var (empresa, color, zona) = await MarcaAsync(parametros, ct);

        // Producción del año.
        var docsAnio = db.Documentos.AsNoTracking().Where(d => d.CreadoEn >= desde && d.CreadoEn < hasta && d.TipoDocumental != "IDX" && d.TipoDocumental != "VPU");
        var registrados = await docsAnio.CountAsync(ct);
        var porTipo = await docsAnio.GroupBy(d => d.TipoDocumental).Select(g => new { g.Key, N = g.Count() }).OrderByDescending(x => x.N).ToListAsync(ct);
        var tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);
        var abiertos = await db.Expedientes.CountAsync(e => e.CreadoEn >= desde && e.CreadoEn < hasta, ct);
        var cerrados = await db.Expedientes.CountAsync(e => e.CerradoEn >= desde && e.CerradoEn < hasta, ct);
        var publicas = await db.Documentos.CountAsync(d => d.DocumentoOrigenId != null && d.CreadoEn >= desde && d.CreadoEn < hasta, ct);

        // Estado del fondo al generar el informe.
        var fases = await db.Expedientes.AsNoTracking().GroupBy(e => e.Fase).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var bloqueados = await db.Expedientes.CountAsync(e => e.BloqueoLegal, ct);
        var conFisico = await db.Expedientes.CountAsync(e => e.TieneFisico && e.Fase != FaseArchivo.Eliminado, ct);

        // Tablas de plazos y valoración.
        var series = await db.Clasificacion.AsNoTracking().Where(n => n.Tipo != TipoNodoClasificacion.Seccion && n.Activo).ToListAsync(ct);
        var propuestas = await db.PropuestasPlazos.AsNoTracking().Where(p => p.ResueltaEn >= desde && p.ResueltaEn < hasta || p.AvalRegistradoEn >= desde && p.AvalRegistradoEn < hasta)
            .OrderBy(p => p.Codigo).Select(p => new { p.Codigo, p.Estado, p.Acuerdo, p.VigenteDesde, p.AvalEntidad, p.AvalNumero, p.AvalFecha, Series = p.Cambios.Count }).ToListAsync(ct);
        var declaradas = series.Where(s => s.DeclaratoriaValor).OrderBy(s => s.Codigo).ToList();
        var expDeclarados = await db.Expedientes.CountAsync(e => e.DeclaratoriaValor, ct);

        // Actas ejecutadas en el año.
        var actas = await db.Actas.AsNoTracking().Where(x => x.EjecutadoEn >= desde && x.EjecutadoEn < hasta).OrderBy(x => x.EjecutadoEn)
            .Select(x => new { x.Codigo, x.Tipo, x.EjecutadoEn, x.Acuerdo, x.AvalEntidad, x.AvalNumero, x.RecibidoEn, Exps = x.Expedientes.Count, Docs = x.Documentos.Count }).ToListAsync(ct);
        IReadOnlyList<IReadOnlyList<string>> Filas(TipoActa t) => actas.Where(x => x.Tipo == t).Select(x => (IReadOnlyList<string>)
        [
            x.Codigo, Fecha(x.EjecutadoEn), N(x.Exps), N(x.Docs), x.Acuerdo ?? "—",
            t == TipoActa.Eliminacion ? (x.AvalNumero is null ? "—" : $"{x.AvalEntidad} {x.AvalNumero}") : t == TipoActa.Transferencia ? (x.RecibidoEn is null ? "Pendiente" : Fecha(x.RecibidoEn)) : "—",
        ]).ToList();

        // Comité, préstamos, digitalización y solicitudes.
        var sesiones = await db.SesionesComite.AsNoTracking().Where(s => s.CerradaEn >= desde && s.CerradaEn < hasta)
            .Select(s => new { s.Codigo, s.Tipo, s.CerradaEn, Puntos = s.Puntos.Count, Aprobados = s.Puntos.Count(p => p.Resultado == ResultadoPunto.Aprobado) }).OrderBy(s => s.CerradaEn).ToListAsync(ct);
        var prestamos = await db.Prestamos.AsNoTracking().Where(p => p.CreadoEn >= desde && p.CreadoEn < hasta).GroupBy(p => new { p.Tipo, p.Estado })
            .Select(g => new { g.Key.Tipo, g.Key.Estado, N = g.Count() }).ToListAsync(ct);
        var lotes = await db.Lotes.AsNoTracking().Where(l => l.CerradoEn >= desde && l.CerradoEn < hasta && l.Estado == EstadoLote.Cerrado)
            .Select(l => new { Items = l.Items.Count }).ToListAsync(ct);
        var solicitudes = await db.Solicitudes.AsNoTracking().Where(s => s.RecibidaEn >= desde && s.RecibidaEn < hasta)
            .Select(s => new { s.Tipo, s.Estado, s.Vence, s.RespondidaEn, s.ProrrogaDias }).ToListAsync(ct);

        var secciones = new List<SeccionReporte>
        {
            new("1. Producción documental", $"Documentos registrados en {a} (sin índices ni versiones públicas): {N(registrados)}. Expedientes abiertos: {N(abiertos)}; cerrados: {N(cerrados)}. Versiones públicas generadas: {N(publicas)}.",
                ["Tipo documental", "Documentos"], porTipo.Select(x => (IReadOnlyList<string>)[tipos.GetValueOrDefault(x.Key) ?? x.Key, N(x.N)]).ToList()),
            new("2. Estado del fondo documental", $"Situación a la fecha de generación. Expedientes con bloqueo legal: {N(bloqueados)}. Con carpeta física: {N(conFisico)}.",
                ["Fase", "Expedientes"],
                [["Archivo de gestión", N(fases.GetValueOrDefault(FaseArchivo.Gestion))], ["Archivo central", N(fases.GetValueOrDefault(FaseArchivo.Central))],
                 ["Archivo histórico (conservación)", N(fases.GetValueOrDefault(FaseArchivo.Historico))], ["Eliminados (con acta)", N(fases.GetValueOrDefault(FaseArchivo.Eliminado))]]),
            new("3. Tablas de plazos", $"Series y subseries activas: {N(series.Count)}; con conservación permanente: {N(series.Count(s => s.Disposicion == DisposicionFinal.Conservacion))}; con eliminación: {N(series.Count(s => s.Disposicion == DisposicionFinal.Eliminacion))}; con selección: {N(series.Count(s => s.Disposicion == DisposicionFinal.Seleccion))}. Propuestas resueltas en el año:",
                ["Propuesta", "Estado", "Series", "Acuerdo", "Rige desde", "Aval externo"],
                propuestas.Select(p => (IReadOnlyList<string>)[p.Codigo, p.Estado switch { EstadoPropuesta.Aprobada => "Aprobada", EstadoPropuesta.Rechazada => "Rechazada", EstadoPropuesta.PorAval => "Por aval externo", _ => p.Estado.ToString() },
                    N(p.Series), p.Acuerdo ?? "—", Fecha(p.VigenteDesde), p.AvalNumero is null ? "—" : $"{p.AvalEntidad} {p.AvalNumero} ({Fecha(p.AvalFecha)})"]).ToList()),
            new("4. Declaratorias de valor científico-cultural", $"Series declaradas: {N(declaradas.Count)}. Expedientes con declaratoria propia: {N(expDeclarados)}.",
                ["Serie", "Nombre", "Declaratoria", "Fecha"], declaradas.Select(s => (IReadOnlyList<string>)[s.Codigo, s.Nombre, s.DeclaratoriaNumero ?? "—", Fecha(s.DeclaratoriaFecha)]).ToList()),
            new("5. Transferencias ejecutadas", null, ["Acta", "Ejecutada", "Expedientes", "Documentos sueltos", "Acuerdo", "Recibida"], Filas(TipoActa.Transferencia)),
            new("6. Eliminaciones ejecutadas", "Destrucción criptográfica del contenido; los metadatos y el acta se conservan como evidencia.",
                ["Acta", "Ejecutada", "Expedientes", "Documentos sueltos", "Acuerdo", "Aval externo"], Filas(TipoActa.Eliminacion)),
            new("7. Conservación (paso al archivo histórico)", null, ["Acta", "Ejecutada", "Expedientes", "Documentos sueltos", "Acuerdo", "—"], Filas(TipoActa.Conservacion)),
            new("8. Comité de selección y eliminación", $"Sesiones cerradas en el año: {N(sesiones.Count)}.", ["Sesión", "Tipo", "Fecha", "Puntos", "Aprobados"],
                sesiones.Select(s => (IReadOnlyList<string>)[s.Codigo, s.Tipo == TipoSesion.Ordinaria ? "Ordinaria" : "Extraordinaria", Fecha(s.CerradaEn), N(s.Puntos), N(s.Aprobados)]).ToList()),
            new("9. Préstamos", $"Préstamos solicitados en el año: {N(prestamos.Sum(p => p.N))}.", ["Tipo", "Estado", "Préstamos"],
                prestamos.OrderBy(p => p.Tipo).ThenBy(p => p.Estado).Select(p => (IReadOnlyList<string>)[p.Tipo == TipoPrestamo.Digital ? "Digital" : "Físico", p.Estado.ToString(), N(p.N)]).ToList()),
            new("10. Digitalización", $"Lotes cerrados: {N(lotes.Count)}; imágenes o archivos digitalizados: {N(lotes.Sum(l => l.Items))}.", [], []),
            new("11. Solicitudes de información, petición y datos personales",
                $"Recibidas: {N(solicitudes.Count)}. Atendidas: {N(solicitudes.Count(s => s.RespondidaEn != null))}, de ellas dentro del plazo: {N(solicitudes.Count(s => s.RespondidaEn is { } r && DateOnly.FromDateTime(r.UtcDateTime) <= s.Vence))}. Con prórroga: {N(solicitudes.Count(s => s.ProrrogaDias > 0))}. Sin atender y vencidas: {N(solicitudes.Count(s => s.RespondidaEn == null && s.Estado is EstadoSolicitud.Recibida or EstadoSolicitud.EnTramite && s.Vence < DateOnly.FromDateTime(ahora.UtcDateTime)))}.",
                ["Tipo", "Recibidas", "Atendidas"],
                solicitudes.GroupBy(s => s.Tipo).OrderBy(g => g.Key).Select(g => (IReadOnlyList<string>)[SolicitudesApi.NombreTipo(g.Key), N(g.Count()), N(g.Count(s => s.RespondidaEn != null))]).ToList()),
        };
        var datos = new DatosReporte(empresa, color, "Informe anual de desarrollo archivístico", $"Año {a}", ahora, zona,
            [new("Período", $"01/01/{a} – 31/12/{a}"), new("Organización", empresa)], secciones);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Acceso, "inventario.informe_anual", Descripcion: $"Informe anual de desarrollo archivístico {a}."), ct);
        return await EntregarAsync(datos, formato, $"informe-archivistico-{a}");
    }
}
