using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Exportación para Auditoría interna (HU-25): los acuerdos de un periodo y un órgano, con cada paso de su seguimiento y su bitácora completa,
/// con fecha, hora y persona. Solo para auditoría y administración del módulo.
/// </summary>
public static class AuditoriaAcuerdosApi
{
    /// <summary>Un paso del seguimiento de un acuerdo, venga de la tabla que venga.</summary>
    internal sealed record Paso(string Numero, DateTimeOffset Fecha, string? Persona, string Evento, string? Detalle);

    private static readonly string[] EncabezadoAcuerdos =
    [
        "Número", "Órgano", "Sesión", "Fecha de la sesión", "Artículo", "Título", "Tipo", "Estado", "Nivel de acceso", "Origen", "Versión",
        "En firme desde", "Comunicado", "Vence", "Vence (original)", "Cumplido", "Avance %", "Responsable", "Unidad", "Recordatorios",
    ];
    private static readonly string[] EncabezadoSeguimiento = ["Número", "Fecha y hora", "Persona", "Evento", "Detalle"];
    private static readonly string[] EncabezadoBitacora = ["Número", "Fecha y hora", "Usuario", "Acción", "Resultado", "Descripción", "Antes", "Después", "Huella"];

    public static void Mapear(IEndpointRouteBuilder app)
        => app.MapGet("/api/acuerdos/auditoria", Exportar).WithTags("Acuerdos").RequierePermiso(Permisos.AcuerdosVer);

    /// <summary>Hoja de seguimiento: por acuerdo y en orden cronológico.</summary>
    internal static List<IReadOnlyList<string>> HojaSeguimiento(IEnumerable<Paso> pasos, TimeZoneInfo zona)
    {
        var filas = new List<IReadOnlyList<string>> { EncabezadoSeguimiento };
        filas.AddRange(pasos.OrderBy(p => p.Numero, StringComparer.Ordinal).ThenBy(p => p.Fecha)
            .Select(p => (IReadOnlyList<string>)[p.Numero, Hora(p.Fecha, zona), p.Persona ?? "", p.Evento, p.Detalle ?? ""]));
        return filas;
    }

    private static string Hora(DateTimeOffset f, TimeZoneInfo zona) => TimeZoneInfo.ConvertTime(f, zona).ToString("yyyy-MM-dd HH:mm:ss");

    private static string Dia(DateOnly? d) => d?.ToString("yyyy-MM-dd") ?? "";

    private static async Task<IResult> Exportar(Guid? organo, DateOnly? desde, DateOnly? hasta, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        ServicioAcuerdos servicio, IServicioParametros parametros, IRegistroBitacora bitacora, CancellationToken ct)
    {
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        if (!amb.Total) return Respuestas.Error("La exportación con bitácora es para Auditoría interna y la administración del módulo.", 403);
        if (desde is { } d0 && hasta is { } h0 && d0 > h0) return Respuestas.Validacion("desde", "La fecha inicial es posterior a la final.");
        TimeZoneInfo zona;
        try { zona = TimeZoneInfo.FindSystemTimeZoneById(await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "America/Costa_Rica"); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { zona = TimeZoneInfo.Utc; }

        var q = amb.Filtrar(db.Acuerdos, db);
        if (organo is { } o) q = q.Where(a => a.OrganoId == o);
        if (desde is { } d) q = q.Where(a => db.SesionesOrgano.Any(s => s.Id == a.SesionId && s.Fecha >= d));
        if (hasta is { } h) q = q.Where(a => db.SesionesOrgano.Any(s => s.Id == a.SesionId && s.Fecha <= h));
        var filas = await AcuerdosApi.FilasAsync(q, db, await servicio.HoyAsync(ct), await servicio.FeriadosAsync(ct), ct);
        var ids = filas.Select(f => f.Id).ToList();
        var extra = await db.Acuerdos.AsNoTracking().Where(a => ids.Contains(a.Id))
            .Select(a => new { a.Id, a.Articulo, a.Origen, a.Version, a.FirmeEn }).ToDictionaryAsync(a => a.Id, ct);
        var numero = filas.ToDictionary(f => f.Id, f => f.Numero);
        var nombres = db.Usuarios.AsNoTracking();

        var hojaAcuerdos = new List<IReadOnlyList<string>> { EncabezadoAcuerdos };
        hojaAcuerdos.AddRange(filas.Select(f =>
        {
            var x = extra[f.Id];
            return (IReadOnlyList<string>)
            [
                f.Numero, f.Organo, f.Sesion, Dia(f.FechaSesion), x.Articulo, f.Titulo, f.Tipo.ToString(), IndicadoresAcuerdosApi.NombreEstado(f.Estado), f.NivelAcceso,
                x.Origen.ToString(), x.Version.ToString(), x.FirmeEn is { } fe ? Hora(fe, zona) : "", f.ComunicadoEn is { } c ? Hora(c, zona) : "", Dia(f.VenceEn),
                Dia(f.VenceOriginal), f.CumplidoEn is { } cu ? Hora(cu, zona) : "", f.Avance.ToString(), f.Responsable ?? "", f.Unidad ?? "", f.Recordatorios.ToString(),
            ];
        }));

        var pasos = new List<Paso>();
        pasos.AddRange((await (from x in db.AvancesAcuerdo.AsNoTracking() join u in nombres on x.UsuarioId equals u.Id where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, x.Tipo, x.Porcentaje, x.Comentario }).ToListAsync(ct))
            .Select(x => new Paso(numero[x.AcuerdoId], x.CreadoEn, x.NombreCompleto, x.Tipo == TipoAvance.Finalizacion ? "Finalizado" : "Avance",
                $"{x.Porcentaje} %{(x.Comentario is null ? "" : $" · {x.Comentario}")}")));
        pasos.AddRange((await (from x in db.ProrrogasAcuerdo.AsNoTracking() join u in nombres on x.SolicitanteId equals u.Id where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, x.FechaActual, x.FechaPropuesta, x.Motivo, x.Estado, x.ResueltoEn, x.MotivoResolucion,
                                   resolvio = nombres.Where(n => n.Id == x.ResueltoPorId).Select(n => n.NombreCompleto).FirstOrDefault() }).ToListAsync(ct))
            .SelectMany(x => new[]
            {
                new Paso(numero[x.AcuerdoId], x.CreadoEn, x.NombreCompleto, "Prórroga solicitada", $"Del {x.FechaActual:dd/MM/yyyy} al {x.FechaPropuesta:dd/MM/yyyy}. {x.Motivo}"),
            }.Concat(x.ResueltoEn is { } r
                ? [new Paso(numero[x.AcuerdoId], r, x.resolvio, x.Estado == EstadoProrroga.Aprobada ? "Prórroga aprobada" : "Prórroga rechazada", x.MotivoResolucion)]
                : [])));
        pasos.AddRange((await (from x in db.ValidacionesAcuerdo.AsNoTracking() join u in nombres on x.UsuarioId equals u.Id where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, x.Resultado, x.Motivo }).ToListAsync(ct))
            .Select(x => new Paso(numero[x.AcuerdoId], x.CreadoEn, x.NombreCompleto, x.Resultado == ResultadoValidacion.Aprobado ? "Cumplimiento validado" : "Cierre devuelto", x.Motivo)));
        pasos.AddRange((await (from x in db.RecordatoriosAcuerdo.AsNoTracking() join u in nombres on x.DestinatarioId equals u.Id where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, x.Tipo, x.Mensaje,
                                   envio = nombres.Where(n => n.Id == x.EnviadoPorId).Select(n => n.NombreCompleto).FirstOrDefault() }).ToListAsync(ct))
            .Select(x => new Paso(numero[x.AcuerdoId], x.CreadoEn, x.envio ?? "Sistema", x.Tipo == TipoRecordatorio.Escalamiento ? "Escalamiento" : "Recordatorio",
                $"A {x.NombreCompleto}. {x.Mensaje}")));
        pasos.AddRange((await db.RecursosAcuerdo.AsNoTracking().Where(x => ids.Contains(x.AcuerdoId))
                .Select(x => new { x.AcuerdoId, x.CreadoEn, x.Tipo, x.Fecha, x.Recurrente, x.Resultado, x.ResueltoEn, x.Resolucion,
                    registro = nombres.Where(n => n.Id == x.RegistradoPorId).Select(n => n.NombreCompleto).FirstOrDefault(),
                    resolvio = nombres.Where(n => n.Id == x.ResueltoPorId).Select(n => n.NombreCompleto).FirstOrDefault() }).ToListAsync(ct))
            .SelectMany(x => new[]
            {
                new Paso(numero[x.AcuerdoId], x.CreadoEn, x.registro, "Recurso registrado", $"{ReglasAcuerdo.NombreRecurso(x.Tipo)} del {x.Fecha:dd/MM/yyyy}, de {x.Recurrente}"),
            }.Concat(x.ResueltoEn is { } r ? [new Paso(numero[x.AcuerdoId], r, x.resolvio, "Recurso resuelto", $"{x.Resultado}. {x.Resolucion}")] : [])));
        pasos.AddRange((await (from x in db.VersionesAcuerdo.AsNoTracking() join u in nombres on x.CorregidoPorId equals u.Id where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, x.Version, x.Justificacion }).ToListAsync(ct))
            .Select(x => new Paso(numero[x.AcuerdoId], x.CreadoEn, x.NombreCompleto, "Corrección de error material", $"Versión {x.Version} → {x.Version + 1}. {x.Justificacion}")));
        pasos.AddRange((await (from x in db.TrasladosAcuerdo.AsNoTracking() join u in nombres on x.SolicitanteId equals u.Id join dd in nombres on x.DestinoId equals dd.Id
                               where ids.Contains(x.AcuerdoId)
                               select new { x.AcuerdoId, x.CreadoEn, u.NombreCompleto, destino = dd.NombreCompleto, x.Estado, x.Motivo }).ToListAsync(ct))
            .Select(x => new Paso(numero[x.AcuerdoId], x.CreadoEn, x.NombreCompleto, $"Traslado ({x.Estado.ToString().ToLowerInvariant()})", $"A {x.destino}. {x.Motivo}")));

        var claves = ids.Select(i => i.ToString()).ToList();
        var porClave = filas.ToDictionary(f => f.Id.ToString(), f => f.Numero);
        var eventos = await db.Bitacora.AsNoTracking().Where(b => b.EntidadTipo == "Acuerdo" && b.EntidadId != null && claves.Contains(b.EntidadId))
            .OrderBy(b => b.Fecha).Take(50000)
            .Select(b => new { b.EntidadId, b.Fecha, b.Usuario, b.Accion, b.Resultado, b.Descripcion, b.Antes, b.Despues, b.Huella }).ToListAsync(ct);
        var hojaBitacora = new List<IReadOnlyList<string>> { EncabezadoBitacora };
        hojaBitacora.AddRange(eventos.Select(b => (IReadOnlyList<string>)
            [porClave[b.EntidadId!], Hora(b.Fecha, zona), b.Usuario ?? "Sistema", b.Accion, b.Resultado.ToString(), b.Descripcion ?? "", b.Antes ?? "", b.Despues ?? "", b.Huella ?? ""]));

        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.auditoria_exportada", Severidad: SeveridadEvento.Media,
            Descripcion: $"Exportación para auditoría de {filas.Count} acuerdos con su seguimiento y su bitácora.",
            Detalle: new { organo, desde, hasta, acuerdos = filas.Count, eventos = eventos.Count }), ct);
        var libro = HojaExcel.CrearLibro([("Acuerdos", hojaAcuerdos), ("Seguimiento", HojaSeguimiento(pasos, zona)), ("Bitácora", hojaBitacora)]);
        return Results.File(libro, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "auditoria-acuerdos.xlsx");
    }
}
