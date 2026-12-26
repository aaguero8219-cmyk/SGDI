using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;
using Sgdi.Infraestructura.Parametrizacion;

namespace Sgdi.Api.Funciones;

public sealed record ErrorMigracion(string Archivo, int Fila, string? Referencia, string Mensaje);
public sealed record InformeMigracion(Guid Id, bool Simulacion, string Estado, int ExpedientesNuevos, int DocumentosNuevos, int Versiones, int Omitidos,
    IReadOnlyList<ErrorMigracion> Errores, int TotalErrores);

/// <summary>
/// Migración desde un sistema anterior con un paquete ZIP: <c>expedientes.csv</c>, <c>documentos.csv</c> y los archivos.
/// Primero se simula (informe por fila sin escribir nada); solo se importa un paquete sin errores. Es idempotente: lo que
/// ya se migró (misma referencia) se omite. Cada archivo se cifra como cualquier versión; las fechas originales se conservan.
/// </summary>
public static class MigracionApi
{
    private const long TamanoMaximo = 4L * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/migracion").WithTags("Migración").RequierePermiso(Permisos.MigracionEjecutar);
        g.MapGet("/plantilla", Plantilla);
        g.MapGet("/acta", ActaMigracion.DescargarAsync);
        g.MapGet("/", async (SgdiDbContext db, CancellationToken ct) => Results.Ok(await db.Importaciones.AsNoTracking().OrderByDescending(i => i.CreadoEn).Take(50)
            .Select(i => new { i.Id, i.NombreArchivo, i.Simulacion, i.Estado, i.ExpedientesNuevos, i.DocumentosNuevos, i.Versiones, i.Omitidos, i.Errores, i.CreadoEn, i.FinalizadoEn })
            .ToListAsync(ct)));
        // El paquete llega como cuerpo binario (application/zip), sin pasar por el límite de formularios.
        g.MapPost("/simular", (HttpContext http, ServicioMigracion s, CancellationToken ct) => Ejecutar(http, s, true, ct))
            .WithMetadata(new RequestSizeLimitAttribute(TamanoMaximo)).DisableAntiforgery();
        g.MapPost("/importar", (HttpContext http, ServicioMigracion s, CancellationToken ct) => Ejecutar(http, s, false, ct))
            .WithMetadata(new RequestSizeLimitAttribute(TamanoMaximo)).DisableAntiforgery();
    }

    private static async Task<IResult> Ejecutar(HttpContext http, ServicioMigracion s, bool simular, CancellationToken ct)
    {
        var nombre = http.Request.Headers["X-Nombre-Archivo"].ToString();
        nombre = string.IsNullOrWhiteSpace(nombre) ? "paquete.zip" : Path.GetFileName(Uri.UnescapeDataString(nombre));
        var temporal = Path.Combine(Path.GetTempPath(), $"sgdi-migracion-{Guid.NewGuid():N}.zip");
        try
        {
            await using (var f = File.Create(temporal)) await http.Request.Body.CopyToAsync(f, ct);
            if (new FileInfo(temporal).Length < 22) return Respuestas.Error("Envíe el paquete ZIP como cuerpo de la solicitud.");
            ZipArchive zip;
            try { zip = ZipFile.OpenRead(temporal); }
            catch (InvalidDataException) { return Respuestas.Error("El archivo no es un ZIP válido."); }
            using (zip) return Results.Ok(await s.ProcesarAsync(zip, nombre, Huella(temporal), http.User.IdObligatorio(), simular, ct));
        }
        finally { try { File.Delete(temporal); } catch (IOException) { /* se limpia en el siguiente reinicio del temporal */ } }
    }

    private static string Huella(string ruta)
    {
        using var f = File.OpenRead(ruta);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    private static IResult Plantilla()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Escribir(string nombre, string texto)
            {
                using var w = new StreamWriter(zip.CreateEntry(nombre).Open(), new UTF8Encoding(true));
                w.Write(texto);
            }
            Escribir("expedientes.csv", "referencia;titulo;descripcion;serie;nivel;unidad;responsable;estado;fecha_apertura;fecha_cierre;area;proceso\n" +
                "EXP-ANT-001;Contratación de servicios 2024;Expediente del sistema anterior;;INT;;;cerrado;2024-02-01;2024-11-30;;\n");
            Escribir("documentos.csv", "referencia;expediente;titulo;asunto;tipo;nivel;soporte;fecha;remitente;destinatario;palabras_clave;unidad;serie;archivos;sha256;creado_por;area;proceso\n" +
                "DOC-ANT-001;EXP-ANT-001;Oficio de solicitud;;OFI;INT;ELE;2024-02-03;Proveedor S.A.;;contrato;;;archivos/oficio-001.pdf;;;;\n");
            Escribir("LEAME.txt", """
                Paquete de migración de SGDI
                ============================
                expedientes.csv y documentos.csv: UTF-8, separados por «;» o «,», con encabezado.
                - referencia: identificador en el sistema anterior (obligatorio y único). Lo ya migrado se omite.
                - nivel, tipo y soporte: códigos de los catálogos (PUB, INT, CON, RES; OFI…; ELE, PAP…).
                - unidad: código de la unidad. serie: código del cuadro de clasificación. responsable y creado_por: nombre de usuario.
                - estado: abierto o cerrado. Fechas: AAAA-MM-DD.
                - area y proceso: código del área productora y del proceso productor (Estructura archivística). Se aceptan
                  nodos ya cerrados (lo histórico conserva su productor). Si falta el área, se toma la de la unidad.
                  Los documentos de un expediente heredan su productor.
                - archivos: rutas dentro del ZIP; varias versiones separadas por «|», en orden.
                - sha256: opcional; si se indica, se comprueba contra el archivo (de la última versión).
                Primero use «Simular»: no escribe nada y devuelve los errores por fila.
                """);
        }
        return Results.File(ms.ToArray(), "application/zip", "plantilla-migracion-sgdi.zip");
    }
}

/// <summary>Lector de CSV con comillas (RFC 4180) y separador «;» o «,» detectado en el encabezado.</summary>
public static class Csv
{
    public static List<Dictionary<string, string>> Leer(TextReader r)
    {
        var filas = new List<Dictionary<string, string>>();
        var texto = r.ReadToEnd();
        if (texto.Length > 0 && texto[0] == '﻿') texto = texto[1..];
        var primera = texto.Split('\n', 2)[0];
        var sep = primera.Count(c => c == ';') >= primera.Count(c => c == ',') ? ';' : ',';
        var registros = Partir(texto, sep);
        if (registros.Count == 0) return filas;
        var encabezado = registros[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        foreach (var reg in registros.Skip(1))
        {
            if (reg.All(string.IsNullOrWhiteSpace)) continue;
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < encabezado.Length; i++) d[encabezado[i]] = i < reg.Count ? reg[i].Trim() : "";
            filas.Add(d);
        }
        return filas;
    }

    private static List<List<string>> Partir(string t, char sep)
    {
        var res = new List<List<string>>();
        var actual = new List<string>();
        var campo = new StringBuilder();
        var comillas = false;
        for (var i = 0; i < t.Length; i++)
        {
            var c = t[i];
            if (comillas)
            {
                if (c == '"' && i + 1 < t.Length && t[i + 1] == '"') { campo.Append('"'); i++; }
                else if (c == '"') comillas = false;
                else campo.Append(c);
            }
            else if (c == '"') comillas = true;
            else if (c == sep) { actual.Add(campo.ToString()); campo.Clear(); }
            else if (c == '\n') { actual.Add(campo.ToString().TrimEnd('\r')); campo.Clear(); res.Add(actual); actual = []; }
            else campo.Append(c);
        }
        if (campo.Length > 0 || actual.Count > 0) { actual.Add(campo.ToString().TrimEnd('\r')); res.Add(actual); }
        return res;
    }
}

public sealed class ServicioMigracion(SgdiDbContext db, ServicioConsecutivos consecutivos, ServicioAlmacenamiento almacenamiento, IServicioParametros parametros,
    IRegistroBitacora bitacora, ILogger<ServicioMigracion> log, TimeProvider reloj, ServicioProductor productor)
{
    private sealed record FilaExp(int Fila, string Ref, string Titulo, string? Descripcion, string? Serie, string Nivel, Guid? Unidad, Guid? Responsable, bool Cerrado,
        DateTimeOffset? Apertura, DateTimeOffset? Cierre, Guid? Area, Guid? Proceso);
    private sealed record FilaDoc(int Fila, string Ref, string? Expediente, string Titulo, string? Asunto, string Tipo, string Nivel, string Soporte, DateOnly? Fecha,
        string? Remitente, string? Destinatario, string? Claves, Guid? Unidad, string? Serie, IReadOnlyList<ZipArchiveEntry> Archivos, string? Sha256, Guid? CreadoPor, Guid? Area, Guid? Proceso);

    public async Task<InformeMigracion> ProcesarAsync(ZipArchive zip, string nombre, string huella, Guid usuario, bool simular, CancellationToken ct)
    {
        var errores = new List<ErrorMigracion>();
        void Error(string archivo, int fila, string? r, string m) { errores.Add(new ErrorMigracion(archivo, fila, r, m)); }

        List<Dictionary<string, string>> Tabla(string n)
        {
            var e = zip.Entries.FirstOrDefault(x => x.FullName.Equals(n, StringComparison.OrdinalIgnoreCase));
            if (e is null) return [];
            // Tope para los CSV: un archivo diminuto comprimido no puede expandirse a gigabytes en memoria (bomba ZIP).
            if (e.Length > 50L * 1024 * 1024) { Error(n, 0, null, "El archivo supera 50 MB sin comprimir: divídalo en varios paquetes."); return []; }
            using var r = new StreamReader(e.Open(), Encoding.UTF8, true);
            return Csv.Leer(r);
        }
        var tExp = Tabla("expedientes.csv");
        var tDoc = Tabla("documentos.csv");
        if (tDoc.Count == 0 && tExp.Count == 0) Error("paquete", 0, null, "El ZIP no trae expedientes.csv ni documentos.csv (use la plantilla).");

        // Catálogos y referencias existentes, en memoria (una consulta por tabla).
        var catalogo = await db.Catalogos.AsNoTracking().Where(c => c.Activo).Select(c => new { c.Catalogo, c.Codigo }).ToListAsync(ct);
        bool En(string cat, string cod) => catalogo.Any(c => c.Catalogo == cat && c.Codigo == cod);
        var unidades = await db.Unidades.AsNoTracking().Where(u => u.Activa).ToDictionaryAsync(u => u.Codigo, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        var usuarios = await db.Usuarios.AsNoTracking().Where(u => u.Activo).ToDictionaryAsync(u => u.NombreUsuario, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        var series = (await db.Clasificacion.AsNoTracking().Where(n => n.Activo && n.Tipo != Dominio.Archivo.TipoNodoClasificacion.Seccion).Select(n => n.Codigo).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expMigrados = await db.Expedientes.AsNoTracking().Where(e => e.ReferenciaMigracion != null).ToDictionaryAsync(e => e.ReferenciaMigracion!, e => e.Id, ct);
        // Nodos de la estructura archivística por código (incluidos los cerrados: lo histórico conserva su productor).
        var nodos = await db.NodosProductores.AsNoTracking().Select(x => new { x.Id, x.Codigo, x.Dimension }).ToListAsync(ct);
        var areas = nodos.Where(x => x.Dimension == Dominio.Archivo.DimensionProductor.Organica).ToDictionary(x => x.Codigo, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var procesos = nodos.Where(x => x.Dimension == Dominio.Archivo.DimensionProductor.Procesos).ToDictionary(x => x.Codigo, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var historicos = nodos.Select(x => (Guid?)x.Id).ToList();
        async Task<(Guid? Area, Guid? Proceso)> ProductorAsync(Dictionary<string, string> f, string a, int n, string r, Guid? unidad, string? serie)
        {
            Guid? area = null, proc = null;
            if (f.GetValueOrDefault("area") is { Length: > 0 } ca) { if (areas.TryGetValue(ca, out var x)) area = x; else { Error(a, n, r, $"Área productora «{ca}» no existe."); return (null, null); } }
            if (f.GetValueOrDefault("proceso") is { Length: > 0 } cp) { if (procesos.TryGetValue(cp, out var x)) proc = x; else { Error(a, n, r, $"Proceso productor «{cp}» no existe."); return (null, null); } }
            var res = await productor.ResolverAsync(area, proc, null, unidad, serie, ct, historicos);
            if (!res.Ok) Error(a, n, r, res.Error!);
            return (res.AreaId, res.ProcesoId);
        }
        var docMigrados = (await db.Documentos.AsNoTracking().Where(d => d.ReferenciaMigracion != null).Select(d => d.ReferenciaMigracion!).ToListAsync(ct)).ToHashSet();
        var maximoMb = await parametros.EnteroAsync(ClavesParametro.TamanoMaximoMb, 50, ct);

        DateTimeOffset? Fecha(string? s, string archivo, int fila, string r, string campo)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            if (DateOnly.TryParseExact(s, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return new DateTimeOffset(d.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
            Error(archivo, fila, r, $"{campo}: use el formato AAAA-MM-DD.");
            return null;
        }

        // ── Validación de expedientes ──
        var exps = new List<FilaExp>();
        var refsExp = new HashSet<string>(StringComparer.Ordinal);
        var omitidos = 0;
        for (var i = 0; i < tExp.Count; i++)
        {
            var f = tExp[i]; var n = i + 2; const string a = "expedientes.csv";
            var r = f.GetValueOrDefault("referencia", "");
            if (string.IsNullOrWhiteSpace(r) || r.Length > 120) { Error(a, n, null, "Falta la referencia (máximo 120 caracteres)."); continue; }
            if (!refsExp.Add(r)) { Error(a, n, r, "Referencia repetida en el archivo."); continue; }
            if (expMigrados.ContainsKey(r)) { omitidos++; continue; }
            var titulo = f.GetValueOrDefault("titulo", "");
            if (string.IsNullOrWhiteSpace(titulo) || titulo.Length > 300) Error(a, n, r, "Falta el título (máximo 300 caracteres).");
            var nivel = f.GetValueOrDefault("nivel", "INT").ToUpperInvariant();
            if (!En("nivel_acceso", nivel)) Error(a, n, r, $"Nivel de acceso «{nivel}» no existe.");
            var serie = f.GetValueOrDefault("serie");
            if (!string.IsNullOrEmpty(serie) && !series.Contains(serie)) Error(a, n, r, $"Serie «{serie}» no existe o no está activa.");
            Guid? unidad = null;
            if (f.GetValueOrDefault("unidad") is { Length: > 0 } cu) { if (unidades.TryGetValue(cu, out var uid)) unidad = uid; else Error(a, n, r, $"Unidad «{cu}» no existe."); }
            Guid? resp = null;
            if (f.GetValueOrDefault("responsable") is { Length: > 0 } ru) { if (usuarios.TryGetValue(ru, out var rid)) resp = rid; else Error(a, n, r, $"Responsable «{ru}» no existe o está inactivo."); }
            var estado = f.GetValueOrDefault("estado", "abierto").ToLowerInvariant();
            if (estado is not ("abierto" or "cerrado" or "")) Error(a, n, r, "Estado: use abierto o cerrado.");
            var apertura = Fecha(f.GetValueOrDefault("fecha_apertura"), a, n, r, "fecha_apertura");
            var cierre = Fecha(f.GetValueOrDefault("fecha_cierre"), a, n, r, "fecha_cierre");
            if (estado == "cerrado" && cierre is null) Error(a, n, r, "Un expediente cerrado necesita fecha_cierre.");
            var (pa, pp) = await ProductorAsync(f, a, n, r, unidad, string.IsNullOrEmpty(serie) ? null : serie);
            exps.Add(new FilaExp(n, r, titulo.Trim(), f.GetValueOrDefault("descripcion"), string.IsNullOrEmpty(serie) ? null : serie, nivel, unidad, resp, estado == "cerrado", apertura, cierre, pa, pp));
        }

        // ── Validación de documentos ──
        var docs = new List<FilaDoc>();
        var refsDoc = new HashSet<string>(StringComparer.Ordinal);
        var exigirExpediente = await parametros.BooleanoAsync(ClavesParametro.ExigirExpediente, false, ct);
        for (var i = 0; i < tDoc.Count; i++)
        {
            var f = tDoc[i]; var n = i + 2; const string a = "documentos.csv";
            var r = f.GetValueOrDefault("referencia", "");
            if (string.IsNullOrWhiteSpace(r) || r.Length > 120) { Error(a, n, null, "Falta la referencia (máximo 120 caracteres)."); continue; }
            if (!refsDoc.Add(r)) { Error(a, n, r, "Referencia repetida en el archivo."); continue; }
            if (docMigrados.Contains(r)) { omitidos++; continue; }
            var titulo = f.GetValueOrDefault("titulo", "");
            if (string.IsNullOrWhiteSpace(titulo) || titulo.Length > 300) Error(a, n, r, "Falta el título (máximo 300 caracteres).");
            var tipo = f.GetValueOrDefault("tipo", "");
            if (!En("tipo_documental", tipo)) Error(a, n, r, $"Tipo documental «{tipo}» no existe.");
            var nivel = f.GetValueOrDefault("nivel", "INT").ToUpperInvariant();
            if (!En("nivel_acceso", nivel)) Error(a, n, r, $"Nivel de acceso «{nivel}» no existe.");
            var soporte = f.GetValueOrDefault("soporte") is { Length: > 0 } so ? so.ToUpperInvariant() : "ELE";
            if (!En("soporte", soporte)) Error(a, n, r, $"Soporte «{soporte}» no existe.");
            var exp = f.GetValueOrDefault("expediente");
            if (!string.IsNullOrEmpty(exp) && !refsExp.Contains(exp) && !expMigrados.ContainsKey(exp)) Error(a, n, r, $"El expediente «{exp}» no está en el paquete ni fue migrado antes.");
            if (string.IsNullOrEmpty(exp) && exigirExpediente) Error(a, n, r, "La empresa exige que cada documento pertenezca a un expediente.");
            var serie = f.GetValueOrDefault("serie");
            if (!string.IsNullOrEmpty(serie) && !series.Contains(serie)) Error(a, n, r, $"Serie «{serie}» no existe o no está activa.");
            Guid? unidad = null;
            if (f.GetValueOrDefault("unidad") is { Length: > 0 } cu) { if (unidades.TryGetValue(cu, out var uid)) unidad = uid; else Error(a, n, r, $"Unidad «{cu}» no existe."); }
            Guid? creador = null;
            if (f.GetValueOrDefault("creado_por") is { Length: > 0 } cp) { if (usuarios.TryGetValue(cp, out var cid)) creador = cid; else Error(a, n, r, $"Usuario «{cp}» no existe o está inactivo."); }
            DateOnly? fecha = null;
            if (Fecha(f.GetValueOrDefault("fecha"), a, n, r, "fecha") is { } fd) fecha = DateOnly.FromDateTime(fd.UtcDateTime);
            var archivos = new List<ZipArchiveEntry>();
            foreach (var ruta in f.GetValueOrDefault("archivos", "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var e = zip.GetEntry(ruta.Replace('\\', '/'));
                if (e is null) { Error(a, n, r, $"El archivo «{ruta}» no está en el ZIP."); continue; }
                if (e.Length > maximoMb * 1024L * 1024L) Error(a, n, r, $"«{ruta}» supera {maximoMb} MB.");
                archivos.Add(e);
            }
            if (archivos.Count == 0) Error(a, n, r, "Indique al menos un archivo.");
            var sha = f.GetValueOrDefault("sha256");
            if (!string.IsNullOrEmpty(sha) && archivos.Count > 0)
            {
                using var s = archivos[^1].Open();
                if (!string.Equals(Convert.ToHexString(SHA256.HashData(s)), sha, StringComparison.OrdinalIgnoreCase)) Error(a, n, r, "El SHA-256 no coincide con el archivo: llegó alterado o incompleto.");
            }
            // En un expediente, el documento hereda su productor; suelto, lleva el suyo.
            (Guid? Area, Guid? Proceso) pd = string.IsNullOrEmpty(exp) ? await ProductorAsync(f, a, n, r, unidad, string.IsNullOrEmpty(serie) ? null : serie) : (null, null);
            docs.Add(new FilaDoc(n, r, string.IsNullOrEmpty(exp) ? null : exp, titulo.Trim(), f.GetValueOrDefault("asunto"), tipo, nivel, soporte, fecha,
                f.GetValueOrDefault("remitente"), f.GetValueOrDefault("destinatario"), f.GetValueOrDefault("palabras_clave"), unidad,
                string.IsNullOrEmpty(serie) ? null : serie, archivos, sha, creador, pd.Area, pd.Proceso));
        }

        var registro = new ImportacionMigracion
        {
            NombreArchivo = nombre.Length > 200 ? nombre[..200] : nombre, HuellaSha256 = huella, Simulacion = simular || errores.Count > 0, CreadoPor = usuario,
            Estado = errores.Count > 0 ? "Con errores" : simular ? "Simulación correcta" : "En curso", Omitidos = omitidos, Errores = errores.Count,
        };
        db.Importaciones.Add(registro);
        await db.SaveChangesAsync(ct);

        int nuevosExp = 0, nuevosDoc = 0, versiones = 0;
        var fallos = new List<ErrorMigracion>();
        if (!simular && errores.Count == 0)
        {
            // Unidad de trabajo: un expediente con todos sus documentos (o un documento suelto), confirmada en una sola
            // transacción. Si algo falla a la mitad no queda un expediente incompleto, y al repetir la importación se retoma
            // desde la unidad que falló (lo confirmado se omite por su referencia).
            var idsExp = new Dictionary<string, Guid>(expMigrados);
            var registroId = registro.Id;
            var estrategia = db.Database.CreateExecutionStrategy();

            async Task<(int E, int D, int V)> UnidadAsync(FilaExp? e, string? refExp, IReadOnlyList<FilaDoc> grupo)
            {
                db.ChangeTracker.Clear();
                await using var tx = db.Database.IsRelational() ? await db.Database.BeginTransactionAsync(ct) : null;
                int ne = 0, nd = 0, nv = 0;
                Guid? expId = refExp is not null && idsExp.TryGetValue(refExp, out var previo) ? previo : null;
                if (e is not null)
                {
                    var x = new Expediente
                    {
                        Codigo = await consecutivos.SiguienteAsync("expediente", ct), Titulo = e.Titulo, Descripcion = e.Descripcion, Serie = e.Serie, NivelAcceso = e.Nivel,
                        UnidadId = e.Unidad, ResponsableId = e.Responsable ?? usuario, CreadoPor = usuario, ReferenciaMigracion = e.Ref,
                        AreaProductoraId = e.Area, ProcesoProductorId = e.Proceso,
                    };
                    db.Expedientes.Add(x);
                    await db.SaveChangesAsync(ct);
                    if (e.Apertura is { } ap)
                    {
                        if (db.Database.IsRelational()) await db.Expedientes.Where(y => y.Id == x.Id).ExecuteUpdateAsync(u => u.SetProperty(y => y.CreadoEn, ap), ct);
                        else { x.CreadoEn = ap; await db.SaveChangesAsync(ct); }   // proveedor en memoria (demostración y pruebas)
                    }
                    expId = x.Id;
                    ne = 1;
                }
                // En cada expediente, los documentos se folian en orden de fecha.
                foreach (var d in grupo.OrderBy(d => d.Fecha ?? DateOnly.MaxValue).ThenBy(d => d.Fila))
                {
                    var prodDoc = expId is { } pe
                        ? await db.Expedientes.AsNoTracking().Where(x => x.Id == pe).Select(x => new { x.AreaProductoraId, x.ProcesoProductorId }).FirstAsync(ct)
                        : new { AreaProductoraId = d.Area, ProcesoProductorId = d.Proceso };
                    var doc = new Documento
                    {
                        Codigo = await consecutivos.SiguienteAsync("documento", ct), Titulo = d.Titulo, Asunto = d.Asunto, TipoDocumental = d.Tipo, NivelAcceso = d.Nivel,
                        Soporte = d.Soporte, Remitente = d.Remitente, Destinatario = d.Destinatario, FechaDocumento = d.Fecha, PalabrasClave = d.Claves,
                        ExpedienteId = expId, UnidadId = d.Unidad, CreadoPor = d.CreadoPor ?? usuario, Serie = expId is null ? d.Serie : null,
                        Folio = expId is { } fe ? await consecutivos.SiguienteFolioAsync(fe, ct) : null, ReferenciaMigracion = d.Ref,
                        AreaProductoraId = prodDoc.AreaProductoraId, ProcesoProductorId = prodDoc.ProcesoProductorId,
                    };
                    var numero = 0;
                    foreach (var entrada in d.Archivos)
                    {
                        ArchivoGuardado g;
                        await using (var s = entrada.Open()) await using (var ms = new MemoryStream())
                        {
                            await s.CopyToAsync(ms, ct);
                            ms.Position = 0;
                            g = await almacenamiento.GuardarAsync(ms, d.Nivel, ct);
                        }
                        numero++;
                        doc.Versiones.Add(new VersionDocumento
                        {
                            DocumentoId = doc.Id, Numero = numero, NombreArchivo = Path.GetFileName(entrada.FullName), TipoContenido = TipoDe(entrada.Name),
                            Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta,
                            KekId = g.Cifrado.KekId, CreadoPor = d.CreadoPor ?? usuario, Comentario = $"Migrado del sistema anterior ({d.Ref})",
                        });
                        nv++;
                    }
                    db.Documentos.Add(doc);
                    await db.SaveChangesAsync(ct);
                    nd++;
                }
                if (e is { Cerrado: true } && expId is { } cerrar)
                {
                    if (db.Database.IsRelational())
                        await db.Expedientes.Where(x => x.Id == cerrar).ExecuteUpdateAsync(u => u.SetProperty(x => x.Estado, EstadoExpediente.Cerrado).SetProperty(x => x.CerradoEn, e.Cierre!.Value), ct);
                    else
                    {
                        var x = await db.Expedientes.FirstAsync(y => y.Id == cerrar, ct);
                        x.Estado = EstadoExpediente.Cerrado; x.CerradoEn = e.Cierre!.Value;
                        await db.SaveChangesAsync(ct);
                    }
                }
                if (tx is not null) await tx.CommitAsync(ct);
                if (e is not null) idsExp[e.Ref] = expId!.Value;
                return (ne, nd, nv);
            }

            var porExpediente = docs.Where(d => d.Expediente is not null).GroupBy(d => d.Expediente!).ToDictionary(g => g.Key, g => (IReadOnlyList<FilaDoc>)g.ToList());
            var trabajo = exps.Select(e => (Exp: (FilaExp?)e, Ref: (string?)e.Ref, Docs: porExpediente.GetValueOrDefault(e.Ref) ?? []))
                // Documentos nuevos de expedientes migrados en una importación anterior.
                .Concat(porExpediente.Where(kv => exps.All(e => e.Ref != kv.Key)).Select(kv => (Exp: (FilaExp?)null, Ref: (string?)kv.Key, Docs: kv.Value)))
                .Concat(docs.Where(d => d.Expediente is null).Select(d => (Exp: (FilaExp?)null, Ref: (string?)null, Docs: (IReadOnlyList<FilaDoc>)[d])))
                .ToList();
            foreach (var u in trabajo)
            {
                try
                {
                    var (ne, nd, nv) = await estrategia.ExecuteAsync(() => UnidadAsync(u.Exp, u.Ref, u.Docs));
                    nuevosExp += ne; nuevosDoc += nd; versiones += nv;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // La unidad se deshizo completa; las demás siguen. Al volver a importar se reintenta solo esta.
                    log.LogWarning(ex, "Migración: no se pudo importar la unidad {Referencia}.", u.Ref ?? u.Docs[0].Ref);
                    fallos.Add(new ErrorMigracion(u.Exp is not null ? "expedientes.csv" : "documentos.csv", u.Exp?.Fila ?? u.Docs[0].Fila, u.Ref ?? u.Docs[0].Ref,
                        $"No se importó{(u.Ref is null ? "" : " el expediente ni sus documentos")}: {ex.Message} Vuelva a importar el paquete para reintentarlo."));
                }
            }
            db.ChangeTracker.Clear();
            registro = await db.Importaciones.FirstAsync(x => x.Id == registroId, ct);
            registro.Estado = fallos.Count == 0 ? "Importada" : "Importada parcialmente";
            registro.Simulacion = false;
        }
        registro.ExpedientesNuevos = simular || errores.Count > 0 ? exps.Count : nuevosExp;
        registro.DocumentosNuevos = simular || errores.Count > 0 ? docs.Count : nuevosDoc;
        registro.Versiones = simular || errores.Count > 0 ? docs.Sum(d => d.Archivos.Count) : versiones;
        registro.FinalizadoEn = reloj.GetUtcNow();
        errores.AddRange(fallos);
        registro.Errores = errores.Count;
        var muestra = errores.Take(500).ToList();
        registro.Informe = JsonSerializer.Serialize(muestra, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, registro.Simulacion ? "migracion.simulacion" : "migracion.importacion",
            errores.Count > 0 ? ResultadoEvento.Fallo : ResultadoEvento.Exito, simular ? SeveridadEvento.Info : SeveridadEvento.Alta,
            $"{(registro.Simulacion ? "Simulación" : "Importación")} de {registro.NombreArchivo}: {registro.ExpedientesNuevos} expedientes, {registro.DocumentosNuevos} documentos, {registro.Versiones} versiones, {omitidos} omitidos, {errores.Count} errores.",
            "ImportacionMigracion", registro.Id.ToString(), new { sha256 = huella }), ct);
        if (!simular && errores.Count == 0) log.LogInformation("Migración {Archivo}: {Docs} documentos importados.", nombre, nuevosDoc);
        return new InformeMigracion(registro.Id, registro.Simulacion, registro.Estado, registro.ExpedientesNuevos, registro.DocumentosNuevos, registro.Versiones,
            omitidos, muestra, errores.Count);
    }

    private static string TipoDe(string nombre) => Path.GetExtension(nombre).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf", ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".tif" or ".tiff" => "image/tiff", ".txt" => "text/plain",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".xml" => "application/xml", ".msg" => "application/vnd.ms-outlook", ".eml" => "message/rfc822", _ => "application/octet-stream",
    };
}
