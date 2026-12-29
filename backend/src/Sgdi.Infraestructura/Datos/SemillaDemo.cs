using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Sgdi.Dominio.Acuerdos;
using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Comun;
using Sgdi.Dominio.Documentos;
using Sgdi.Dominio.FirmaDigital;
using Sgdi.Dominio.Integraciones;
using Sgdi.Dominio.Notificaciones;
using Sgdi.Dominio.Privacidad;
using Sgdi.Dominio.Parametrizacion;
using Sgdi.Dominio.Produccion;
using Sgdi.Dominio.Seguridad;
using Sgdi.Infraestructura.Almacenamiento;
using Sgdi.Infraestructura.Archivo;
using Sgdi.Infraestructura.Firmas;
using Sgdi.Infraestructura.Integraciones;
using Sgdi.Infraestructura.Parametrizacion;
using Sgdi.Infraestructura.Produccion;
using Sgdi.Infraestructura.Seguridad;

namespace Sgdi.Infraestructura.Datos;

/// <summary>Cuenta de demostración: una por rol del sistema, con la contraseña común de <c>Demo:Contrasena</c>.</summary>
public sealed record CuentaDemo(string Usuario, string Nombre, string CodigoRol, string NombreRol, string Unidad, string Cargo, string Descripcion, string[]? OtrosRoles = null);

/// <summary>
/// Persona de demostración del portal ciudadano: entra con su correo y la contraseña común, y ve trámites en una situación
/// distinta (recién presentado, por subsanar, con firma digital, con respuesta y notificación en el buzón).
/// </summary>
/// <param name="Solicitante">Nombre con que la semilla registra su solicitud (para ligarla a la cuenta).</param>
public sealed record CiudadanoDemo(string Correo, string Nombre, string Perfil, string Descripcion, string Identificacion, string Telefono, string Solicitante, bool Firma = false);

/// <summary>
/// Modo demo (<c>Demo:Activo</c>): después de la semilla normal crea cuentas por rol y una organización ficticia con datos
/// en todos los módulos (expedientes en todas las fases, documentos cifrados, préstamos, recepción, producción, comité,
/// tablas de plazos, transferencias, transparencia y avisos). Es idempotente: los datos se cargan una sola vez (marca en
/// <c>tareas_programadas</c>); las cuentas demo se revisan en cada arranque (contraseña común, sin bloqueo ni cambio obligatorio).
/// No usa SQL ni actualizaciones masivas: funciona igual con PostgreSQL y con el proveedor en memoria.
/// </summary>
public sealed class SemillaDemo(SgdiDbContext db, ServicioContrasenas contrasenas, ServicioAlmacenamiento almacenamiento, ServicioFirma firmas,
    IServicioParametros parametros, IConfiguration config, TimeProvider reloj, ILogger<SemillaDemo> log)
{
    public const string ContrasenaPorDefecto = "Demo-SGDI-2026!";
    /// <summary>Código de la marca en <c>tareas_programadas</c> que indica que los datos de demostración ya se cargaron.</summary>
    public const string Marca = "demo.datos";

    public static string Contrasena(IConfiguration config)
        => string.IsNullOrWhiteSpace(config["Demo:Contrasena"]) ? ContrasenaPorDefecto : config["Demo:Contrasena"]!;

    public static readonly IReadOnlyDictionary<string, string> NombresUnidad = new Dictionary<string, string>
    {
        ["GG"] = "Gerencia General", ["TI"] = "Tecnologías de Información", ["LEG"] = "Asesoría Legal", ["FIN"] = "Finanzas", ["ARC"] = "Archivo Central",
        ["THU"] = "Talento Humano", ["SCL"] = "Servicio al Cliente", ["OPE"] = "Operaciones", ["AUD"] = "Auditoría Interna", ["TES"] = "Tesorería",
    };

    public static readonly IReadOnlyList<CuentaDemo> Cuentas =
    [
        new("ana.rojas", "Ana Rojas Méndez", "administrador", "Administrador funcional", "TI", "Jefa de Tecnologías de Información",
            "Configura el sistema (parámetros, plantillas, flujos, integraciones) y, como jefatura de TI, revisa y firma; no administra cuentas ni ve contenido ajeno.",
            ["jefatura"]),
        new("carlos.vargas", "Carlos Vargas Solís", "seguridad", "Oficial de seguridad", "TI", "Oficial de seguridad de la información",
            "Administra cuentas, roles, sesiones y unidades, y revisa la segregación de funciones; no fiscaliza su propia bitácora."),
        new("lucia.mora", "Lucía Mora Castro", "auditor", "Auditor", "AUD", "Auditora interna",
            "Consulta, exporta y verifica la integridad de la bitácora, la configuración y los reportes, sin modificar nada."),
        new("daniel.quiros", "Daniel Quirós Arias", "gestor_documental", "Gestor documental", "ARC", "Gestor documental",
            "Administra expedientes y documentos, recepción, accesos, digitalización y versiones públicas; además lleva la secretaría de la Junta Directiva (control de acuerdos).",
            ["secretaria_organo"]),
        new("mariela.jimenez", "Mariela Jiménez Brenes", "jefatura", "Jefatura", "FIN", "Jefa de Finanzas",
            "Revisa y firma los documentos de su unidad, ve toda su información en el explorador de la unidad, atiende su bandeja y consulta reportes."),
        new("silvia.navarro", "Silvia Navarro Rojas", "administrativo_unidad", "Administrativo de unidad", "FIN", "Asistente administrativa de Finanzas",
            "Consulta y organiza toda la información de Finanzas (también la confidencial y restringida) desde el explorador de la unidad; registra documentos, pero no revisa ni firma."),
        new("jose.chaves", "José Chaves Ulate", "colaborador", "Colaborador", "FIN", "Analista financiero",
            "Registra y consulta documentos de su unidad, redacta borradores y solicita préstamos."),
        new("andrea.salas", "Andrea Salas Monge", "colaborador", "Colaborador", "FIN", "Contadora",
            "Colaboradora de Finanzas: participa en las reuniones de la unidad y revisa sus minutas; propone ajustes que la jefatura aprueba o descarta."),
        new("pablo.herrera", "Pablo Herrera Vega", "colaborador", "Colaborador", "FIN", "Analista de presupuesto",
            "Colaborador de Finanzas: otro participante para probar la revisión de minutas con varias personas (observaciones, conformidad y plazo)."),
        new("monica.araya", "Mónica Araya Fallas", "colaborador", "Colaborador", "TES", "Tesorera",
            "Colaboradora de Tesorería: participa en reuniones de otra unidad y revisa esas minutas como cualquier participante."),
        new("esteban.picado", "Esteban Picado León", "jefatura", "Jefatura", "TES", "Jefe de Tesorería",
            "Jefatura de Tesorería: en una minuta de Finanzas es un participante más (propone ajustes); en las minutas de Tesorería es quien aprueba o descarta las observaciones."),
        new("sofia.campos", "Sofía Campos Rojas", "archivista", "Archivista", "ARC", "Archivista",
            "Cuadro de clasificación, retención y disposición, préstamos, archivo físico y secretaría del comité."),
        new("ricardo.alfaro", "Ricardo Alfaro Céspedes", "comite_disposicion", "Comité de disposición", "LEG", "Asesor legal y presidente del comité",
            "Vota en las sesiones del comité, aprueba la disposición documental y ordena bloqueos legales. Atiende los acuerdos que le asignan.", ["consulta"]),
        new("valeria.soto", "Valeria Soto Méndez", "transparencia", "Oficial de acceso a la información", "GG", "Oficial de acceso a la información",
            "Tramita las solicitudes de información y de datos personales; las versiones públicas las prepara el gestor documental."),
        new("marco.solano", "Marco Solano Quesada", "operador_digitalizacion", "Operador de digitalización", "ARC", "Técnico de digitalización",
            "Escanea e indexa los lotes de digitalización; el control de calidad lo hace otra persona."),
        new("laura.vindas", "Laura Vindas Corrales", "consulta", "Consulta", "GG", "Asistente de Gerencia",
            "Solo consulta los documentos y expedientes a los que tiene acceso, sin registrar ni modificar."),
    ];

    /// <summary>Cuentas del portal ciudadano, una por situación típica de una persona que hace trámites.</summary>
    public static readonly IReadOnlyList<CiudadanoDemo> Ciudadanos =
    [
        new("marco.brenes@correo-demo.example", "Marco Antonio Brenes Calderón", "Solicitud recién presentada",
            "Acaba de pedir información pública: ve el número, el plazo y en qué va. Puede presentar otro trámite o una cita.",
            "109870321", "8801-1001", "Marco Antonio Brenes Calderón"),
        new("rosa.quiros@correo-demo.example", "Rosa Elena Quirós Mata", "Debe subsanar",
            "Tiene una petición en trámite fuera de plazo y otra con una prevención: le piden aclarar un dato antes de una fecha.",
            "205430876", "8802-2002", "Rosa Elena Quirós Mata"),
        new("luis.arce@correo-demo.example", "Luis Fernando Arce Solís", "Con firma digital vinculada",
            "Su cuenta tiene la firma digital comprobada; su solicitud de acceso a datos personales ya fue atendida.",
            "112340567", "8803-3003", "Luis Fernando Arce Solís", Firma: true),
        new("paula.mendez@correo-demo.example", "Paula Méndez Rojas", "Respuesta y notificación",
            "Periodista: recibió la respuesta con la versión pública del informe para descargar y una notificación formal en su buzón.",
            "304560789", "8804-4004", "Diario Digital La Voz (ficticio)"),
        new("carolina.vargas@correo-demo.example", "Carolina Vargas Montero", "Funcionaria municipal con permiso",
            "Encargada de presupuesto de la Municipalidad de Cartago: la jefatura de Finanzas le dio permiso para ver y descargar los expedientes de su municipalidad.",
            "303330444", "8805-5005", "Municipalidad de Cartago"),
    ];

    /// <summary>Gobiernos locales de Costa Rica (provincia, cantón, nombre): 84 municipalidades y los concejos municipales de distrito.</summary>
    public static readonly IReadOnlyList<(string Provincia, string Canton, string Nombre)> GobiernosLocales =
    [
        ("San José", "San José", "Municipalidad de San José"),
        ("San José", "Escazú", "Municipalidad de Escazú"),
        ("San José", "Desamparados", "Municipalidad de Desamparados"),
        ("San José", "Puriscal", "Municipalidad de Puriscal"),
        ("San José", "Tarrazú", "Municipalidad de Tarrazú"),
        ("San José", "Aserrí", "Municipalidad de Aserrí"),
        ("San José", "Mora", "Municipalidad de Mora"),
        ("San José", "Goicoechea", "Municipalidad de Goicoechea"),
        ("San José", "Santa Ana", "Municipalidad de Santa Ana"),
        ("San José", "Alajuelita", "Municipalidad de Alajuelita"),
        ("San José", "Vázquez de Coronado", "Municipalidad de Vázquez de Coronado"),
        ("San José", "Acosta", "Municipalidad de Acosta"),
        ("San José", "Tibás", "Municipalidad de Tibás"),
        ("San José", "Moravia", "Municipalidad de Moravia"),
        ("San José", "Montes de Oca", "Municipalidad de Montes de Oca"),
        ("San José", "Turrubares", "Municipalidad de Turrubares"),
        ("San José", "Dota", "Municipalidad de Dota"),
        ("San José", "Curridabat", "Municipalidad de Curridabat"),
        ("San José", "Pérez Zeledón", "Municipalidad de Pérez Zeledón"),
        ("San José", "León Cortés Castro", "Municipalidad de León Cortés Castro"),
        ("Alajuela", "Alajuela", "Municipalidad de Alajuela"),
        ("Alajuela", "San Ramón", "Municipalidad de San Ramón"),
        ("Alajuela", "Grecia", "Municipalidad de Grecia"),
        ("Alajuela", "San Mateo", "Municipalidad de San Mateo"),
        ("Alajuela", "Atenas", "Municipalidad de Atenas"),
        ("Alajuela", "Naranjo", "Municipalidad de Naranjo"),
        ("Alajuela", "Palmares", "Municipalidad de Palmares"),
        ("Alajuela", "Poás", "Municipalidad de Poás"),
        ("Alajuela", "Orotina", "Municipalidad de Orotina"),
        ("Alajuela", "San Carlos", "Municipalidad de San Carlos"),
        ("Alajuela", "Zarcero", "Municipalidad de Zarcero"),
        ("Alajuela", "Sarchí", "Municipalidad de Sarchí"),
        ("Alajuela", "Upala", "Municipalidad de Upala"),
        ("Alajuela", "Los Chiles", "Municipalidad de Los Chiles"),
        ("Alajuela", "Guatuso", "Municipalidad de Guatuso"),
        ("Alajuela", "Río Cuarto", "Municipalidad de Río Cuarto"),
        ("Cartago", "Cartago", "Municipalidad de Cartago"),
        ("Cartago", "Paraíso", "Municipalidad de Paraíso"),
        ("Cartago", "La Unión", "Municipalidad de La Unión"),
        ("Cartago", "Jiménez", "Municipalidad de Jiménez"),
        ("Cartago", "Turrialba", "Municipalidad de Turrialba"),
        ("Cartago", "Alvarado", "Municipalidad de Alvarado"),
        ("Cartago", "Oreamuno", "Municipalidad de Oreamuno"),
        ("Cartago", "El Guarco", "Municipalidad de El Guarco"),
        ("Heredia", "Heredia", "Municipalidad de Heredia"),
        ("Heredia", "Barva", "Municipalidad de Barva"),
        ("Heredia", "Santo Domingo", "Municipalidad de Santo Domingo"),
        ("Heredia", "Santa Bárbara", "Municipalidad de Santa Bárbara"),
        ("Heredia", "San Rafael", "Municipalidad de San Rafael"),
        ("Heredia", "San Isidro", "Municipalidad de San Isidro"),
        ("Heredia", "Belén", "Municipalidad de Belén"),
        ("Heredia", "Flores", "Municipalidad de Flores"),
        ("Heredia", "San Pablo", "Municipalidad de San Pablo"),
        ("Heredia", "Sarapiquí", "Municipalidad de Sarapiquí"),
        ("Guanacaste", "Liberia", "Municipalidad de Liberia"),
        ("Guanacaste", "Nicoya", "Municipalidad de Nicoya"),
        ("Guanacaste", "Santa Cruz", "Municipalidad de Santa Cruz"),
        ("Guanacaste", "Bagaces", "Municipalidad de Bagaces"),
        ("Guanacaste", "Carrillo", "Municipalidad de Carrillo"),
        ("Guanacaste", "Cañas", "Municipalidad de Cañas"),
        ("Guanacaste", "Abangares", "Municipalidad de Abangares"),
        ("Guanacaste", "Tilarán", "Municipalidad de Tilarán"),
        ("Guanacaste", "Nandayure", "Municipalidad de Nandayure"),
        ("Guanacaste", "La Cruz", "Municipalidad de La Cruz"),
        ("Guanacaste", "Hojancha", "Municipalidad de Hojancha"),
        ("Puntarenas", "Puntarenas", "Municipalidad de Puntarenas"),
        ("Puntarenas", "Esparza", "Municipalidad de Esparza"),
        ("Puntarenas", "Buenos Aires", "Municipalidad de Buenos Aires"),
        ("Puntarenas", "Montes de Oro", "Municipalidad de Montes de Oro"),
        ("Puntarenas", "Osa", "Municipalidad de Osa"),
        ("Puntarenas", "Quepos", "Municipalidad de Quepos"),
        ("Puntarenas", "Golfito", "Municipalidad de Golfito"),
        ("Puntarenas", "Coto Brus", "Municipalidad de Coto Brus"),
        ("Puntarenas", "Parrita", "Municipalidad de Parrita"),
        ("Puntarenas", "Corredores", "Municipalidad de Corredores"),
        ("Puntarenas", "Garabito", "Municipalidad de Garabito"),
        ("Puntarenas", "Monteverde", "Municipalidad de Monteverde"),
        ("Puntarenas", "Puerto Jiménez", "Municipalidad de Puerto Jiménez"),
        ("Limón", "Limón", "Municipalidad de Limón"),
        ("Limón", "Pococí", "Municipalidad de Pococí"),
        ("Limón", "Siquirres", "Municipalidad de Siquirres"),
        ("Limón", "Talamanca", "Municipalidad de Talamanca"),
        ("Limón", "Matina", "Municipalidad de Matina"),
        ("Limón", "Guácimo", "Municipalidad de Guácimo"),
        ("Puntarenas", "Puntarenas", "Concejo Municipal de Distrito de Paquera"),
        ("Puntarenas", "Puntarenas", "Concejo Municipal de Distrito de Lepanto"),
        ("Puntarenas", "Puntarenas", "Concejo Municipal de Distrito de Cóbano"),
        ("Puntarenas", "Puntarenas", "Concejo Municipal de Distrito de Isla Chira"),
        ("Alajuela", "San Carlos", "Concejo Municipal de Distrito de Pocosol"),
        ("Alajuela", "San Carlos", "Concejo Municipal de Distrito de Venecia"),
        ("Alajuela", "Alajuela", "Concejo Municipal de Distrito de San Isidro de Peñas Blancas"),
        ("Cartago", "Turrialba", "Concejo Municipal de Distrito de Cervantes"),
        ("Cartago", "Turrialba", "Concejo Municipal de Distrito de Tucurrique")
    ];

    /// <summary>Personas ficticias sin acceso (no tienen contraseña): integran el comité, son responsables y destinatarios.</summary>
    /// <remarks>Quien es responsable de acuerdos lleva además un rol con acceso al módulo (Extra), para poder atenderlos.</remarks>
    private static readonly (string Usuario, string Nombre, string? Rol, string Unidad, string Cargo, string? Extra)[] Personal =
    [
        ("gabriela.urena", "Gabriela Ureña Pacheco", "comite_disposicion", "GG", "Gerente de planificación", "consulta"),
        ("esteban.murillo", "Esteban Murillo Vindas", "comite_disposicion", "OPE", "Jefe de Operaciones", "consulta"),
        ("paola.herrera", "Paola Herrera Lobo", "colaborador", "SCL", "Ejecutiva de servicio al cliente", null),
        ("kevin.araya", "Kevin Araya Monge", "colaborador", "TI", "Analista de infraestructura", null),
        ("andrea.salas", "Andrea Salas Fonseca", "colaborador", "THU", "Encargada de Talento Humano", null),
    ];

    private DateTimeOffset _ahora;
    private DateOnly _hoy;
    private readonly List<(IConCreacion Entidad, DateTimeOffset Fecha)> _fechas = [];
    private readonly Dictionary<(string, int), Consecutivo> _consecutivos = [];
    private readonly Dictionary<string, (string Prefijo, int Digitos)> _formatos = [];
    private Dictionary<string, Usuario> _u = [];
    private Dictionary<string, Unidad> _un = [];
    private Dictionary<string, NodoProductor> _areas = [];
    private Dictionary<string, NodoProductor> _procesos = [];
    private Dictionary<string, NodoClasificacion> _series = [];
    private Dictionary<string, string> _tipos = [];
    private readonly Dictionary<string, Expediente> _exp = [];
    private readonly Dictionary<string, Documento> _docs = [];
    private readonly List<PlanDoc> _planes = [];
    private readonly Dictionary<string, UbicacionFisica> _ubic = [];
    private string _empresa = "Empresa", _color = "#1e4fd8", _zona = "America/Costa_Rica";
    private string? _lema;

    private sealed class PlanDoc
    {
        public required Documento D { get; init; }
        public required string Cuerpo { get; init; }
        public required DateTimeOffset Fecha { get; init; }
        public int Versiones { get; init; } = 1;
        public bool Pdf { get; init; } = true;
        public List<VersionDocumento> Creadas { get; } = [];
    }

    private sealed record PlanExp(string Clave, string Serie, string Titulo, string Unidad, string Nivel, string Responsable, int Creado, int? Cerrado,
        FaseArchivo Fase, int? Transferido, bool Fisico, string? Proceso, (string Tipo, string Titulo, string? Externo)[] Docs, string? Descripcion = null);

    public async Task EjecutarAsync(CancellationToken ct = default)
    {
        _ahora = Segundos(reloj.GetUtcNow());
        _hoy = DateOnly.FromDateTime(_ahora.UtcDateTime);
        await UnidadesAsync(ct);
        await CuentasAsync(ct);
        await CiudadanosAsync(ct);
        await GobiernosLocalesAsync(ct);
        if (await db.Tareas.AnyAsync(t => t.Codigo == Marca, ct))
        {
            log.LogInformation("Modo demo: los datos de demostración ya estaban cargados.");
            return;
        }
        if (!almacenamiento.Proveedores.Any(p => p.Configurado))
            throw new InvalidOperationException("El modo demo necesita un almacenamiento configurado (Almacenamiento:SistemaArchivos:Ruta y Almacenamiento:Claves).");
        await RepositorioAsync(ct);

        var inicio = reloj.GetTimestamp();
        await PreparacionAsync(ct);
        await EstructuraAsync(ct);
        await PersonalAsync(ct);
        await ParametrosAsync(ct);
        await ExpedientesAsync(ct);
        await ArchivosAsync(ct);
        RecepcionesDemo();
        await ControlesAsync(ct);
        await ArchivoFisicoAsync(ct);
        await DisposicionYComiteAsync(ct);
        await PrestamosAsync(ct);
        await DistribucionesAsync(ct);
        await ProduccionAsync(ct);
        await DigitalizacionAsync(ct);
        await TransparenciaAsync(ct);
        await PermisosEntesAsync(ct);
        await DescripcionAsync(ct);
        await FlujosAsync(ct);
        await NotificacionesAsync(ct);
        await AcuerdosAsync(ct);
        VistasExplorador();

        // Los documentos de la historia se crean sin indicar si son correspondencia (al guardar quedan en «no»):
        // lo es todo el que lleva De y Para.
        foreach (var d in db.Documentos.Local)
            d.EsCorrespondencia = !string.IsNullOrWhiteSpace(d.Remitente) && !string.IsNullOrWhiteSpace(d.Destinatario);

        db.Tareas.Add(new TareaProgramada { Codigo = Marca, UltimaEjecucion = _ahora });
        await db.SaveChangesAsync(ct);
        // La infraestructura pone la fecha de creación al guardar: se ajustan después a las fechas de la historia ficticia.
        foreach (var (e, f) in _fechas) e.CreadoEn = f;
        await db.SaveChangesAsync(ct);
        log.LogInformation("Modo demo: datos de demostración cargados en {Segundos:0.0} s ({Expedientes} expedientes, {Documentos} documentos).",
            reloj.GetElapsedTime(inicio).TotalSeconds, _exp.Count, await db.Documentos.CountAsync(ct));
    }

    // ───────────── Utilidades ─────────────

    private static DateTimeOffset Segundos(DateTimeOffset d) => new(d.Ticks - d.Ticks % TimeSpan.TicksPerSecond, TimeSpan.Zero);

    /// <summary>Fecha de hace <paramref name="dias"/> días a la hora UTC indicada (15:00 UTC = 9:00 en Costa Rica), en día hábil.</summary>
    private DateTimeOffset Hace(int dias, int hora = 15, int minuto = 0)
    {
        var d = _ahora.UtcDateTime.Date.AddDays(-dias);
        if (dias > 0 && d.DayOfWeek == DayOfWeek.Saturday) d = d.AddDays(-1);
        else if (dias > 0 && d.DayOfWeek == DayOfWeek.Sunday) d = d.AddDays(-2);
        var f = new DateTimeOffset(d.Year, d.Month, d.Day, hora, minuto, 0, TimeSpan.Zero);
        return f > _ahora ? _ahora.AddMinutes(-25) : f;
    }

    private DateOnly Dia(int dias) => DateOnly.FromDateTime(Hace(dias).UtcDateTime);

    private T Fecha<T>(T entidad, DateTimeOffset fecha) where T : IConCreacion
    {
        _fechas.Add((entidad, fecha));
        return entidad;
    }

    private Guid U(string usuario) => _u[usuario].Id;

    private async Task<long> NumeroAsync(string clave, int anio, CancellationToken ct)
    {
        if (!_consecutivos.TryGetValue((clave, anio), out var c))
        {
            c = await db.Set<Consecutivo>().FirstOrDefaultAsync(x => x.Clave == clave && x.Anio == anio, ct);
            if (c is null) db.Set<Consecutivo>().Add(c = new Consecutivo { Clave = clave, Anio = anio });
            _consecutivos[(clave, anio)] = c;
        }
        return ++c.Ultimo;
    }

    /// <summary>Consecutivo con el formato real (DOC-AAAA-000001…) en el año de la fecha; deja el contador listo para lo que siga.</summary>
    private async Task<string> CodigoAsync(string clave, DateTimeOffset fecha, CancellationToken ct)
    {
        var anio = fecha.UtcDateTime.Year;
        var n = await NumeroAsync(clave, anio, ct);
        var (prefijo, digitos) = _formatos[clave];
        return $"{prefijo}-{anio}-{n.ToString(CultureInfo.InvariantCulture).PadLeft(digitos, '0')}";
    }

    private async Task<int> FolioAsync(Guid expediente, CancellationToken ct) => (int)await NumeroAsync($"folio:{expediente:N}", 0, ct);

    private async Task<VersionDocumento> GuardarVersionAsync(Documento d, int numero, byte[] contenido, string nombre, string tipo, Guid autor,
        DateTimeOffset fecha, string? comentario, CancellationToken ct)
    {
        ArchivoGuardado g;
        await using (var flujo = new MemoryStream(contenido, writable: false)) g = await almacenamiento.GuardarAsync(flujo, d.NivelAcceso, ct);
        var v = new VersionDocumento
        {
            DocumentoId = d.Id, Numero = numero, NombreArchivo = nombre, TipoContenido = tipo, Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256,
            Proveedor = g.Proveedor, Ubicacion = g.Ubicacion, DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, Comentario = comentario,
            CreadoPor = autor, Paginas = tipo == "application/pdf" ? 1 : null,
        };
        db.Versiones.Add(Fecha(v, fecha));
        return v;
    }

    private byte[] Pdf(string titulo, string? codigo, string tipo, string? destinatario, string? asunto, string cuerpo, DateTimeOffset fecha,
        IReadOnlyList<FirmaEnPdf>? firmasPdf = null)
        => GeneradorPdf.Generar(new DatosPdf(_empresa, _lema, _color, titulo, codigo, _tipos.GetValueOrDefault(tipo, tipo), destinatario, asunto, cuerpo,
            fecha, _zona, false, firmasPdf ?? [], null));

    private string Cuerpo(string tipo, string titulo, string unidad, string? externo)
    {
        var t = titulo.Length > 0 ? char.ToLowerInvariant(titulo[0]) + titulo[1..] : titulo;
        return tipo switch
        {
            "OFI" when externo is not null => $"""
                Estimados señores:

                Reciban un cordial saludo. En atención a la gestión en curso, se comunica lo relativo a {t}.

                **Antecedentes**

                - La solicitud se recibió por los canales oficiales y se trasladó a {unidad}.
                - Se revisaron los registros y la documentación de respaldo disponible.

                Quedamos atentos a cualquier consulta adicional.

                Documento ficticio generado para la demostración del sistema.
                """,
            "OFI" => $"""
                Estimado(a) señor(a):

                Por este medio se remite {t} para su conocimiento y trámite correspondiente.

                Se solicita confirmar el recibo y comunicar cualquier observación dentro del plazo establecido.

                Documento ficticio generado para la demostración del sistema.
                """,
            "MEM" => $"""
                PARA: Personal de {unidad}

                Se informa sobre {t}.

                - Revisar el contenido y aplicar las indicaciones a partir de esta fecha.
                - Las consultas se atienden por medio de la jefatura inmediata.

                Documento ficticio generado para la demostración del sistema.
                """,
            "ACT" => $"""
                En las instalaciones de la empresa se reúnen las personas convocadas para tratar {t}.

                **Agenda**

                - Comprobación del quórum y aprobación de la agenda.
                - Seguimiento de acuerdos anteriores.
                - Asuntos varios.

                **Acuerdos**

                - Se aprueban los puntos presentados, con los responsables y plazos indicados.

                Documento ficticio generado para la demostración del sistema.
                """,
            "CON" => $"""
                Entre las partes que suscriben se celebra el presente documento: {t}.

                **Cláusulas principales**

                - Objeto: prestación del servicio descrito en el pliego de condiciones.
                - Plazo: doce meses, prorrogables por períodos iguales.
                - Precio: el indicado en la oferta adjudicada, pagadero por mensualidades vencidas.
                - Confidencialidad: las partes protegen la información a la que tengan acceso.

                Documento ficticio generado para la demostración del sistema.
                """,
            "FAC" => $"""
                Comprobante: {titulo}

                - Detalle: servicios prestados según la orden de compra.
                - Condición: crédito a 30 días.
                - Estado: recibido conforme por {unidad}.

                Documento ficticio generado para la demostración del sistema.
                """,
            _ => $"""
                **Resumen**

                Este informe presenta {t}, elaborado por {unidad}.

                **Hallazgos**

                - Los procesos revisados cumplen con los procedimientos internos.
                - Se identifican oportunidades de mejora en los tiempos de respuesta.

                **Recomendaciones**

                - Dar seguimiento trimestral a los indicadores definidos.

                Documento ficticio generado para la demostración del sistema.
                """,
        };
    }

    // ───────────── Cuentas y estructura ─────────────

    private async Task UnidadesAsync(CancellationToken ct)
    {
        var existentes = await db.Unidades.ToDictionaryAsync(u => u.Codigo, ct);
        foreach (var (codigo, nombre) in NombresUnidad.Where(x => !existentes.ContainsKey(x.Key) && x.Key != "TES"))
        {
            var u = new Unidad { Codigo = codigo, Nombre = nombre };
            db.Unidades.Add(u);
            existentes[codigo] = u;
        }
        if (!existentes.ContainsKey("TES"))
        {
            var tes = new Unidad { Codigo = "TES", Nombre = NombresUnidad["TES"], UnidadPadreId = existentes.GetValueOrDefault("FIN")?.Id };
            db.Unidades.Add(tes);
            existentes["TES"] = tes;
        }
        await db.SaveChangesAsync(ct);
        _un = existentes;
    }

    /// <summary>Cuentas demo: se crean si faltan y en cada arranque se restablecen (contraseña común, activas, sin bloqueo ni MFA).</summary>
    private async Task CuentasAsync(CancellationToken ct)
    {
        var clave = Contrasena(config);
        var roles = await db.Roles.ToDictionaryAsync(r => r.Codigo, ct);
        var nombres = Cuentas.Select(c => c.Usuario).ToList();
        var existentes = await db.Usuarios.Include(u => u.Roles).Where(u => nombres.Contains(u.NombreUsuario)).ToDictionaryAsync(u => u.NombreUsuario, ct);
        foreach (var c in Cuentas)
        {
            if (!existentes.TryGetValue(c.Usuario, out var u))
            {
                u = new Usuario
                {
                    NombreUsuario = c.Usuario, NombreCompleto = c.Nombre, Correo = $"{c.Usuario}@empresa-demo.example", Cargo = c.Cargo,
                    UnidadId = _un[c.Unidad].Id, DebeCambiarContrasena = false, NotificarPorCorreo = false, ContrasenaCambiadaEn = _ahora,
                };
                u.HashContrasena = contrasenas.Hash(u, clave);
                db.Usuarios.Add(u);
                existentes[c.Usuario] = u;
            }
            else
            {
                if (u.HashContrasena is null || !contrasenas.Verificar(u, clave, out _)) { u.HashContrasena = contrasenas.Hash(u, clave); u.ContrasenaCambiadaEn = _ahora; u.SelloSeguridad++; }
                if (!u.Activo || u.DebeCambiarContrasena || u.MfaActivo || u.BloqueadoHasta is not null || u.IntentosFallidos > 0)
                {
                    u.Activo = true; u.DebeCambiarContrasena = false; u.MfaActivo = false; u.SecretoMfaCifrado = null; u.BloqueadoHasta = null; u.IntentosFallidos = 0;
                    u.SelloSeguridad++;
                }
            }
            foreach (var codigo in (c.OtrosRoles ?? []).Prepend(c.CodigoRol))
                if (roles.TryGetValue(codigo, out var rol) && u.Roles.All(r => r.RolId != rol.Id))
                    u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = rol.Id, AsignadoEn = _ahora });
            // Firma real en la demo (RÚBRICA o agente): la cédula de quien firma con su tarjeta, por cuenta (Demo:Identificaciones:<usuario>).
            if (Identificaciones.Normalizar(config[$"Demo:Identificaciones:{c.Usuario}"]) is { } cedula && u.Identificacion != cedula)
                u.Identificacion = cedula;
        }
        await db.SaveChangesAsync(ct);
        _u = existentes;
    }

    private static readonly PasswordHasher<CuentaCiudadana> HasherCiudadano =
        new(Microsoft.Extensions.Options.Options.Create(new PasswordHasherOptions { IterationCount = ServicioContrasenas.Iteraciones }));

    /// <summary>Cuentas del portal ciudadano: se crean o se dejan listas en cada arranque (contraseña común, sin bloqueo, correo verificado).</summary>
    private async Task CiudadanosAsync(CancellationToken ct)
    {
        var clave = Contrasena(config);
        var correos = Ciudadanos.Select(c => c.Correo).ToList();
        var existentes = await db.CuentasCiudadanas.Where(c => correos.Contains(c.Correo)).ToDictionaryAsync(c => c.Correo, ct);
        foreach (var d in Ciudadanos)
        {
            if (!existentes.TryGetValue(d.Correo, out var c))
            {
                c = new CuentaCiudadana { Correo = d.Correo, NombreCompleto = d.Nombre, Identificacion = d.Identificacion, Telefono = d.Telefono, HashContrasena = "-" };
                c.HashContrasena = HasherCiudadano.HashPassword(c, clave);
                db.CuentasCiudadanas.Add(c);
            }
            else if (HasherCiudadano.VerifyHashedPassword(c, c.HashContrasena, clave) == PasswordVerificationResult.Failed)
            {
                c.HashContrasena = HasherCiudadano.HashPassword(c, clave);
                c.Sello++;
            }
            c.Activa = true;
            c.CorreoVerificadoEn ??= _ahora;
            c.IntentosFallidos = 0;
            c.BloqueadaHasta = null;
            if (d.Firma && c.CedulaFirma is null) { c.CedulaFirma = d.Identificacion; c.FirmaVinculadaEn = _ahora.AddDays(-40); }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Todos los gobiernos locales como entes externos (se agregan los que falten en cada arranque).</summary>
    private async Task GobiernosLocalesAsync(CancellationToken ct)
    {
        var nombres = (await db.EntesExternos.Select(e => e.Nombre).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (provincia, canton, nombre) in GobiernosLocales)
        {
            if (!nombres.Add(nombre)) continue;
            var concejo = nombre.StartsWith("Concejo", StringComparison.Ordinal);
            db.EntesExternos.Add(new EnteExterno
            {
                Nombre = nombre, Tipo = concejo ? TiposEnteExterno.ConcejoDistrito : TiposEnteExterno.Municipalidad, Provincia = provincia, Canton = canton,
                Contacto = concejo ? "Intendencia" : "Alcaldía municipal", Cargo = concejo ? "Intendente" : "Alcalde",
            });
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Expedientes de Finanzas ligados a municipalidades y el permiso que la jefatura de Finanzas dio a la funcionaria de la
    /// Municipalidad de Cartago (ver y descargar, todos los expedientes de su municipalidad, seis meses).
    /// </summary>
    private async Task PermisosEntesAsync(CancellationToken ct)
    {
        var entes = await db.EntesExternos.Where(e => e.Nombre == "Municipalidad de Cartago" || e.Nombre == "Municipalidad de Heredia").ToDictionaryAsync(e => e.Nombre, ct);
        if (entes.Count < 2) return;
        var cartago = entes["Municipalidad de Cartago"];
        _exp["E09"].EnteExternoId = cartago.Id;
        _exp["E25"].EnteExternoId = cartago.Id;
        _exp["E04"].EnteExternoId = entes["Municipalidad de Heredia"].Id;
        var cuenta = await db.CuentasCiudadanas.FirstAsync(c => c.Correo == "carolina.vargas@correo-demo.example", ct);
        db.PermisosEntes.Add(new PermisoEnteExterno
        {
            Codigo = $"PEE-{_ahora.Year}-0001", CuentaCiudadanaId = cuenta.Id, EnteExternoId = cartago.Id, UnidadId = _un["FIN"].Id,
            Cargo = "Encargada de presupuesto", Desde = _hoy.AddDays(-20), Hasta = _hoy.AddDays(160), PermiteDescarga = true, TodosLosExpedientes = true,
            Motivo = "Seguimiento del convenio de cooperación con la Municipalidad de Cartago: revisión de presupuestos y liquidaciones.",
            OtorgadoPor = _u["mariela.jimenez"].Id,
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task PreparacionAsync(CancellationToken ct)
    {
        _empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? "Empresa";
        _lema = await parametros.TextoAsync(ClavesParametro.Lema, ct);
        _color = await parametros.TextoAsync(ClavesParametro.ColorPrimario, ct) ?? "#1e4fd8";
        _zona = await parametros.TextoAsync(ClavesParametro.ZonaHoraria, ct) ?? "America/Costa_Rica";
        var digArchivo = await parametros.EnteroAsync(ClavesParametro.DigitosArchivo, 4, ct);
        _formatos["expediente"] = (await parametros.TextoAsync(ClavesParametro.PrefijoExpediente, ct) ?? "EXP", await parametros.EnteroAsync(ClavesParametro.DigitosExpediente, 4, ct));
        _formatos["documento"] = (await parametros.TextoAsync(ClavesParametro.PrefijoDocumento, ct) ?? "DOC", await parametros.EnteroAsync(ClavesParametro.DigitosDocumento, 6, ct));
        _formatos["acta"] = (await parametros.TextoAsync(ClavesParametro.PrefijoActa, ct) ?? "ACD", digArchivo);
        _formatos["prestamo"] = (await parametros.TextoAsync(ClavesParametro.PrefijoPrestamo, ct) ?? "PRE", digArchivo);
        _formatos["lote"] = (await parametros.TextoAsync(ClavesParametro.PrefijoLote, ct) ?? "LOT", digArchivo);
        _formatos["sesion"] = ("SES", digArchivo);
        _formatos["propuesta_plazos"] = ("TPC", digArchivo);
        _formatos["solicitud"] = (await parametros.TextoAsync(ClavesParametro.PrefijoSolicitud, ct) ?? "SOL", digArchivo);
        _formatos["notificacion"] = ("NTF", digArchivo);
        _tipos = await db.Catalogos.AsNoTracking().Where(c => c.Catalogo == "tipo_documental").ToDictionaryAsync(c => c.Codigo, c => c.Nombre, ct);
    }

    /// <summary>Áreas de las unidades nuevas, un mapa de procesos y series adicionales del cuadro de clasificación.</summary>
    private async Task EstructuraAsync(CancellationToken ct)
    {
        var niveles = await db.NivelesEstructura.ToListAsync(ct);
        var org = niveles.Where(n => n.Dimension == DimensionProductor.Organica).OrderBy(n => n.Orden).ToList();
        var seccion = org.First(n => n.AdmiteDocumentos);
        var subseccion = org.LastOrDefault(n => n.AdmiteDocumentos && n.Orden > seccion.Orden) ?? seccion;
        var nodos = await db.NodosProductores.ToListAsync(ct);
        var fondo = nodos.FirstOrDefault(n => n.Dimension == DimensionProductor.Organica && n.PadreId == null);
        if (fondo is null)
        {
            fondo = new NodoProductor { Dimension = DimensionProductor.Organica, NivelId = org[0].Id, Codigo = "FONDO", Nombre = "Fondo documental de la organización" };
            db.NodosProductores.Add(fondo);
            nodos.Add(fondo);
        }
        _areas = nodos.Where(n => n.Dimension == DimensionProductor.Organica && n.UnidadId != null)
            .GroupBy(n => _un.Values.FirstOrDefault(u => u.Id == n.UnidadId)?.Codigo ?? n.Codigo).ToDictionary(g => g.Key, g => g.First());
        var orden = 100;
        foreach (var (codigo, unidad) in _un.Where(x => !_areas.ContainsKey(x.Key)).OrderBy(x => x.Value.UnidadPadreId is null ? 0 : 1))
        {
            var padre = unidad.UnidadPadreId is { } p ? _areas.Values.FirstOrDefault(a => a.UnidadId == p) : null;
            var n = new NodoProductor
            {
                Dimension = DimensionProductor.Organica, NivelId = padre is null ? seccion.Id : subseccion.Id, Codigo = codigo, Nombre = unidad.Nombre,
                PadreId = (padre ?? fondo).Id, UnidadId = unidad.Id, Orden = ++orden, VigenteDesde = Dia(1095),
            };
            db.NodosProductores.Add(n);
            _areas[codigo] = n;
        }

        var nivProc = niveles.Where(n => n.Dimension == DimensionProductor.Procesos).OrderBy(n => n.Orden).ToList();
        var macro = nivProc.First();
        var proceso = nivProc.FirstOrDefault(n => n.AdmiteDocumentos) ?? macro;
        var codigosProc = nodos.Where(n => n.Dimension == DimensionProductor.Procesos).ToDictionary(n => n.Codigo);
        NodoProductor P(string codigo, string nombre, NodoProductor? padre, string? desc = null)
        {
            if (codigosProc.TryGetValue(codigo, out var x)) return x;
            var n = new NodoProductor
            {
                Dimension = DimensionProductor.Procesos, NivelId = padre is null ? macro.Id : proceso.Id, Codigo = codigo, Nombre = nombre, Descripcion = desc,
                PadreId = padre?.Id, Orden = ++orden, VigenteDesde = Dia(1095),
            };
            db.NodosProductores.Add(n);
            codigosProc[codigo] = n;
            return n;
        }
        var est = P("MP-EST", "Procesos estratégicos", null);
        var mis = P("MP-MIS", "Procesos sustantivos", null);
        var apo = P("MP-APO", "Procesos de apoyo", null);
        _procesos = new()
        {
            ["PLA"] = P("PR-PLA", "Planificación y dirección", est, "Planes, actas de órganos colegiados y seguimiento estratégico."),
            ["ATC"] = P("PR-ATC", "Atención al cliente", mis, "Recepción y respuesta de consultas, quejas y reclamos."),
            ["TRA"] = P("PR-TRA", "Transparencia y acceso a la información", mis),
            ["CON"] = P("PR-CON", "Contratación de bienes y servicios", apo),
            ["FIN"] = P("PR-FIN", "Gestión financiera", apo),
            ["THU"] = P("PR-THU", "Gestión del talento humano", apo),
            ["TEC"] = P("PR-TEC", "Gestión tecnológica", apo),
            ["DOC"] = P("PR-DOC", "Gestión documental", apo),
        };
        await db.SaveChangesAsync(ct);

        // Cuadro de clasificación: se completa con series de ejemplo (datos personales, declaratoria y plazos distintos).
        _series = await db.Clasificacion.ToDictionaryAsync(n => n.Codigo, ct);
        var ordenSerie = await db.Clasificacion.MaxAsync(n => (int?)n.Orden, ct) ?? 0;
        NodoClasificacion N(string codigo, string nombre, TipoNodoClasificacion tipo, string? padre, string? unidad, int gestion, int central, DisposicionFinal disp,
            string nivel = NivelesAcceso.Interno, DatosPersonales datos = DatosPersonales.Ninguno, string? justificacion = null, string? descripcion = null)
        {
            if (_series.TryGetValue(codigo, out var x)) return x;
            var p = padre is null ? null : _series[padre];
            var n = new NodoClasificacion
            {
                Codigo = codigo, Nombre = nombre, Tipo = tipo, PadreId = p?.Id, UnidadId = unidad is null ? p?.UnidadId : _un[unidad].Id, PlazoGestionAnios = gestion,
                PlazoCentralAnios = central, Disposicion = disp, NivelAccesoSugerido = nivel, DatosPersonales = datos, Justificacion = justificacion,
                Descripcion = descripcion, Orden = ++ordenSerie,
            };
            db.Clasificacion.Add(n);
            _series[codigo] = n;
            return n;
        }
        if (_series.TryGetValue("THU", out var thu)) thu.UnidadId ??= _un["THU"].Id;
        if (_series.TryGetValue("CONT", out var cont)) cont.DatosPersonales = DatosPersonales.Personales;
        // Expedientes de personal: el plazo corre desde el fin de la relación laboral (el del cesado espera su fecha).
        if (_series.TryGetValue("RRHH", out var rrhh)) { rrhh.DatosPersonales = DatosPersonales.Sensibles; rrhh.EventoRetencion = "Fin de la relación laboral"; }
        if (_series.TryGetValue("LEGA", out var lega)) lega.DatosPersonales = DatosPersonales.Personales;
        var plan = N("PLAN", "Planes estratégicos e institucionales", TipoNodoClasificacion.Serie, "DIR", null, 5, 10, DisposicionFinal.Conservacion,
            NivelesAcceso.Publico, justificacion: "Testimonio de la dirección y la evolución de la organización.",
            descripcion: "Planes estratégicos quinquenales, planes anuales operativos y sus evaluaciones.");
        plan.DeclaratoriaValor = true; plan.DeclaratoriaNumero = "DVCC-2024-007"; plan.DeclaratoriaFecha = Dia(820);
        plan.DeclaratoriaObservacion = "Declarada de valor científico-cultural por el ente rector: se conserva de forma permanente (dato ficticio).";
        N("TRAN", "Solicitudes de acceso a la información", TipoNodoClasificacion.Serie, "ADM", "GG", 2, 5, DisposicionFinal.Eliminacion,
            datos: DatosPersonales.Personales, justificacion: "Valor administrativo hasta agotar los plazos de reclamo.");
        N("RRHH.01", "Incapacidades y salud ocupacional", TipoNodoClasificacion.Subserie, "RRHH", null, 2, 8, DisposicionFinal.Eliminacion,
            NivelesAcceso.Restringido, DatosPersonales.Sensibles, "Datos de salud: acceso restringido y plazo de reclamo de riesgos del trabajo.");
        N("SCL", "Servicio al cliente", TipoNodoClasificacion.Seccion, null, "SCL", 0, 0, DisposicionFinal.Conservacion);
        N("QUEJ", "Quejas y reclamos", TipoNodoClasificacion.Serie, "SCL", null, 1, 2, DisposicionFinal.Eliminacion,
            datos: DatosPersonales.Personales, justificacion: "Valor administrativo de corto plazo; se conservan las estadísticas.");
        N("TEC", "Gestión tecnológica", TipoNodoClasificacion.Seccion, null, "TI", 0, 0, DisposicionFinal.Conservacion);
        N("PROY", "Proyectos tecnológicos", TipoNodoClasificacion.Serie, "TEC", null, 3, 5, DisposicionFinal.Seleccion,
            justificacion: "Se conservan los proyectos de impacto institucional.");
        await db.SaveChangesAsync(ct);

        (string Serie, string[] Areas)[] relaciones =
        [
            ("ACTA", ["GG"]), ("PLAN", ["GG"]), ("CORR", ["GG", "FIN", "OPE", "SCL"]), ("TRAN", ["GG"]), ("CONT", ["LEG"]), ("LEGA", ["LEG"]),
            ("FINA", ["FIN"]), ("FINA.01", ["FIN", "TES"]), ("FINA.02", ["FIN"]), ("RRHH", ["THU"]), ("RRHH.01", ["THU"]), ("QUEJ", ["SCL"]), ("PROY", ["TI", "ARC"]),
        ];
        var existentes = await db.SeriesProductores.Select(s => new { s.NodoId, s.SerieId }).ToListAsync(ct);
        foreach (var (serie, areas) in relaciones)
            foreach (var a in areas.Where(a => _areas.ContainsKey(a) && _series.ContainsKey(serie)))
                if (!existentes.Any(x => x.NodoId == _areas[a].Id && x.SerieId == _series[serie].Id))
                    db.SeriesProductores.Add(new SerieProductor { NodoId = _areas[a].Id, SerieId = _series[serie].Id });
        await db.SaveChangesAsync(ct);
    }

    private async Task PersonalAsync(CancellationToken ct)
    {
        var roles = await db.Roles.ToDictionaryAsync(r => r.Codigo, ct);
        foreach (var (usuario, nombre, rol, unidad, cargo, extra) in Personal)
        {
            if (await db.Usuarios.FirstOrDefaultAsync(u => u.NombreUsuario == usuario, ct) is { } ya) { _u[usuario] = ya; continue; }
            var u = new Usuario
            {
                NombreUsuario = usuario, NombreCompleto = nombre, Correo = $"{usuario}@empresa-demo.example", Cargo = cargo, UnidadId = _un[unidad].Id,
                DebeCambiarContrasena = false, NotificarPorCorreo = false,
            };
            if (rol is not null) u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = roles[rol].Id, AsignadoEn = _ahora });
            if (extra is not null) u.Roles.Add(new UsuarioRol { UsuarioId = u.Id, RolId = roles[extra].Id, AsignadoEn = _ahora });
            db.Usuarios.Add(u);
            _u[usuario] = u;
        }
        foreach (var (codigo, responsable) in new[] { ("GG", "gabriela.urena"), ("FIN", "mariela.jimenez"), ("LEG", "ricardo.alfaro"), ("ARC", "sofia.campos"),
                     ("THU", "andrea.salas"), ("SCL", "paola.herrera"), ("OPE", "esteban.murillo"), ("TI", "ana.rojas") })
            if (_areas.TryGetValue(codigo, out var a)) a.ResponsableId ??= U(responsable);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Parámetros que muestran los flujos completos: comité colegiado, tablas con aprobación y aval para eliminar.</summary>
    /// <summary>
    /// Repositorio principal de la demo (Demo:Almacenamiento, por ejemplo «azure_blob»). Con Azure Blob, el contenedor de la
    /// demo se crea si falta y se vacía (Demo:VaciarAlmacenamiento, por defecto sí): la base se recrea en cada arranque.
    /// </summary>
    private async Task RepositorioAsync(CancellationToken ct)
    {
        var codigo = config["Demo:Almacenamiento"];
        if (string.IsNullOrWhiteSpace(codigo)) return;
        var proveedor = almacenamiento.Proveedores.FirstOrDefault(p => p.Codigo == codigo);
        if (proveedor is not { Configurado: true })
        {
            log.LogWarning("Modo demo: el repositorio «{Codigo}» no está configurado; los archivos quedan en el repositorio predeterminado.", codigo);
            return;
        }
        if (proveedor is ProveedorAzureBlob blob)
        {
            var borrados = await blob.PrepararDemoAsync(config.GetValue("Demo:VaciarAlmacenamiento", true), ct);
            log.LogInformation("Modo demo: contenedor de Azure Blob listo ({Borrados} objetos anteriores borrados).", borrados);
        }
        var p = await db.Parametros.FirstOrDefaultAsync(x => x.Clave == ClavesParametro.ProveedorPredeterminado, ct);
        if (p is null) return;
        p.Valor = codigo;
        await db.SaveChangesAsync(ct);
        parametros.Invalidar();
        log.LogInformation("Modo demo: repositorio principal «{Nombre}».", proveedor.Nombre);
    }

    private async Task ParametrosAsync(CancellationToken ct)
    {
        var cambios = new Dictionary<string, string>
        {
            [ClavesParametro.NombreEmpresa] = "Empresa Demo de Servicios S.A.",
            [ClavesParametro.ComiteColegiado] = "true",
            [ClavesParametro.TablasRequierenAprobacion] = "true",
            [ClavesParametro.EliminacionRequiereAval] = "true",
            [ClavesParametro.PortalActivo] = "true",
            [ClavesParametro.MarcaAgua] = "Confidenciales",
            [ClavesParametro.PortalTitulo] = "Archivo histórico de Empresa Demo",
            [ClavesParametro.CodigoInstitucion] = "EDS",
        };
        // Con la integración de RÚBRICA configurada (Rubrica:ClaveApi), la demo firma con firma digital real por RÚBRICA.
        if (!string.IsNullOrWhiteSpace(config["Rubrica:ClaveApi"])) cambios[ClavesParametro.RubricaFirma] = "true";
        if (!string.IsNullOrWhiteSpace(config["Rubrica:ClienteId"])) { cambios[ClavesParametro.RubricaIngreso] = "true"; cambios[ClavesParametro.RubricaPortal] = "true"; }
        var claves = cambios.Keys.ToList();
        foreach (var p in await db.Parametros.Where(p => claves.Contains(p.Clave)).ToListAsync(ct))
        {
            // El nombre de la empresa solo se reemplaza si sigue el genérico.
            if (p.Clave == ClavesParametro.NombreEmpresa && p.Valor is not ("Empresa" or null)) continue;
            p.Valor = cambios[p.Clave];
        }
        await db.SaveChangesAsync(ct);
        parametros.Invalidar();
        _empresa = await parametros.TextoAsync(ClavesParametro.NombreEmpresa, ct) ?? _empresa;
    }

    // ───────────── Expedientes y documentos ─────────────

    private static readonly PlanExp[] Expedientes =
    [
        // Archivo de gestión, abiertos.
        new("E01", "ACTA", "Actas de Junta Directiva 2026", "GG", NivelesAcceso.Interno, "gabriela.urena", 330, null, FaseArchivo.Gestion, null, false, "PLA",
            [("ACT", "Acta de la sesión ordinaria 01-2026 de Junta Directiva", null), ("ACT", "Acta de la sesión ordinaria 02-2026 de Junta Directiva", null),
             ("ACT", "Acta de la sesión extraordinaria 03-2026 de Junta Directiva", null), ("INF", "Informe de seguimiento de acuerdos del primer semestre", null),
             ("ACT", "Acta de la sesión ordinaria 04-2026 de Junta Directiva", null)]),
        new("E02", "ACTA", "Actas del Comité de Gerencia 2026", "GG", NivelesAcceso.Interno, "gabriela.urena", 320, null, FaseArchivo.Gestion, null, false, "PLA",
            [("ACT", "Acta de la reunión 01-2026 del Comité de Gerencia", null), ("ACT", "Acta de la reunión 02-2026 del Comité de Gerencia", null),
             ("MEM", "Convocatoria a la reunión 03-2026 del Comité de Gerencia", null), ("ACT", "Acta de la reunión 03-2026 del Comité de Gerencia", null)]),
        new("E03", "CORR", "Correspondencia con clientes corporativos 2026", "GG", NivelesAcceso.Interno, "valeria.soto", 300, null, FaseArchivo.Gestion, null, false, "ATC",
            [("OFI", "Solicitud de ampliación del contrato de servicios", "Inversiones Monteverde S.A."), ("OFI", "Respuesta a la solicitud de ampliación del contrato", null),
             ("OFI", "Consulta sobre la facturación del tercer trimestre", "Distribuidora La Sabana Ltda."), ("OFI", "Propuesta comercial para el período 2027", null)]),
        new("E04", "CORR", "Correspondencia con proveedores 2026", "FIN", NivelesAcceso.Interno, "jose.chaves", 280, null, FaseArchivo.Gestion, null, false, "FIN",
            [("OFI", "Aviso de actualización de precios", "Suministros del Valle S.A."), ("OFI", "Solicitud de nota de crédito por mercadería dañada", null),
             ("OFI", "Confirmación de la nota de crédito", "Suministros del Valle S.A.")]),
        new("E05", "CONT", "Contrato de servicios de limpieza CL-2026-004", "LEG", NivelesAcceso.Confidencial, "ricardo.alfaro", 200, null, FaseArchivo.Gestion, null, false, "CON",
            [("INF", "Informe técnico de adjudicación del servicio de limpieza", null), ("CON", "Contrato de servicios de limpieza CL-2026-004", "Servicios Brillo Total S.A."),
             ("OFI", "Orden de inicio del servicio de limpieza", null), ("INF", "Informe de fiscalización del primer trimestre", null)]),
        new("E06", "CONT", "Contrato de arrendamiento de oficinas en Heredia", "LEG", NivelesAcceso.Confidencial, "ricardo.alfaro", 400, null, FaseArchivo.Gestion, null, true, "CON",
            [("CON", "Contrato de arrendamiento de oficinas en Heredia", "Inmobiliaria Barva S.A."), ("OFI", "Solicitud de reparaciones al arrendante", null),
             ("CON", "Adenda 1 al contrato de arrendamiento", "Inmobiliaria Barva S.A.")]),
        new("E07", "LEGA", "Proceso laboral 25-000123-LAB", "LEG", NivelesAcceso.Confidencial, "ricardo.alfaro", 500, null, FaseArchivo.Gestion, null, true, null,
            [("OFI", "Notificación de la demanda laboral", "Juzgado de Trabajo (ficticio)"), ("INF", "Criterio legal sobre la demanda", null),
             ("OFI", "Contestación de la demanda", null), ("OFI", "Resolución de admisión de pruebas", "Juzgado de Trabajo (ficticio)")]),
        new("E08", "FINA.01", "Facturas de proveedores - II semestre 2026", "FIN", NivelesAcceso.Interno, "jose.chaves", 150, null, FaseArchivo.Gestion, null, false, "FIN",
            [("FAC", "Factura electrónica 00100001010000004521", "Suministros del Valle S.A."), ("FAC", "Factura electrónica 00100001010000004588", "Tecnología Central S.A."),
             ("FAC", "Factura electrónica 00100001010000004602", "Servicios Brillo Total S.A."), ("FAC", "Factura electrónica 00100001010000004655", "Papelería Moderna Ltda."),
             ("FAC", "Factura electrónica 00100001010000004701", "Suministros del Valle S.A.")]),
        new("E09", "FINA.02", "Presupuesto ordinario 2027", "FIN", NivelesAcceso.Interno, "mariela.jimenez", 90, null, FaseArchivo.Gestion, null, false, "FIN",
            [("INF", "Formulación del presupuesto ordinario 2027", null), ("MEM", "Lineamientos para la formulación presupuestaria", null),
             ("ACT", "Acta de aprobación del presupuesto ordinario 2027", null)]),
        new("E10", "RRHH", "Expediente de personal - María Fernanda Solano Rojas", "THU", NivelesAcceso.Confidencial, "andrea.salas", 700, null, FaseArchivo.Gestion, null, true, "THU",
            [("CON", "Contrato laboral por tiempo indefinido", null), ("INF", "Evaluación del desempeño 2025", null),
             ("MEM", "Comunicación de ajuste salarial", null), ("OFI", "Solicitud de vacaciones", null)]),
        new("E11", "RRHH", "Expediente de personal - Andrés Castillo Vega", "THU", NivelesAcceso.Confidencial, "andrea.salas", 650, null, FaseArchivo.Gestion, null, true, "THU",
            [("CON", "Contrato laboral por tiempo indefinido", null), ("INF", "Evaluación del desempeño 2025", null), ("MEM", "Nombramiento como coordinador", null)]),
        new("E12", "RRHH.01", "Incapacidades y salud ocupacional 2026", "THU", NivelesAcceso.Restringido, "andrea.salas", 250, null, FaseArchivo.Gestion, null, false, "THU",
            [("INF", "Registro de incapacidades del primer semestre", null), ("INF", "Informe de la comisión de salud ocupacional", null)]),
        new("E13", "QUEJ", "Quejas y reclamos - IV trimestre 2026", "SCL", NivelesAcceso.Interno, "paola.herrera", 60, null, FaseArchivo.Gestion, null, false, "ATC",
            [("OFI", "Reclamo por atraso en la prestación del servicio", "Cliente particular (ficticio)"), ("OFI", "Respuesta al reclamo por atraso", null),
             ("INF", "Estadística mensual de quejas y reclamos", null)]),
        new("E14", "TRAN", "Solicitudes de información pública 2026", "GG", NivelesAcceso.Interno, "valeria.soto", 330, null, FaseArchivo.Gestion, null, false, "TRA",
            [("INF", "Procedimiento interno de atención de solicitudes", null), ("INF", "Informe semestral de solicitudes atendidas", null)]),
        new("E15", "PLAN", "Plan estratégico 2026-2030", "GG", NivelesAcceso.Publico, "gabriela.urena", 600, null, FaseArchivo.Gestion, null, false, "PLA",
            [("INF", "Diagnóstico institucional para el plan estratégico", null), ("ACT", "Acta del taller de formulación estratégica", null),
             ("INF", "Plan estratégico 2026-2030", null), ("INF", "Primer informe de evaluación del plan estratégico", null)]),
        new("E16", "PROY", "Proyecto de renovación de la plataforma de correo", "TI", NivelesAcceso.Interno, "kevin.araya", 180, null, FaseArchivo.Gestion, null, false, "TEC",
            [("INF", "Acta de constitución del proyecto", null), ("INF", "Análisis de alternativas de la plataforma de correo", null), ("INF", "Informe de avance del proyecto", null)]),
        new("E17", "PROY", "Proyecto de digitalización del archivo central", "ARC", NivelesAcceso.Interno, "sofia.campos", 400, null, FaseArchivo.Gestion, null, false, "DOC",
            [("INF", "Diagnóstico del archivo central", null), ("INF", "Plan de digitalización 2026", null), ("MEM", "Criterios de calidad de la imagen digitalizada", null)]),
        new("E18", "CORR", "Correspondencia interna de Operaciones 2026", "OPE", NivelesAcceso.Interno, "esteban.murillo", 200, null, FaseArchivo.Gestion, null, false, null,
            [("MEM", "Programación de turnos del mes", null), ("MEM", "Recordatorio de normas de seguridad", null), ("MEM", "Cambio en el horario de atención", null)]),

        // Archivo de gestión, cerrados.
        new("E19", "ACTA", "Actas de Junta Directiva 2025", "GG", NivelesAcceso.Interno, "gabriela.urena", 700, 340, FaseArchivo.Gestion, null, true, "PLA",
            [("ACT", "Acta de la sesión ordinaria 01-2025 de Junta Directiva", null), ("ACT", "Acta de la sesión ordinaria 02-2025 de Junta Directiva", null),
             ("ACT", "Acta de la sesión ordinaria 03-2025 de Junta Directiva", null)]),
        new("E20", "ACTA", "Actas de Junta Directiva 2024", "GG", NivelesAcceso.Interno, "gabriela.urena", 1060, 700, FaseArchivo.Gestion, null, true, "PLA",
            [("ACT", "Acta de la sesión ordinaria 01-2024 de Junta Directiva", null), ("ACT", "Acta de la sesión ordinaria 02-2024 de Junta Directiva", null)]),
        new("E21", "CORR", "Correspondencia con clientes corporativos 2024", "GG", NivelesAcceso.Interno, "valeria.soto", 1090, 760, FaseArchivo.Gestion, null, true, "ATC",
            [("OFI", "Solicitud de cotización de servicios", "Inversiones Monteverde S.A."), ("OFI", "Cotización de servicios 2024", null),
             ("OFI", "Aceptación de la cotización", "Inversiones Monteverde S.A.")]),
        new("E22", "CORR", "Correspondencia con proveedores 2024", "FIN", NivelesAcceso.Interno, "jose.chaves", 1080, 770, FaseArchivo.Gestion, null, true, "FIN",
            [("OFI", "Actualización de datos bancarios del proveedor", "Tecnología Central S.A."), ("OFI", "Confirmación del cambio de cuenta", null)]),
        new("E23", "CONT", "Contrato de mantenimiento de aire acondicionado CM-2023-011", "LEG", NivelesAcceso.Confidencial, "ricardo.alfaro", 1000, 400, FaseArchivo.Gestion, null, true, "CON",
            [("CON", "Contrato de mantenimiento CM-2023-011", "Climatización Tropical S.A."), ("INF", "Informe final de ejecución del contrato", null),
             ("OFI", "Finiquito del contrato de mantenimiento", null)]),
        new("E24", "FINA.01", "Facturas de proveedores - I semestre 2026", "FIN", NivelesAcceso.Interno, "jose.chaves", 330, 160, FaseArchivo.Gestion, null, false, "FIN",
            [("FAC", "Factura electrónica 00100001010000003105", "Papelería Moderna Ltda."), ("FAC", "Factura electrónica 00100001010000003220", "Tecnología Central S.A."),
             ("FAC", "Factura electrónica 00100001010000003377", "Suministros del Valle S.A.")]),
        new("E25", "FINA.02", "Liquidación presupuestaria 2025", "FIN", NivelesAcceso.Interno, "mariela.jimenez", 400, 300, FaseArchivo.Gestion, null, false, "FIN",
            [("INF", "Liquidación presupuestaria 2025", null), ("INF", "Informe de ejecución presupuestaria 2025", null)]),
        new("E26", "QUEJ", "Quejas y reclamos - III trimestre 2026", "SCL", NivelesAcceso.Interno, "paola.herrera", 150, 60, FaseArchivo.Gestion, null, false, "ATC",
            [("OFI", "Queja por cobro indebido", "Cliente particular (ficticio)"), ("OFI", "Respuesta a la queja por cobro indebido", null)]),
        new("E27", "RRHH", "Expediente de personal - Roberto Méndez Quesada (cesado)", "THU", NivelesAcceso.Confidencial, "andrea.salas", 1080, 500, FaseArchivo.Gestion, null, true, "THU",
            [("CON", "Contrato laboral", null), ("OFI", "Carta de renuncia", null), ("INF", "Liquidación de extremos laborales", null)]),
        new("E28", "PROY", "Proyecto de actualización de servidores 2025", "TI", NivelesAcceso.Interno, "kevin.araya", 600, 200, FaseArchivo.Gestion, null, false, "TEC",
            [("INF", "Acta de constitución del proyecto", null), ("INF", "Informe de cierre del proyecto", null)]),

        // Archivo central (transferidos).
        new("E29", "CORR", "Correspondencia con clientes corporativos 2023", "GG", NivelesAcceso.Interno, "valeria.soto", 1095, 1060, FaseArchivo.Central, 120, true, "ATC",
            [("OFI", "Solicitud de información de servicios", "Grupo Empresarial Arenal S.A."), ("OFI", "Respuesta con el portafolio de servicios", null)]),
        new("E30", "CORR", "Correspondencia con proveedores 2023", "FIN", NivelesAcceso.Interno, "jose.chaves", 1095, 1050, FaseArchivo.Central, 120, true, "FIN",
            [("OFI", "Oferta de suministros de oficina", "Papelería Moderna Ltda."), ("OFI", "Solicitud de aclaración de la oferta", null)]),
        new("E31", "QUEJ", "Quejas y reclamos - II semestre 2024", "SCL", NivelesAcceso.Interno, "paola.herrera", 900, 720, FaseArchivo.Central, 400, true, "ATC",
            [("OFI", "Reclamo por facturación duplicada", "Cliente particular (ficticio)"), ("INF", "Estadística semestral de quejas y reclamos", null)]),
        new("E32", "CORR", "Correspondencia interna de Operaciones 2023", "OPE", NivelesAcceso.Interno, "esteban.murillo", 1090, 1040, FaseArchivo.Central, 120, true, null,
            [("MEM", "Plan de contingencia operativa", null), ("MEM", "Cierre de operaciones de fin de año", null)]),

        // Archivo histórico.
        new("E33", "ACTA", "Actas de Junta Directiva 2015-2019 (fondo antiguo)", "GG", NivelesAcceso.Publico, "gabriela.urena", 1000, 990, FaseArchivo.Historico, 600, true, "PLA",
            [("ACT", "Libro de actas de Junta Directiva 2015-2017 (digitalizado)", null), ("ACT", "Libro de actas de Junta Directiva 2018-2019 (digitalizado)", null)]),
        new("E34", "PLAN", "Plan estratégico 2016-2020", "GG", NivelesAcceso.Publico, "gabriela.urena", 1000, 985, FaseArchivo.Historico, 600, true, "PLA",
            [("INF", "Plan estratégico 2016-2020", null), ("INF", "Evaluación final del plan estratégico 2016-2020", null)]),

        // Eliminados por acta con aval externo.
        new("E35", "QUEJ", "Quejas y reclamos - 2022", "SCL", NivelesAcceso.Interno, "paola.herrera", 1095, 1080, FaseArchivo.Eliminado, 700, false, "ATC",
            [("OFI", "Reclamo por servicio no prestado", "Cliente particular (ficticio)"), ("OFI", "Respuesta al reclamo", null)]),
        new("E36", "QUEJ", "Quejas y reclamos - I semestre 2023", "SCL", NivelesAcceso.Interno, "paola.herrera", 1090, 1075, FaseArchivo.Eliminado, 700, false, "ATC",
            [("OFI", "Queja por trato inadecuado en ventanilla", "Cliente particular (ficticio)"), ("INF", "Estadística semestral de quejas", null)]),
        new("E37", "FINA.01", "Facturas de proveedores 2019", "FIN", NivelesAcceso.Interno, "jose.chaves", 1095, 1094, FaseArchivo.Eliminado, 1000, false, "FIN",
            [("FAC", "Facturas de proveedores enero-junio 2019 (digitalizadas)", null), ("FAC", "Facturas de proveedores julio-diciembre 2019 (digitalizadas)", null)]),

        // En el archivo central, con actas rechazada y aprobada sin ejecutar.
        new("E38", "FINA.01", "Facturas de proveedores 2020", "FIN", NivelesAcceso.Interno, "jose.chaves", 1095, 1093, FaseArchivo.Central, 1000, true, "FIN",
            [("FAC", "Facturas de proveedores 2020 (digitalizadas)", null), ("INF", "Conciliación de proveedores 2020", null)]),
        new("E39", "LEGA", "Recurso de amparo 2018-004521 (concluido)", "LEG", NivelesAcceso.Confidencial, "ricardo.alfaro", 1095, 1090, FaseArchivo.Central, 900, true, null,
            [("OFI", "Notificación del recurso de amparo", "Sala Constitucional (ficticio)"), ("OFI", "Informe rendido a la Sala", null),
             ("OFI", "Sentencia que declara sin lugar el recurso", "Sala Constitucional (ficticio)")]),
        new("E40", "CORR", "Correspondencia con proveedores 2024 - Tesorería", "TES", NivelesAcceso.Interno, "mariela.jimenez", 1000, 760, FaseArchivo.Gestion, null, false, "FIN",
            [("OFI", "Programación de pagos a proveedores", null), ("OFI", "Confirmación de pagos realizados", "Banco Comercial (ficticio)")]),
        // Plazos totales vencidos en el archivo central: aparece «por disponer» en Retención.
        new("E41", "QUEJ", "Quejas y reclamos - II semestre 2023", "SCL", NivelesAcceso.Interno, "paola.herrera", 1110, 1100, FaseArchivo.Central, 740, true, "ATC",
            [("OFI", "Reclamo por demora en la instalación", "Cliente particular (ficticio)"), ("INF", "Estadística semestral de quejas", null)]),
    ];

    private async Task ExpedientesAsync(CancellationToken ct)
    {
        var porFecha = Expedientes.OrderByDescending(e => e.Creado).ToList();
        foreach (var p in porFecha)
        {
            var creado = Hace(p.Creado, 14);
            var unidad = _un[p.Unidad];
            var e = new Expediente
            {
                Codigo = await CodigoAsync("expediente", creado, ct), Titulo = p.Titulo, Serie = p.Serie, NivelAcceso = p.Nivel, UnidadId = unidad.Id,
                ResponsableId = U(p.Responsable), CreadoPor = U(p.Responsable), Fase = p.Fase, TieneFisico = p.Fisico,
                Estado = p.Cerrado is null ? EstadoExpediente.Abierto : EstadoExpediente.Cerrado, CerradoEn = p.Cerrado is { } c ? Hace(c, 21) : null,
                TransferidoEn = p.Transferido is { } t ? Hace(t, 16) : null, AreaProductoraId = _areas[p.Unidad].Id,
                ProcesoProductorId = p.Proceso is null ? null : _procesos[p.Proceso].Id,
                Descripcion = p.Descripcion ?? $"Expediente de la serie {_series[p.Serie].Nombre.ToLowerInvariant()} a cargo de {unidad.Nombre}.",
            };
            db.Expedientes.Add(Fecha(e, creado));
            _exp[p.Clave] = e;

            // Los documentos se reparten entre la apertura y el cierre (o hoy).
            var fin = p.Cerrado ?? 2;
            for (var i = 0; i < p.Docs.Length; i++)
            {
                var (tipo, titulo, externo) = p.Docs[i];
                var dias = p.Creado - (int)Math.Round((p.Creado - fin) * (i + 0.5) / p.Docs.Length);
                var fecha = Hace(Math.Max(dias, 1), 15 + i % 5, 10 * (i % 6));
                var autor = U(p.Responsable);
                var d = new Documento
                {
                    Codigo = "", Titulo = titulo, TipoDocumental = tipo, NivelAcceso = p.Nivel, ExpedienteId = e.Id, UnidadId = unidad.Id, CreadoPor = autor,
                    FechaDocumento = DateOnly.FromDateTime(fecha.UtcDateTime), Fase = p.Fase, TransferidoEn = e.TransferidoEn, AreaProductoraId = e.AreaProductoraId,
                    ProcesoProductorId = e.ProcesoProductorId, Soporte = p.Fisico ? "HIB" : "ELE", CanalRecepcion = externo is null ? null : (i % 2 == 0 ? "COR" : "VEN"),
                    Remitente = externo ?? $"{_u[p.Responsable].NombreCompleto} ({unidad.Nombre})",
                    Destinatario = externo is null && tipo == "OFI" ? "Destinatario externo (ficticio)" : (externo is not null ? unidad.Nombre : null),
                    Asunto = titulo, PalabrasClave = $"{_series[p.Serie].Nombre.ToLowerInvariant()}, demo",
                };
                db.Documentos.Add(Fecha(d, fecha));
                // Ejemplos de versiones múltiples: contratos y presupuestos.
                var versiones = (p.Clave, i) switch { ("E05", 1) => 3, ("E09", 0) => 2, ("E15", 2) => 2, ("E06", 2) => 2, _ => 1 };
                _planes.Add(new PlanDoc
                {
                    D = d, Fecha = fecha, Versiones = versiones, Pdf = !(tipo == "FAC" && i % 2 == 1),
                    Cuerpo = p.Clave == "E05" && i == 0 ? CuerpoAdjudicacion : Cuerpo(tipo, titulo, unidad.Nombre, externo),
                });
                _docs[$"{p.Clave}.{i + 1}"] = d;
            }
        }

        // Documentos sueltos (sin expediente): correspondencia recibida, resoluciones y circulares.
        (string Clave, string Tipo, string Titulo, string Unidad, string Autor, int Dias, string? Externo, string Nivel, string? Serie)[] sueltos =
        [
            ("S01", "OFI", "Invitación a la feria empresarial de servicios", "GG", "valeria.soto", 12, "Cámara de Comercio (ficticia)", NivelesAcceso.Publico, "CORR"),
            ("S02", "OFI", "Solicitud de constancia de proveedor", "FIN", "jose.chaves", 6, "Tecnología Central S.A.", NivelesAcceso.Interno, "CORR"),
            ("S03", "OFI", "Requerimiento de información tributaria", "FIN", "mariela.jimenez", 9, "Administración Tributaria (ficticia)", NivelesAcceso.Confidencial, "CORR"),
            ("S04", "MEM", "Circular sobre el uso del sistema de gestión documental", "ARC", "daniel.quiros", 40, null, NivelesAcceso.Interno, "CORR"),
            ("S05", "OFI", "Resolución de la comisión de selección y eliminación CNSED-R-045-2026", "ARC", "sofia.campos", 115, "Comisión Nacional de Selección y Eliminación (ficticia)", NivelesAcceso.Publico, "CORR"),
            ("S06", "OFI", "Notificación de auditoría externa de estados financieros", "AUD", "lucia.mora", 20, "Auditores Asociados (ficticio)", NivelesAcceso.Confidencial, "CORR"),
            ("S07", "OFI", "Oferta de servicios de mensajería", "OPE", "esteban.murillo", 3, "Mensajería Express (ficticia)", NivelesAcceso.Interno, "CORR"),
            ("S08", "OFI", "Consulta sobre el estado de una solicitud de crédito comercial", "SCL", "paola.herrera", 4, "Cliente particular (ficticio)", NivelesAcceso.Interno, "CORR"),
            ("S09", "OFI", "Orden de embargo sobre cuentas de un proveedor", "LEG", "ricardo.alfaro", 30, "Juzgado Civil (ficticio)", NivelesAcceso.Confidencial, "LEGA"),
            ("S10", "INF", "Informe de auditoría interna sobre control de inventarios", "AUD", "lucia.mora", 65, null, NivelesAcceso.Confidencial, "CORR"),
            ("S11", "OFI", "Correspondencia de cortesía 2021", "GG", "valeria.soto", 1093, "Asociación de Empresas (ficticia)", NivelesAcceso.Interno, "CORR"),
            ("S12", "OFI", "Solicitud de información pública sobre contrataciones", "GG", "valeria.soto", 25, "Persona solicitante (ficticia)", NivelesAcceso.Interno, "TRAN"),
            ("S13", "OFI", "Solicitud de acceso a datos personales", "GG", "valeria.soto", 50, "Persona solicitante (ficticia)", NivelesAcceso.Confidencial, "TRAN"),
        ];
        foreach (var (clave, tipo, titulo, unidad, autor, dias, externo, nivel, serie) in sueltos.OrderByDescending(s => s.Dias))
        {
            var fecha = Hace(dias, 16, 30);
            var d = new Documento
            {
                Codigo = "", Titulo = titulo, TipoDocumental = tipo, NivelAcceso = nivel, UnidadId = _un[unidad].Id, CreadoPor = U(autor), Serie = serie,
                FechaDocumento = DateOnly.FromDateTime(fecha.UtcDateTime), AreaProductoraId = _areas[unidad].Id, Asunto = titulo,
                CanalRecepcion = externo is null ? null : (dias % 3 == 0 ? "POR" : dias % 3 == 1 ? "COR" : "VEN"), Remitente = externo ?? _u[autor].NombreCompleto,
                Destinatario = externo is null ? "Todo el personal" : NombresUnidad[unidad], PalabrasClave = "correspondencia, demo",
            };
            db.Documentos.Add(Fecha(d, fecha));
            _planes.Add(new PlanDoc { D = d, Fecha = fecha, Cuerpo = Cuerpo(tipo, titulo, NombresUnidad[unidad], externo) });
            _docs[clave] = d;
        }

        await SistemaConectadoAsync(ct);

        // Consecutivos en orden cronológico y foliado de cada expediente.
        foreach (var p in _planes.OrderBy(x => x.Fecha))
        {
            p.D.Codigo = await CodigoAsync("documento", p.Fecha, ct);
            if (p.D.ExpedienteId is { } eid) p.D.Folio = await FolioAsync(eid, ct);
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Flujos de trabajo ─────────────

    /// <summary>Flujo «Aprobación de oficios» (revisión del responsable y aprobación de la jefatura) con uno en curso.</summary>
    private async Task FlujosAsync(CancellationToken ct)
    {
        var jefatura = await db.Roles.FirstAsync(r => r.Codigo == "jefatura", ct);
        PasoFlujo[] pasos =
        [
            new("rev", "Revisión del responsable", TipoPaso.Revisar, AsignacionPaso.ResponsableExpediente, null, 2, "fin"),
            new("apr", "Aprobación de la jefatura", TipoPaso.Aprobar, AsignacionPaso.Rol, jefatura.Id.ToString(), 3, "rev"),
        ];
        var opciones = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var def = new FlujoDefinicion
        {
            Codigo = "APR-OFI", Nombre = "Aprobación de oficios", Descripcion = "Todo oficio que sale de la empresa pasa por la revisión del responsable y la aprobación de la jefatura.",
            TipoDocumental = "OFI", Pasos = JsonSerializer.Serialize(pasos, opciones),
        };
        db.FlujosDefiniciones.Add(def);
        var doc = _docs.Values.Where(d => d.TipoDocumental == "OFI" && d.Estado == EstadoDocumento.Registrado && d.ExpedienteId != null && d.NivelAcceso != NivelesAcceso.Restringido)
            .OrderByDescending(d => d.FechaDocumento).FirstOrDefault();
        if (doc is not null)
        {
            var inicio = Hace(2, 15);
            var inst = new FlujoInstancia { DefinicionId = def.Id, Nombre = def.Nombre, Pasos = def.Pasos, DocumentoId = doc.Id, IniciadoPor = U("jose.chaves"), IniciadoEn = inicio, PasoActual = "apr" };
            inst.Tareas.Add(new FlujoTarea { InstanciaId = inst.Id, PasoId = "rev", PasoNombre = pasos[0].Nombre, Tipo = TipoPaso.Revisar, UsuarioId = U("jose.chaves"),
                Estado = EstadoTarea.Aprobada, CreadaEn = inicio, Vence = inicio.AddDays(2), AtendidaPor = U("jose.chaves"), AtendidaEn = inicio.AddHours(3), Comentario = "Revisado; listo para aprobar." });
            inst.Tareas.Add(new FlujoTarea { InstanciaId = inst.Id, PasoId = "apr", PasoNombre = pasos[1].Nombre, Tipo = TipoPaso.Aprobar, RolId = jefatura.Id,
                CreadaEn = inicio.AddHours(3), Vence = inicio.AddDays(3) });
            db.FlujosInstancias.Add(inst);
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Descripción archivística y portal de consulta ─────────────

    /// <summary>
    /// Descripciones ISAD(G) del fondo, algunas series y los expedientes del archivo histórico, registros de autoridad
    /// ISAAR(CPF) de la empresa y de dos áreas, todo publicado en el portal de consulta (/consulta).
    /// </summary>
    private async Task DescripcionAsync(CancellationToken ct)
    {
        var empresa = new RegistroAutoridad
        {
            Codigo = "CR-EDS-AUT-001", Tipo = TipoEntidadAutoridad.Institucion, FormaAutorizada = _empresa, FechasExistencia = "1998-",
            Identificadores = "Cédula jurídica 3-101-000000 (ficticia)", Lugares = "San José, Costa Rica", EstatusJuridico = "Sociedad anónima (ficticia)",
            Historia = "Empresa ficticia creada en 1998 para prestar servicios administrativos y financieros.\nEn 2010 abrió sus áreas de servicio al cliente y operaciones, y en 2020 digitalizó su gestión documental.",
            Funciones = "Servicios administrativos, financieros y de atención al cliente.", Mandatos = "Pacto constitutivo y reglamento interno (ficticios).",
            EstructuraInterna = "Gerencia General y diez áreas: Tecnologías de Información, Asesoría Legal, Finanzas, Archivo Central, Talento Humano, Servicio al Cliente, Operaciones, Auditoría Interna y Tesorería.",
            Relaciones = "Cámara de Comercio (ficticia) | asociativa | 2005- | Empresa afiliada", Reglas = "ISAAR(CPF), 2.ª ed.", Estado = EstadoDescripcion.Revisada,
            NivelDetalle = "Parcial", Fuentes = "Actas de Junta Directiva y planes estratégicos del fondo.", Publicada = true, NodoProductorId = _areas["GG"].PadreId,
        };
        db.Autoridades.Add(empresa);
        db.Autoridades.Add(new RegistroAutoridad
        {
            Codigo = "CR-EDS-AUT-002", FormaAutorizada = $"{_empresa.TrimEnd('.')}. Gerencia General", FechasExistencia = "1998-", Estado = EstadoDescripcion.Revisada, Publicada = true,
            Historia = "Dirige la empresa, atiende a la Junta Directiva y aprueba los planes estratégicos.", Funciones = "Dirección, planificación y relación con la Junta Directiva.",
            Relaciones = $"{_empresa} | jerárquica | 1998- | Órgano de dirección", NodoProductorId = _areas["GG"].Id, Reglas = "ISAAR(CPF), 2.ª ed.",
        });
        db.Autoridades.Add(new RegistroAutoridad
        {
            Codigo = "CR-EDS-AUT-003", FormaAutorizada = $"{_empresa.TrimEnd('.')}. Archivo Central", FechasExistencia = "2005-", Estado = EstadoDescripcion.Borrador,
            Historia = "Custodia la documentación transferida por las áreas y coordina el comité de selección y eliminación.", NodoProductorId = _areas["ARC"].Id,
        });
        db.Descripciones.Add(new DescripcionArchivistica
        {
            Nivel = NivelDescripcion.Fondo, EntidadId = Guid.Empty, Estado = EstadoDescripcion.Revisada, Publicada = true, AutoridadId = empresa.Id,
            HistoriaArchivistica = "La documentación se produjo en las áreas y se transfirió al Archivo Central según el cronograma anual; lo de conservación permanente pasa al archivo histórico.",
            FormaIngreso = "Producción propia y transferencias internas.",
            AlcanceContenido = "Actas de órganos colegiados, planes, contratos, correspondencia, documentación financiera y de talento humano, y trámites de atención al cliente.",
            InstrumentosDescripcion = "Cuadro de clasificación, tablas de plazos e inventarios generados por el sistema.",
            Notas = "Fondo y datos ficticios, creados para la demostración del sistema.", FechasDescripcion = $"Descripción elaborada en {_hoy.Year}.",
            NotaArchivero = "Descripción elaborada por el Archivo Central.",
        });
        foreach (var (codigo, alcance) in new[]
        {
            ("ACTA", "Actas de la Junta Directiva y de los comités, con sus acuerdos y anexos."),
            ("PLAN", "Planes estratégicos y operativos de la empresa y su seguimiento."),
            ("CORR", "Correspondencia oficial recibida y enviada por las áreas."),
        })
            if (_series.TryGetValue(codigo, out var n))
                db.Descripciones.Add(new DescripcionArchivistica
                {
                    Nivel = n.Tipo == TipoNodoClasificacion.Subserie ? NivelDescripcion.Subserie : n.Tipo == TipoNodoClasificacion.Seccion ? NivelDescripcion.Seccion : NivelDescripcion.Serie,
                    EntidadId = n.Id, Estado = EstadoDescripcion.Revisada, Publicada = true, AlcanceContenido = alcance,
                });
        foreach (var n in _series.Values.Where(x => x.Tipo == TipoNodoClasificacion.Seccion && (x.Codigo is "DIR" or "ADM" or "GG")))
            db.Descripciones.Add(new DescripcionArchivistica { Nivel = NivelDescripcion.Seccion, EntidadId = n.Id, Estado = EstadoDescripcion.Revisada, Publicada = true });
        foreach (var e in _exp.Values.Where(x => x.Fase == FaseArchivo.Historico))
            db.Descripciones.Add(new DescripcionArchivistica
            {
                Nivel = NivelDescripcion.Expediente, EntidadId = e.Id, Estado = EstadoDescripcion.Revisada, Publicada = e.NivelAcceso == NivelesAcceso.Publico,
                AlcanceContenido = $"{e.Descripcion} Conservación permanente.", HistoriaArchivistica = "Transferido del Archivo Central al archivo histórico por acta de conservación.",
            });
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Sistema conectado con archivado automático ─────────────

    private ClienteApi? _portal;
    private readonly List<(Documento? D, string Referencia, EstadoRecepcion Estado, string? Errores, DateTimeOffset Fecha)> _recepciones = [];

    /// <summary>
    /// «Portal de trámites en línea» (ficticio): un sistema conectado que archiva solo sus quejas y reclamos, un expediente por
    /// trámite, con metadatos propios. Su clave no se conserva: para probar la API se genera una nueva en Sistemas conectados.
    /// </summary>
    private async Task SistemaConectadoAsync(CancellationToken ct)
    {
        var rol = await db.Roles.FirstAsync(r => r.Codigo == "colaborador", ct);
        var (_, prefijo, huella) = ClavesApi.Nueva();
        var cuenta = new Usuario
        {
            NombreUsuario = $"svc-portal-tramites-{prefijo[..4]}", NombreCompleto = "Sistema: Portal de trámites en línea", Correo = $"svc-{prefijo}@sistemas.invalid",
            Cargo = "Cuenta de servicio", UnidadId = _un["SCL"].Id, DebeCambiarContrasena = false, NotificarPorCorreo = false,
        };
        cuenta.Roles.Add(new UsuarioRol { UsuarioId = cuenta.Id, RolId = rol.Id, AsignadoEn = _ahora });
        db.Usuarios.Add(cuenta);
        _portal = new ClienteApi
        {
            Nombre = "Portal de trámites en línea", Descripcion = "Sistema ficticio de atención al cliente: envía las quejas y reclamos y sus respuestas para archivarlas solas.",
            Tipo = TipoClienteApi.Api, UsuarioServicioId = cuenta.Id, Prefijo = prefijo, HuellaClave = huella, CreadoPor = U("ana.rojas"),
            UltimoUso = Hace(1, 18, 40), UltimaIp = "203.0.113.25",
        };
        db.ClientesApi.Add(Fecha(_portal, Hace(75)));
        CampoMetadato[] campos =
        [
            new("numero_tramite", "Número de trámite", TipoMetadato.Texto, true, null, "^T-\\d+$"),
            new("canal", "Canal", TipoMetadato.Lista, true, "web,app,ventanilla"),
            new("identificacion", "Identificación de la persona", TipoMetadato.Texto, false),
        ];
        db.PerfilesArchivado.Add(new PerfilArchivado
        {
            ClienteApiId = _portal.Id, TipoDocumental = "OFI", TiposPermitidos = "OFI,INF", NivelAcceso = NivelesAcceso.Interno, NivelFijo = true,
            Serie = "QUEJ", SeriesPermitidas = "QUEJ", AreaProductoraId = _areas["SCL"].Id, ProcesoProductorId = _procesos["ATC"].Id, ProductorFijo = true,
            ModoExpediente = ModoExpediente.PorClave, SerieExpediente = "QUEJ", PermitirCierre = true, PermitirVersiones = true,
            Metadatos = JsonSerializer.Serialize(campos, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });

        // Trámites: clave, título, persona, días desde la apertura, días desde el cierre (null = abierto), documentos (tipo, título, días).
        (string Clave, string Titulo, string Persona, string Canal, int? Cerrado, (string Tipo, string Titulo, int Dias)[] Docs)[] tramites =
        [
            ("T-20418", "Reclamo por cobro duplicado en la factura de octubre", "Marta Solano Ruiz (ficticia)", "web", 18,
                [("OFI", "Reclamo por cobro duplicado", 34), ("INF", "Análisis del cobro y ajuste aplicado", 27), ("OFI", "Respuesta al reclamo por cobro duplicado", 19)]),
            ("T-20577", "Queja por demora en la entrega de un pedido", "Jorge Pacheco Vega (ficticio)", "app", null,
                [("OFI", "Queja por demora en la entrega", 12), ("INF", "Informe de la unidad de operaciones sobre la entrega", 6)]),
            ("T-20603", "Solicitud de devolución por producto defectuoso", "Andrea Calvo Mora (ficticia)", "ventanilla", null,
                [("OFI", "Solicitud de devolución por producto defectuoso", 8)]),
            ("T-20651", "Reclamo por atención en sucursal", "Luis Esquivel Ramírez (ficticio)", "web", null,
                [("OFI", "Reclamo por atención en sucursal", 3), ("OFI", "Acuse de recibo del reclamo", 2)]),
        ];
        var serie = _series["QUEJ"].Nombre.ToLowerInvariant();
        var n = 0;
        foreach (var (clave, titulo, persona, canal, cerrado, docs) in tramites)
        {
            var abierto = Hace(docs[0].Dias, 14, 5);
            var e = new Expediente
            {
                Codigo = await CodigoAsync("expediente", abierto, ct), Titulo = $"Trámite {clave}: {titulo}", Serie = "QUEJ", NivelAcceso = NivelesAcceso.Interno,
                UnidadId = _un["SCL"].Id, ResponsableId = U("paola.herrera"), CreadoPor = cuenta.Id, Fase = FaseArchivo.Gestion,
                Estado = cerrado is null ? EstadoExpediente.Abierto : EstadoExpediente.Cerrado, CerradoEn = cerrado is { } c ? Hace(c, 15, 30) : null,
                AreaProductoraId = _areas["SCL"].Id, ProcesoProductorId = _procesos["ATC"].Id, SistemaOrigenId = _portal.Id, ClaveExterna = clave,
                Descripcion = $"Expediente abierto automáticamente por el Portal de trámites en línea (serie {serie}).",
            };
            db.Expedientes.Add(Fecha(e, abierto));
            for (var i = 0; i < docs.Length; i++)
            {
                var (tipo, tituloDoc, dias) = docs[i];
                var fecha = Hace(dias, 14 + i, 5 + 7 * i);
                var referencia = $"PTL-{clave[2..]}-{i + 1:00}";
                var respuesta = i > 0 && tipo == "OFI";
                var d = new Documento
                {
                    Codigo = "", Titulo = tituloDoc, TipoDocumental = tipo, NivelAcceso = NivelesAcceso.Interno, ExpedienteId = e.Id, UnidadId = _un["SCL"].Id,
                    CreadoPor = cuenta.Id, FechaDocumento = DateOnly.FromDateTime(fecha.UtcDateTime), AreaProductoraId = e.AreaProductoraId,
                    ProcesoProductorId = e.ProcesoProductorId, Soporte = "ELE", CanalRecepcion = "API", Asunto = $"{tituloDoc} (trámite {clave})",
                    Remitente = respuesta || tipo == "INF" ? "Servicio al Cliente" : persona, Destinatario = respuesta ? persona : "Servicio al Cliente",
                    PalabrasClave = $"{serie}, trámite {clave}, demo", SistemaOrigenId = _portal.Id, ReferenciaExterna = referencia,
                };
                d.Metadatos.Add(new DocumentoMetadato { DocumentoId = d.Id, Clave = "numero_tramite", Valor = clave });
                d.Metadatos.Add(new DocumentoMetadato { DocumentoId = d.Id, Clave = "canal", Valor = canal });
                db.Documentos.Add(Fecha(d, fecha));
                var versiones = clave == "T-20418" && i == 1 ? 2 : 1;
                _planes.Add(new PlanDoc
                {
                    D = d, Fecha = fecha, Versiones = versiones,
                    Cuerpo = $"""
                        **{tituloDoc}**

                        Trámite {clave}: {titulo.ToLowerInvariant()}.

                        - Persona usuaria: {persona}.
                        - Canal de ingreso: {canal}.
                        - Recibido y archivado automáticamente desde el Portal de trámites en línea.

                        Documento ficticio generado para la demostración del sistema.
                        """,
                });
                _docs[$"PTL.{++n}"] = d;
                _recepciones.Add((d, referencia, EstadoRecepcion.Archivado, null, fecha));
                if (versiones == 2) _recepciones.Add((d, referencia, EstadoRecepcion.NuevaVersion, null, fecha.AddHours(3)));
                if (clave == "T-20577" && i == 0) _recepciones.Add((d, referencia, EstadoRecepcion.Duplicado, null, fecha.AddMinutes(2)));
            }
        }
        _recepciones.Add((null, "PTL-20690-01", EstadoRecepcion.Rechazado,
            "metadatos.numero_tramite: Falta «Número de trámite». expediente.titulo: El trámite es nuevo: indique el título del expediente.", Hace(1, 17, 12)));
        _recepciones.Add((null, "PTL-20690-01", EstadoRecepcion.Rechazado,
            "tipoDocumental: El tipo «FAC» no está permitido para este sistema.", Hace(1, 17, 20)));
    }

    /// <summary>Registro de recepciones del sistema de ejemplo (después de dar los códigos a los documentos).</summary>
    private void RecepcionesDemo()
    {
        if (_portal is null) return;
        var i = 0;
        foreach (var (d, referencia, estado, errores, fecha) in _recepciones.OrderBy(r => r.Fecha))
        {
            var v = d is null ? null : _planes.First(p => p.D == d).Creadas.OrderBy(x => x.Numero).LastOrDefault();
            db.Recepciones.Add(new RecepcionAutomatica
            {
                ClienteApiId = _portal.Id, Referencia = referencia, Estado = estado, DocumentoId = d?.Id, CodigoDocumento = d?.Codigo,
                CodigoExpediente = d?.ExpedienteId is { } eid ? db.Expedientes.Local.First(e => e.Id == eid).Codigo : null,
                NombreArchivo = d is null ? "reclamo.pdf" : $"{referencia.ToLowerInvariant()}.pdf", Tamano = v?.Tamano ?? 48213, HuellaSha256 = v?.HuellaSha256,
                Errores = errores, Ip = "203.0.113.25", Milisegundos = 180 + 37 * (i++ % 9), RecibidoEn = fecha,
            });
        }
    }

    private const string CuerpoAdjudicacion = """
        **Informe técnico de adjudicación**

        Se analizaron tres ofertas para el servicio de limpieza de las oficinas centrales.

        **Datos de la oferta recomendada**

        - Empresa: Servicios Brillo Total S.A.
        - Representante legal: Laura Gómez Quesada, cédula 1-0987-0654 (dato ficticio).
        - Teléfono de contacto: 8800-1234 (dato ficticio).
        - Correo: laura.gomez@brillo-total.example

        **Recomendación**

        Se recomienda adjudicar a la oferta que obtuvo el mayor puntaje (92 de 100) y cumple todos los requisitos de admisibilidad.

        Documento ficticio generado para la demostración del sistema.
        """;

    /// <summary>Genera y guarda cifrado el contenido de cada versión (PDF con QuestPDF o texto plano).</summary>
    private async Task ArchivosAsync(CancellationToken ct)
    {
        foreach (var p in _planes)
        {
            var d = p.D;
            for (var n = 1; n <= p.Versiones; n++)
            {
                var fecha = n == 1 ? p.Fecha : p.Fecha.AddDays(3 * (n - 1));
                if (fecha > _ahora) fecha = _ahora.AddHours(-n);
                var cuerpo = n == 1 ? p.Cuerpo : p.Cuerpo + $"\n\n**Versión {n}:** se incorporan las observaciones recibidas durante la revisión.";
                var comentario = n == 1 ? "Versión inicial" : $"Versión {n} con observaciones incorporadas";
                var v = p.Pdf
                    ? await GuardarVersionAsync(d, n, Pdf(d.Titulo, d.Codigo, d.TipoDocumental, d.Destinatario, d.Asunto, cuerpo, fecha), $"{d.Codigo}{(n > 1 ? $"-v{n}" : "")}.pdf",
                        "application/pdf", d.CreadoPor, fecha, comentario, ct)
                    : await GuardarVersionAsync(d, n, System.Text.Encoding.UTF8.GetBytes($"{d.Titulo}\r\n{d.Codigo}\r\n\r\n{cuerpo.Replace("**", "")}\r\n"),
                        $"{d.Codigo}.txt", "text/plain", d.CreadoPor, fecha, comentario, ct);
                p.Creadas.Add(v);
            }
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Documento anulado, bloqueos legales y permisos explícitos.</summary>
    private async Task ControlesAsync(CancellationToken ct)
    {
        var anulado = _docs["E03.4"];
        anulado.Estado = EstadoDocumento.Anulado;
        anulado.MotivoAnulacion = "Se registró por error con una propuesta que no fue aprobada por la gerencia; se sustituye por la versión definitiva.";

        var e07 = _exp["E07"];
        e07.BloqueoLegal = true;
        e07.MotivoBloqueo = "Proceso judicial en curso: conservar íntegro hasta sentencia firme (orden de la Asesoría Legal).";
        var s09 = _docs["S09"];
        s09.BloqueoLegal = true;
        s09.MotivoBloqueo = "Orden judicial vigente: no transferir ni eliminar.";

        db.PermisosRecurso.Add(Fecha(new PermisoRecurso
        {
            ExpedienteId = _exp["E10"].Id, UsuarioId = U("lucia.mora"), Nivel = NivelPermiso.Ver, VenceEn = _ahora.AddDays(30),
            Motivo = "Auditoría de expedientes de personal (estudio AI-2026-05).", OtorgadoPor = U("andrea.salas"),
        }, Hace(5)));
        db.PermisosRecurso.Add(Fecha(new PermisoRecurso
        {
            ExpedienteId = _exp["E05"].Id, UnidadId = _un["FIN"].Id, Nivel = NivelPermiso.Descargar,
            Motivo = "Finanzas tramita los pagos del contrato.", OtorgadoPor = U("ricardo.alfaro"),
        }, Hace(190)));
        db.PermisosRecurso.Add(Fecha(new PermisoRecurso
        {
            DocumentoId = _docs["E07.2"].Id, UnidadId = _un["THU"].Id, Negado = true,
            Motivo = "Criterio legal reservado a la Asesoría Legal.", OtorgadoPor = U("ricardo.alfaro"),
        }, Hace(480)));
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Archivo físico ─────────────

    private async Task ArchivoFisicoAsync(CancellationToken ct)
    {
        UbicacionFisica L(string codigo, string nombre, TipoUbicacion tipo, string? padre, int? capacidad = null, string? obs = null)
        {
            var u = new UbicacionFisica { Codigo = codigo, Nombre = nombre, Tipo = tipo, PadreId = padre is null ? null : _ubic[padre].Id, Capacidad = capacidad, Observaciones = obs };
            db.Ubicaciones.Add(Fecha(u, Hace(1095)));
            _ubic[codigo] = u;
            return u;
        }
        L("ED-01", "Edificio central", TipoUbicacion.Edificio, null, obs: "Avenida principal, San José (dirección ficticia).");
        L("DEP-G", "Depósito del archivo de gestión", TipoUbicacion.Deposito, "ED-01", 4);
        L("EST-G1", "Estante G1", TipoUbicacion.Estante, "DEP-G", 6);
        L("DEP-C", "Depósito del archivo central", TipoUbicacion.Deposito, "ED-01", 8, "Control de humedad y temperatura.");
        L("EST-C1", "Estante C1", TipoUbicacion.Estante, "DEP-C", 6);
        L("EST-C2", "Estante C2", TipoUbicacion.Estante, "DEP-C", 6);
        L("DEP-H", "Bóveda del archivo histórico", TipoUbicacion.Deposito, "ED-01", 2, "Acceso restringido; préstamo solo en sala.");
        L("EST-H1", "Estante H1", TipoUbicacion.Estante, "DEP-H", 4);
        L("ED-02", "Bodega externa de custodia", TipoUbicacion.Edificio, null, obs: "Custodia externa contratada (ficticia).");
        L("DEP-X", "Nave 3", TipoUbicacion.Deposito, "ED-02", 10);
        for (var i = 1; i <= 4; i++) L($"CJ-G{i:000}", $"Caja G-{i:000}", TipoUbicacion.Caja, "EST-G1", 10);
        for (var i = 1; i <= 3; i++) L($"CJ-C{i:000}", $"Caja C-{i:000}", TipoUbicacion.Caja, i <= 2 ? "EST-C1" : "EST-C2", 12);
        L("CJ-H001", "Caja H-001", TipoUbicacion.Caja, "EST-H1", 6);
        await db.SaveChangesAsync(ct);

        var asignacion = new (string Exp, string Caja)[]
        {
            ("E06", "CJ-G001"), ("E07", "CJ-G001"), ("E10", "CJ-G002"), ("E11", "CJ-G002"), ("E19", "CJ-G003"), ("E20", "CJ-G003"), ("E21", "CJ-G004"),
            ("E22", "CJ-G004"), ("E23", "CJ-G001"), ("E27", "CJ-G002"), ("E29", "CJ-C001"), ("E30", "CJ-C001"), ("E31", "CJ-C002"), ("E32", "CJ-C002"),
            ("E38", "CJ-C003"), ("E39", "CJ-C003"), ("E41", "CJ-C002"), ("E33", "CJ-H001"), ("E34", "CJ-H001"),
        };
        foreach (var (clave, caja) in asignacion)
        {
            var e = _exp[clave];
            var p = Expedientes.First(x => x.Clave == clave);
            e.UbicacionId = _ubic[caja].Id;
            var folios = _planes.Count(x => x.D.ExpedienteId == e.Id);
            if (p.Fase == FaseArchivo.Gestion)
                db.Movimientos.Add(Fecha(new MovimientoFisico
                {
                    ExpedienteId = e.Id, HaciaId = _ubic[caja].Id, Motivo = "Ingreso de la carpeta al archivo de gestión", Folios = folios, UsuarioId = U("sofia.campos"),
                }, Hace(p.Creado - 2)));
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Disposición, comité, tablas de plazos y transferencias ─────────────

    private ActaExpediente Linea(ActaDisposicion acta, string clave)
    {
        var e = _exp[clave];
        var docs = _planes.Where(x => x.D.ExpedienteId == e.Id).ToList();
        return new ActaExpediente
        {
            ActaId = acta.Id, ExpedienteId = e.Id, Codigo = e.Codigo, Titulo = e.Titulo, Serie = e.Serie,
            Productor = $"{_areas.Values.First(a => a.Id == e.AreaProductoraId).Codigo} · {_areas.Values.First(a => a.Id == e.AreaProductoraId).Nombre}",
            FechaInicial = docs.Min(x => x.D.FechaDocumento), FechaFinal = docs.Max(x => x.D.FechaDocumento), Folios = docs.Count,
            Soporte = e.TieneFisico ? "HIB" : "ELE", Ubicacion = e.UbicacionId is { } u ? _ubic.Values.First(x => x.Id == u).Codigo : null,
            Documentos = docs.Count, Versiones = docs.Sum(x => x.Creadas.Count), Bytes = docs.Sum(x => x.Creadas.Sum(v => v.Tamano)),
        };
    }

    private async Task<ActaDisposicion> ActaAsync(TipoActa tipo, EstadoActa estado, string justificacion, string proponente, int propuestaHace, string[] expedientes,
        CancellationToken ct)
    {
        var creada = Hace(propuestaHace, 17);
        var acta = new ActaDisposicion { Codigo = await CodigoAsync("acta", creada, ct), Tipo = tipo, Estado = estado, Justificacion = justificacion, CreadoPor = U(proponente) };
        acta.Expedientes = expedientes.Select(x => Linea(acta, x)).ToList();
        db.Actas.Add(Fecha(acta, creada));
        return acta;
    }

    private async Task DisposicionYComiteAsync(CancellationToken ct)
    {
        // Integrantes del comité: presidencia y dos integrantes con voto; la archivista lleva la secretaría.
        MiembroComite M(string usuario, string cargo, bool secretaria = false)
        {
            var m = new MiembroComite { UsuarioId = U(usuario), Cargo = cargo, Secretaria = secretaria };
            db.MiembrosComite.Add(Fecha(m, Hace(500)));
            return m;
        }
        var presidente = M("ricardo.alfaro", "Presidencia");
        var secretaria = M("sofia.campos", "Secretaría", true);
        var gabriela = M("gabriela.urena", "Integrante");
        var esteban = M("esteban.murillo", "Integrante");
        var miembros = new[] { presidente, secretaria, gabriela, esteban };
        await db.SaveChangesAsync(ct);

        // Actas antiguas (antes del comité colegiado): las aprobó una persona.
        var a1 = await ActaAsync(TipoActa.Transferencia, EstadoActa.Ejecutada, "Vencido el plazo de gestión de la serie Quejas y reclamos; se transfiere al archivo central.",
            "sofia.campos", 410, ["E31"], ct);
        a1.AprobadoPor = U("ricardo.alfaro"); a1.AprobadoEn = Hace(405); a1.EjecutadoPor = U("sofia.campos"); a1.EjecutadoEn = Hace(400, 16);
        a1.RecibidoPor = U("daniel.quiros"); a1.RecibidoEn = Hace(400, 18); a1.ObservacionesRecepcion = "Recibido conforme según la lista de remisión.";
        foreach (var l in a1.Expedientes) { l.Recibido = true; }
        var a2 = await ActaAsync(TipoActa.Conservacion, EstadoActa.Ejecutada, "Series de conservación permanente con plazos vencidos: pasan al archivo histórico.",
            "sofia.campos", 610, ["E33", "E34"], ct);
        a2.AprobadoPor = U("ricardo.alfaro"); a2.AprobadoEn = Hace(605); a2.EjecutadoPor = U("sofia.campos"); a2.EjecutadoEn = Hace(600, 16);

        // Sesión ordinaria cerrada con votos y acuerdos.
        var a3 = await ActaAsync(TipoActa.Transferencia, EstadoActa.Ejecutada, "Transferencia anual de correspondencia 2023 al archivo central según el cronograma.",
            "sofia.campos", 135, ["E29", "E30", "E32"], ct);
        var a4 = await ActaAsync(TipoActa.Eliminacion, EstadoActa.Ejecutada, "Quejas y facturas con plazos totales vencidos y disposición de eliminación en la tabla de plazos.",
            "sofia.campos", 135, ["E35", "E36", "E37"], ct);
        var s11 = _docs["S11"];
        a4.Documentos.Add(new ActaDocumento
        {
            ActaId = a4.Id, DocumentoId = s11.Id, Codigo = s11.Codigo, Titulo = s11.Titulo, Productor = "GG · Gerencia General",
            Versiones = 1, Bytes = _planes.First(x => x.D == s11).Creadas.Sum(v => v.Tamano),
        });
        var a5 = await ActaAsync(TipoActa.Eliminacion, EstadoActa.Rechazada, "Facturas de 2020 con plazos vencidos: se propone su eliminación.",
            "sofia.campos", 134, ["E38"], ct);
        var a6 = await ActaAsync(TipoActa.Conservacion, EstadoActa.Aprobada, "Recurso de amparo concluido con valor jurídico permanente: pasa al archivo histórico.",
            "sofia.campos", 134, ["E39"], ct);

        var propuestaAprobada = new PropuestaPlazos
        {
            Codigo = await CodigoAsync("propuesta_plazos", Hace(150), ct), Estado = EstadoPropuesta.Aprobada, CreadoPor = U("sofia.campos"), EnviadaEn = Hace(148),
            Justificacion = "Los proyectos tecnológicos pierden vigencia administrativa antes: se reduce el plazo de gestión y se amplía el central para respaldo de auditoría.",
        };
        var proy = _series["PROY"];
        propuestaAprobada.Cambios.Add(new CambioPlazos
        {
            PropuestaId = propuestaAprobada.Id, SerieId = proy.Id, GestionAntes = proy.PlazoGestionAnios, CentralAntes = proy.PlazoCentralAnios, DisposicionAntes = proy.Disposicion,
            GestionNueva = 2, CentralNueva = 6, DisposicionNueva = DisposicionFinal.Seleccion,
            JustificacionNueva = "Respaldo para auditorías de tecnologías de información; se conservan los proyectos de impacto institucional.",
        });
        db.PropuestasPlazos.Add(Fecha(propuestaAprobada, Hace(150)));

        var fechaSesion = Hace(125, 20);
        var sesion = new SesionComite
        {
            Codigo = await CodigoAsync("sesion", Hace(140), ct), Tipo = TipoSesion.Ordinaria, Fecha = fechaSesion, Lugar = "Sala de sesiones, Edificio central",
            Estado = EstadoSesion.Cerrada, ConvocadaPor = U("sofia.campos"), AbiertaEn = fechaSesion, CerradaEn = fechaSesion.AddHours(2), CerradaPor = U("sofia.campos"),
            Observaciones = "Sesión con quórum completo. Se aprueba la minuta al final de la sesión.",
        };
        foreach (var m in miembros) sesion.Asistencias.Add(new AsistenciaSesion { SesionId = sesion.Id, MiembroId = m.Id, Presente = true });
        var votantes = new[] { presidente, gabriela, esteban };
        var orden = 0;
        PuntoAgenda Punto(ActaDisposicion? acta, PropuestaPlazos? prop, string desc, bool aprobado, string? razonContra = null)
        {
            var p = new PuntoAgenda
            {
                SesionId = sesion.Id, Orden = ++orden, Tipo = acta is null ? TipoPunto.PropuestaPlazos : TipoPunto.Acta, ActaId = acta?.Id, PropuestaId = prop?.Id,
                Descripcion = desc, Resultado = aprobado ? ResultadoPunto.Aprobado : ResultadoPunto.Rechazado, Acuerdo = $"{sesion.Codigo}-A{orden}",
            };
            for (var i = 0; i < votantes.Length; i++)
            {
                var sentido = aprobado ? (i == 2 && orden == 2 ? SentidoVoto.Abstencion : SentidoVoto.AFavor) : (i == 0 ? SentidoVoto.AFavor : SentidoVoto.EnContra);
                p.Votos.Add(new VotoComite
                {
                    PuntoId = p.Id, MiembroId = votantes[i].Id, Sentido = sentido, EmitidoEn = fechaSesion.AddMinutes(20 * orden + i),
                    Razonamiento = sentido == SentidoVoto.EnContra ? razonContra : sentido == SentidoVoto.Abstencion ? "Participó en la revisión previa de la serie." : null,
                });
            }
            p.AFavor = p.Votos.Count(v => v.Sentido == SentidoVoto.AFavor);
            p.EnContra = p.Votos.Count(v => v.Sentido == SentidoVoto.EnContra);
            p.Abstenciones = p.Votos.Count(v => v.Sentido == SentidoVoto.Abstencion);
            sesion.Puntos.Add(p);
            return p;
        }
        var p1 = Punto(a3, null, $"Acta {a3.Codigo}: transferencia de correspondencia 2023", true);
        var p2 = Punto(a4, null, $"Acta {a4.Codigo}: eliminación de quejas 2022-2023 y facturas 2019", true);
        var p3 = Punto(a5, null, $"Acta {a5.Codigo}: eliminación de facturas 2020", false,
            "La auditoría externa solicitó conservar las facturas de 2020 hasta concluir su revisión.");
        var p4 = Punto(a6, null, $"Acta {a6.Codigo}: conservación del recurso de amparo 2018", true);
        var p5 = Punto(null, propuestaAprobada, $"Propuesta {propuestaAprobada.Codigo}: plazos de la serie Proyectos tecnológicos", true);
        db.SesionesComite.Add(Fecha(sesion, Hace(140)));

        foreach (var (acta, punto) in new[] { (a3, p1), (a4, p2), (a5, p3), (a6, p4) })
        {
            acta.Acuerdo = punto.Acuerdo; acta.AprobadoEn = sesion.CerradaEn;
            if (acta.Estado == EstadoActa.Rechazada) acta.MotivoRechazo = $"Rechazada por el comité en el acuerdo {punto.Acuerdo}.";
        }
        a3.EjecutadoPor = U("sofia.campos"); a3.EjecutadoEn = Hace(120, 16);
        a3.RecibidoPor = U("daniel.quiros"); a3.RecibidoEn = Hace(119, 17); a3.ObservacionesRecepcion = "Se recibieron las tres carpetas; una con folios sin numerar (se corrigió).";
        foreach (var l in a3.Expedientes) { l.Recibido = true; }
        a3.Expedientes.Last().ObservacionRecepcion = "Folios sin numerar en la carpeta física; se numeraron al recibir.";
        a4.AvalEntidad = "Comisión Nacional de Selección y Eliminación de Documentos (ficticia)"; a4.AvalNumero = "CNSED-R-045-2026";
        a4.AvalFecha = Dia(116); a4.AvalDocumentoId = _docs["S05"].Id; a4.AvalRegistradoPor = U("sofia.campos"); a4.AvalRegistradoEn = Hace(115);
        a4.EjecutadoPor = U("sofia.campos"); a4.EjecutadoEn = Hace(110, 16);

        // Propuesta aprobada: rige y queda el historial de versiones de la serie.
        propuestaAprobada.Acuerdo = p5.Acuerdo; propuestaAprobada.ResueltaPor = U("sofia.campos"); propuestaAprobada.ResueltaEn = sesion.CerradaEn;
        propuestaAprobada.VigenteDesde = DateOnly.FromDateTime(sesion.CerradaEn!.Value.UtcDateTime);
        propuestaAprobada.AvalEntidad = "Comisión Nacional de Selección y Eliminación de Documentos (ficticia)"; propuestaAprobada.AvalNumero = "CNSED-T-012-2026";
        propuestaAprobada.AvalFecha = Dia(100); propuestaAprobada.AvalRegistradoPor = U("sofia.campos"); propuestaAprobada.AvalRegistradoEn = Hace(99);
        var resolucion = $"{propuestaAprobada.AvalEntidad} {propuestaAprobada.AvalNumero} del {propuestaAprobada.AvalFecha:yyyy-MM-dd}";
        db.VersionesRetencion.Add(new VersionRetencion
        {
            SerieId = proy.Id, Version = 1, PlazoGestionAnios = proy.PlazoGestionAnios, PlazoCentralAnios = proy.PlazoCentralAnios, Disposicion = proy.Disposicion,
            Justificacion = proy.Justificacion, VigenteDesde = Dia(1095), RegistradaEn = sesion.CerradaEn.Value,
        });
        proy.PlazoGestionAnios = 2; proy.PlazoCentralAnios = 6; proy.Justificacion = propuestaAprobada.Cambios[0].JustificacionNueva;
        db.VersionesRetencion.Add(new VersionRetencion
        {
            SerieId = proy.Id, Version = 2, PlazoGestionAnios = 2, PlazoCentralAnios = 6, Disposicion = DisposicionFinal.Seleccion, Justificacion = proy.Justificacion,
            VigenteDesde = propuestaAprobada.VigenteDesde.Value, PropuestaId = propuestaAprobada.Id, Acuerdo = p5.Acuerdo, ResolucionExterna = resolucion,
            RegistradaPor = U("sofia.campos"), RegistradaEn = sesion.CerradaEn.Value,
        });

        // Propuesta en revisión y acta por aprobar: agenda de la próxima sesión convocada.
        var quej = _series["QUEJ"];
        var propuestaRevision = new PropuestaPlazos
        {
            Codigo = await CodigoAsync("propuesta_plazos", Hace(20), ct), Estado = EstadoPropuesta.EnRevision, CreadoPor = U("sofia.campos"), EnviadaEn = Hace(18),
            Justificacion = "La Auditoría Interna recomienda conservar las quejas un año más en el archivo central para el análisis de reincidencias.",
        };
        propuestaRevision.Cambios.Add(new CambioPlazos
        {
            PropuestaId = propuestaRevision.Id, SerieId = quej.Id, GestionAntes = quej.PlazoGestionAnios, CentralAntes = quej.PlazoCentralAnios, DisposicionAntes = quej.Disposicion,
            GestionNueva = 1, CentralNueva = 3, DisposicionNueva = DisposicionFinal.Eliminacion,
            JustificacionNueva = "Valor administrativo de corto plazo; se conservan las estadísticas y se amplía el plazo central para el análisis de reincidencias.",
        });
        db.PropuestasPlazos.Add(Fecha(propuestaRevision, Hace(20)));
        var propuestaBorrador = new PropuestaPlazos
        {
            Codigo = await CodigoAsync("propuesta_plazos", Hace(3), ct), Estado = EstadoPropuesta.Borrador, CreadoPor = U("sofia.campos"),
            Justificacion = "Revisión de los plazos de la correspondencia general (borrador en preparación).",
        };
        var corr = _series["CORR"];
        propuestaBorrador.Cambios.Add(new CambioPlazos
        {
            PropuestaId = propuestaBorrador.Id, SerieId = corr.Id, GestionAntes = corr.PlazoGestionAnios, CentralAntes = corr.PlazoCentralAnios, DisposicionAntes = corr.Disposicion,
            GestionNueva = 2, CentralNueva = 5, DisposicionNueva = DisposicionFinal.Seleccion,
        });
        db.PropuestasPlazos.Add(Fecha(propuestaBorrador, Hace(3)));

        var a7 = await ActaAsync(TipoActa.Transferencia, EstadoActa.PorAprobar, "Correspondencia 2024 con plazo de gestión vencido: transferencia al archivo central.",
            "sofia.campos", 8, ["E21", "E22"], ct);
        var convocada = new SesionComite
        {
            Codigo = await CodigoAsync("sesion", Hace(6), ct), Tipo = TipoSesion.Ordinaria, Fecha = new DateTimeOffset(_ahora.UtcDateTime.Date.AddDays(9).AddHours(20), TimeSpan.Zero),
            Lugar = "Sala de sesiones, Edificio central", Estado = EstadoSesion.Convocada, ConvocadaPor = U("sofia.campos"),
        };
        convocada.Puntos.Add(new PuntoAgenda { SesionId = convocada.Id, Orden = 1, Tipo = TipoPunto.Acta, ActaId = a7.Id, Descripcion = $"Acta {a7.Codigo}: transferencia de correspondencia 2024" });
        convocada.Puntos.Add(new PuntoAgenda
        {
            SesionId = convocada.Id, Orden = 2, Tipo = TipoPunto.PropuestaPlazos, PropuestaId = propuestaRevision.Id,
            Descripcion = $"Propuesta {propuestaRevision.Codigo}: plazos de la serie Quejas y reclamos",
        });
        db.SesionesComite.Add(Fecha(convocada, Hace(6)));
        await db.SaveChangesAsync(ct);

        // Efectos de las actas ejecutadas: movimientos físicos y destrucción criptográfica de lo eliminado.
        foreach (var (acta, desde, hacia, fecha) in new[] { (a1, "CJ-G004", "CJ-C002", Hace(400, 16)), (a3, "CJ-G003", "CJ-C001", Hace(120, 16)), (a2, "CJ-C002", "CJ-H001", Hace(600, 16)) })
            foreach (var l in acta.Expedientes)
            {
                var e = _exp.Values.First(x => x.Id == l.ExpedienteId);
                var caja = e.UbicacionId is { } u ? u : _ubic[hacia].Id;
                db.Movimientos.Add(Fecha(new MovimientoFisico
                {
                    ExpedienteId = e.Id, DesdeId = _ubic[desde].Id, HaciaId = caja, ActaId = acta.Id, Folios = l.Folios, UsuarioId = U("sofia.campos"),
                    Motivo = acta.Tipo == TipoActa.Transferencia ? $"Transferencia al archivo central (acta {acta.Codigo})" : $"Traslado al archivo histórico (acta {acta.Codigo})",
                }, fecha));
            }
        var eliminados = a4.Expedientes.Select(l => l.ExpedienteId).ToHashSet();
        foreach (var p in _planes.Where(x => (x.D.ExpedienteId is { } id && eliminados.Contains(id)) || x.D == s11))
        {
            foreach (var v in p.Creadas)
            {
                await almacenamiento.DestruirAsync(v, ct);
                v.DestruidaEn = a4.EjecutadoEn;
            }
            p.D.Estado = EstadoDocumento.Eliminado;
            p.D.Fase = FaseArchivo.Eliminado;
        }
        foreach (var id in eliminados) _exp.Values.First(e => e.Id == id).UbicacionId = null;

        // Cronograma anual de transferencias.
        var anio = _hoy.Year;
        (int Anio, string Area, int Mes, int Dia, ActaDisposicion? Acta, string? Obs)[] cronograma =
        [
            (anio, "GG", 8, 15, a3, "Correspondencia 2023."), (anio, "FIN", 8, 15, a3, "Correspondencia 2023."), (anio, "OPE", 8, 22, a3, null),
            (anio, "SCL", 3, 10, null, "Pendiente: la unidad solicitó reprogramar por inventario incompleto."),
            (anio, "LEG", 12, 15, null, null), (anio, "TI", 12, 18, null, "Incluye proyectos cerrados de 2023."),
            (anio + 1, "GG", 3, 16, null, null), (anio + 1, "FIN", 3, 18, null, null), (anio + 1, "THU", 4, 20, null, "Expedientes de personal cesado."),
        ];
        foreach (var (a, area, mes, dia, acta, obs) in cronograma.Where(c => _areas.ContainsKey(c.Area)))
            db.CronogramasTransferencia.Add(Fecha(new CronogramaTransferencia
            {
                Anio = a, AreaId = _areas[area].Id, FechaProgramada = new DateOnly(a, mes, dia), ActaId = acta?.Id, Observaciones = obs,
            }, Hace(330)));
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Préstamos ─────────────

    private async Task PrestamosAsync(CancellationToken ct)
    {
        (string Exp, string Solicitante, TipoPrestamo Tipo, EstadoPrestamo Estado, int Hace, int Dias, string Motivo, string? Obs)[] lista =
        [
            ("E23", "jose.chaves", TipoPrestamo.Digital, EstadoPrestamo.Solicitado, 1, 5, "Consulta de las condiciones de pago del contrato vencido.", null),
            ("E25", "lucia.mora", TipoPrestamo.Digital, EstadoPrestamo.Aprobado, 3, 7, "Revisión de la liquidación presupuestaria para el informe de auditoría.", "Aprobado por 7 días."),
            ("E10", "mariela.jimenez", TipoPrestamo.Digital, EstadoPrestamo.Rechazado, 20, 5, "Consulta del historial salarial.", "No corresponde: la información se solicita a Talento Humano."),
            ("E29", "valeria.soto", TipoPrestamo.Fisico, EstadoPrestamo.Solicitado, 2, 3, "Atender una solicitud de información que cita la correspondencia de 2023.", null),
            ("E33", "daniel.quiros", TipoPrestamo.Fisico, EstadoPrestamo.Entregado, 4, 5, "Digitalización complementaria de los libros de actas.", "Consulta en sala; no sale del edificio."),
            ("E30", "jose.chaves", TipoPrestamo.Fisico, EstadoPrestamo.Entregado, 15, 5, "Conciliación de saldos con un proveedor.", null),
            ("E19", "gabriela.urena", TipoPrestamo.Fisico, EstadoPrestamo.Devuelto, 60, 3, "Preparación del informe anual de la Junta Directiva.", "Devuelto completo."),
            ("E31", "paola.herrera", TipoPrestamo.Digital, EstadoPrestamo.Devuelto, 90, 5, "Análisis de reincidencia de reclamos.", null),
            ("E24", "mariela.jimenez", TipoPrestamo.Digital, EstadoPrestamo.Cancelado, 45, 5, "Consulta de facturas.", "Cancelado por quien lo pidió: ya no se necesita."),
            ("E28", "ana.rojas", TipoPrestamo.Digital, EstadoPrestamo.Aprobado, 40, 10, "Documentación técnica para la nueva plataforma.", "Préstamo vencido sin uso reciente."),
        ];
        foreach (var (exp, sol, tipo, estado, hace, dias, motivo, obs) in lista)
        {
            var creado = Hace(hace, 15);
            var p = new Prestamo
            {
                Codigo = await CodigoAsync("prestamo", creado, ct), ExpedienteId = _exp[exp].Id, SolicitanteId = U(sol), Tipo = tipo, Motivo = motivo, Dias = dias,
                Estado = estado, Observaciones = obs,
            };
            if (estado is not EstadoPrestamo.Solicitado and not EstadoPrestamo.Cancelado)
            {
                p.GestionadoPor = U("sofia.campos");
                p.AprobadoEn = creado.AddHours(2);
            }
            if (estado is EstadoPrestamo.Aprobado or EstadoPrestamo.Entregado or EstadoPrestamo.Devuelto) p.VenceEn = creado.AddDays(dias);
            if (estado is EstadoPrestamo.Entregado || (estado == EstadoPrestamo.Devuelto && tipo == TipoPrestamo.Fisico)) p.EntregadoEn = creado.AddHours(4);
            if (estado == EstadoPrestamo.Devuelto) p.DevueltoEn = creado.AddDays(dias - 1);
            db.Prestamos.Add(Fecha(p, creado));
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Recepción y distribución ─────────────

    private async Task DistribucionesAsync(CancellationToken ct)
    {
        (string Doc, string Unidad, string? Usuario, TipoDistribucion Tipo, EstadoDistribucion Estado, int Hace, int? Limite, string? Instruccion, string? Respuesta)[] lista =
        [
            ("S02", "FIN", "jose.chaves", TipoDistribucion.Tramite, EstadoDistribucion.Pendiente, 6, 3, "Emitir la constancia solicitada por el proveedor.", null),
            ("S03", "FIN", null, TipoDistribucion.Tramite, EstadoDistribucion.Pendiente, 9, -2, "Preparar la información tributaria requerida.", null),
            ("S03", "LEG", "ricardo.alfaro", TipoDistribucion.Copia, EstadoDistribucion.Pendiente, 9, null, "Para su conocimiento.", null),
            ("S07", "OPE", "esteban.murillo", TipoDistribucion.Tramite, EstadoDistribucion.Recibida, 3, 1, "Valorar la oferta y responder.", null),
            ("S08", "SCL", "paola.herrera", TipoDistribucion.Tramite, EstadoDistribucion.Recibida, 4, 2, "Responder al cliente en el plazo.", null),
            ("S09", "FIN", "mariela.jimenez", TipoDistribucion.Tramite, EstadoDistribucion.Atendida, 30, -20, "Aplicar la orden de embargo en los pagos al proveedor.",
                "Se aplicó la retención en el pago programado y se informó al juzgado."),
            ("S01", "GG", "valeria.soto", TipoDistribucion.Copia, EstadoDistribucion.Atendida, 12, null, null, "Enterada."),
            ("S06", "FIN", "mariela.jimenez", TipoDistribucion.Tramite, EstadoDistribucion.Pendiente, 20, 1, "Coordinar la entrega de los estados financieros.", null),
            ("S06", "GG", null, TipoDistribucion.Copia, EstadoDistribucion.Recibida, 20, null, null, null),
            ("S10", "FIN", "jose.chaves", TipoDistribucion.Tramite, EstadoDistribucion.Devuelta, 60, -50, "Atender las recomendaciones del informe.",
                "Se devuelve: las recomendaciones corresponden a Operaciones (inventarios)."),
            ("S10", "OPE", "esteban.murillo", TipoDistribucion.Tramite, EstadoDistribucion.Atendida, 55, -45, "Atender las recomendaciones del informe.",
                "Se implementó el conteo cíclico mensual y se actualizó el procedimiento."),
            ("S04", "TI", null, TipoDistribucion.Copia, EstadoDistribucion.Pendiente, 40, null, "Para divulgar al personal.", null),
        ];
        foreach (var (doc, unidad, usuario, tipo, estado, hace, limite, instr, resp) in lista)
        {
            var enviado = Hace(hace, 17);
            var d = new Distribucion
            {
                DocumentoId = _docs[doc].Id, UnidadDestinoId = _un[unidad].Id, UsuarioDestinoId = usuario is null ? null : U(usuario), Tipo = tipo, Instruccion = instr,
                FechaLimite = limite is { } l ? _hoy.AddDays(l) : null, Estado = estado, EnviadoPor = U("daniel.quiros"), Respuesta = resp,
            };
            if (estado != EstadoDistribucion.Pendiente) d.RecibidoEn = enviado.AddHours(3);
            if (estado is EstadoDistribucion.Atendida or EstadoDistribucion.Devuelta)
            {
                d.AtendidoEn = enviado.AddDays(2);
                d.AtendidoPor = usuario is null ? null : U(usuario);
            }
            db.Distribuciones.Add(Fecha(d, enviado));
        }
        await db.SaveChangesAsync(ct);

        // La jefatura de Finanzas acusó recibo del requerimiento tributario y se lo asignó a un analista con plazo.
        var fin = _un["FIN"].Id;
        var origen = db.Distribuciones.Local.Single(x => x.DocumentoId == _docs["S03"].Id && x.UnidadDestinoId == fin);
        var acuse = Hace(8, 9);
        origen.Estado = EstadoDistribucion.Recibida; origen.RecibidoEn = acuse; origen.RecibidoPor = U("mariela.jimenez");
        db.AcusesUnidad.Add(new AcuseUnidad { DocumentoId = _docs["S03"].Id, UnidadId = fin, UsuarioId = U("mariela.jimenez"), Fecha = acuse });
        db.Distribuciones.Add(Fecha(new Distribucion
        {
            DocumentoId = _docs["S03"].Id, UnidadDestinoId = fin, UsuarioDestinoId = U("jose.chaves"), Tipo = TipoDistribucion.Tramite, Asignacion = true, OrigenId = origen.Id,
            Instruccion = "Prepare la información tributaria requerida y un borrador de respuesta para mi firma.", FechaLimite = _hoy.AddDays(2),
            EnviadoPor = U("mariela.jimenez"),
        }, acuse.AddMinutes(20)));
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Producción documental ─────────────

    private async Task ProduccionAsync(CancellationToken ct)
    {
        var plantillas = await db.Plantillas.ToDictionaryAsync(p => p.Codigo, ct);
        if (!plantillas.ContainsKey("RESPUESTA_SOL"))
        {
            var nueva = new Plantilla
            {
                Codigo = "RESPUESTA_SOL", Nombre = "Respuesta a solicitud de información", TipoDocumental = "OFI", NivelAccesoSugerido = NivelesAcceso.Interno,
                Descripcion = "Respuesta formal a una solicitud de acceso a la información pública.", AsuntoSugerido = "Respuesta a su solicitud de información",
                Cuerpo = """
                    {{lugar}}, {{fecha}}

                    {{destinatario}}

                    Estimado(a) señor(a):

                    En atención a su solicitud de información, se le comunica lo siguiente:

                    [Detalle de la información entregada o del fundamento de la denegatoria.]

                    Atentamente,
                    """,
            };
            db.Plantillas.Add(nueva);
            plantillas[nueva.Codigo] = nueva;
        }
        // Plantillas «de formulario»: quien redacta elige el tipo documental, llena los datos y escribe solo el cuerpo.
        static string Campos(params CampoPlantilla[] c) => JsonSerializer.Serialize(c, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Plantilla[] formularios =
        [
            new()
            {
                Codigo = "OFICIO_FORM", Nombre = "Oficio con formulario", TipoDocumental = "OFI", SoloCuerpo = true, Predeterminada = true, RequiereFirma = true,
                Descripcion = "Llene los datos y escriba el cuerpo; se firma con firma digital y se envía con el PDF.",
                Campos = Campos(
                    new CampoPlantilla("referencia", "Referencia", "Texto", false, "Oficio o expediente al que responde."),
                    new CampoPlantilla("plazo_respuesta", "Plazo de respuesta", "Fecha", false)),
                Cuerpo = """
                    {{lugar}}, {{fecha}}

                    {{destinatario}}

                    **Asunto:** {{asunto}}

                    **Referencia:** {{referencia}}

                    Estimado(a) señor(a):

                    {{cuerpo}}

                    **Plazo de respuesta:** {{plazo_respuesta}}

                    Atentamente,
                    """,
            },
            new()
            {
                Codigo = "MEMORANDO_FORM", Nombre = "Memorando con formulario", TipoDocumental = "MEM", SoloCuerpo = true, Predeterminada = true, RequiereFirma = false,
                Descripcion = "Comunicación interna: datos, cuerpo y envío a las unidades.",
                Campos = Campos(
                    new CampoPlantilla("prioridad", "Prioridad", "Lista", true, Opciones: ["Normal", "Alta", "Urgente"]),
                    new CampoPlantilla("fecha_limite", "Atender a más tardar", "Fecha", false)),
                Cuerpo = """
                    PARA: {{destinatario}}
                    DE: {{de}}
                    FECHA: {{fecha}}
                    ASUNTO: {{asunto}}
                    PRIORIDAD: {{prioridad}}

                    {{cuerpo}}

                    **Atender a más tardar:** {{fecha_limite}}
                    """,
            },
        ];
        foreach (var f in formularios.Where(f => !plantillas.ContainsKey(f.Codigo)))
        {
            db.Plantillas.Add(f);
            plantillas[f.Codigo] = f;
        }
        await db.SaveChangesAsync(ct);
        Guid? Pl(string codigo) => plantillas.TryGetValue(codigo, out var p) ? p.Id : null;

        Borrador B(string titulo, string tipo, string plantilla, string autor, string? revisor, EstadoBorrador estado, int hace, string cuerpo, string? destinatario,
            string? expediente = null, string? observacion = null, string? firmante = null)
        {
            var a = _u[autor];
            var b = new Borrador
            {
                PlantillaId = Pl(plantilla), Titulo = titulo, TipoDocumental = tipo, Destinatario = destinatario, Asunto = titulo, Cuerpo = cuerpo,
                ExpedienteId = expediente is null ? null : _exp[expediente].Id, UnidadId = a.UnidadId, AreaProductoraId = _areas.Values.FirstOrDefault(x => x.UnidadId == a.UnidadId)?.Id,
                AutorId = a.Id, RevisorId = revisor is null ? null : U(revisor), FirmanteId = firmante is null ? null : U(firmante), Estado = estado, ObservacionRevision = observacion,
                Revision = estado == EstadoBorrador.Borrador ? 1 : 3,
            };
            if (estado is not EstadoBorrador.Borrador and not EstadoBorrador.Descartado) b.EnviadoEn = Hace(Math.Max(hace - 1, 0), 18);
            if (estado is EstadoBorrador.Devuelto or EstadoBorrador.Aprobado or EstadoBorrador.Emitido) b.RevisadoEn = Hace(Math.Max(hace - 2, 0), 20);
            db.Borradores.Add(Fecha(b, Hace(hace, 15)));
            return b;
        }

        B("Memorando sobre el cierre contable de diciembre", "MEM", "MEMORANDO", "jose.chaves", null, EstadoBorrador.Borrador, 1, """
            PARA: Personal de Finanzas
            DE: José Chaves Ulate, Finanzas
            FECHA: {{fecha}}

            Se recuerda el calendario de cierre contable de diciembre:

            - Registro de facturas hasta el día 20.
            - Conciliaciones bancarias hasta el día 27.
            """, "Personal de Finanzas");
        B("Oficio de respuesta a la Administración Tributaria", "OFI", "OFICIO", "jose.chaves", "mariela.jimenez", EstadoBorrador.EnRevision, 3, """
            San José, {{fecha}}

            Administración Tributaria (ficticia)

            Estimados señores:

            En atención al requerimiento recibido, se adjunta la información tributaria solicitada del período fiscal anterior.

            Sin otro particular, se despide atentamente,
            """, "Administración Tributaria (ficticia)");
        B("Informe de ejecución presupuestaria del III trimestre", "INF", "MEMORANDO", "jose.chaves", "mariela.jimenez", EstadoBorrador.Devuelto, 10, """
            **Resumen**

            La ejecución presupuestaria del tercer trimestre alcanzó el 71 % de lo programado.

            - Gasto corriente: 74 %.
            - Inversión: 52 %.
            """, "Gerencia General", "E09", "Agregar la comparación con el mismo trimestre del año anterior y las causas de la baja ejecución en inversión.");
        B("Circular sobre la transferencia anual de documentos", "MEM", "MEMORANDO", "daniel.quiros", "mariela.jimenez", EstadoBorrador.Aprobado, 6, """
            PARA: Jefaturas de todas las unidades
            DE: Daniel Quirós Arias, Archivo Central
            FECHA: {{fecha}}

            Se comunica el cronograma de transferencias del próximo año. Cada unidad debe preparar su lista de remisión con quince días de anticipación.

            - Las carpetas físicas se entregan foliadas y en cajas rotuladas.
            - Los expedientes electrónicos se transfieren desde el sistema.
            """, "Jefaturas de todas las unidades", firmante: "daniel.quiros");
        B("Invitación a la feria empresarial (descartado)", "OFI", "OFICIO", "valeria.soto", null, EstadoBorrador.Descartado, 11, "Borrador descartado: la invitación se respondió por correo.",
            "Cámara de Comercio (ficticia)");

        // Documentos emitidos y firmados (firma electrónica del sistema, si hay clave configurada).
        if (!firmas.Configurado)
            log.LogWarning("Modo demo: no hay clave de firma (Firma:Claves); los documentos emitidos de ejemplo quedan sin firma electrónica.");
        (string Titulo, string Tipo, string Plantilla, string Autor, string Revisor, string Firmante, int Hace, string Destinatario, string? Exp, string Cuerpo)[] emitidos =
        [
            ("Respuesta a la solicitud de ampliación del contrato de servicios", "OFI", "OFICIO", "valeria.soto", "daniel.quiros", "gabriela.urena", 45, "Inversiones Monteverde S.A.", "E03",
                "Estimados señores:\n\nEn atención a su solicitud, la empresa acepta ampliar el contrato de servicios por seis meses adicionales en las mismas condiciones.\n\nAtentamente,"),
            ("Lineamientos de cierre del período fiscal", "MEM", "MEMORANDO", "jose.chaves", "mariela.jimenez", "mariela.jimenez", 30, "Todas las unidades", "E09",
                "PARA: Todas las unidades\n\nSe comunican los lineamientos de cierre del período fiscal:\n\n- Liquidar las cajas chicas antes del día 15.\n- Enviar las facturas pendientes a Finanzas.\n\nAtentamente,"),
            ("Acta de la reunión de seguimiento del plan estratégico", "ACT", "ACTA", "gabriela.urena", "daniel.quiros", "gabriela.urena", 15, "Comité de Gerencia", "E15",
                "Se reúnen las jefaturas para dar seguimiento al plan estratégico.\n\n**Acuerdos**\n\n- Actualizar los indicadores del eje de servicio al cliente.\n- Presentar el segundo informe de evaluación en marzo."),
        ];
        foreach (var (titulo, tipo, plantilla, autor, revisor, firmanteU, hace, destinatario, exp, cuerpo) in emitidos)
        {
            var b = B(titulo, tipo, plantilla, autor, revisor, EstadoBorrador.Emitido, hace + 2, cuerpo, destinatario, exp, firmante: firmanteU == autor ? null : firmanteU);
            var firmante = _u[firmanteU];
            var fecha = Hace(hace, 19);
            var codigo = await CodigoAsync("documento", fecha, ct);
            var codigoVerif = firmas.Configurado ? await firmas.NuevoCodigoAsync(ct) : null;
            var pdf = Pdf(titulo, codigo, tipo, destinatario, titulo, cuerpo, fecha,
                codigoVerif is null ? [] : [new FirmaEnPdf(firmante.NombreCompleto, firmante.Cargo, "Firma", fecha, codigoVerif)]);
            var unidad = NombresUnidad.GetValueOrDefault(_un.Values.First(u => u.Id == firmante.UnidadId).Codigo);
            var doc = new Documento
            {
                Codigo = codigo, Titulo = titulo, Asunto = titulo, TipoDocumental = tipo, NivelAcceso = NivelesAcceso.Interno, Soporte = "ELE",
                Remitente = $"{firmante.NombreCompleto} ({unidad})", Destinatario = destinatario, FechaDocumento = DateOnly.FromDateTime(fecha.UtcDateTime),
                ExpedienteId = b.ExpedienteId, UnidadId = b.UnidadId, CreadoPor = b.AutorId, AreaProductoraId = b.AreaProductoraId,
                ProcesoProductorId = b.ExpedienteId is { } e ? _exp.Values.First(x => x.Id == e).ProcesoProductorId : null,
                Folio = b.ExpedienteId is { } ef ? await FolioAsync(ef, ct) : null,
            };
            db.Documentos.Add(Fecha(doc, fecha));
            var v = await GuardarVersionAsync(doc, 1, pdf, $"{codigo}.pdf", "application/pdf", firmante.Id, fecha, "Emitido y firmado", ct);
            if (codigoVerif is not null)
                db.Firmas.Add(Fecha(firmas.Firmar(new SolicitudFirma(doc, 1, v.HuellaSha256, firmante, "Firma", "Contraseña", null), codigoVerif, fecha), fecha));
            b.DocumentoId = doc.Id;
            b.Cuerpo = cuerpo;
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Digitalización ─────────────

    private async Task DigitalizacionAsync(CancellationToken ct)
    {
        async Task<ItemLote> Item(LoteDigitalizacion lote, int orden, string titulo, EstadoItemLote estado, int hace, string? obs = null, string? alertas = null)
        {
            var fecha = Hace(hace, 16);
            var contenido = Pdf(titulo, null, lote.TipoDocumental, null, "Imagen digitalizada", $"Imagen digitalizada de: {titulo}.\n\nDocumento ficticio generado para la demostración del sistema.", fecha);
            ArchivoGuardado g;
            await using (var flujo = new MemoryStream(contenido, writable: false)) g = await almacenamiento.GuardarAsync(flujo, lote.NivelAcceso, ct);
            var i = new ItemLote
            {
                LoteId = lote.Id, Orden = orden, Titulo = titulo, FechaDocumento = DateOnly.FromDateTime(fecha.UtcDateTime).AddDays(-400), NombreArchivo = $"escaneo-{orden:000}.pdf",
                TipoContenido = "application/pdf", Tamano = g.Cifrado.Tamano, HuellaSha256 = g.Cifrado.HuellaSha256, Proveedor = g.Proveedor, Ubicacion = g.Ubicacion,
                DekEnvuelta = g.Cifrado.DekEnvuelta, KekId = g.Cifrado.KekId, Paginas = 1, Estado = estado, Observacion = obs, Alertas = alertas,
            };
            lote.Items.Add(i);
            _fechas.Add((i, fecha));
            return i;
        }

        // Lote cerrado: los documentos quedaron registrados y foliados en el expediente de personal.
        var e10 = _exp["E10"];
        var cerrado = new LoteDigitalizacion
        {
            Codigo = await CodigoAsync("lote", Hace(80), ct), Descripcion = "Digitalización del expediente de personal de María Fernanda Solano Rojas", ExpedienteId = e10.Id,
            TipoDocumental = "INF", NivelAcceso = NivelesAcceso.Confidencial, Serie = "RRHH", UnidadId = e10.UnidadId, AreaProductoraId = e10.AreaProductoraId,
            Estado = EstadoLote.Cerrado, CreadoPor = U("daniel.quiros"), ControladoPor = U("sofia.campos"), CerradoEn = Hace(76),
        };
        db.Lotes.Add(Fecha(cerrado, Hace(80)));
        foreach (var (titulo, orden) in new[] { ("Título universitario", 1), ("Certificado de antecedentes", 2), ("Constancia de capacitación en servicio al cliente", 3) })
        {
            var item = await Item(cerrado, orden, titulo, EstadoItemLote.Registrado, 80);
            var fecha = Hace(76, 18);
            var doc = new Documento
            {
                Codigo = await CodigoAsync("documento", fecha, ct), Titulo = titulo, TipoDocumental = cerrado.TipoDocumental, NivelAcceso = cerrado.NivelAcceso, Soporte = "ELE",
                ExpedienteId = e10.Id, Folio = await FolioAsync(e10.Id, ct), Serie = cerrado.Serie, UnidadId = cerrado.UnidadId, AreaProductoraId = cerrado.AreaProductoraId,
                ProcesoProductorId = e10.ProcesoProductorId, CreadoPor = U("daniel.quiros"), FechaDocumento = item.FechaDocumento, Asunto = $"Digitalizado en el lote {cerrado.Codigo}.",
            };
            db.Documentos.Add(Fecha(doc, fecha));
            db.Versiones.Add(Fecha(new VersionDocumento
            {
                DocumentoId = doc.Id, Numero = 1, NombreArchivo = item.NombreArchivo, TipoContenido = item.TipoContenido, Tamano = item.Tamano, HuellaSha256 = item.HuellaSha256,
                Proveedor = item.Proveedor, Ubicacion = item.Ubicacion, DekEnvuelta = item.DekEnvuelta, KekId = item.KekId, Paginas = 1, CreadoPor = U("daniel.quiros"),
                Comentario = $"Digitalizado (lote {cerrado.Codigo})",
            }, fecha));
            item.DocumentoId = doc.Id;
        }

        // Lote en control de calidad, con ítems aprobados, rechazados y pendientes.
        var e08 = _exp["E08"];
        var control = new LoteDigitalizacion
        {
            Codigo = await CodigoAsync("lote", Hace(4), ct), Descripcion = "Facturas físicas recibidas en noviembre", ExpedienteId = e08.Id, TipoDocumental = "FAC",
            NivelAcceso = NivelesAcceso.Interno, Serie = "FINA.01", UnidadId = e08.UnidadId, AreaProductoraId = e08.AreaProductoraId, Estado = EstadoLote.EnControl,
            CreadoPor = U("daniel.quiros"),
        };
        db.Lotes.Add(Fecha(control, Hace(4)));
        await Item(control, 1, "Factura 00100001010000004720", EstadoItemLote.Aprobado, 4);
        await Item(control, 2, "Factura 00100001010000004733", EstadoItemLote.Rechazado, 4, "Imagen borrosa: volver a escanear a 300 ppp.", "Archivo muy liviano para la cantidad de páginas.");
        await Item(control, 3, "Factura 00100001010000004741", EstadoItemLote.Pendiente, 4);
        await Item(control, 4, "Nota de crédito 00300001010000000112", EstadoItemLote.Pendiente, 4);

        var abierto = new LoteDigitalizacion
        {
            Codigo = await CodigoAsync("lote", Hace(1), ct), Descripcion = "Correspondencia recibida en ventanilla", TipoDocumental = "OFI", NivelAcceso = NivelesAcceso.Interno,
            Serie = "CORR", UnidadId = _un["ARC"].Id, AreaProductoraId = _areas["ARC"].Id, Estado = EstadoLote.Abierto, CreadoPor = U("daniel.quiros"),
        };
        db.Lotes.Add(Fecha(abierto, Hace(1)));
        await Item(abierto, 1, "Carta de felicitación de un cliente", EstadoItemLote.Pendiente, 1);
        await Item(abierto, 2, "Invitación a capacitación externa", EstadoItemLote.Pendiente, 1);
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Transparencia ─────────────

    private static DateOnly Pascua(int anio)
    {
        int a = anio % 19, b = anio / 100, c = anio % 100, d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        var mes = (h + l - 7 * m + 114) / 31;
        var dia = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(anio, mes, dia);
    }

    private async Task TransparenciaAsync(CancellationToken ct)
    {
        // Días no hábiles: feriados de Costa Rica como ejemplo (anuales) y Semana Santa de cada año.
        var anio = _hoy.Year;
        var existentes = (await db.Feriados.Select(f => f.Fecha).ToListAsync(ct)).ToHashSet();
        var feriados = await db.Feriados.ToListAsync(ct);
        void F(DateOnly fecha, string nombre, bool anual)
        {
            if (!existentes.Add(fecha)) return;
            var f = new Feriado { Fecha = fecha, Nombre = nombre, Anual = anual };
            db.Feriados.Add(f);
            feriados.Add(f);
        }
        foreach (var (mes, dia, nombre) in new[] { (1, 1, "Año Nuevo"), (4, 11, "Día de Juan Santamaría"), (5, 1, "Día Internacional del Trabajo"),
                     (7, 25, "Anexión del Partido de Nicoya"), (8, 2, "Día de la Virgen de los Ángeles"), (8, 15, "Día de la Madre"),
                     (8, 31, "Día de la Persona Negra y la Cultura Afrocostarricense"), (9, 15, "Día de la Independencia"), (12, 1, "Día de la Abolición del Ejército"),
                     (12, 25, "Navidad") })
            F(new DateOnly(anio, mes, dia), nombre, true);
        foreach (var a in new[] { anio - 1, anio, anio + 1 })
        {
            var p = Pascua(a);
            F(p.AddDays(-3), $"Jueves Santo {a}", false);
            F(p.AddDays(-2), $"Viernes Santo {a}", false);
        }
        F(new DateOnly(anio, 12, 24), $"Asueto de Nochebuena {anio} (ejemplo)", false);
        await db.SaveChangesAsync(ct);

        var plazoInfo = await parametros.EnteroAsync(ClavesParametro.SolicitudesPlazoInformacion, 10, ct);
        var plazoPeticion = await parametros.EnteroAsync(ClavesParametro.SolicitudesPlazoPeticion, 10, ct);
        var plazoDatos = await parametros.EnteroAsync(ClavesParametro.SolicitudesPlazoDatos, 5, ct);
        int Plazo(TipoSolicitud t) => t switch { TipoSolicitud.InformacionPublica => plazoInfo, TipoSolicitud.Peticion => plazoPeticion, _ => plazoDatos };
        // Fecha de recepción para que a hoy le queden «restantes» días hábiles (negativo = vencida).
        DateOnly RecibidaPara(TipoSolicitud t, int restantes)
        {
            for (var d = _hoy; d > _hoy.AddDays(-120); d = d.AddDays(-1))
                if (CalendarioHabil.EsHabil(d, feriados) && CalendarioHabil.Restantes(_hoy, CalendarioHabil.Sumar(d, Plazo(t), feriados), feriados) <= restantes) return d;
            return _hoy.AddDays(-30);
        }

        // Versión pública del informe de adjudicación (datos personales tachados).
        var origen = _docs["E05.1"];
        var fechaVpu = Hace(22, 17);
        var vpuPdf = VersionPublicaPdf(origen.Codigo, fechaVpu);
        var vpu = new Documento
        {
            Codigo = await CodigoAsync("documento", fechaVpu, ct), Titulo = $"Versión pública · {origen.Titulo}", TipoDocumental = "VPU", NivelAcceso = NivelesAcceso.Publico,
            Soporte = "ELE", Asunto = $"Versión pública de {origen.Codigo} (versión 1) con 3 zona(s) tachada(s).", FechaDocumento = DateOnly.FromDateTime(fechaVpu.UtcDateTime),
            Serie = "CONT", UnidadId = origen.UnidadId, AreaProductoraId = origen.AreaProductoraId, ProcesoProductorId = origen.ProcesoProductorId, CreadoPor = U("valeria.soto"),
            DocumentoOrigenId = origen.Id, VersionOrigen = 1, MarcasTachado = 3,
            FundamentoTachado = "Datos personales de terceros (identificación, teléfono y correo) protegidos por la ley de protección de datos personales.",
        };
        db.Documentos.Add(Fecha(vpu, fechaVpu));
        var versionVpu = await GuardarVersionAsync(vpu, 1, vpuPdf, $"{vpu.Codigo}-version-publica.pdf", "application/pdf", U("valeria.soto"), fechaVpu, "Versión pública con datos tachados", ct);

        (TipoSolicitud Tipo, string Nombre, string Asunto, string Detalle, EstadoSolicitud Estado, int Restantes, string Canal, ResultadoSolicitud? Resultado, string? Respuesta,
            string? Fundamento, int Prorroga, string? Unidad, string? Asignado)[] lista =
        [
            (TipoSolicitud.InformacionPublica, "Marco Antonio Brenes Calderón", "Monto anual de la publicidad contratada",
                "Solicito el monto total pagado por publicidad en los últimos dos años, desglosado por medio.", EstadoSolicitud.Recibida, 8, "POR", null, null, null, 0, null, null),
            (TipoSolicitud.InformacionPublica, "Asociación de Consumidores (ficticia)", "Cantidad de quejas recibidas por trimestre",
                "Requerimos la estadística de quejas y reclamos por trimestre del año en curso.", EstadoSolicitud.EnTramite, 1, "COR", null, null, null, 0, "SCL", "paola.herrera"),
            (TipoSolicitud.Peticion, "Rosa Elena Quirós Mata", "Revisión de un cobro en su cuenta",
                "Pido que se revise un cobro que considero indebido en mi cuenta de cliente.", EstadoSolicitud.EnTramite, -3, "VEN", null, null, null, 0, "FIN", "jose.chaves"),
            (TipoSolicitud.InformacionPublica, "Diario Digital La Voz (ficticio)", "Contratos de servicios de limpieza vigentes",
                "Solicito copia del informe de adjudicación del contrato de limpieza vigente.", EstadoSolicitud.Atendida, -15, "COR", ResultadoSolicitud.Parcial,
                "Se entrega la versión pública del informe de adjudicación.", "Se tacharon datos personales de terceros (identificación, teléfono y correo).", 0, "LEG", "valeria.soto"),
            (TipoSolicitud.InformacionPublica, "Cámara de Proveedores (ficticia)", "Plazos promedio de pago a proveedores",
                "Solicitamos el plazo promedio de pago a proveedores durante el último año.", EstadoSolicitud.EnTramite, 4, "POR", null, null, null, 5, "FIN", "mariela.jimenez"),
            (TipoSolicitud.AccesoDatos, "Luis Fernando Arce Solís", "Acceso a sus datos personales como cliente",
                "Solicito conocer qué datos personales míos conserva la empresa y con qué fin.", EstadoSolicitud.Atendida, -20, "VEN", ResultadoSolicitud.Concedida,
                "Se entregó el detalle de los datos registrados y su finalidad.", null, 0, "SCL", "valeria.soto"),
            (TipoSolicitud.Peticion, "Grupo Vecinal El Carmen (ficticio)", "Instalación de un punto de atención en el cantón",
                "Pedimos valorar la apertura de un punto de atención presencial en nuestro cantón.", EstadoSolicitud.Rechazada, -30, "COR", ResultadoSolicitud.Inadmisible,
                "La petición no corresponde a las competencias de la empresa en la zona indicada.", "Fuera del ámbito de servicios de la empresa.", 0, "GG", "valeria.soto"),
            (TipoSolicitud.Rectificacion, "Carolina Vargas Rojas", "Corrección del correo electrónico registrado",
                "Solicito corregir mi correo electrónico en la base de clientes.", EstadoSolicitud.Desistida, -40, "COR", null,
                "La persona desistió: actualizó el dato por el portal de clientes.", null, 0, "SCL", null),
            (TipoSolicitud.Cancelacion, "Jorge Luis Sánchez Mora", "Eliminación de sus datos de la lista de mercadeo",
                "Solicito que eliminen mis datos de las listas de mercadeo.", EstadoSolicitud.EnTramite, 2, "POR", null, null, null, 0, "SCL", "paola.herrera"),
            (TipoSolicitud.InformacionPublica, "Municipalidad de Cartago", "Detalle de transferencias a la Municipalidad de Cartago",
                "Solicito el detalle de las transferencias giradas a la Municipalidad de Cartago en el último año, para la liquidación presupuestaria.", EstadoSolicitud.Atendida, -10, "POR",
                ResultadoSolicitud.Concedida, "Se entregó el detalle de transferencias; los expedientes de presupuesto quedan disponibles en el portal con el permiso otorgado.", null, 0, "FIN", "mariela.jimenez"),
        ];
        var n = 0;
        foreach (var (tipo, nombre, asunto, detalle, estado, restantes, canal, resultado, respuesta, fundamento, prorroga, unidad, asignado) in lista)
        {
            n++;
            var recibida = RecibidaPara(tipo, restantes - prorroga);
            var recibidaEn = new DateTimeOffset(recibida.ToDateTime(new TimeOnly(15, 30 + n)), TimeSpan.Zero);
            var vence = CalendarioHabil.Sumar(recibida, Plazo(tipo), feriados);
            var s = new SolicitudInformacion
            {
                Codigo = await CodigoAsync("solicitud", recibidaEn, ct), Tipo = tipo, SolicitanteNombre = nombre, Asunto = asunto, Detalle = detalle, RecibidaEn = recibidaEn,
                SolicitanteIdentificacion = $"1-{1000 + n * 37:0000}-{2000 + n * 53:0000}", SolicitanteCorreo = $"solicitante{n}@correo.example",
                SolicitanteTelefono = $"8{n}00-00{n:00}", MedioNotificacion = $"Correo electrónico: solicitante{n}@correo.example", Canal = canal,
                UnidadId = unidad is null ? null : _un[unidad].Id, AsignadaA = asignado is null ? null : U(asignado), Estado = estado, PlazoDias = Plazo(tipo),
                Vence = prorroga > 0 ? CalendarioHabil.Sumar(vence, prorroga, feriados) : vence, ProrrogaDias = prorroga, Resultado = resultado, Respuesta = respuesta,
                Fundamento = fundamento, CreadoPor = U("valeria.soto"),
                MotivoProrroga = prorroga > 0 ? "La información debe consolidarse de varios sistemas contables; se comunicó a la persona antes del vencimiento." : null,
            };
            if (estado is EstadoSolicitud.Atendida or EstadoSolicitud.Rechazada or EstadoSolicitud.Desistida)
            {
                var resp = CalendarioHabil.Sumar(recibida, Math.Max(Plazo(tipo) - 2, 1), feriados);
                s.RespondidaEn = new DateTimeOffset(resp.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero);
                s.RespondidaPor = U("valeria.soto");
            }
            if (n == 4)
            {
                s.DocumentoEntradaId = _docs["S12"].Id;
                s.Documentos.Add(new SolicitudDocumento { SolicitudId = s.Id, DocumentoId = vpu.Id, AgregadoEn = fechaVpu });
            }
            if (n == 6) s.DocumentoEntradaId = _docs["S13"].Id;
            db.Solicitudes.Add(Fecha(s, recibidaEn));
        }
        await db.SaveChangesAsync(ct);
        await PortalCiudadanoAsync(vpu, versionVpu, Plazo(TipoSolicitud.Peticion), feriados, ct);
    }

    /// <summary>
    /// Liga las solicitudes de la historia a las cuentas del portal (el portal las muestra en «Mis trámites»), agrega una
    /// solicitud con prevención por subsanar y una notificación formal en el buzón de la periodista.
    /// </summary>
    private async Task PortalCiudadanoAsync(Documento vpu, VersionDocumento versionVpu, int plazoPeticion, IReadOnlyCollection<Feriado> feriados, CancellationToken ct)
    {
        var correos = Ciudadanos.Select(c => c.Correo).ToList();
        var cuentas = await db.CuentasCiudadanas.Where(c => correos.Contains(c.Correo)).ToDictionaryAsync(c => c.Correo, ct);
        var porNombre = Ciudadanos.ToDictionary(c => c.Solicitante);
        foreach (var s in db.Solicitudes.Local.Where(s => s.CuentaCiudadanaId is null && porNombre.ContainsKey(s.SolicitanteNombre)).ToList())
        {
            var d = porNombre[s.SolicitanteNombre];
            var c = cuentas[d.Correo];
            s.CuentaCiudadanaId = c.Id;
            s.SolicitanteNombre = d.Nombre;
            s.SolicitanteIdentificacion = d.Identificacion;
            s.SolicitanteCorreo = d.Correo;
            s.SolicitanteTelefono = d.Telefono;
            s.MedioNotificacion = $"Correo electrónico: {d.Correo}";
            s.Canal = "Portal ciudadano";
        }

        var rosa = Ciudadanos.First(c => c.Correo.StartsWith("rosa.", StringComparison.Ordinal));
        var recibida = _hoy.AddDays(-12);
        while (!CalendarioHabil.EsHabil(recibida, feriados)) recibida = recibida.AddDays(-1);
        var recibidaEn = new DateTimeOffset(recibida.ToDateTime(new TimeOnly(16, 10)), TimeSpan.Zero);
        var prevenida = new SolicitudInformacion
        {
            Codigo = await CodigoAsync("solicitud", recibidaEn, ct), Tipo = TipoSolicitud.Peticion, SolicitanteNombre = rosa.Nombre, SolicitanteIdentificacion = rosa.Identificacion,
            SolicitanteCorreo = rosa.Correo, SolicitanteTelefono = rosa.Telefono, MedioNotificacion = $"Correo electrónico: {rosa.Correo}", Canal = "Portal ciudadano",
            Asunto = "Constancia de pagos realizados en el último año", Detalle = "Solicito una constancia de los pagos que he realizado durante el último año.",
            RecibidaEn = recibidaEn, UnidadId = _un["FIN"].Id, AsignadaA = U("jose.chaves"), Estado = EstadoSolicitud.Prevenida, PlazoDias = plazoPeticion,
            Vence = CalendarioHabil.Sumar(recibida, plazoPeticion, feriados), CreadoPor = U("valeria.soto"), CuentaCiudadanaId = cuentas[rosa.Correo].Id,
            Prevencion = "Indique el número de cliente o de contrato al que corresponden los pagos, para emitir la constancia correcta.",
            PrevenidaEn = Hace(3, 14), SubsanarAntes = CalendarioHabil.Sumar(_hoy, 5, feriados),
        };
        db.Solicitudes.Add(Fecha(prevenida, recibidaEn));

        var paula = Ciudadanos.First(c => c.Correo.StartsWith("paula.", StringComparison.Ordinal));
        var enviada = Hace(14, 16);
        db.NotificacionesFormales.Add(new NotificacionFormal
        {
            Codigo = await CodigoAsync("notificacion", enviada, ct), DocumentoId = vpu.Id, Version = versionVpu.Numero, HuellaDocumento = versionVpu.HuellaSha256.ToLowerInvariant(),
            Destinatario = paula.Nombre, Correo = paula.Correo, EnviadaEn = enviada, AbiertaEn = enviada.AddHours(3), Aperturas = 1,
            Mensaje = "Se le notifica la versión pública del informe de adjudicación que pidió en su solicitud de información.",
            TenidaPorNotificadaEl = DateOnly.FromDateTime(enviada.UtcDateTime).AddDays(1),
            HuellaToken = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Guid.NewGuid().ToByteArray())), CreadoPor = U("valeria.soto"),
        });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>PDF de la versión pública: el texto del informe con los datos personales cubiertos por marcas negras.</summary>
    private byte[] VersionPublicaPdf(string origen, DateTimeOffset fecha)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var color = Color.FromHex(_color is { Length: 7 } c && c[0] == '#' ? c : "#1e4fd8");
        return Document.Create(doc => doc.Page(p =>
        {
            p.Size(PageSizes.Letter);
            p.Margin(2.2f, Unit.Centimetre);
            p.DefaultTextStyle(t => t.FontSize(10.5f).LineHeight(1.35f).FontColor("#1f2937"));
            p.Header().PaddingBottom(12).Column(col =>
            {
                col.Item().Text(_empresa).FontSize(14).Bold().FontColor(color);
                col.Item().Text($"VERSIÓN PÚBLICA de {origen} · {fecha:dd/MM/yyyy}").FontSize(9).SemiBold().FontColor("#6b7280");
                col.Item().PaddingTop(6).LineHorizontal(1.5f).LineColor(color);
            });
            p.Content().Column(col =>
            {
                col.Spacing(6);
                col.Item().Text("Informe técnico de adjudicación").FontSize(13).Bold();
                col.Item().Text("Se analizaron tres ofertas para el servicio de limpieza de las oficinas centrales.");
                col.Item().Text("Datos de la oferta recomendada").Bold();
                col.Item().Text("- Empresa: Servicios Brillo Total S.A.");
                void Tachado(string etiqueta, float ancho) => col.Item().Row(r =>
                {
                    r.AutoItem().Text(etiqueta);
                    r.ConstantItem(ancho).PaddingLeft(4).Height(12).Background("#000000");
                });
                Tachado("- Representante legal:", 220);
                Tachado("- Teléfono de contacto:", 90);
                Tachado("- Correo:", 180);
                col.Item().Text("Recomendación").Bold();
                col.Item().Text("Se recomienda adjudicar a la oferta que obtuvo el mayor puntaje (92 de 100) y cumple todos los requisitos de admisibilidad.");
                col.Item().PaddingTop(10).Text("Fundamento del tachado: datos personales de terceros protegidos por la ley de protección de datos personales.")
                    .FontSize(9).Italic().FontColor("#6b7280");
            });
            p.Footer().AlignCenter().Text("Documento ficticio generado para la demostración del sistema.").FontSize(8).FontColor("#9ca3af");
        })).GeneratePdf();
    }

    // ───────────── Avisos ─────────────

    /// <summary>Vistas guardadas del explorador de la unidad: dos compartidas por la jefatura de Finanzas y una personal.</summary>
    private void VistasExplorador()
    {
        static string Def(string ambito, string condiciones, string orden = "recientes", string vista = "archivo")
            => $$"""{"ambito":"{{ambito}}","vista":"{{vista}}","carpeta":null,"combinar":"todas","condiciones":{{condiciones}},"texto":"","orden":"{{orden}}"}""";
        db.VistasGuardadas.AddRange(
            new VistaGuardada { UsuarioId = U("mariela.jimenez"), UnidadId = _un["FIN"].Id, Compartida = true, Nombre = "Correspondencia recibida este año",
                Descripcion = "Lo que otras unidades y entes externos dirigieron a Finanzas en el año.",
                Definicion = Def("recibidos", """[{"campo":"correspondencia","operador":"es","valor":"si"},{"campo":"registrado","operador":"este_anio"}]""") },
            new VistaGuardada { UsuarioId = U("mariela.jimenez"), UnidadId = _un["FIN"].Id, Compartida = true, Nombre = "Confidenciales y restringidos de Finanzas",
                Definicion = Def("unidad", """[{"campo":"nivel","operador":"uno_de","valores":["CON","RES"]}]""") },
            new VistaGuardada { UsuarioId = U("silvia.navarro"), UnidadId = _un["FIN"].Id, Nombre = "Pendientes de completar",
                Descripcion = "Documentos de la unidad a los que les falta algún dato obligatorio.",
                Definicion = Def("unidad", """[{"campo":"completos","operador":"es","valor":"no"}]""", "antiguos") });
    }

    private async Task NotificacionesAsync(CancellationToken ct)
    {
        (string Usuario, string Tipo, string Titulo, string Mensaje, string Enlace, int Hace, bool Leida)[] lista =
        [
            ("jose.chaves", "distribucion.recibida", "Documento para trámite: " + _docs["S02"].Codigo, "Emitir la constancia solicitada por el proveedor.", "/bandeja", 6, false),
            ("jose.chaves", "borrador.devuelto", "Borrador devuelto con observaciones", "Informe de ejecución presupuestaria del III trimestre.", "/redactar", 8, false),
            ("jose.chaves", "prestamo.vencido", "Préstamo físico vencido", "Devuelva la carpeta de correspondencia con proveedores 2023.", "/prestamos", 2, false),
            ("mariela.jimenez", "borrador.revision", "Borrador por revisar", "Oficio de respuesta a la Administración Tributaria.", "/redactar", 3, false),
            ("mariela.jimenez", "borrador.revision", "Borrador por revisar", "Circular sobre la transferencia anual de documentos.", "/redactar", 8, true),
            ("mariela.jimenez", "solicitud.asignada", "Solicitud de información asignada", "Plazos promedio de pago a proveedores (con prórroga).", "/solicitudes", 12, true),
            ("daniel.quiros", "borrador.aprobado", "Borrador aprobado: listo para firmar", "Circular sobre la transferencia anual de documentos.", "/redactar", 4, false),
            ("daniel.quiros", "lote.control", "Lote en control de calidad", "Facturas físicas recibidas en noviembre.", "/digitalizacion", 4, false),
            ("sofia.campos", "prestamo.solicitado", "Préstamo físico por aprobar", "Correspondencia con clientes corporativos 2023.", "/prestamos", 2, false),
            ("sofia.campos", "acta.aprobada", "Acta aprobada en sesión", "La conservación del recurso de amparo 2018 está lista para ejecutarse.", "/retencion", 125, true),
            ("ricardo.alfaro", "comite.convocatoria", "Convocatoria a sesión del comité", "Sesión ordinaria con un acta y una propuesta de plazos en agenda.", "/comite", 6, false),
            ("ricardo.alfaro", "acta.propuesta", "Acta por aprobar", "Transferencia de correspondencia 2024.", "/retencion", 8, true),
            ("valeria.soto", "solicitud.por_vencer", "Solicitud por vencer", "Cantidad de quejas recibidas por trimestre.", "/solicitudes", 1, false),
            ("valeria.soto", "solicitud.vencida", "Solicitud vencida", "Revisión de un cobro en su cuenta.", "/solicitudes", 0, false),
            ("lucia.mora", "prestamo.aprobado", "Préstamo digital aprobado", "Liquidación presupuestaria 2025, por 7 días.", "/prestamos", 3, false),
            ("lucia.mora", "acceso.otorgado", "Acceso otorgado a un expediente", "Expediente de personal de María Fernanda Solano Rojas (30 días).", "/expedientes", 5, true),
            ("carlos.vargas", "seguridad.aviso", "Revisión trimestral de accesos", "Revise las cuentas inactivas y los roles con permisos críticos.", "/usuarios", 7, false),
            ("ana.rojas", "sistema.aviso", "Bienvenida a la demostración", "Esta instancia se reinicia periódicamente; los cambios no se conservan.", "/inicio", 0, false),
        ];
        foreach (var (usuario, tipo, titulo, mensaje, enlace, hace, leida) in lista)
        {
            var fecha = Hace(hace, 14 + hace % 6);
            db.Notificaciones.Add(Fecha(new Notificacion
            {
                UsuarioId = U(usuario), Tipo = tipo, Titulo = titulo, Mensaje = mensaje, Enlace = enlace, Leida = leida, LeidaEn = leida ? fecha.AddHours(1) : null,
            }, fecha));
        }
        await db.SaveChangesAsync(ct);
    }

    // ───────────── Control de acuerdos ─────────────

    /// <summary>Junta Directiva con su Secretaría, tres sesiones y acuerdos en cada estado del ciclo (vencido, por vencer, en validación, cumplido…).</summary>
    private async Task AcuerdosAsync(CancellationToken ct)
    {
        var temas = new Dictionary<string, TemaAcuerdo>();
        foreach (var t in new[] { "Finanzas y presupuesto", "Infraestructura", "Talento humano", "Tecnología", "Gestión documental", "Servicio al cliente" })
            db.TemasAcuerdo.Add(temas[t] = new TemaAcuerdo { Nombre = t });
        var jd = new OrganoColegiado
        {
            Codigo = "JD", Nombre = "Junta Directiva", Descripcion = "Órgano superior de dirección. Sesiona los martes.", UnidadSecretariaId = _un["GG"].Id,
            PlazoDiasDefecto = 10, DiasEscalamiento = 3, PublicarEnPortal = true,
        };
        var cg = new OrganoColegiado { Codigo = "CG", Nombre = "Comité Gerencial", Descripcion = "Coordinación de las jefaturas.", UnidadSecretariaId = _un["GG"].Id, PlazoDiasDefecto = 15, DiasEscalamiento = 0,
            FirmezaAlFirmarActa = true };
        db.OrganosColegiados.AddRange(jd, cg);
        foreach (var (u, rol) in new[] { ("daniel.quiros", RolOrgano.Secretaria), ("gabriela.urena", RolOrgano.Presidencia), ("ricardo.alfaro", RolOrgano.Miembro),
                     ("mariela.jimenez", RolOrgano.Miembro), ("esteban.murillo", RolOrgano.Miembro), ("lucia.mora", RolOrgano.Auditoria) })
            db.MiembrosOrgano.Add(new MiembroOrgano { OrganoId = jd.Id, UsuarioId = U(u), Rol = rol });
        db.MiembrosOrgano.Add(new MiembroOrgano { OrganoId = cg.Id, UsuarioId = U("daniel.quiros"), Rol = RolOrgano.Secretaria });
        db.MiembrosOrgano.Add(new MiembroOrgano { OrganoId = cg.Id, UsuarioId = U("gabriela.urena"), Rol = RolOrgano.Presidencia });
        var anio = _hoy.Year;
        var s40 = new SesionOrgano { OrganoId = jd.Id, Numero = $"40-{anio}", Tipo = TipoSesionOrgano.Ordinaria, Fecha = _hoy.AddDays(-42), ActaAprobada = true, ActaAprobadaEn = Hace(35) };
        var s41 = new SesionOrgano { OrganoId = jd.Id, Numero = $"41-{anio}", Tipo = TipoSesionOrgano.Ordinaria, Fecha = _hoy.AddDays(-28), ActaAprobada = true, ActaAprobadaEn = Hace(21) };
        var s42 = new SesionOrgano { OrganoId = jd.Id, Numero = $"42-{anio}", Tipo = TipoSesionOrgano.Extraordinaria, Fecha = _hoy.AddDays(-3) };
        s40.AprobadaEnSesionId = s41.Id;
        // Próxima sesión: la Secretaría prepara con el sistema los puntos de seguimiento para su orden del día.
        var s43 = new SesionOrgano { OrganoId = jd.Id, Numero = $"43-{anio}", Tipo = TipoSesionOrgano.Ordinaria, Fecha = _hoy.AddDays(2), Estado = EstadoSesionOrgano.Programada,
            HoraConvocada = new TimeOnly(16, 0), Lugar = "Sala de sesiones de la Junta Directiva" };
        db.SesionesOrgano.AddRange(s40, s41, s42, s43);

        Acuerdo A(SesionOrgano s, string art, string titulo, string texto, TipoAcuerdo tipo, string tema, EstadoAcuerdo estado, string? responsable, int? comunicadoHace,
            int? venceEn, int avance = 0, string nivel = NivelesAcceso.Interno, AprobacionAcuerdo ap = AprobacionAcuerdo.Ordinaria, int recordatorios = 0)
        {
            var firme = estado != EstadoAcuerdo.PendienteFirmeza;
            var a = new Acuerdo
            {
                Numero = $"JD-{art}-{s.Numero.Split('-')[0]}-{s.Fecha.Year}", OrganoId = jd.Id, SesionId = s.Id, Articulo = art, Titulo = titulo, Texto = texto, Tipo = tipo,
                TemaId = temas[tema].Id, VotosFavor = 5, VotosContra = 0, Aprobacion = ap, Firme = firme, FirmeEn = firme ? Hace(comunicadoHace ?? 20) : null, Estado = estado,
                Avance = avance, PlazoTipo = venceEn is null ? PlazoAcuerdo.SinPlazo : PlazoAcuerdo.DiasHabiles, PlazoDias = venceEn is null ? null : 10,
                VenceEn = venceEn is { } v ? _hoy.AddDays(v) : null, VenceOriginal = venceEn is { } v2 ? _hoy.AddDays(v2) : null,
                ComunicadoEn = comunicadoHace is { } c ? Hace(c) : null, NivelAcceso = nivel, Recordatorios = recordatorios, CreadoPorId = U("daniel.quiros"),
            };
            db.Acuerdos.Add(a);
            if (responsable is not null)
                db.AsignacionesAcuerdo.Add(new AsignacionAcuerdo
                {
                    AcuerdoId = a.Id, UsuarioId = U(responsable), UnidadId = _u[responsable].UnidadId, Principal = true,
                    NotificadoEn = a.ComunicadoEn, AcuseEn = comunicadoHace is { } c2 && c2 > 2 ? Hace(c2 - 1) : null,
                });
            return a;
        }

        var vencido = A(s40, "5", "Plan de reducción de cuentas por cobrar", "Se acuerda instruir a Finanzas para que presente un plan de reducción de las cuentas por cobrar mayores a 90 días, con metas trimestrales.",
            TipoAcuerdo.Ejecucion, "Finanzas y presupuesto", EstadoAcuerdo.EnProceso, "jose.chaves", 34, -6, 40, recordatorios: 1);
        db.AvancesAcuerdo.Add(new AvanceAcuerdo { AcuerdoId = vencido.Id, UsuarioId = U("jose.chaves"), Porcentaje = 40, Comentario = "Se depuró la cartera y se clasificaron los saldos por antigüedad.", Tipo = TipoAvance.Avance });
        db.RecordatoriosAcuerdo.Add(new RecordatorioAcuerdo { AcuerdoId = vencido.Id, EnviadoPorId = U("daniel.quiros"), DestinatarioId = U("jose.chaves"), Mensaje = "Le recordamos que el plan vence esta semana.", Tipo = TipoRecordatorio.Manual });
        A(s40, "7", "Reparación del techo de la bodega central", "Se acuerda autorizar a Operaciones la contratación de la reparación del techo de la bodega central antes de la temporada lluviosa.",
            TipoAcuerdo.Ejecucion, "Infraestructura", EstadoAcuerdo.EnProceso, "esteban.murillo", 34, -2, 70, NivelesAcceso.Publico);
        var validar = A(s41, "3", "Política de teletrabajo actualizada", "Se acuerda encargar a Talento Humano la actualización de la política de teletrabajo conforme a la reforma legal vigente.",
            TipoAcuerdo.Ejecucion, "Talento humano", EstadoAcuerdo.EnValidacion, "andrea.salas", 20, 4, 100);
        db.AvancesAcuerdo.Add(new AvanceAcuerdo { AcuerdoId = validar.Id, UsuarioId = U("andrea.salas"), Porcentaje = 100, Comentario = "Se adjunta la política actualizada y revisada por Legal.", Tipo = TipoAvance.Finalizacion });
        var correo = A(s41, "4", "Migración del correo institucional", "Se acuerda que Tecnologías de Información migre el correo institucional a la nube con doble factor obligatorio.",
            TipoAcuerdo.Ejecucion, "Tecnología", EstadoAcuerdo.EnProceso, "ana.rojas", 20, 3, 60);
        // Error material corregido: la transcripción decía «opcional» y el acta aprobada dice «obligatorio».
        correo.Version = 2;
        db.VersionesAcuerdo.Add(new VersionAcuerdo
        {
            AcuerdoId = correo.Id, Version = 1, Titulo = correo.Titulo,
            Texto = "Se acuerda que Tecnologías de Información migre el correo institucional a la nube con doble factor opcional.",
            Justificacion = "El acta aprobada dice «doble factor obligatorio»; al transcribir se escribió «opcional». Lo advirtió la Presidencia.", CorregidoPorId = U("daniel.quiros"),
        });
        var periodico = A(s41, "6", "Transferencia anual al archivo central", "Se acuerda que cada unidad transfiera al archivo central los expedientes cerrados según el calendario de transferencias, e informe mensualmente.",
            TipoAcuerdo.SeguimientoPeriodico, "Gestión documental", EstadoAcuerdo.EnProceso, "jose.chaves", 40, 20, 25, nivel: NivelesAcceso.Publico);
        // Seguimiento periódico: informe mensual durante cuatro meses; el primero ya se aceptó.
        periodico.Periodicidad = Periodicidad.Mensual;
        periodico.FinPeriodicidad = _hoy.AddDays(80);
        periodico.PlazoTipo = PlazoAcuerdo.FechaFija;
        periodico.FechaFija = periodico.FinPeriodicidad;
        periodico.VenceOriginal = periodico.FinPeriodicidad;
        db.InformesPeriodicos.Add(new InformePeriodico
        {
            AcuerdoId = periodico.Id, Numero = 1, Vence = _hoy.AddDays(-10), Estado = EstadoInforme.Aceptado, PresentadoPorId = U("jose.chaves"), PresentadoEn = Hace(12),
            Comentario = "Transfirieron Finanzas y Talento Humano (38 cajas). Operaciones lo hará la próxima semana.", RevisadoPorId = U("daniel.quiros"), RevisadoEn = Hace(9),
        });
        for (var i = 2; i <= 4; i++)
            db.InformesPeriodicos.Add(new InformePeriodico { AcuerdoId = periodico.Id, Numero = i, Vence = _hoy.AddDays(20 + (i - 2) * 30) });
        var cumplido = A(s40, "2", "Informe de satisfacción del cliente", "Se acuerda solicitar a Servicio al Cliente el informe de satisfacción del segundo semestre.",
            TipoAcuerdo.Ejecucion, "Servicio al cliente", EstadoAcuerdo.Cumplido, "paola.herrera", 34, -10, 100, NivelesAcceso.Publico);
        cumplido.CumplidoEn = Hace(17);
        db.ValidacionesAcuerdo.Add(new ValidacionAcuerdo { AcuerdoId = cumplido.Id, Resultado = ResultadoValidacion.Aprobado, UsuarioId = U("daniel.quiros") });
        A(s40, "1", "Lectura de correspondencia", "Se toma nota de la correspondencia recibida en la semana.", TipoAcuerdo.Informativo, "Gestión documental", EstadoAcuerdo.Archivado, null, null, null,
            nivel: NivelesAcceso.Publico);
        var suspendido = A(s41, "9", "Venta del lote de la sede norte", "Se acuerda autorizar a la Gerencia General el inicio del proceso de venta del lote de la sede norte, previo avalúo.",
            TipoAcuerdo.Ejecucion, "Finanzas y presupuesto", EstadoAcuerdo.Suspendido, "mariela.jimenez", 20, 9, 10, NivelesAcceso.Publico);
        suspendido.SuspendidoEn = Hace(2);
        suspendido.MotivoSuspension = "Suspendido por la Junta Directiva mientras se resuelve el recurso de revisión presentado contra el avalúo.";
        suspendido.EstadoAntesDeSuspender = EstadoAcuerdo.EnProceso;
        suspendido.DiasRestantesAlSuspender = 7;
        db.RecursosAcuerdo.Add(new RecursoAcuerdo
        {
            AcuerdoId = suspendido.Id, Tipo = TipoRecurso.Revision, Fecha = _hoy.AddDays(-2), Recurrente = "Ricardo Alfaro Céspedes (directivo)",
            Detalle = "Objeta el avalúo por no considerar la plusvalía de la zona.", SuspendeEjecucion = true, SuspendioAcuerdo = true, RegistradoPorId = U("daniel.quiros"),
        });
        A(s41, "8", "Investigación preliminar de un reclamo", "Se acuerda trasladar a Asesoría Legal el reclamo administrativo presentado por un proveedor, para su análisis confidencial.",
            TipoAcuerdo.Ejecucion, "Finanzas y presupuesto", EstadoAcuerdo.EnProceso, "ricardo.alfaro", 20, 8, 20, NivelesAcceso.Confidencial);
        A(s42, "2", "Presupuesto extraordinario 1-" + anio, "Se acuerda que Finanzas prepare el presupuesto extraordinario para atender el aumento del tipo de cambio.",
            TipoAcuerdo.Ejecucion, "Finanzas y presupuesto", EstadoAcuerdo.PendienteFirmeza, "mariela.jimenez", null, null);
        A(s42, "3", "Compra de equipo de digitalización", "Se acuerda autorizar la compra de dos escáneres de alto volumen para el archivo central. Acuerdo definitivamente aprobado.",
            TipoAcuerdo.Ejecucion, "Gestión documental", EstadoAcuerdo.PorIniciar, "daniel.quiros", 2, 8, nivel: NivelesAcceso.Publico, ap: AprobacionAcuerdo.Definitiva);
        await db.SaveChangesAsync(ct);
    }
}
