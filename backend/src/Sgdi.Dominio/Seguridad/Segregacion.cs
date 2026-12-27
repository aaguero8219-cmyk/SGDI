namespace Sgdi.Dominio.Seguridad;

/// <summary>
/// Segregación de funciones (SoD): pares de funciones que una misma persona no debe reunir. Una regla crítica no se
/// puede asignar; una no crítica se permite solo con justificación (queda en la bitácora y en el informe de conflictos).
/// Basado en ISO/IEC 27001:2022 A.5.3 y A.8.2, NIST SP 800-53 AC-5 y AC-6, ISO 15489-1, MoReq2010 y la Ley 7202.
/// </summary>
public static class Segregacion
{
    public sealed record Regla(string Codigo, string Nombre, string Riesgo, string[] FuncionA, string[] FuncionB, bool Critica, string Norma);

    public static readonly IReadOnlyList<Regla> Reglas =
    [
        new("SOD-01", "Proponer y aprobar la disposición documental",
            "Una misma persona podría proponer y aprobar la eliminación o transferencia de documentos sin control del comité.",
            [Permisos.DisposicionGestionar], [Permisos.DisposicionAprobar], true, "Ley 7202 art. 33 · ISO 15489-1 9.9"),
        new("SOD-02", "Administrar identidades y fiscalizar la bitácora",
            "Quien crea cuentas o define roles podría exportar o validar la evidencia de sus propios cambios.",
            [Permisos.UsuariosGestionar, Permisos.RolesGestionar, Permisos.UsuariosRestablecer], [Permisos.BitacoraExportar, Permisos.BitacoraVerificar], true,
            "ISO/IEC 27001 A.5.3 y A.8.15 · NIST AU-9"),
        new("SOD-03", "Configurar el sistema y fiscalizar la bitácora",
            "Quien cambia la configuración o las integraciones podría encubrir sus cambios en la auditoría.",
            [Permisos.ParametrosGestionar, Permisos.IntegracionesGestionar, Permisos.MigracionEjecutar], [Permisos.BitacoraExportar, Permisos.BitacoraVerificar], true,
            "ISO/IEC 27001 A.5.3 · NIST AC-5"),
        new("SOD-04", "Digitalizar y controlar la calidad de lo digitalizado",
            "Quien digitaliza no debe aprobar su propio trabajo: la copia digital pierde garantía de fidelidad.",
            [Permisos.DigitalizacionGestionar], [Permisos.DigitalizacionControlar], false, "ISO 13028 · Directrices de digitalización del Archivo Nacional"),
        new("SOD-05", "Elaborar y aprobar las tablas de plazos",
            "Quien elabora el cuadro de clasificación y los plazos no debe aprobar la disposición que de ellos se deriva.",
            [Permisos.ClasificacionGestionar], [Permisos.DisposicionAprobar], false, "Ley 7202 · Reglamento de la Ley 7202 (CNSED)"),
        new("SOD-06", "Administración técnica y acceso al contenido sensible",
            "Una cuenta con privilegios técnicos no debe ver documentos confidenciales o restringidos de otras unidades.",
            [Permisos.ParametrosGestionar, Permisos.IntegracionesGestionar, Permisos.MigracionEjecutar],
            [Permisos.DocumentosRestringidos, Permisos.DocumentosConfidenciales, Permisos.DocumentosUnidad], false, "ISO/IEC 27001 A.8.2 · NIST AC-6 · Ley 8968"),
        new("SOD-07", "Ejecutar la disposición y levantar bloqueos legales",
            "Quien ejecuta eliminaciones podría levantar la retención legal que las impide.",
            [Permisos.DisposicionGestionar], [Permisos.BloqueoLegal], false, "ISO 15489-1 · ISO 16175"),
        new("SOD-08", "Gestionar préstamos y administrar todos los accesos",
            "Quien entrega expedientes no debe poder abrirse acceso a cualquier documento sin intervención de otra persona.",
            [Permisos.PrestamosGestionar], [Permisos.AccesosGestionarTodos], false, "ISO/IEC 27001 A.5.15 y A.5.18"),
        new("SOD-09", "Gestionar solicitudes de información y publicar versiones sin revisión",
            "Recibir la solicitud, tachar el documento y entregarlo sin otra revisión eleva el riesgo de divulgar datos personales.",
            [Permisos.SolicitudesGestionar], [Permisos.VersionPublica], false, "Ley 8968 · Ley 9097"),
    ];

    /// <summary>Un conflicto: la regla y qué permisos de cada lado lo producen.</summary>
    public sealed record Conflicto(Regla Regla, string[] LadoA, string[] LadoB);

    /// <summary>Reglas que se incumplen con este conjunto de permisos.</summary>
    public static List<Conflicto> Conflictos(IEnumerable<string> permisos)
    {
        var p = permisos as ISet<string> ?? permisos.ToHashSet();
        var r = new List<Conflicto>();
        foreach (var regla in Reglas)
        {
            var a = regla.FuncionA.Where(p.Contains).ToArray();
            var b = regla.FuncionB.Where(p.Contains).ToArray();
            if (a.Length > 0 && b.Length > 0) r.Add(new Conflicto(regla, a, b));
        }
        return r;
    }
}

/// <summary>
/// Catálogo de roles del sistema (modelo de roles segregado). La empresa puede crear los suyos; estos se sincronizan al
/// iniciar. <see cref="AccesoEmergencia"/> es la única cuenta con todos los permisos: se asigna solo de forma temporal.
/// </summary>
public static class RolesSistema
{
    public const string Administrador = "administrador";
    public const string AccesoEmergencia = "acceso_emergencia";
    public const string Seguridad = "seguridad";
    public const string Auditor = "auditor";
    public const string GestorDocumental = "gestor_documental";
    public const string Archivista = "archivista";
    public const string OperadorDigitalizacion = "operador_digitalizacion";
    public const string ComiteDisposicion = "comite_disposicion";
    public const string Transparencia = "transparencia";
    public const string Jefatura = "jefatura";
    public const string AdministrativoUnidad = "administrativo_unidad";
    public const string Colaborador = "colaborador";
    public const string Consulta = "consulta";
    public const string SecretariaOrgano = "secretaria_organo";

    /// <summary>Horas máximas de una asignación de acceso de emergencia.</summary>
    public const int HorasEmergencia = 72;

    public static class Categorias
    {
        public const string Gobierno = "Gobierno y seguridad";
        public const string Tecnica = "Administración técnica";
        public const string Archivo = "Gestión documental y archivo";
        public const string Negocio = "Operación institucional";
        public const string Control = "Control y fiscalización";
    }

    public sealed record Definicion(string Codigo, string Nombre, string Categoria, string Descripcion, string[] Permisos);

    public static readonly IReadOnlyList<Definicion> Catalogo =
    [
        new(Administrador, "Administrador funcional", Categorias.Tecnica,
            "Configura el sistema: parámetros, catálogos, menú, plantillas, flujos, integraciones y migración. Es el único rol que ve todos los documentos y expedientes. No gestiona cuentas ni aprueba disposiciones.",
            [Permisos.ParametrosVer, Permisos.ParametrosGestionar, Permisos.CatalogosGestionar, Permisos.MenuGestionar, Permisos.PlantillasGestionar,
             Permisos.FlujosGestionar, Permisos.IntegracionesGestionar, Permisos.MigracionEjecutar, Permisos.AlmacenamientoVer, Permisos.BusquedaAdministrar,
             Permisos.FirmaDigitalAdministrar, Permisos.UsuariosVer, Permisos.RolesVer, Permisos.ReportesVer, Permisos.BitacoraVer, Permisos.AcuerdosAdministrar,
             Permisos.PapeleraAdministrar, Permisos.DocumentosTodos]),
        new(AccesoEmergencia, "Acceso de emergencia", Categorias.Gobierno,
            "Todos los permisos, para contingencias. Solo se asigna temporalmente (máximo 72 horas), con justificación y la autorización de otra persona; cada uso queda en la bitácora.",
            ["*"]),
        new(Seguridad, "Oficial de seguridad", Categorias.Gobierno,
            "Administra identidades y accesos: cuentas, roles, sesiones y unidades. Consulta la bitácora, pero no la exporta ni la valida.",
            [Permisos.UsuariosVer, Permisos.UsuariosGestionar, Permisos.UsuariosRestablecer, Permisos.SesionesRevocar, Permisos.RolesVer, Permisos.RolesGestionar,
             Permisos.UnidadesGestionar, Permisos.BitacoraVer, Permisos.AlmacenamientoVer, Permisos.ParametrosVer]),
        new(Auditor, "Auditor", Categorias.Control,
            "Fiscaliza sin modificar nada: consulta, exporta y verifica la integridad de la bitácora, revisa accesos, configuración y conflictos de funciones. " +
            "Legaliza los libros de actas: abre y cierra tomos y firma digitalmente sus razones.",
            [Permisos.BitacoraVer, Permisos.BitacoraExportar, Permisos.BitacoraVerificar, Permisos.UsuariosVer, Permisos.RolesVer, Permisos.ParametrosVer,
             Permisos.AlmacenamientoVer, Permisos.ReportesVer, Permisos.AcuerdosVer, Permisos.AcuerdosAuditar,
             Permisos.DocumentosVer, Permisos.DocumentosDescargar, Permisos.DocumentosFirmar]),
        new(GestorDocumental, "Gestor documental", Categorias.Archivo,
            "Administra la gestión documental de la organización: expedientes, documentos, recepción y distribución, accesos, versiones públicas y la búsqueda.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.DocumentosAnular, Permisos.DocumentosBorrar, Permisos.DocumentosConfidenciales,
             Permisos.ExpedientesVer, Permisos.ExpedientesGestionar, Permisos.RecepcionGestionar, Permisos.AccesosGestionarTodos, Permisos.BusquedaAdministrar,
             Permisos.PrestamosSolicitar, Permisos.DigitalizacionGestionar, Permisos.VersionPublica, Permisos.ReportesVer, Permisos.AcuerdosVer]),
        new(Archivista, "Archivista", Categorias.Archivo,
            "Cuadro de clasificación, estructura, tablas de plazos, disposición, préstamos, archivo físico, descripción, preservación, control de calidad de la digitalización y secretaría del comité.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar,
             Permisos.ClasificacionGestionar, Permisos.EstructuraGestionar, Permisos.DisposicionGestionar, Permisos.PrestamosSolicitar, Permisos.PrestamosGestionar,
             Permisos.ArchivoFisicoGestionar, Permisos.DigitalizacionControlar, Permisos.ComiteSecretaria, Permisos.PreservacionGestionar,
             Permisos.DescripcionGestionar, Permisos.ReportesVer]),
        new(OperadorDigitalizacion, "Operador de digitalización", Categorias.Archivo,
            "Digitaliza por lotes y carga lo escaneado; otra persona controla la calidad.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.ExpedientesVer, Permisos.DigitalizacionGestionar]),
        new(ComiteDisposicion, "Comité de selección y eliminación", Categorias.Control,
            "Vota en las sesiones del comité, aprueba o rechaza las actas de transferencia y eliminación y ordena bloqueos legales.",
            [Permisos.DocumentosVer, Permisos.ExpedientesVer, Permisos.DisposicionAprobar, Permisos.BloqueoLegal, Permisos.ReportesVer]),
        new(Transparencia, "Oficial de acceso a la información", Categorias.Negocio,
            "Recibe, asigna y responde las solicitudes de información pública, de petición y de datos personales.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.SolicitudesGestionar,
             Permisos.SolicitudesAtender, Permisos.PrivacidadGestionar, Permisos.ReportesVer]),
        new(Jefatura, "Jefatura", Categorias.Negocio,
            "Revisa y firma los documentos de su unidad, ve toda su información (explorador de la unidad), atiende las solicitudes asignadas y consulta reportes.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar,
             Permisos.PrestamosSolicitar, Permisos.DocumentosRevisar, Permisos.DocumentosFirmar, Permisos.ReportesVer, Permisos.SolicitudesAtender,
             Permisos.DocumentosUnidad, Permisos.AcuerdosVer, Permisos.DocumentosBorrar]),
        new(AdministrativoUnidad, "Administrativo de unidad", Categorias.Negocio,
            "Apoya la gestión de su unidad: consulta y organiza toda la información de la unidad (en cualquier nivel de acceso) desde el explorador, registra documentos y solicita préstamos. No revisa ni firma.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar,
             Permisos.PrestamosSolicitar, Permisos.SolicitudesAtender, Permisos.DocumentosUnidad, Permisos.AcuerdosVer, Permisos.DocumentosBorrar]),
        new(Colaborador, "Colaborador", Categorias.Negocio,
            "Redacta y registra documentos; consulta aquellos en que participa o que se le comparten, y solicita préstamos.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar,
             Permisos.PrestamosSolicitar, Permisos.SolicitudesAtender, Permisos.AcuerdosVer, Permisos.DocumentosBorrar]),
        new(Consulta, "Consulta", Categorias.Negocio,
            "Solo lectura: consulta documentos y expedientes a los que tiene acceso y solicita préstamos.",
            [Permisos.DocumentosVer, Permisos.ExpedientesVer, Permisos.PrestamosSolicitar, Permisos.AcuerdosVer]),
        new(SecretariaOrgano, "Secretaría de órganos colegiados", Categorias.Negocio,
            "Lleva los acuerdos del Concejo, la Junta Directiva o las comisiones donde es Secretaría: los registra o los importa del acta, controla su firmeza, los comunica, da seguimiento y valida su cumplimiento.",
            [Permisos.DocumentosVer, Permisos.DocumentosCrear, Permisos.DocumentosDescargar, Permisos.ExpedientesVer, Permisos.ExpedientesGestionar,
             Permisos.DocumentosFirmar, Permisos.AcuerdosVer, Permisos.AcuerdosRegistrar, Permisos.ReportesVer]),
    ];

    /// <summary>Permisos efectivos de una definición («*» = todos).</summary>
    public static IEnumerable<string> PermisosDe(Definicion d) => d.Permisos is ["*"] ? Sgdi.Dominio.Seguridad.Permisos.Todos.Select(p => p.Codigo) : d.Permisos;

    public static Definicion? Buscar(string codigo) => Catalogo.FirstOrDefault(d => d.Codigo == codigo);
}
