namespace Sgdi.Dominio.Parametrizacion;

/// <summary>
/// Catálogos que alimentan las listas de la interfaz. Todos se mantienen en Parametrización › Catálogos.
/// Los «del sistema» tienen valores que el código usa para aplicar reglas (plazos, permisos, flujos): se puede cambiar
/// su nombre, descripción, color, orden y si están activos, pero no su código, y no se agregan ni se eliminan valores.
/// Los demás son información de la organización y se mantienen libremente.
/// </summary>
public static class CatalogosSistema
{
    public sealed record Valor(string Codigo, string Nombre, string? Color = null);
    public sealed record Definicion(string Catalogo, string Titulo, bool Sistema, Valor[] Valores);

    public static readonly Definicion[] Todos =
    [
        // Información de la organización: se agregan, cambian y eliminan valores.
        new("tipo_documental", "Tipos documentales", false, []),
        new("soporte", "Soportes", false, []),
        new("canal_recepcion", "Canales de recepción", false, []),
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
    ];

    private static readonly Dictionary<string, Definicion> PorNombre = Todos.ToDictionary(d => d.Catalogo);

    public static Definicion? De(string catalogo) => PorNombre.GetValueOrDefault(catalogo);
    public static bool EsSistema(string catalogo) => PorNombre.TryGetValue(catalogo, out var d) && d.Sistema;
    public static string Titulo(string catalogo) => PorNombre.TryGetValue(catalogo, out var d) ? d.Titulo : catalogo.Replace('_', ' ');
}
