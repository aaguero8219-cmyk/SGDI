using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Sgdi.Api.Web;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Bitacora;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Bitacora;
using Sgdi.Infraestructura.Datos;
using Sgdi.Infraestructura.Documentos;

namespace Sgdi.Api.Funciones.Acuerdos;

/// <summary>
/// Migración de la matriz de seguimiento que hoy se lleva en Excel. Dos pasos: el análisis lee el archivo y muestra, fila por
/// fila, qué se va a crear y qué no sirve; la importación crea las sesiones que falten y los acuerdos válidos, ya en firme y
/// con su estado. No envía avisos ni oficios: son acuerdos históricos.
/// </summary>
public static class MatrizAcuerdosApi
{
    public const int MaxFilas = 2000;
    private const long MaxBytes = 10 * 1024 * 1024;
    private static readonly char[] Espacios = [' ', '\n', '\r', '\t'];

    public enum Columna { Sesion, Fecha, Articulo, Titulo, Texto, Tipo, Responsable, Unidad, Vence, Estado, Avance, Tema, Nivel, Cumplido }

    /// <summary>Una fila de la matriz ya interpretada. Es lo que se muestra y lo que vuelve para importar.</summary>
    public sealed record FilaMatriz(int Fila, string? Sesion, DateOnly? Fecha, string? Articulo, string? Titulo, string? Texto, TipoAcuerdo Tipo,
        string? Responsable, Guid? ResponsableId, string? Unidad, DateOnly? Vence, EstadoAcuerdo Estado, int Avance, string? Tema, Guid? TemaId,
        string NivelAcceso, DateOnly? CumplidoEn);

    public sealed record FilaAnalizada(FilaMatriz Datos, string? Numero, string? ResponsableNombre, IReadOnlyList<string> Errores, IReadOnlyList<string> Avisos);

    public sealed record ResultadoAnalisis(string? Error, IReadOnlyList<string> Columnas, IReadOnlyList<string> Ignoradas, IReadOnlyList<FilaAnalizada> Filas);

    public sealed record PersonaMatriz(Guid Id, string Nombre, string Usuario, string Correo, Guid? UnidadId);

    public sealed record TemaMatriz(Guid Id, string Nombre);

    /// <summary>Lo que el análisis necesita saber de la base, para que la lógica se pruebe sin ella.</summary>
    public sealed record ContextoMatriz(string CodigoOrgano, IReadOnlyList<PersonaMatriz> Personas, IReadOnlyList<TemaMatriz> Temas, IReadOnlySet<string> NumerosExistentes);

    public sealed record SolicitudImportarMatriz([Required] Guid OrganoId, [Required, MaxLength(MaxFilas)] IReadOnlyList<FilaMatriz> Filas);

    public static void Mapear(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/acuerdos/matriz").WithTags("Acuerdos").RequiereAlgunPermiso(Permisos.AcuerdosRegistrar, Permisos.AcuerdosAdministrar);
        g.MapGet("/plantilla", Plantilla);
        g.MapPost("/analizar", AnalizarArchivo).DisableAntiforgery();
        g.MapPost("/importar", Importar);
    }

    // ── Lectura e interpretación (sin base de datos) ──

    /// <summary>Reconoce el encabezado de una columna por su texto («N.º de sesión», «Fecha límite», «% avance»…).</summary>
    internal static Columna? Reconocer(string encabezado)
    {
        var h = Clave(encabezado);
        if (h.Length == 0) return null;
        if (h.Contains("cumpl") && h.Contains("fecha")) return Columna.Cumplido;
        if (h.Contains("venc") || h.Contains("fecha limite") || h.Contains("plazo")) return Columna.Vence;
        if (h.Contains("fecha")) return Columna.Fecha;
        if (h.Contains("sesion")) return Columna.Sesion;
        if (h.StartsWith("art", StringComparison.Ordinal)) return Columna.Articulo;
        if (h.Contains("titulo") || h.Contains("asunto")) return Columna.Titulo;
        if (h.Contains("texto") || h is "acuerdo" or "detalle" or "descripcion" || h.Contains("resolutiv")) return Columna.Texto;
        if (h.StartsWith("tipo", StringComparison.Ordinal)) return Columna.Tipo;
        if (h.Contains("unidad") || h.Contains("dependencia") || h.Contains("departamento")) return Columna.Unidad;
        if (h.Contains("responsable") || h.Contains("encargad") || h.Contains("funcionari")) return Columna.Responsable;
        if (h.Contains("estado") || h.Contains("situacion")) return Columna.Estado;
        if (h.Contains("avance") || h.Contains("porcentaje")) return Columna.Avance;
        if (h.Contains("tema") || h.Contains("eje")) return Columna.Tema;
        if (h.Contains("nivel") || h.Contains("acceso") || h.Contains("confidencial")) return Columna.Nivel;
        return null;
    }

    /// <summary>Texto en minúsculas, sin tildes ni signos, con un solo espacio entre palabras.</summary>
    internal static string Clave(string t)
    {
        var n = ActasIaApi.Normal(t);
        var sb = new StringBuilder(n.Length);
        foreach (var ch in n) sb.Append(ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') ? ch : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    internal static ResultadoAnalisis Analizar(IReadOnlyList<IReadOnlyList<string>> hoja, ContextoMatriz ctx)
    {
        // El encabezado es la primera de las 10 primeras filas con al menos tres columnas reconocidas, una de ellas el texto o el título.
        int fila0 = -1;
        Dictionary<Columna, int> columnas = [];
        for (var i = 0; i < Math.Min(10, hoja.Count) && fila0 < 0; i++)
        {
            var mapa = new Dictionary<Columna, int>();
            for (var j = 0; j < hoja[i].Count; j++)
                if (Reconocer(hoja[i][j]) is { } c) mapa.TryAdd(c, j);
            if (mapa.Count >= 3 && (mapa.ContainsKey(Columna.Texto) || mapa.ContainsKey(Columna.Titulo))) { fila0 = i; columnas = mapa; }
        }
        if (fila0 < 0)
            return new ResultadoAnalisis("No se encontró la fila de encabezados: la matriz debe tener al menos las columnas de sesión, artículo y texto (o título). Descargue la plantilla para ver el formato.",
                [], [], []);
        foreach (var obligatoria in (Columna[])[Columna.Sesion, Columna.Articulo])
            if (!columnas.ContainsKey(obligatoria))
                return new ResultadoAnalisis($"Falta la columna «{NombreColumna(obligatoria)}». Descargue la plantilla para ver el formato.", [], [], []);
        var ignoradas = hoja[fila0].Select((h, j) => (h, j)).Where(x => !string.IsNullOrWhiteSpace(x.h) && !columnas.ContainsValue(x.j)).Select(x => x.h.Trim()).ToList();

        var filas = new List<FilaAnalizada>();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = fila0 + 1; i < hoja.Count && filas.Count < MaxFilas; i++)
        {
            var r = hoja[i];
            string? V(Columna c) => columnas.TryGetValue(c, out var j) && j < r.Count && !string.IsNullOrWhiteSpace(r[j]) ? r[j].Trim() : null;
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            var avisos = new List<string>();
            var tipo = TipoDe(V(Columna.Tipo));
            var avance = AvanceDe(V(Columna.Avance));
            var estado = EstadoDe(V(Columna.Estado), avance, tipo, avisos);
            if (estado == EstadoAcuerdo.Cumplido) avance = 100;
            var respTexto = V(Columna.Responsable);
            var persona = respTexto is null ? null : BuscarPersona(respTexto, ctx.Personas);
            var temaTexto = V(Columna.Tema);
            var tema = temaTexto is null ? null : ctx.Temas.FirstOrDefault(t => Clave(t.Nombre) == Clave(temaTexto));
            if (temaTexto is not null && tema is null) avisos.Add($"El tema «{temaTexto}» no está en el catálogo: queda sin tema.");
            var texto = V(Columna.Texto);
            var titulo = V(Columna.Titulo) ?? (texto is null ? null : Resumen(texto));
            var datos = new FilaMatriz(i + 1, V(Columna.Sesion), HojaExcel.FechaDe(V(Columna.Fecha)), V(Columna.Articulo), titulo, texto ?? titulo, tipo,
                respTexto, persona?.Id, V(Columna.Unidad), HojaExcel.FechaDe(V(Columna.Vence)), estado, avance, temaTexto, tema?.Id, NivelDe(V(Columna.Nivel)),
                HojaExcel.FechaDe(V(Columna.Cumplido)));
            if (V(Columna.Fecha) is { } f && datos.Fecha is null) avisos.Add($"No se entendió la fecha «{f}».");
            if (V(Columna.Vence) is { } fv && datos.Vence is null) avisos.Add($"No se entendió el vencimiento «{fv}»: queda sin plazo.");
            if (respTexto is not null && persona is null) avisos.Add($"No hay una persona activa con acceso a acuerdos llamada «{respTexto}»: el acuerdo queda en firme sin responsable.");
            var (numero, errores, mas) = Validar(datos, ctx, vistos);
            avisos.AddRange(mas);
            filas.Add(new FilaAnalizada(datos, numero, persona?.Nombre, errores, avisos));
        }
        return new ResultadoAnalisis(null, columnas.OrderBy(c => c.Value).Select(c => NombreColumna(c.Key)).ToList(), ignoradas, filas);
    }

    /// <summary>Reglas de una fila, las mismas al analizar y al importar. Devuelve el número, los errores (no se importa) y los avisos.</summary>
    internal static (string? Numero, List<string> Errores, List<string> Avisos) Validar(FilaMatriz d, ContextoMatriz ctx, HashSet<string> vistos)
    {
        var errores = new List<string>();
        var avisos = new List<string>();
        if (string.IsNullOrWhiteSpace(d.Sesion)) errores.Add("Falta la sesión.");
        else if (d.Sesion.Length > 20) errores.Add("La sesión no puede pasar de 20 caracteres.");
        if (d.Fecha is null) errores.Add("Falta la fecha de la sesión.");
        if (string.IsNullOrWhiteSpace(d.Articulo)) errores.Add("Falta el artículo.");
        else if (d.Articulo.Length > 20) errores.Add("El artículo no puede pasar de 20 caracteres.");
        if (string.IsNullOrWhiteSpace(d.Texto)) errores.Add("Falta el texto del acuerdo.");
        else if (d.Texto.Length > 20_000) errores.Add("El texto pasa de 20 000 caracteres.");
        if (d.Titulo is { Length: > 200 }) errores.Add("El título no puede pasar de 200 caracteres.");
        string? numero = null;
        if (errores.Count == 0)
        {
            numero = ReglasAcuerdo.Numero(ctx.CodigoOrgano, d.Articulo!, d.Sesion!, d.Fecha!.Value);
            if (ctx.NumerosExistentes.Contains(numero)) errores.Add($"El acuerdo {numero} ya está registrado.");
            else if (!vistos.Add(numero)) errores.Add($"El acuerdo {numero} se repite en la matriz.");
        }
        if (errores.Count > 0) return (numero, errores, avisos);
        if (ReglasAcuerdo.GeneraTareas(d.Tipo) && ReglasAcuerdo.Activos.Contains(d.Estado) && d.ResponsableId is null)
            avisos.Add("Está en curso pero sin responsable: queda en firme, sin comunicar, para que la Secretaría lo asigne.");
        if (d.Estado == EstadoAcuerdo.Cumplido && d.CumplidoEn is null)
            avisos.Add("Cumplido sin fecha de cumplimiento: no entra en el cálculo de puntualidad.");
        return (numero, errores, avisos);
    }

    internal static PersonaMatriz? BuscarPersona(string texto, IReadOnlyList<PersonaMatriz> personas)
    {
        var k = Clave(texto);
        var t = texto.Trim();
        var exacta = personas.FirstOrDefault(p => Clave(p.Nombre) == k)
            ?? personas.FirstOrDefault(p => string.Equals(p.Usuario, t, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Correo, t, StringComparison.OrdinalIgnoreCase));
        if (exacta is not null) return exacta;
        // «Andrea Salas» por «Andrea Salas Vargas»: todas las palabras escritas están en el nombre, y solo hay una persona así.
        var palabras = k.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (palabras.Length < 2) return null;
        var parecidas = personas.Where(p => Clave(p.Nombre).Split(' ') is var n && palabras.All(n.Contains)).Take(2).ToList();
        return parecidas.Count == 1 ? parecidas[0] : null;
    }

    internal static TipoAcuerdo TipoDe(string? t)
    {
        var k = t is null ? "" : Clave(t);
        return k.Contains("seguim") || k.Contains("periodic") ? TipoAcuerdo.SeguimientoPeriodico
            : k.Contains("informa") || k.Contains("conocimiento") ? TipoAcuerdo.Informativo
            : k.Contains("traslad") || k.Contains("comision") ? TipoAcuerdo.TrasladoComision
            : TipoAcuerdo.Ejecucion;
    }

    /// <summary>«40», «40 %», «0,4» o «0.4» (porcentaje de Excel). Se redondea a múltiplos de 5, entre 0 y 100.</summary>
    internal static int AvanceDe(string? t)
    {
        if (string.IsNullOrWhiteSpace(t)) return 0;
        var v = t.Replace("%", "").Trim().Replace(',', '.');
        if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return 0;
        if (n is > 0 and <= 1 && !t.Contains('%') && v.Contains('.')) n *= 100;
        return Math.Clamp((int)(Math.Round(n / 5, MidpointRounding.AwayFromZero) * 5), 0, 100);
    }

    internal static EstadoAcuerdo EstadoDe(string? t, int avance, TipoAcuerdo tipo, List<string> avisos)
    {
        if (!ReglasAcuerdo.GeneraTareas(tipo)) return EstadoAcuerdo.Archivado;
        var k = t is null ? "" : Clave(t);
        if (k.Length == 0) return avance >= 100 ? EstadoAcuerdo.Cumplido : avance > 0 ? EstadoAcuerdo.EnProceso : EstadoAcuerdo.PorIniciar;
        if (k.Contains("suspend")) return EstadoAcuerdo.Suspendido;
        if (k.Contains("archiv") || k.Contains("anulad") || k.Contains("deroga")) return EstadoAcuerdo.Archivado;
        if (k.Contains("valida") || k.Contains("revision")) return EstadoAcuerdo.EnValidacion;
        if (k.StartsWith("no ", StringComparison.Ordinal) || k.Contains("incumpl") || k.Contains("pendiente") || k.Contains("sin iniciar") || k.Contains("por iniciar")
            || k.Contains("asignad")) return avance > 0 ? EstadoAcuerdo.EnProceso : EstadoAcuerdo.PorIniciar;
        if (k.Contains("cumpl") || k.Contains("ejecutad") || k.Contains("atendid") || k.Contains("finaliz") || k.Contains("conclu") || k.Contains("cerrad")) return EstadoAcuerdo.Cumplido;
        if (k.Contains("proceso") || k.Contains("tramite") || k.Contains("ejecucion") || k.Contains("curso") || k.Contains("parcial")) return EstadoAcuerdo.EnProceso;
        avisos.Add($"No se reconoció el estado «{t}»: se toma por el avance.");
        return avance >= 100 ? EstadoAcuerdo.Cumplido : avance > 0 ? EstadoAcuerdo.EnProceso : EstadoAcuerdo.PorIniciar;
    }

    internal static string NivelDe(string? t)
    {
        var k = t is null ? "" : Clave(t);
        return k switch
        {
            "pub" or "publico" or "publica" => NivelesAcceso.Publico,
            "con" or "confidencial" => NivelesAcceso.Confidencial,
            "res" or "restringido" or "restringida" => NivelesAcceso.Restringido,
            _ => NivelesAcceso.Interno,
        };
    }

    private static string Resumen(string texto)
    {
        var t = string.Join(' ', texto.Split(Espacios, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= 120 ? t : string.Concat(t.AsSpan(0, 117), "…");
    }

    internal static string NombreColumna(Columna c) => c switch
    {
        Columna.Sesion => "Sesión", Columna.Fecha => "Fecha de la sesión", Columna.Articulo => "Artículo", Columna.Titulo => "Título", Columna.Texto => "Texto del acuerdo",
        Columna.Tipo => "Tipo", Columna.Responsable => "Responsable", Columna.Unidad => "Unidad", Columna.Vence => "Vencimiento", Columna.Estado => "Estado",
        Columna.Avance => "Avance", Columna.Tema => "Tema", Columna.Nivel => "Nivel de acceso", Columna.Cumplido => "Fecha de cumplimiento", _ => c.ToString(),
    };

    // ── Endpoints ──

    private static IResult Plantilla()
    {
        IReadOnlyList<IReadOnlyList<string>> filas =
        [
            ["Sesión", "Fecha de la sesión", "Artículo", "Título", "Texto del acuerdo", "Tipo", "Responsable", "Unidad", "Vencimiento", "Estado", "Avance",
                "Fecha de cumplimiento", "Tema", "Nivel de acceso"],
            ["12-2026", "2026-03-10", "4", "Plan de reducción de cuentas por cobrar", "Se acuerda instruir a Finanzas para que presente un plan de reducción de las cuentas por cobrar.",
                "Ejecución", "Nombre y apellidos o usuario", "Finanzas", "2026-04-15", "En proceso", "40", "", "Finanzas y presupuesto", "Interno"],
            ["12-2026", "2026-03-10", "5", "Informe de labores del trimestre", "Se da por recibido el informe de labores del primer trimestre.",
                "Informativo", "", "", "", "", "", "", "", "Público"],
        ];
        return Results.File(HojaExcel.Crear(filas, "Matriz de acuerdos"), HojaExcel.TipoContenido, "plantilla-matriz-acuerdos.xlsx");
    }

    private static async Task<IResult> AnalizarArchivo(HttpRequest req, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, CancellationToken ct)
    {
        if (!req.HasFormContentType) return Respuestas.Validacion("archivo", "Adjunte la matriz en Excel (.xlsx) o CSV.");
        var form = await req.ReadFormAsync(ct);
        if (!Guid.TryParse(form["organoId"], out var organoId)) return Respuestas.Validacion("organoId", "Elija el órgano.");
        var (organo, error) = await OrganoDeSecretariaAsync(organoId, http, db, acceso, ct);
        if (organo is null) return error!;
        var archivo = form.Files["archivo"];
        if (archivo is null || archivo.Length == 0) return Respuestas.Validacion("archivo", "Adjunte la matriz en Excel (.xlsx) o CSV.");
        if (archivo.Length > MaxBytes) return Respuestas.Validacion("archivo", "La matriz no puede pasar de 10 MB.");
        var extension = Path.GetExtension(archivo.FileName).ToLowerInvariant();
        List<List<string>> hoja;
        try
        {
            await using var s = archivo.OpenReadStream();
            if (extension == ".xlsx")
            {
                using var copia = new MemoryStream();
                await s.CopyToAsync(copia, ct);
                copia.Position = 0;
                hoja = HojaExcel.LeerXlsx(copia, MaxFilas + 10);
            }
            else if (extension is ".csv" or ".txt")
            {
                using var lector = new StreamReader(s, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                hoja = HojaExcel.LeerCsv(await lector.ReadToEndAsync(ct));
            }
            else return Respuestas.Validacion("archivo", "Use un archivo .xlsx (Excel) o .csv. Si la matriz está en .xls, guárdela antes como .xlsx.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Respuestas.Validacion("archivo", "No se pudo leer el archivo: verifique que sea una hoja de Excel válida.");
        }
        var r = Analizar(hoja.Select(f => (IReadOnlyList<string>)f).ToList(), await ContextoAsync(db, organo, ct));
        return r.Error is { } e ? Respuestas.Validacion("archivo", e) : Results.Ok(r);
    }

    private static async Task<IResult> Importar(SolicitudImportarMatriz s, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso, ServicioAcuerdos servicio,
        IRegistroBitacora bitacora, TimeProvider reloj, CancellationToken ct)
    {
        var (organo, error) = await OrganoDeSecretariaAsync(s.OrganoId, http, db, acceso, ct);
        if (organo is null) return error!;
        if (s.Filas.Count == 0) return Respuestas.Validacion("filas", "No hay filas para importar.");
        var ctx = await ContextoAsync(db, organo, ct);
        var usuario = http.User.IdObligatorio();
        var ahora = reloj.GetUtcNow();
        var hoy = await servicio.HoyAsync(ct);
        var feriados = await servicio.FeriadosAsync(ct);
        var sesiones = await db.SesionesOrgano.Where(x => x.OrganoId == organo.Id).ToListAsync(ct);
        var personas = ctx.Personas.ToDictionary(p => p.Id);
        var temas = ctx.Temas.Select(t => t.Id).ToHashSet();
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var omitidas = new List<object>();
        int creados = 0, sesionesNuevas = 0;
        foreach (var f in s.Filas)
        {
            // Lo que viene del navegador se vuelve a validar: personas y temas tienen que existir.
            var d = f with
            {
                ResponsableId = f.ResponsableId is { } rid && personas.ContainsKey(rid) ? rid : null,
                TemaId = f.TemaId is { } tid && temas.Contains(tid) ? tid : null,
                NivelAcceso = NivelDe(f.NivelAcceso),
                Avance = Math.Clamp(f.Avance / 5 * 5, 0, 100),
                Titulo = string.IsNullOrWhiteSpace(f.Titulo) ? (f.Texto is null ? null : Resumen(f.Texto)) : f.Titulo.Trim(),
            };
            if (!ReglasAcuerdo.GeneraTareas(d.Tipo)) d = d with { Estado = EstadoAcuerdo.Archivado };
            var (numero, errores, _) = Validar(d, ctx, vistos);
            if (errores.Count > 0) { omitidas.Add(new { d.Fila, error = errores[0] }); continue; }

            var claveSesion = Clave(d.Sesion!);
            var sesion = sesiones.FirstOrDefault(x => Clave(x.Numero) == claveSesion && x.Fecha.Year == d.Fecha!.Value.Year);
            if (sesion is null)
            {
                sesion = new SesionOrgano { OrganoId = organo.Id, Numero = d.Sesion!.Trim(), Fecha = d.Fecha!.Value, Tipo = TipoSesionOrgano.Ordinaria, ActaAprobada = true, ActaAprobadaEn = ahora };
                db.SesionesOrgano.Add(sesion);
                sesiones.Add(sesion);
                sesionesNuevas++;
            }
            var enCurso = ReglasAcuerdo.Activos.Contains(d.Estado) || d.Estado is EstadoAcuerdo.EnValidacion or EstadoAcuerdo.Suspendido;
            var estado = d.ResponsableId is null && enCurso ? EstadoAcuerdo.EnFirme : d.Estado;
            var comunicado = d.ResponsableId is not null && ReglasAcuerdo.GeneraTareas(d.Tipo);
            var fechaSesion = new DateTimeOffset(sesion.Fecha.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
            var a = new Acuerdo
            {
                Numero = numero!, OrganoId = organo.Id, SesionId = sesion.Id, Articulo = d.Articulo!.Trim(), Titulo = d.Titulo!, Texto = d.Texto!.Trim(), Tipo = d.Tipo, TemaId = d.TemaId,
                Aprobacion = AprobacionAcuerdo.Ordinaria, Firme = true, FirmeEn = fechaSesion, Estado = estado,
                Avance = estado == EstadoAcuerdo.Cumplido ? 100 : d.Avance,
                PlazoTipo = d.Vence is null ? PlazoAcuerdo.SinPlazo : PlazoAcuerdo.FechaFija, FechaFija = d.Vence, VenceEn = d.Vence, VenceOriginal = d.Vence,
                ComunicadoEn = comunicado ? fechaSesion : null,
                CumplidoEn = estado == EstadoAcuerdo.Cumplido && d.CumplidoEn is { } c ? new DateTimeOffset(c.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero) : null,
                NivelAcceso = d.NivelAcceso, Origen = OrigenAcuerdo.Matriz, CreadoPorId = usuario,
            };
            if (estado == EstadoAcuerdo.Suspendido)
            {
                a.SuspendidoEn = ahora; a.MotivoSuspension = "Suspendido según la matriz de seguimiento importada.";
                a.EstadoAntesDeSuspender = EstadoAcuerdo.EnProceso;
                a.DiasRestantesAlSuspender = ReglasAcuerdo.DiasAlSuspender(a.VenceEn, hoy, feriados);
            }
            // Lo que ya venció no dispara avisos ni escalamientos en la primera revisión: es historia que se migra.
            if (ReglasAcuerdo.Atrasado(estado, a.VenceEn, hoy)) { a.UltimoAvisoAutomatico = "vencido"; a.EscaladoEn = ahora; }
            db.Acuerdos.Add(a);
            if (d.ResponsableId is { } r)
                db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo { AcuerdoId = a.Id, UsuarioId = r, UnidadId = personas[r].UnidadId, Principal = true, NotificadoEn = a.ComunicadoEn });
            creados++;
        }
        if (creados > 0) await db.SaveChangesAsync(ct);
        await bitacora.RegistrarAsync(new NuevoEvento(CategoriasBitacora.Datos, "acuerdo.matriz", Severidad: SeveridadEvento.Media,
            Descripcion: $"Se importó la matriz de acuerdos de {organo.Nombre}: {creados} acuerdos y {sesionesNuevas} sesiones nuevas; {omitidas.Count} filas omitidas.",
            EntidadTipo: "OrganoColegiado", EntidadId: organo.Id.ToString()), ct);
        return Results.Ok(new { creados, sesiones = sesionesNuevas, omitidas });
    }

    private static async Task<(OrganoColegiado? Organo, IResult? Error)> OrganoDeSecretariaAsync(Guid organoId, HttpContext http, SgdiDbContext db, ControlAccesoDocumentos acceso,
        CancellationToken ct)
    {
        var organo = await db.OrganosColegiados.AsNoTracking().FirstOrDefaultAsync(o => o.Id == organoId, ct);
        if (organo is null) return (null, Respuestas.NoEncontrado("El órgano"));
        var amb = await AmbitoAcuerdos.DeAsync(db, acceso, http.User.IdObligatorio(), ct);
        return amb.EsSecretaria(organoId) ? (organo, null) : (null, Respuestas.Error("Solo la Secretaría del órgano importa su matriz.", 403));
    }

    private static async Task<ContextoMatriz> ContextoAsync(SgdiDbContext db, OrganoColegiado organo, CancellationToken ct)
    {
        // Solo quien puede atender acuerdos: al resto no se le asigna (no podría abrirlos).
        var conAcceso = AmbitoAcuerdos.ConAcceso(db, DateTimeOffset.UtcNow);
        var personas = await db.Usuarios.AsNoTracking().Where(u => u.Activo && conAcceso.Contains(u.Id))
            .Select(u => new PersonaMatriz(u.Id, u.NombreCompleto, u.NombreUsuario, u.Correo, u.UnidadId)).ToListAsync(ct);
        var temas = await db.TemasAcuerdo.AsNoTracking().Where(t => t.Activo).Select(t => new TemaMatriz(t.Id, t.Nombre)).ToListAsync(ct);
        var prefijo = organo.Codigo + "-";
        var numeros = (await db.Acuerdos.AsNoTracking().Where(a => a.Numero.StartsWith(prefijo)).Select(a => a.Numero).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new ContextoMatriz(organo.Codigo, personas, temas, numeros);
    }
}
