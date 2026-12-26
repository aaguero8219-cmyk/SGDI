namespace Sgdi.Dominio.Parametrizacion;

/// <summary>
/// Catálogos que alimentan las listas de la interfaz. Todos se mantienen en Parametrización › Catálogos.
/// Los «del sistema» tienen valores que el código usa para aplicar reglas (plazos, permisos, flujos): se puede cambiar
/// su nombre, descripción, color, orden y si están activos, pero no su código, y no se agregan ni se eliminan valores.
/// Los demás son información de la organización y se mantienen libremente.
/// </summary>
public static class CatalogosSistema
{
    public sealed record Valor(string Codigo, string Nombre, string? Color = null, string? Descripcion = null);
    public sealed record Definicion(string Catalogo, string Titulo, bool Sistema, Valor[] Valores);

    public static readonly Definicion[] Todos =
    [
        // Información de la organización: se agregan, cambian y eliminan valores.
        new("tipo_documental", "Tipos documentales", false, []),
        new("soporte", "Soportes", false, []),
        new("canal_recepcion", "Canales de recepción", false, [new("WEB", "Portal web")]),
        new("serie_documental", "Series documentales (importación)", false, []),
        new("canal_solicitud", "Canales de solicitudes de información", false,
        [
            new("VEN", "Ventanilla"), new("COR", "Correo electrónico"), new("WEB", "Portal web"), new("POS", "Correo postal"), new("TEL", "Teléfono"),
        ]),
        new("fundamento_reserva", "Fundamentos para tachar en versiones públicas", false,
        [
            new("DPT", "Datos personales de acceso restringido de terceros (ley de protección de la persona frente al tratamiento de sus datos personales)."),
            new("DSE", "Datos sensibles: salud, origen étnico, convicciones, vida sexual u otros (ley de protección de datos personales)."),
            new("CLE", "Información confidencial por disposición legal expresa."),
            new("SEC", "Secreto comercial, industrial o económico de un tercero."),
            new("PRO", "Información que forma parte de un proceso en trámite cuya divulgación lo perjudicaría."),
        ]),

        // Del sistema: el código gobierna reglas.
        new("nivel_acceso", "Niveles de acceso", true, []),
        new("tipo_solicitud", "Tipos de solicitud de información", true,
        [
            new("InformacionPublica", "Información pública"), new("Peticion", "Derecho de petición"), new("AccesoDatos", "Acceso a datos personales"),
            new("Rectificacion", "Rectificación de datos"), new("Cancelacion", "Cancelación de datos"), new("Oposicion", "Oposición al tratamiento"),
        ]),
        new("resultado_solicitud", "Resultados de solicitudes", true,
        [
            new("Concedida", "Concedida"), new("Parcial", "Concedida en parte"), new("Denegada", "Denegada"), new("Inadmisible", "Inadmisible"),
        ]),
        new("tipo_prestamo", "Tipos de préstamo", true,
        [
            new("Digital", "Digital (consulta en el sistema)"), new("Fisico", "Físico (carpeta)"),
        ]),
        new("tipo_sesion_comite", "Tipos de sesión del comité", true, [new("Ordinaria", "Ordinaria"), new("Extraordinaria", "Extraordinaria")]),
        new("tipo_ubicacion", "Tipos de ubicación física", true,
        [
            new("Edificio", "Edificio"), new("Deposito", "Depósito"), new("Estante", "Estante"), new("Caja", "Caja"), new("Otro", "Otro"),
        ]),
        new("tipo_autoridad", "Tipos de productor (registros de autoridad)", true,
        [
            new("Institucion", "Institución"), new("Persona", "Persona"), new("Familia", "Familia"),
        ]),
        new("disposicion_final", "Disposiciones finales", true,
        [
            new("Conservacion", "Conservación total"), new("Seleccion", "Selección (muestreo)"), new("Eliminacion", "Eliminación"),
        ]),
        new("datos_personales", "Datos personales en las series", true,
        [
            new("Ninguno", "No contiene"), new("Personales", "Datos personales"), new("Sensibles", "Datos sensibles"),
        ]),
        new("tipo_paso_flujo", "Tipos de paso de los flujos", true, [new("Revisar", "Revisar"), new("Aprobar", "Aprobar"), new("VistoBueno", "Visto bueno")]),
        new("tipo_distribucion", "Tipos de distribución", true, [new("Tramite", "Trámite"), new("Copia", "Copia informativa")]),
        // Gobiernos locales que piden acceso a expedientes desde el portal: las 84 municipalidades de Costa Rica (código del
        // cantón) y los concejos municipales de distrito. La descripción es la provincia. Se mantiene libremente.
        new("municipalidad", "Municipalidades y gobiernos locales", false,
        [
            new("101", "Municipalidad de San José", Descripcion: "San José"),
            new("102", "Municipalidad de Escazú", Descripcion: "San José"),
            new("103", "Municipalidad de Desamparados", Descripcion: "San José"),
            new("104", "Municipalidad de Puriscal", Descripcion: "San José"),
            new("105", "Municipalidad de Tarrazú", Descripcion: "San José"),
            new("106", "Municipalidad de Aserrí", Descripcion: "San José"),
            new("107", "Municipalidad de Mora", Descripcion: "San José"),
            new("108", "Municipalidad de Goicoechea", Descripcion: "San José"),
            new("109", "Municipalidad de Santa Ana", Descripcion: "San José"),
            new("110", "Municipalidad de Alajuelita", Descripcion: "San José"),
            new("111", "Municipalidad de Vázquez de Coronado", Descripcion: "San José"),
            new("112", "Municipalidad de Acosta", Descripcion: "San José"),
            new("113", "Municipalidad de Tibás", Descripcion: "San José"),
            new("114", "Municipalidad de Moravia", Descripcion: "San José"),
            new("115", "Municipalidad de Montes de Oca", Descripcion: "San José"),
            new("116", "Municipalidad de Turrubares", Descripcion: "San José"),
            new("117", "Municipalidad de Dota", Descripcion: "San José"),
            new("118", "Municipalidad de Curridabat", Descripcion: "San José"),
            new("119", "Municipalidad de Pérez Zeledón", Descripcion: "San José"),
            new("120", "Municipalidad de León Cortés Castro", Descripcion: "San José"),
            new("201", "Municipalidad de Alajuela", Descripcion: "Alajuela"),
            new("202", "Municipalidad de San Ramón", Descripcion: "Alajuela"),
            new("203", "Municipalidad de Grecia", Descripcion: "Alajuela"),
            new("204", "Municipalidad de San Mateo", Descripcion: "Alajuela"),
            new("205", "Municipalidad de Atenas", Descripcion: "Alajuela"),
            new("206", "Municipalidad de Naranjo", Descripcion: "Alajuela"),
            new("207", "Municipalidad de Palmares", Descripcion: "Alajuela"),
            new("208", "Municipalidad de Poás", Descripcion: "Alajuela"),
            new("209", "Municipalidad de Orotina", Descripcion: "Alajuela"),
            new("210", "Municipalidad de San Carlos", Descripcion: "Alajuela"),
            new("211", "Municipalidad de Zarcero", Descripcion: "Alajuela"),
            new("212", "Municipalidad de Sarchí", Descripcion: "Alajuela"),
            new("213", "Municipalidad de Upala", Descripcion: "Alajuela"),
            new("214", "Municipalidad de Los Chiles", Descripcion: "Alajuela"),
            new("215", "Municipalidad de Guatuso", Descripcion: "Alajuela"),
            new("216", "Municipalidad de Río Cuarto", Descripcion: "Alajuela"),
            new("301", "Municipalidad de Cartago", Descripcion: "Cartago"),
            new("302", "Municipalidad de Paraíso", Descripcion: "Cartago"),
            new("303", "Municipalidad de La Unión", Descripcion: "Cartago"),
            new("304", "Municipalidad de Jiménez", Descripcion: "Cartago"),
            new("305", "Municipalidad de Turrialba", Descripcion: "Cartago"),
            new("306", "Municipalidad de Alvarado", Descripcion: "Cartago"),
            new("307", "Municipalidad de Oreamuno", Descripcion: "Cartago"),
            new("308", "Municipalidad de El Guarco", Descripcion: "Cartago"),
            new("401", "Municipalidad de Heredia", Descripcion: "Heredia"),
            new("402", "Municipalidad de Barva", Descripcion: "Heredia"),
            new("403", "Municipalidad de Santo Domingo", Descripcion: "Heredia"),
            new("404", "Municipalidad de Santa Bárbara", Descripcion: "Heredia"),
            new("405", "Municipalidad de San Rafael", Descripcion: "Heredia"),
            new("406", "Municipalidad de San Isidro", Descripcion: "Heredia"),
            new("407", "Municipalidad de Belén", Descripcion: "Heredia"),
            new("408", "Municipalidad de Flores", Descripcion: "Heredia"),
            new("409", "Municipalidad de San Pablo", Descripcion: "Heredia"),
            new("410", "Municipalidad de Sarapiquí", Descripcion: "Heredia"),
            new("501", "Municipalidad de Liberia", Descripcion: "Guanacaste"),
            new("502", "Municipalidad de Nicoya", Descripcion: "Guanacaste"),
            new("503", "Municipalidad de Santa Cruz", Descripcion: "Guanacaste"),
            new("504", "Municipalidad de Bagaces", Descripcion: "Guanacaste"),
            new("505", "Municipalidad de Carrillo", Descripcion: "Guanacaste"),
            new("506", "Municipalidad de Cañas", Descripcion: "Guanacaste"),
            new("507", "Municipalidad de Abangares", Descripcion: "Guanacaste"),
            new("508", "Municipalidad de Tilarán", Descripcion: "Guanacaste"),
            new("509", "Municipalidad de Nandayure", Descripcion: "Guanacaste"),
            new("510", "Municipalidad de La Cruz", Descripcion: "Guanacaste"),
            new("511", "Municipalidad de Hojancha", Descripcion: "Guanacaste"),
            new("601", "Municipalidad de Puntarenas", Descripcion: "Puntarenas"),
            new("602", "Municipalidad de Esparza", Descripcion: "Puntarenas"),
            new("603", "Municipalidad de Buenos Aires", Descripcion: "Puntarenas"),
            new("604", "Municipalidad de Montes de Oro", Descripcion: "Puntarenas"),
            new("605", "Municipalidad de Osa", Descripcion: "Puntarenas"),
            new("606", "Municipalidad de Quepos", Descripcion: "Puntarenas"),
            new("607", "Municipalidad de Golfito", Descripcion: "Puntarenas"),
            new("608", "Municipalidad de Coto Brus", Descripcion: "Puntarenas"),
            new("609", "Municipalidad de Parrita", Descripcion: "Puntarenas"),
            new("610", "Municipalidad de Corredores", Descripcion: "Puntarenas"),
            new("611", "Municipalidad de Garabito", Descripcion: "Puntarenas"),
            new("612", "Municipalidad de Monteverde", Descripcion: "Puntarenas"),
            new("613", "Municipalidad de Puerto Jiménez", Descripcion: "Puntarenas"),
            new("701", "Municipalidad de Limón", Descripcion: "Limón"),
            new("702", "Municipalidad de Pococí", Descripcion: "Limón"),
            new("703", "Municipalidad de Siquirres", Descripcion: "Limón"),
            new("704", "Municipalidad de Talamanca", Descripcion: "Limón"),
            new("705", "Municipalidad de Matina", Descripcion: "Limón"),
            new("706", "Municipalidad de Guácimo", Descripcion: "Limón"),
            new("CMD-COB", "Concejo Municipal de Distrito de Cóbano", Descripcion: "Puntarenas"),
            new("CMD-LEP", "Concejo Municipal de Distrito de Lepanto", Descripcion: "Puntarenas"),
            new("CMD-PAQ", "Concejo Municipal de Distrito de Paquera", Descripcion: "Puntarenas"),
            new("CMD-COL", "Concejo Municipal de Distrito de Colorado", Descripcion: "Guanacaste"),
            new("CMD-CER", "Concejo Municipal de Distrito de Cervantes", Descripcion: "Cartago"),
            new("CMD-TUC", "Concejo Municipal de Distrito de Tucurrique", Descripcion: "Cartago"),
        ]),
    ];

    private static readonly Dictionary<string, Definicion> PorNombre = Todos.ToDictionary(d => d.Catalogo);

    public static Definicion? De(string catalogo) => PorNombre.GetValueOrDefault(catalogo);
    public static bool EsSistema(string catalogo) => PorNombre.TryGetValue(catalogo, out var d) && d.Sistema;
    public static string Titulo(string catalogo) => PorNombre.TryGetValue(catalogo, out var d) ? d.Titulo : catalogo.Replace('_', ' ');
}
