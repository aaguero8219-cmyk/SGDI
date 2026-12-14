using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Sgdi.Dominio.Produccion;
using Sgdi.Infraestructura.Datos;

namespace Sgdi.Api.Funciones;

/// <summary>Datos de un borrador tal como quedan en una versión (para comparar lo que corrigió quien firma).</summary>
public sealed record VersionBorrador(string Titulo, string TipoDocumental, string NivelAcceso, string? Destinatario, string? Asunto, string Cuerpo, string? CuerpoHtml,
    Dictionary<string, string?>? Campos, Guid? ExpedienteId, List<Guid> Remitentes, string? Destinos, string? Correos, Guid? AreaProductoraId,
    Guid? ProcesoProductorId, List<Guid>? AreasProductorasAdicionales = null);

public sealed record EventoBorradorDto(Guid Id, int Ronda, string Tipo, string? Texto, IReadOnlyList<CambioBorrador> Cambios, Guid UsuarioId, string? Usuario,
    DateTimeOffset CreadoEn, DateTimeOffset? ActualizadoEn);

/// <summary>
/// Revisión de quien firma: puede corregir el documento que le enviaron antes de emitirlo (todo: datos, cuerpo y envío) o
/// devolverlo al autor con un comentario. Cada paso queda en el historial del borrador, agrupado por vuelta.
/// </summary>
public static class RedaccionRevision
{
    /// <summary>Nombre del cambio hecho en el editor de Word (no se compara campo a campo).</summary>
    public const string CampoWord = "Documento de Word";
    public const string CampoCuerpo = "Cuerpo del documento";
    private const int MaximoValor = 300;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>El autor lo edita mientras está en redacción o se lo devolvieron.</summary>
    public static bool AutorEdita(Borrador b, Guid yo) => b.AutorId == yo && b.Estado is EstadoBorrador.Borrador or EstadoBorrador.Devuelto;

    /// <summary>Le llegó para firmar (aprobado o enviado a firma) y no es el autor: puede corregirlo antes de emitirlo.</summary>
    public static bool FirmanteCorrige(Borrador b, Guid yo) =>
        b.Estado == EstadoBorrador.Aprobado && b.AutorId != yo && RedaccionFormulario.RemitentesDe(b).Contains(yo);

    public static bool PuedeEditar(Borrador b, Guid yo) => AutorEdita(b, yo) || FirmanteCorrige(b, yo);

    public static VersionBorrador Instantanea(Borrador b) => new(b.Titulo, b.TipoDocumental, b.NivelAcceso, b.Destinatario, b.Asunto, b.Cuerpo, b.CuerpoHtml,
        RedaccionFormulario.Valores(b.Campos), b.ExpedienteId, RedaccionFormulario.Lista<Guid>(b.Remitentes), b.Destinos, b.Correos, b.AreaProductoraId,
        b.ProcesoProductorId, b.AreasProductorasAdicionales.ToList());

    /// <summary>Lo que cambió entre dos versiones, con nombres de dato legibles (los valores largos no se repiten).</summary>
    public static List<CambioBorrador> Comparar(VersionBorrador antes, VersionBorrador despues, IReadOnlyList<CampoPlantilla> defs,
        IReadOnlyDictionary<Guid, string>? nombres = null)
    {
        var r = new List<CambioBorrador>();
        void Texto(string campo, string? a, string? d)
        {
            a = string.IsNullOrWhiteSpace(a) ? null : a.Trim();
            d = string.IsNullOrWhiteSpace(d) ? null : d.Trim();
            if (a != d) r.Add(new(campo, Corto(a), Corto(d)));
        }
        Texto("Título", antes.Titulo, despues.Titulo);
        Texto("Tipo documental", antes.TipoDocumental, despues.TipoDocumental);
        Texto("Nivel de acceso", antes.NivelAcceso, despues.NivelAcceso);
        Texto("Destinatario", antes.Destinatario, despues.Destinatario);
        Texto("Asunto", antes.Asunto, despues.Asunto);
        // Datos propios de la plantilla, uno por uno y con su etiqueta.
        var va = antes.Campos ?? [];
        var vd = despues.Campos ?? [];
        foreach (var clave in va.Keys.Union(vd.Keys))
        {
            var etiqueta = defs.FirstOrDefault(c => c.Clave == clave)?.Etiqueta ?? clave;
            Texto(etiqueta, va.GetValueOrDefault(clave), vd.GetValueOrDefault(clave));
        }
        // El cuerpo va completo (como texto) para que la pantalla muestre la comparación línea por línea.
        if ((antes.CuerpoHtml ?? "").Trim() != (despues.CuerpoHtml ?? "").Trim() || antes.Cuerpo.Trim() != despues.Cuerpo.Trim())
            r.Add(new(CampoCuerpo, antes.Cuerpo, despues.Cuerpo));
        if (antes.ExpedienteId != despues.ExpedienteId) r.Add(new("Expediente", null, null));
        if (!antes.Remitentes.SequenceEqual(despues.Remitentes))
            r.Add(new("Remitentes", Corto(Nombres(antes.Remitentes, nombres)), Corto(Nombres(despues.Remitentes, nombres))));
        if (JsonIgual(antes.Destinos, despues.Destinos) is false) r.Add(new("Destinatarios internos", null, null));
        if (JsonIgual(antes.Correos, despues.Correos) is false) r.Add(new("Destinatarios por correo", null, null));
        if (antes.AreaProductoraId != despues.AreaProductoraId || !(antes.AreasProductorasAdicionales ?? []).SequenceEqual(despues.AreasProductorasAdicionales ?? []))
            r.Add(new("Área productora", null, null));
        if (antes.ProcesoProductorId != despues.ProcesoProductorId) r.Add(new("Proceso productor", null, null));
        return r;
    }

    /// <summary>
    /// Anota (o actualiza) la corrección de quien firma en la vuelta actual: la primera vez guarda la versión del autor y
    /// después recalcula qué cambió respecto de ella. Si deshizo todo, la corrección se quita. No guarda: lo hace quien llama.
    /// </summary>
    public static async Task RegistrarCorreccionAsync(SgdiDbContext db, Borrador b, Guid yo, VersionBorrador antesDeGuardar, IReadOnlyList<CampoPlantilla> defs,
        TimeProvider reloj, CancellationToken ct, string? cambioExtra = null)
    {
        PrimeraVuelta(b);
        var ev = await db.EventosBorrador.FirstOrDefaultAsync(x => x.BorradorId == b.Id && x.Ronda == b.Ronda && x.UsuarioId == yo && x.Tipo == TiposEventoBorrador.Correccion, ct);
        var ahora = reloj.GetUtcNow();
        if (ev is null)
        {
            ev = new EventoBorrador { BorradorId = b.Id, UsuarioId = yo, Ronda = b.Ronda, Tipo = TiposEventoBorrador.Correccion, VersionAutor = JsonSerializer.Serialize(antesDeGuardar, Json), CreadoEn = ahora };
            db.EventosBorrador.Add(ev);
        }
        var autor = JsonSerializer.Deserialize<VersionBorrador>(ev.VersionAutor!, Json)!;
        var actual = Instantanea(b);
        var ids = autor.Remitentes.Concat(actual.Remitentes).Distinct().ToList();
        var nombres = ids.Count == 0 ? new Dictionary<Guid, string>()
            : await db.Usuarios.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.NombreCompleto, ct);
        var cambios = Comparar(autor, actual, defs, nombres);
        // Los cambios hechos en Word no se comparan: una vez anotados, se conservan en la vuelta.
        var word = cambioExtra == CampoWord || LeerCambios(ev.Cambios).Any(c => c.Campo == CampoWord);
        if (word) cambios.Add(new(CampoWord, null, null));
        if (cambios.Count == 0)
        {
            db.EventosBorrador.Remove(ev);
            return;
        }
        ev.Cambios = JsonSerializer.Serialize(cambios, Json);
        ev.ActualizadoEn = ahora;
    }

    /// <summary>Anota un paso del historial (envío, aprobación, devolución o emisión). No guarda: lo hace quien llama.</summary>
    public static void Anotar(SgdiDbContext db, Borrador b, Guid usuario, string tipo, string? texto, TimeProvider reloj)
    {
        PrimeraVuelta(b);
        db.EventosBorrador.Add(new EventoBorrador { BorradorId = b.Id, UsuarioId = usuario, Ronda = b.Ronda, Tipo = tipo, Texto = string.IsNullOrWhiteSpace(texto) ? null : texto.Trim(), CreadoEn = reloj.GetUtcNow() });
    }

    /// <summary>Un borrador enviado antes de existir el historial está en su primera vuelta.</summary>
    private static void PrimeraVuelta(Borrador b)
    {
        if (b.Ronda == 0) b.Ronda = 1;
    }

    /// <summary>Lo que corrigió quien firma en la vuelta actual (vacío si no corrigió nada).</summary>
    public static async Task<List<CambioBorrador>> CorreccionAsync(SgdiDbContext db, Borrador b, Guid usuario, CancellationToken ct) =>
        LeerCambios(await db.EventosBorrador.AsNoTracking()
            .Where(x => x.BorradorId == b.Id && x.Ronda == b.Ronda && x.UsuarioId == usuario && x.Tipo == TiposEventoBorrador.Correccion)
            .Select(x => x.Cambios).FirstOrDefaultAsync(ct));

    public static async Task<List<EventoBorradorDto>> HistorialAsync(SgdiDbContext db, Guid borradorId, CancellationToken ct)
    {
        var lista = await db.EventosBorrador.AsNoTracking().Where(x => x.BorradorId == borradorId).OrderBy(x => x.CreadoEn)
            .Select(x => new { x.Id, x.Ronda, x.Tipo, x.Texto, x.Cambios, x.UsuarioId, Usuario = x.Usuario!.NombreCompleto, x.CreadoEn, x.ActualizadoEn }).ToListAsync(ct);
        return lista.Select(x => new EventoBorradorDto(x.Id, x.Ronda, x.Tipo, x.Texto, LeerCambios(x.Cambios), x.UsuarioId, x.Usuario, x.CreadoEn, x.ActualizadoEn)).ToList();
    }

    /// <summary>«Título, Asunto y Cuerpo del documento»: resumen de los cambios para un aviso.</summary>
    public static string Resumen(IReadOnlyList<CambioBorrador> cambios)
    {
        var n = cambios.Select(c => c.Campo).ToList();
        return n.Count switch { 0 => "", 1 => n[0], _ => string.Join(", ", n.Take(n.Count - 1)) + " y " + n[^1] };
    }

    public static List<CambioBorrador> LeerCambios(string? json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<CambioBorrador>>(json, Json) ?? [];

    private static string? Corto(string? v) => v is null ? null : v.Length > MaximoValor ? v[..MaximoValor] + "…" : v;

    private static string? Nombres(List<Guid> ids, IReadOnlyDictionary<Guid, string>? nombres) =>
        ids.Count == 0 ? null : string.Join(", ", ids.Select(i => nombres?.GetValueOrDefault(i) ?? "—"));

    private static bool JsonIgual(string? a, string? b)
    {
        static string Normal(string? j)
        {
            if (string.IsNullOrWhiteSpace(j)) return "[]";
            try { return JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(j)); } catch (JsonException) { return j; }
        }
        return Normal(a) == Normal(b);
    }
}
