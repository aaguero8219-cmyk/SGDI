using Sgdi.Dominio.Archivo;
using Sgdi.Dominio.Documentos;

namespace Sgdi.Api.Funciones.AltaInstitucion;

public sealed record UnidadSector(string Codigo, string Nombre, string? Padre = null);
public sealed record SerieSector(string Codigo, string Nombre, string Tipo, string? Padre, string? Unidad, int Gestion, int Central, string Disposicion, string Nivel, string? Justificacion = null);
public sealed record TipoSector(string Codigo, string Nombre);
public sealed record PlantillaSector(string Codigo, string Nombre, string TipoDocumental, string Descripcion, string Cuerpo, bool RequiereFirma = true);
public sealed record Sector(string Codigo, string Nombre, string Descripcion, string Icono, IReadOnlyList<UnidadSector> Unidades, IReadOnlyList<SerieSector> Cuadro,
    IReadOnlyList<TipoSector> Tipos, IReadOnlyList<PlantillaSector> Plantillas);

/// <summary>
/// Plantillas de arranque por sector: estructura orgánica, cuadro de clasificación con plazos de retención, tipos
/// documentales y modelos de redacción. Son un punto de partida razonable que el asistente de alta deja editar antes de
/// aplicar; los plazos deben validarse luego con la comisión de selección y eliminación de la institución.
/// </summary>
public static class PlantillasSector
{
    private const string S = nameof(TipoNodoClasificacion.Seccion), Se = nameof(TipoNodoClasificacion.Serie), Sub = nameof(TipoNodoClasificacion.Subserie);
    private const string Con = nameof(DisposicionFinal.Conservacion), Eli = nameof(DisposicionFinal.Eliminacion), Sel = nameof(DisposicionFinal.Seleccion);
    private const string Pub = NivelesAcceso.Publico, Int = NivelesAcceso.Interno, Conf = NivelesAcceso.Confidencial;

    // Series que comparte cualquier institución (administración, finanzas, talento humano, archivo).
    private static readonly SerieSector[] Comunes =
    [
        new("ADM", "Administración general", S, null, "DG", 0, 0, Con, Int),
        new("ADM.01", "Correspondencia", Se, "ADM", null, 2, 3, Sel, Int, "Valor administrativo; se conserva una muestra representativa."),
        new("ADM.02", "Informes de gestión", Se, "ADM", null, 5, 10, Con, Pub, "Rendición de cuentas; valor histórico."),
        new("ADM.03", "Planes institucionales", Se, "ADM", null, 5, 10, Con, Pub, "Planificación estratégica y operativa."),
        new("FIN", "Gestión financiera", S, null, "FIN", 0, 0, Con, Int),
        new("FIN.01", "Presupuestos y liquidaciones", Se, "FIN", null, 5, 10, Con, Pub, "Valor fiscal e histórico."),
        new("FIN.02", "Comprobantes contables", Se, "FIN", null, 5, 5, Eli, Int, "Plazo de prescripción fiscal."),
        new("FIN.03", "Contratación administrativa", Se, "FIN", null, 5, 10, Sel, Int, "Prescripción de obligaciones contractuales."),
        new("THU", "Talento humano", S, null, "RH", 0, 0, Con, Conf),
        new("THU.01", "Expedientes de personal", Se, "THU", null, 5, 45, Sel, Conf, "Derechos laborales y de pensión."),
        new("THU.02", "Planillas", Se, "THU", null, 5, 45, Con, Conf, "Prueba de cotizaciones a la seguridad social."),
        new("JUR", "Gestión jurídica", S, null, "LEG", 0, 0, Con, Conf),
        new("JUR.01", "Criterios y dictámenes legales", Se, "JUR", null, 5, 15, Con, Int),
        new("JUR.02", "Procesos judiciales", Se, "JUR", null, 5, 15, Con, Conf, "Hasta la firmeza de la sentencia y su ejecución."),
        new("ARC", "Gestión documental", S, null, "ARC", 0, 0, Con, Int),
        new("ARC.01", "Actas de eliminación y transferencia", Se, "ARC", null, 5, 10, Con, Pub, "Prueba de la disposición documental."),
        new("ARC.02", "Inventarios documentales", Se, "ARC", null, 5, 10, Con, Int),
    ];

    private static readonly UnidadSector[] UnidadesComunes =
    [
        new("FIN", "Finanzas", "DG"), new("RH", "Talento Humano", "DG"), new("LEG", "Asesoría Legal", "DG"),
        new("TI", "Tecnologías de Información", "DG"), new("ARC", "Archivo Central", "DG"),
    ];

    private static readonly PlantillaSector Resolucion = new("RESOLUCION", "Resolución", "RES", "Acto administrativo que resuelve un asunto.", """
        RESOLUCIÓN N.º {{numero}}

        {{institucion}}. {{lugar}}, a las {{hora}} del {{fecha}}.

        RESULTANDO:
        1. [Antecedentes del caso.]

        CONSIDERANDO:
        1. [Fundamento jurídico y técnico.]

        POR TANTO:
        Se resuelve: [parte dispositiva].

        Notifíquese.
        """);

    private static readonly PlantillaSector Informe = new("INFORME", "Informe técnico", "INF", "Informe con hallazgos y recomendaciones.", """
        INFORME {{numero}}
        Para: {{destinatario}}
        De: {{autor}}, {{unidad}}
        Fecha: {{fecha}}

        1. Objetivo
        [Propósito del informe.]

        2. Antecedentes

        3. Análisis

        4. Conclusiones y recomendaciones
        """);

    public static readonly IReadOnlyList<Sector> Todos =
    [
        new("general", "Institución u organización", "Ministerios, instituciones autónomas, empresas y organizaciones en general.", "building-2",
            [new("DG", "Dirección General"), .. UnidadesComunes, new("COM", "Comunicación", "DG"), new("OPE", "Operaciones", "DG")],
            [.. Comunes,
             new("DIR", "Dirección y órganos colegiados", S, null, "DG", 0, 0, Con, Int),
             new("DIR.01", "Actas de junta directiva", Se, "DIR", null, 5, 10, Con, Pub, "Valor histórico y legal permanente."),
             new("DIR.02", "Acuerdos", Se, "DIR", null, 5, 10, Con, Pub),
             new("OPE", "Operaciones", S, null, "OPE", 0, 0, Con, Int),
             new("OPE.01", "Proyectos", Se, "OPE", null, 3, 7, Sel, Int),
             new("OPE.02", "Atención de clientes y usuarios", Se, "OPE", null, 2, 3, Eli, Int)],
            [new("RES", "Resolución"), new("CIR", "Circular")],
            [Resolucion, Informe,
             new("CIRCULAR", "Circular", "CIR", "Comunicación general a todo el personal o a varias unidades.", """
                CIRCULAR {{numero}}
                Para: Todo el personal
                De: {{autor}}, {{unidad}}
                Fecha: {{fecha}}
                Asunto: {{asunto}}

                [Contenido de la circular.]
                """)]),

        new("municipalidad", "Municipalidad o gobierno local", "Concejo municipal, alcaldía, patentes, catastro, gestión vial y servicios.", "landmark",
            [new("DG", "Alcaldía"), new("CM", "Secretaría del Concejo Municipal"), .. UnidadesComunes,
             new("TRI", "Administración Tributaria", "DG"), new("PAT", "Patentes", "TRI"), new("CAT", "Catastro y Valoración", "TRI"),
             new("DU", "Desarrollo Urbano", "DG"), new("GV", "Gestión Vial", "DG"), new("SER", "Servicios Municipales", "DG"), new("PLT", "Plataforma de Servicios", "DG")],
            [.. Comunes,
             new("CON", "Concejo Municipal", S, null, "CM", 0, 0, Con, Pub),
             new("CON.01", "Actas del Concejo Municipal", Se, "CON", null, 5, 10, Con, Pub, "Valor histórico y legal permanente."),
             new("CON.02", "Acuerdos municipales", Se, "CON", null, 5, 10, Con, Pub),
             new("CON.03", "Mociones y dictámenes de comisión", Se, "CON", null, 5, 10, Con, Pub),
             new("TRI", "Gestión tributaria", S, null, "TRI", 0, 0, Con, Int),
             new("TRI.01", "Licencias comerciales (patentes)", Se, "TRI", "PAT", 5, 5, Sel, Int, "Vigencia de la licencia y plazo de prescripción tributaria."),
             new("TRI.02", "Declaraciones de bienes inmuebles", Se, "TRI", "CAT", 5, 5, Eli, Conf, "Prescripción tributaria."),
             new("TRI.03", "Arreglos de pago y cobro judicial", Se, "TRI", null, 5, 5, Eli, Conf),
             new("TRI.04", "Avalúos", Se, "TRI", "CAT", 5, 10, Sel, Int),
             new("URB", "Desarrollo urbano", S, null, "DU", 0, 0, Con, Int),
             new("URB.01", "Permisos de construcción", Se, "URB", null, 5, 25, Con, Pub, "Valor histórico del desarrollo del cantón."),
             new("URB.02", "Usos de suelo", Se, "URB", null, 5, 10, Sel, Pub),
             new("URB.03", "Plan regulador", Se, "URB", null, 10, 10, Con, Pub),
             new("VIA", "Gestión vial", S, null, "GV", 0, 0, Con, Int),
             new("VIA.01", "Proyectos de obra vial", Se, "VIA", null, 5, 10, Sel, Pub),
             new("SRV", "Servicios municipales", S, null, "SER", 0, 0, Con, Int),
             new("SRV.01", "Recolección de residuos", Se, "SRV", null, 2, 3, Eli, Int),
             new("SRV.02", "Cementerios", Se, "SRV", null, 10, 40, Con, Int, "Derechos de arrendamiento a largo plazo."),
             new("SRV.03", "Denuncias y quejas ciudadanas", Se, "SRV", "PLT", 2, 3, Eli, Conf)],
            [new("RES", "Resolución"), new("ACU", "Acuerdo municipal"), new("PAT", "Licencia comercial"), new("PCO", "Permiso de construcción"), new("USO", "Certificado de uso de suelo")],
            [Resolucion, Informe,
             new("ACUERDO", "Transcripción de acuerdo", "ACU", "Comunica un acuerdo del Concejo Municipal.", """
                {{lugar}}, {{fecha}}
                {{numero}}

                Señor(a)
                {{destinatario}}

                Para su conocimiento y fines consiguientes, le transcribo el acuerdo tomado por el Concejo Municipal en la sesión
                ordinaria N.º [número], artículo [número], celebrada el [fecha]:

                «[Texto literal del acuerdo]».

                ACUERDO DEFINITIVAMENTE APROBADO.
                """),
             new("USO_SUELO", "Certificado de uso de suelo", "USO", "Certifica la conformidad de un uso con el plan regulador.", """
                CERTIFICADO DE USO DE SUELO {{numero}}

                La {{unidad}} certifica que la finca inscrita bajo el folio real [número], plano catastrado [número],
                ubicada en [distrito], se encuentra en la zona [zona] del plan regulador vigente, y que el uso solicitado
                «[uso]» se considera: [CONFORME / NO CONFORME].

                Este certificado no constituye permiso de construcción ni licencia comercial.
                """)]),

        new("salud", "Salud", "Hospitales, áreas de salud, clínicas y laboratorios.", "heart-pulse",
            [new("DG", "Dirección Médica"), .. UnidadesComunes, new("REDES", "Registros y Estadísticas de Salud", "DG"),
             new("ENF", "Enfermería", "DG"), new("FAR", "Farmacia", "DG"), new("LAB", "Laboratorio Clínico", "DG"), new("CS", "Contraloría de Servicios", "DG")],
            [.. Comunes,
             new("CLI", "Atención clínica", S, null, "REDES", 0, 0, Con, Conf),
             new("CLI.01", "Expedientes clínicos", Se, "CLI", null, 5, 15, Sel, Conf, "Ley de derechos de los pacientes; se conserva una muestra con valor científico."),
             new("CLI.02", "Consentimientos informados", Sub, "CLI.01", null, 5, 15, Sel, Conf),
             new("CLI.03", "Referencias y contrarreferencias", Se, "CLI", null, 5, 5, Eli, Conf),
             new("CLI.04", "Incapacidades", Se, "CLI", null, 5, 5, Eli, Conf),
             new("FAR", "Farmacia", S, null, "FAR", 0, 0, Con, Int),
             new("FAR.01", "Recetas de psicotrópicos y estupefacientes", Se, "FAR", null, 2, 3, Eli, Conf, "Control sanitario de sustancias reguladas."),
             new("FAR.02", "Inventarios de medicamentos", Se, "FAR", null, 2, 3, Eli, Int),
             new("LAB", "Laboratorio", S, null, "LAB", 0, 0, Con, Conf),
             new("LAB.01", "Resultados de laboratorio", Se, "LAB", null, 5, 5, Eli, Conf),
             new("LAB.02", "Controles de calidad", Se, "LAB", null, 3, 2, Eli, Int),
             new("EPI", "Vigilancia epidemiológica", S, null, "DG", 0, 0, Con, Int),
             new("EPI.01", "Boletas de notificación obligatoria", Se, "EPI", null, 5, 10, Con, Conf, "Valor estadístico e histórico."),
             new("CSV", "Contraloría de servicios", S, null, "CS", 0, 0, Con, Conf),
             new("CSV.01", "Quejas e inconformidades", Se, "CSV", null, 3, 2, Eli, Conf)],
            [new("REF", "Referencia médica"), new("CIN", "Consentimiento informado"), new("EPI", "Epicrisis"), new("INC", "Incapacidad")],
            [Informe,
             new("REFERENCIA", "Referencia médica", "REF", "Traslado de la atención de un paciente a otro servicio o centro.", """
                REFERENCIA {{numero}}
                Centro que refiere: {{institucion}} – {{unidad}}
                Fecha: {{fecha}}
                Servicio de destino: {{destinatario}}

                Paciente: [nombre] · Identificación: [número] · Edad: [años]
                Motivo de la referencia:
                Resumen clínico:
                Diagnóstico presuntivo:
                Tratamiento actual:
                """),
             new("CONSENTIMIENTO", "Consentimiento informado", "CIN", "Constancia de que el paciente recibió la información y acepta el procedimiento.", """
                CONSENTIMIENTO INFORMADO

                Yo, [nombre del paciente o representante], identificación [número], declaro que el profesional
                {{autor}} me explicó en forma comprensible el procedimiento «[procedimiento]», sus beneficios,
                riesgos y alternativas, y que pude hacer preguntas. Acepto voluntariamente su realización.

                {{lugar}}, {{fecha}}
                """)]),

        new("educacion", "Educación", "Universidades, colegios, escuelas y centros de formación.", "graduation-cap",
            [new("DG", "Rectoría"), .. UnidadesComunes, new("VD", "Vicerrectoría de Docencia", "DG"), new("REG", "Registro Académico", "VD"),
             new("VE", "Vida Estudiantil", "DG"), new("BEC", "Becas", "VE"), new("INV", "Investigación", "DG"), new("BIB", "Biblioteca", "VD")],
            [.. Comunes,
             new("ACA", "Gestión académica", S, null, "VD", 0, 0, Con, Int),
             new("ACA.01", "Expedientes estudiantiles", Se, "ACA", "REG", 5, 50, Sel, Conf, "Prueba de estudios realizados durante toda la vida de la persona."),
             new("ACA.02", "Actas de calificaciones", Se, "ACA", "REG", 5, 10, Con, Conf, "Valor legal permanente."),
             new("ACA.03", "Títulos y graduaciones", Se, "ACA", "REG", 5, 10, Con, Int, "Valor legal permanente."),
             new("ACA.04", "Planes de estudio y programas de curso", Se, "ACA", null, 5, 10, Con, Pub),
             new("EST", "Vida estudiantil", S, null, "VE", 0, 0, Con, Conf),
             new("EST.01", "Becas y beneficios", Se, "EST", "BEC", 5, 5, Eli, Conf),
             new("EST.02", "Procesos disciplinarios", Se, "EST", null, 5, 5, Eli, Conf),
             new("INV", "Investigación", S, null, "INV", 0, 0, Con, Int),
             new("INV.01", "Proyectos de investigación", Se, "INV", null, 5, 10, Con, Pub, "Valor científico."),
             new("INV.02", "Trabajos finales de graduación", Se, "INV", null, 5, 10, Con, Pub)],
            [new("CER", "Certificación"), new("CNS", "Constancia"), new("ACL", "Acta de calificaciones"), new("RES", "Resolución")],
            [Resolucion, Informe,
             new("CONSTANCIA", "Constancia de estudios", "CNS", "Hace constar la condición académica de una persona estudiante.", """
                CONSTANCIA {{numero}}

                La {{unidad}} de {{institucion}} hace constar que [nombre], identificación [número], es estudiante
                regular de la carrera [carrera] en el período [período], con [número] créditos matriculados.

                Se extiende a solicitud de la persona interesada en {{lugar}}, el {{fecha}}.
                """),
             new("CERTIFICACION", "Certificación de notas", "CER", "Certifica las calificaciones obtenidas.", """
                CERTIFICACIÓN {{numero}}

                La {{unidad}} certifica que, según los registros oficiales, [nombre], identificación [número],
                aprobó los cursos que se detallan a continuación:

                [Código · Curso · Créditos · Nota · Período]

                Se extiende en {{lugar}}, el {{fecha}}.
                """)]),
    ];

    public static Sector? Buscar(string? codigo) => Todos.FirstOrDefault(s => s.Codigo == codigo);
}
