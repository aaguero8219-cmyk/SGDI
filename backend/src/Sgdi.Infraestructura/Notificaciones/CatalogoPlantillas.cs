using System.Text.RegularExpressions;

namespace Sgdi.Infraestructura.Notificaciones;

public sealed record VariablePlantilla(string Codigo, string Descripcion, string Ejemplo);

/// <summary>Plantilla predeterminada de un tipo de aviso.</summary>
public sealed record DefinicionPlantilla(string Tipo, string Nombre, string Descripcion, string Titulo, string Mensaje, IReadOnlyList<VariablePlantilla> Variables);

/// <summary>
/// Plantillas de todos los avisos que emite el sistema (campana y correo). Cada una tiene variables entre llaves, por ejemplo
/// <c>{documento}</c>. Todas aceptan además <c>{destinatario}</c>, <c>{fecha}</c>, <c>{titulo}</c> y <c>{mensaje}</c> (el texto
/// que arma el sistema). La persona administradora puede personalizarlas; si no, rige la de este catálogo.
/// </summary>
public static partial class CatalogoPlantillas
{
    public const int MaxTitulo = 300;
    public const int MaxMensaje = 1000;

    private static VariablePlantilla V(string c, string d, string e) => new(c, d, e);

    private static DefinicionPlantilla Texto(string tipo, string nombre, string descripcion, string ejTitulo, string ejMensaje)
        => new(tipo, nombre, descripcion, "{titulo}", "{mensaje}",
            [V("titulo", "Título que arma el sistema", ejTitulo), V("mensaje", "Detalle que arma el sistema", ejMensaje)]);

    private static readonly VariablePlantilla[] Comunes =
    [
        V("destinatario", "Nombre de quien recibe el aviso", "José Chaves Ulate"),
        V("fecha", "Fecha del aviso", "14/12/2026"),
    ];

    private static readonly VariablePlantilla Doc = V("documento", "Código del documento (y su título, salvo confidenciales y restringidos)", "DOC-2026-000076 «Requerimiento de información tributaria»");

    public static readonly IReadOnlyList<DefinicionPlantilla> Todas =
    [
        // ── Bandeja y correspondencia ──
        new("distribucion.recibida", "Documento distribuido", "Le llega a una persona o a su unidad cuando le distribuyen un documento.",
            "{tipo_envio}: {documento}", "{indicacion}",
            [Doc, V("tipo_envio", "«Para trámite» o «Copia para su información»", "Para trámite"), V("indicacion", "Instrucción de quien distribuye (o el plazo)", "Preparar la información tributaria requerida."),
             V("fecha_limite", "Fecha límite, si la hay", "17/12/2026"), V("enviado_por", "Quien distribuyó", "Daniel Quirós Arias")]),
        new("distribucion.asignada", "Asignación a un funcionario", "La jefatura o el personal administrativo asigna un documento con indicaciones y plazo. Siempre va por correo.",
            "Se le asignó {documento}", "{asignado_por} le asignó este documento. Indicación: {indicacion} Plazo: del {fecha_inicio} al {fecha_limite} (vence {plazo}).",
            [Doc, V("asignado_por", "Quien asignó", "Mariela Jiménez Brenes"), V("indicacion", "Indicaciones", "Prepare un borrador de respuesta para mi firma."),
             V("fecha_inicio", "Fecha de la asignación", "14/12/2026"), V("fecha_limite", "Fecha límite", "17/12/2026"), V("plazo", "Cuándo vence, en palabras", "en 3 días")]),
        new("distribucion.recordatorio", "Recordatorio de asignación", "Dos días antes, el día del vencimiento y mientras siga vencida. Siempre va por correo.",
            "Recordatorio: {documento} {cuando}", "Tiene asignado este documento con fecha límite {fecha_limite}. Indicación: {indicacion}",
            [Doc, V("cuando", "«vence en 2 días», «vence hoy» o «venció hace 3 día(s)»", "vence en 2 días"), V("fecha_limite", "Fecha límite", "17/12/2026"),
             V("indicacion", "Indicaciones de la asignación", "Prepare un borrador de respuesta para mi firma.")]),
        new("distribucion.vencida", "Asignación vencida (a quien asignó)", "Al día siguiente del vencimiento, a la jefatura o asistente que asignó.",
            "Venció la asignación de {documento}", "{funcionario} no la ha atendido; la fecha límite era el {fecha_limite}.",
            [V("documento", "Código del documento", "DOC-2026-000076"), V("funcionario", "Funcionario asignado", "José Chaves Ulate"), V("fecha_limite", "Fecha límite", "17/12/2026")]),
        new("distribucion.escalada", "Escalamiento de lo vencido", "A la jefatura de la unidad cuando un trámite lleva los días de atraso configurados; al doble, a la jefatura superior.",
            "Escalamiento: {documento} lleva {dias} día(s) vencido", "Está a cargo de {responsable}; la fecha límite era el {fecha_limite}. Se le avisa como {nivel}.",
            [V("documento", "Código del documento", "DOC-2026-000076"), V("responsable", "Persona o unidad a cargo", "José Chaves Ulate"), V("dias", "Días de atraso", "3"),
             V("fecha_limite", "Fecha límite", "17/12/2026"), V("nivel", "«jefatura de la unidad» o «jefatura superior»", "jefatura de la unidad")]),
        new("distribucion.acuse", "Acuse de recibido de la unidad", "A quien distribuyó el documento, cuando la unidad da el acuse de recibido.",
            "{unidad} acusó recibo de {documento}", "",
            [V("documento", "Código del documento", "DOC-2026-000076"), V("unidad", "Unidad que acusó recibo", "Finanzas")]),
        new("distribucion.atendida", "Documento atendido", "A quien distribuyó o asignó, cuando se atiende.",
            "{documento} fue atendido", "{respuesta}",
            [V("documento", "Código del documento", "DOC-2026-000076"), V("respuesta", "Respuesta o gestión realizada", "Se envió la información a la Administración Tributaria."),
             V("atendido_por", "Quien lo atendió", "José Chaves Ulate")]),
        new("distribucion.devuelta", "Documento devuelto", "A quien distribuyó o asignó, cuando la persona lo devuelve.",
            "{documento} le fue devuelto", "{motivo}",
            [V("documento", "Código del documento", "DOC-2026-000076"), V("motivo", "Motivo de la devolución", "Corresponde a Operaciones."), V("devuelto_por", "Quien lo devolvió", "José Chaves Ulate")]),
        new("distribucion.reasignada", "Trámites reasignados", "A quien deja trámites que la jefatura reasignó a otra persona.",
            "{cantidad} trámite(s) pasaron a {a}", "{reasignado_por} reasignó: {documentos}. Motivo: {motivo}",
            [V("documentos", "Códigos de los documentos", "DOC-2026-000076, DOC-2026-000081"), V("cantidad", "Cantidad", "2"), V("a", "Nueva persona a cargo", "José Chaves Ulate"),
             V("reasignado_por", "Quien reasignó", "Mariela Jiménez Brenes"), V("motivo", "Motivo", "Vacaciones del 16 al 30 de diciembre.")]),
        new("delegacion.asignada", "Suplencia asignada", "Al suplente, cuando se registra una suplencia a su cargo.",
            "Atenderá la suplencia de {titular}", "Del {desde} al {hasta}{jefatura}. Motivo: {motivo}",
            [V("titular", "Persona a quien suple", "Mariela Jiménez Brenes"), V("desde", "Primer día", "15/12/2026"), V("hasta", "Último día", "31/12/2026"),
             V("jefatura", "Si incluye la jefatura de la unidad", ", con la jefatura de Finanzas"), V("motivo", "Motivo de la ausencia", "Vacaciones"),
             V("registrada_por", "Quien la registró", "Mariela Jiménez Brenes")]),
        new("suplencia.reasignar", "Ausencia con trámites asignados", "A la jefatura, cuando se registra la suplencia de alguien de su unidad que tiene trámites sin atender.",
            "{titular} tiene {tramites} trámite(s) sin atender y estará ausente",
            "{suplente} lo suple del {desde} al {hasta} y verá esos trámites en su bandeja. Si prefiere que pasen a otra persona, puede reasignarlos.",
            [V("titular", "Titular", "José Chaves Ulate"), V("suplente", "Suplente", "Silvia Navarro Rojas"), V("desde", "Primer día", "15/12/2026"),
             V("hasta", "Último día", "31/12/2026"), V("tramites", "Trámites asignados abiertos", "3")]),
        new("suplencia.devueltos", "Trámites devueltos al terminar la suplencia", "A titular y suplente, cuando lo reasignado por la suplencia vuelve a la titular.",
            "Volvieron a su bandeja {tramites} trámite(s)",
            "Terminó la suplencia de {suplente}: los trámites que se le habían reasignado y siguen sin atender vuelven a usted, con su fecha límite.",
            [V("titular", "Titular", "José Chaves Ulate"), V("suplente", "Suplente", "Silvia Navarro Rojas"), V("tramites", "Trámites devueltos", "2")]),
        new("delegacion.registrada", "Suplencia registrada por otra persona", "Al titular, cuando un administrador registra su suplencia.",
            "Se registró su suplencia", "{suplente} atenderá su bandeja del {desde} al {hasta}{jefatura}. Registrada por {registrada_por}.",
            [V("suplente", "Suplente", "José Chaves Ulate"), V("desde", "Primer día", "15/12/2026"), V("hasta", "Último día", "31/12/2026"),
             V("jefatura", "Si incluye la jefatura de la unidad", ", con la jefatura de Finanzas"), V("registrada_por", "Quien la registró", "Silvia Mora Rojas")]),
        new("delegacion.revocada", "Suplencia terminada", "A titular y suplente, cuando la suplencia se termina antes de tiempo.",
            "Terminó la suplencia de {titular}", "{suplente} ya no atiende la bandeja de {titular}. La terminó {revocada_por}.",
            [V("titular", "Titular", "Mariela Jiménez Brenes"), V("suplente", "Suplente", "José Chaves Ulate"), V("revocada_por", "Quien la terminó", "Mariela Jiménez Brenes")]),
        Texto("solicitud.asignada", "Solicitud de información asignada", "Se le asigna la atención de una solicitud de información.", "Solicitud de información asignada", "Plazos promedio de pago a proveedores."),
        Texto("acceso.municipal", "Acceso de una municipalidad a un expediente", "Una persona de un gobierno local pide desde el portal consultar un expediente de su unidad (a la jefatura).",
            "Acceso solicitado a EXP-2026-0004", "Municipalidad de Escazú (Encargada de Catastro) pide consultar «Convenio de cooperación». Apruébelo o rechácelo."),
        Texto("acceso.aporte", "Documento subido por una municipalidad", "Una persona con acceso de carga sube un documento a un expediente; queda por revisar e incorporar.",
            "Documento por revisar en EXP-2026-0004", "Municipalidad de Escazú subió «Plano catastrado». Revíselo, complete sus datos e incorpórelo al expediente."),
        Texto("disposicion.mensual", "Disposición del mes", "Cada mes: lo que ya cumplió su plazo de conservación y debe ir a acta (Ley 7202).",
            "Disposición del mes: 12 por transferir y 4 por disponer", "Ya cumplieron su plazo de conservación 12 para transferencia y 4 para eliminación o conservación permanente."),
        Texto("transferencia.recordatorio", "Recordatorio de transferencia", "Se acerca una transferencia del cronograma (15, 7 y 1 día antes).",
            "Transferencia de Proveeduría en 7 días", "Programada para el 22/12/2026. Prepare la lista de remisión."),
        Texto("correo.urgente", "Correo urgente capturado", "Un buzón de captura recibe un asunto con plazo perentorio (amparo, notificación judicial, requerimiento).",
            "Correo urgente: DOC-2026-000123", "Recurso de amparo (plazo perentorio de la Sala Constitucional). Llegó al buzón «Correspondencia»."),
        Texto("correo.capturado", "Correos capturados", "Un buzón de captura registra correos nuevos como documentos.",
            "3 correo(s) capturados de «Correspondencia»", "DOC-2026-000120, DOC-2026-000121, DOC-2026-000122"),
        Texto("privacidad.incidente", "Vulneración de datos personales", "Se registra una vulneración de seguridad de datos personales (Ley 8968).",
            "Vulneración de datos VDP-2026-001", "Avise a las personas afectadas antes del 22/12/2026."),
        Texto("privacidad.incidente_vencido", "Aviso de vulneración vencido", "Venció el plazo para avisar a las personas afectadas por una vulneración de datos.",
            "Plazo vencido: VDP-2026-001", "Venció el 22/12/2026 el plazo para avisar a las personas afectadas por la vulneración de datos."),
        Texto("solicitud.subsanada", "Solicitud subsanada", "La persona aporta lo que se le previno; el plazo de respuesta corre de nuevo (Ley 10554).",
            "Solicitud subsanada: SOL-2026-0012", "La persona aportó lo que se le previno. Vence el 22/12/2026."),
        Texto("solicitud.portal", "Solicitud recibida por el portal", "Entra una solicitud de información por el portal ciudadano.", "Nueva solicitud de información SOL-2026-0012", "Recibida por el portal ciudadano."),
        Texto("solicitud.prorrogada", "Solicitud prorrogada", "Se prorroga el plazo de una solicitud de información.", "Se prorrogó la solicitud SOL-2026-0012", "Nuevo plazo: 22/12/2026."),
        Texto("solicitud.respondida", "Solicitud respondida", "Se responde una solicitud de información.", "Se respondió la solicitud SOL-2026-0012", "Respuesta enviada a la persona solicitante."),
        Texto("solicitud.desistida", "Desistimiento de solicitud", "La persona solicitante desiste.", "Se registró el desistimiento de la solicitud SOL-2026-0012", "La persona ya no requiere la información."),
        // ── Redacción y firma ──
        Texto("borrador.revision", "Borrador por revisar", "Le envían un borrador para su revisión.", "Borrador por revisar", "Oficio de respuesta a la Administración Tributaria."),
        Texto("borrador.devuelto", "Borrador devuelto", "Le devuelven un borrador con observaciones.", "Borrador devuelto con observaciones", "Ajuste el segundo párrafo."),
        Texto("correo.prueba_fallida", "Falla la prueba diaria del correo", "A quienes administran los parámetros, si el correo de prueba diario no sale.",
            "El correo de prueba no salió", "La prueba diaria del correo falló: el servidor rechazó la conexión. Las personas podrían no estar recibiendo sus avisos."),
        Texto("congelamiento.aviso", "Congelamiento legal", "A responsables de expedientes y documentos que quedan retenidos por un litigio, una auditoría o una investigación.",
            "Congelamiento legal CL-2026-001: no elimine ni altere", "«Auditoría de compras 2025» (oficio AI-045-2026). Expedientes a su cargo quedaron retenidos: consérvelos tal como están hasta que se levante."),
        Texto("firma_externa.firmada", "Firma de una persona externa", "A quien invitó a firmar, cuando la persona externa firma.",
            "María Pérez firmó DOC-2026-000123", "Firmó «Contrato de servicios» con código por correo. La constancia está en la ficha del documento."),
        Texto("firma_externa.rechazada", "Firma externa rechazada", "A quien invitó a firmar, cuando la persona externa no firma.",
            "María Pérez no firmó DOC-2026-000123", "Motivo: el monto no coincide con la oferta."),
        Texto("firma_sobre.turno", "Le toca firmar (sobre)", "A una persona de la institución, cuando le llega su turno en un sobre de firma.",
            "Documento para firmar: DOC-2026-000123", "Ana Rojas le pidió firmar «Contrato de servicios». El enlace llegó a su correo."),
        Texto("sesion.convocatoria", "Convocatoria a sesión", "A los miembros e invitados del órgano colegiado, cuando la Secretaría convoca o actualiza la convocatoria.",
            "Convocatoria: sesión ordinaria JD-43-2026", "Martes 22/12/2026 a las 16:00, Sala de sesiones. El orden del día sellado está en la sesión."),
        Texto("sesion.cancelada", "Sesión cancelada", "A los miembros del órgano, cuando se cancela una sesión ya convocada.",
            "Se cancela la sesión JD-43-2026", "La sesión del 22/12/2026 no se celebrará. Motivo: falta de quórum anunciada."),
        Texto("acta.borrador", "Borrador del acta para revisión", "A los miembros del órgano, cuando la Secretaría circula el borrador del acta.",
            "Borrador del acta JD-43-2026 para revisión", "Revise el borrador y envíe sus observaciones antes del 05/01/2027."),
        Texto("acta.observacion", "Observación al acta", "A la Secretaría del órgano, cuando un miembro hace una observación al borrador del acta.",
            "Observación al acta JD-43-2026", "Gabriela Ureña: en el artículo 3 debe decir «licitación» y no «contratación directa»."),
        Texto("acta.observacion_resuelta", "Observación al acta resuelta", "Al miembro que hizo la observación, cuando la Secretaría la incorpora o la rechaza.",
            "Su observación al acta JD-43-2026", "Se incorporó al borrador del acta."),
        Texto("acta.firma", "Acta para firma", "A quienes deben firmar el acta aprobada (Presidencia, votos en contra y, si aplica, la Secretaría).",
            "Acta JD-43-2026 para su firma digital", "El acta fue aprobada y emitida. Fírmela digitalmente desde el documento."),
        Texto("acta.transcripcion", "Transcripción de la grabación", "A quien pidió transcribir la grabación de una sesión, cuando termina o si falla.",
            "Transcripción lista: sesión JD-43-2026", "Revise las voces y los artículos y agregue las intervenciones al acta."),
        Texto("acta_reunion.lista", "Minuta de reunión lista para revisar", "A quien grabó la reunión, cuando la transcripción y la propuesta de la minuta terminan o si fallan.",
            "Minuta lista para revisar: Reunión de coordinación", "Revise los acuerdos propuestos y páselos al documento."),
        Texto("acta_reunion.observaciones", "Minuta para observaciones", "A los participantes del personal, cuando se les envía el documento de la minuta para que propongan ajustes.",
            "Minuta para sus observaciones: Reunión de coordinación", "Revise el texto y proponga ajustes si hace falta: la jefatura los aprueba antes de que pasen al documento. Tiene 3 días hábiles: hasta el 31/12/2026."),
        Texto("acta_reunion.observacion", "Observación a una minuta", "A la jefatura de la unidad, cuando un participante propone un cambio al cuerpo de la minuta.",
            "Observación a la minuta: Reunión de coordinación", "Silvia Navarro propone un cambio en un párrafo. Apruébela para que pase al documento o descártela."),
        Texto("acta_reunion.observacion_resuelta", "Observación a una minuta resuelta", "A quien hizo la observación, cuando la jefatura la aprueba o la descarta.",
            "Su observación a la minuta «Reunión de coordinación» fue aprobada", "El cambio pasó al documento de la minuta."),
        Texto("acta_reunion.plazo", "Último día para revisar una minuta", "A los participantes que no han respondido, el último día del plazo de revisión de la minuta.",
            "Hoy vence el plazo para revisar la minuta: Reunión de coordinación", "Si no envía observaciones hoy, la jefatura podrá enviar la minuta a firma con el texto actual."),
        Texto("acta_reunion.revision_terminada", "Revisión de una minuta terminada", "A la jefatura, cuando vence el plazo de revisión de la minuta o todos los participantes respondieron.",
            "Terminó la revisión de la minuta: Reunión de coordinación", "Venció el plazo de revisión: ya puede enviar la minuta a firma."),
        Texto("acta_reunion.archivada", "Minuta de reunión archivada", "A los participantes del personal, cuando la minuta de una reunión en la que estuvieron queda emitida y archivada.",
            "Minuta archivada: ACT-ADM-2026-0004", "La minuta de «Reunión de coordinación» quedó en el expediente de minutas de la unidad."),
        Texto("libro_actas.verificacion", "Integridad del libro de actas", "A la Auditoría Interna, cuando la verificación diaria encuentra actas alteradas o ilegibles en un tomo.",
            "Libro de actas: revisar el tomo 38 del Junta Directiva", "La verificación periódica encontró 1 alterada(s), 0 sin leer. Si el daño se confirma, restituya las actas desde el respaldo o consigne la razón de reposición."),
        Texto("acuerdo.asignado", "Acuerdo asignado", "Al responsable, cuando se le comunica un acuerdo del órgano colegiado.",
            "Acuerdo CM-45-12-2026 asignado", "Reparar el puente sobre el río Seco. Vence el 10/12/2026. Indique el avance desde Mis acuerdos."),
        Texto("acuerdo.recordatorio", "Recordatorio de acuerdo", "Al responsable, cuando la Secretaría le envía un recordatorio.",
            "Recordatorio: acuerdo CM-45-12-2026", "Le recordamos que el acuerdo venció el 10/12/2026. Indique el avance o la respuesta."),
        Texto("acuerdo.por_vencer", "Acuerdo por vencer", "Al responsable, 5 y 1 días hábiles antes del vencimiento.",
            "El acuerdo CM-45-12-2026 vence en 5 días hábiles", "Reparar el puente sobre el río Seco. Vence el 10/12/2026."),
        Texto("acuerdo.vencido", "Acuerdo vencido", "Al responsable y a la Secretaría, el día en que el acuerdo vence sin cumplirse.",
            "Venció el acuerdo CM-45-12-2026", "Reparar el puente sobre el río Seco venció el 10/12/2026 sin respuesta."),
        Texto("acuerdo.escalado", "Acuerdo vencido escalado", "A la jefatura del responsable, cuando el acuerdo lleva varios días hábiles vencido.",
            "Acuerdo vencido en su unidad: CM-45-12-2026", "Lleva 7 días hábiles de atraso; responsable: José Chaves."),
        Texto("acuerdo.por_validar", "Cumplimiento por validar", "A la Secretaría del órgano, cuando el responsable marca un acuerdo como finalizado.",
            "Por validar: acuerdo CM-45-12-2026", "José Chaves marcó el acuerdo como finalizado y adjuntó la respuesta."),
        Texto("acuerdo.validado", "Acuerdo cumplido", "Al responsable, cuando la Secretaría valida el cumplimiento.",
            "Acuerdo CM-45-12-2026 cumplido", "La Secretaría validó el cumplimiento del acuerdo."),
        Texto("acuerdo.devuelto", "Cumplimiento devuelto", "Al responsable, cuando la Secretaría devuelve el cierre con observaciones.",
            "Acuerdo CM-45-12-2026 devuelto", "Motivo: falta el informe técnico de la reparación."),
        Texto("acuerdo.suspendido", "Acuerdo suspendido", "Al responsable, cuando el órgano suspende el acuerdo y su plazo queda congelado.",
            "Acuerdo CM-45-12-2026 suspendido", "El plazo queda congelado hasta que se reactive. Motivo: recurso de revisión pendiente."),
        Texto("acuerdo.reactivado", "Acuerdo reactivado", "Al responsable, cuando el órgano reactiva un acuerdo suspendido.",
            "Acuerdo CM-45-12-2026 reactivado", "El acuerdo vuelve a estar en curso. Nuevo vencimiento: 20/12/2026."),
        Texto("acuerdo.sin_efecto", "Acuerdo sin efecto", "Al responsable, cuando otro acuerdo revoca o deroga el suyo, o el órgano acoge un recurso que lo anula.",
            "Acuerdo CM-45-12-2026 sin efecto", "El acuerdo ya no se ejecuta: se archivó. Lo revocó el acuerdo CM-3-20-2026."),
        Texto("acuerdo.corregido", "Acuerdo corregido", "Al responsable, cuando la Secretaría corrige un error material del texto del acuerdo.",
            "Acuerdo CM-45-12-2026 corregido", "Se corrigió un error material del texto (versión 2). La versión anterior sigue disponible en la ficha."),
        Texto("acuerdo.traslado", "Traslado solicitado", "A la Secretaría del órgano, cuando un responsable pide trasladar el acuerdo a alguien de otra unidad.",
            "Traslado solicitado: CM-45-12-2026", "Se pide trasladar el acuerdo a Ana Rojas, de otra unidad. Motivo: el tema es de Tecnología."),
        Texto("acuerdo.traslado_resuelto", "Traslado resuelto", "Al responsable que pidió el traslado, cuando la Secretaría lo aprueba o lo rechaza.",
            "Traslado aprobado: CM-45-12-2026", "La Secretaría aprobó el traslado: el acuerdo ya no está a su cargo."),
        Texto("acuerdo.informes_programados", "Informes periódicos programados", "A los responsables, cuando la Secretaría programa los informes de un acuerdo de seguimiento periódico.",
            "Informes trimestrales del acuerdo CM-45-12-2026", "Presente un informe trimestral hasta el 31/12/2027. El primero vence el 31/03/2027."),
        Texto("acuerdo.informe_presentado", "Informe periódico presentado", "A la Secretaría del órgano, cuando un responsable presenta un informe periódico.",
            "Informe 2 del acuerdo CM-45-12-2026", "El responsable presentó el informe periódico. Revíselo y acéptelo o devuélvalo."),
        Texto("acuerdo.informe_revisado", "Informe periódico revisado", "A los responsables, cuando la Secretaría acepta o devuelve un informe periódico.",
            "Informe 2 aceptado: CM-45-12-2026", "La Secretaría aceptó el informe. El próximo vence el 30/06/2027."),
        Texto("acuerdo.orden_del_dia", "Seguimiento para el orden del día", "A la Secretaría del órgano, en los días previos a una sesión, con los acuerdos que conviene incluir en el orden del día.",
            "Seguimiento de acuerdos para la sesión 46-2026", "Para la sesión del 22/12/2026 hay 4 puntos de seguimiento (acuerdos vencidos: 2, prórrogas por resolver: 2)."),
        Texto("acuerdo.prorroga", "Prórroga solicitada", "A la Secretaría del órgano, cuando un responsable pide más plazo.",
            "Prórroga solicitada: CM-45-12-2026", "José Chaves pide pasar del 10/12/2026 al 20/12/2026. Motivo: espera de materiales."),
        Texto("acuerdo.prorroga_resuelta", "Prórroga resuelta", "Al responsable, cuando la Secretaría aprueba o rechaza su prórroga.",
            "Prórroga aprobada: CM-45-12-2026", "El nuevo vencimiento es el 20/12/2026."),
        Texto("acuerdo.resumen", "Resumen semanal de acuerdos", "A responsables y Secretaría, cada lunes, con sus pendientes, por vencer y vencidos.",
            "Sus acuerdos esta semana", "3 pendientes, 1 por vencer y 1 vencido."),
        Texto("acuerdo.extraccion", "Acta procesada", "A quien subió un acta, cuando la IA terminó de extraer los acuerdos.",
            "Acta de la sesión 12-2026 procesada", "Se extrajeron 6 acuerdos como borradores. Revíselos y acéptelos."),
        Texto("seguridad.archivo_bloqueado", "Archivo bloqueado por el antivirus", "A quienes revisan la bitácora, cuando el antivirus rechaza un archivo subido.",
            "Archivo bloqueado por el antivirus", "Se rechazó un archivo con «Eicar-Test-Signature» en el registro de documentos (subido por jose.chaves). No se guardó."),
        Texto("migracion.continua", "Migración continua", "A quien la programó, cuando la corrida nocturna importó documentos nuevos o falló.",
            "Migración continua: SharePoint · Expedientes", "Se importaron 12 documentos nuevos en 3 expedientes. Descargue el acta en Migración de datos."),
        Texto("rubrica.caida", "RÚBRICA no está disponible", "A quienes administran los parámetros, cuando la firma con RÚBRICA deja de responder.",
            "RÚBRICA no está disponible", "RÚBRICA no respondió. Mientras tanto no se puede firmar con RÚBRICA desde SGDI."),
        Texto("rubrica.restablecida", "RÚBRICA restablecida", "A quienes administran los parámetros, cuando RÚBRICA vuelve a responder.",
            "RÚBRICA volvió a estar disponible", "La firma con RÚBRICA responde de nuevo."),
        Texto("rubrica.actualizada", "RÚBRICA se volvió a publicar", "A quienes administran los parámetros, cuando cambia la versión publicada de RÚBRICA.",
            "RÚBRICA se volvió a publicar", "Cambió de «integración 7830a7046b52» a «integración 91c2d0e4aa10». Pruebe una firma de un oficio con RÚBRICA."),
        Texto("respaldo.restauracion_ok", "Prueba de restauración correcta", "A quienes administran los parámetros, cuando la prueba mensual de restauración del respaldo sale bien.",
            "La prueba de restauración salió bien", "Prueba de restauración correcta del respaldo 20270101T083000Z: 40 de 40 versiones se descifraron con su huella intacta."),
        Texto("respaldo.restauracion_fallida", "Prueba de restauración con problemas", "A quienes administran los parámetros, cuando la prueba mensual de restauración encuentra problemas.",
            "La prueba de restauración encontró problemas", "2 de 40 versiones de la muestra no se pudieron recuperar íntegras."),
        Texto("sgdi.problema", "SGDI tiene un problema", "A quienes administran los parámetros, cuando la vigilancia encuentra errores, lentitud, la base de datos lenta o poco disco.",
            "SGDI tiene un problema", "Queda poco espacio en /datos/archivos: 1,6 GB libres de 50 GB."),
        Texto("sgdi.normal", "SGDI volvió a la normalidad", "A quienes administran los parámetros, cuando el problema que se avisó desaparece.",
            "SGDI volvió a la normalidad", "La vigilancia ya no encuentra problemas."),
        Texto("sgdi.reinicio", "SGDI se reinició seguido", "A quienes administran los parámetros, cuando SGDI arranca dos veces en menos de 15 minutos.",
            "SGDI se reinició seguido", "SGDI arrancó dos veces en 6 minutos. Si nadie lo publicó, revise el registro del contenedor de la API."),
        Texto("borrador.firma", "Documento por firmar", "Un documento aprobado espera su firma.", "Borrador aprobado: listo para firmar", "Circular sobre la transferencia anual de documentos."),
        Texto("documento.firma_suplencia", "Firmado en su suplencia", "Su suplente firma un documento que esperaba su firma.", "Firmado en su suplencia: OF-FIN-2026-0042",
            "Ana Rojas firmó «Respuesta a la consulta» en su suplencia."),
        Texto("documento.emitido", "Documento emitido", "Se emite (firma y numera) un documento que usted redactó.", "Se emitió OF-FIN-2026-0042", "Ya tiene número oficial y quedó registrado."),
        Texto("documento.envio_fallido", "Envío fallido", "No se pudo enviar un documento emitido a sus destinatarios.", "No se pudo enviar OF-FIN-2026-0042", "El correo de un destinatario rechazó el mensaje."),
        Texto("documento.anulado", "Documento anulado", "Se anula un documento que usted registró o tiene en su bandeja.", "Se anuló DOC-2026-000076", "Motivo: registro duplicado."),
        Texto("documento.bloqueo_legal", "Bloqueo legal de documento", "Se aplica un bloqueo legal a un documento.", "Bloqueo legal en DOC-2026-000076", "No se puede eliminar mientras dure el bloqueo."),
        Texto("documento.bloqueo_levantado", "Bloqueo legal levantado", "Se levanta el bloqueo legal de un documento.", "Se levantó el bloqueo legal de DOC-2026-000076", "Vuelve a seguir su plazo normal."),
        // ── Flujos ──
        Texto("flujo.tarea", "Tarea de flujo asignada", "Le asignan una tarea en un flujo de trabajo.", "Tarea de flujo: aprobar", "Aprobación de oficios · DOC-2026-000076."),
        Texto("flujo.fin", "Flujo finalizado", "Termina un flujo que usted inició.", "Finalizó el flujo «Aprobación de oficios»", "Resultado: aprobado."),
        // ── Préstamos ──
        Texto("prestamo.solicitado", "Préstamo por aprobar", "Alguien solicita un préstamo que usted debe aprobar.", "Préstamo físico por aprobar", "Correspondencia con clientes corporativos 2023."),
        Texto("prestamo.aprobado", "Préstamo aprobado", "Se aprueba su solicitud de préstamo.", "Préstamo digital aprobado", "Liquidación presupuestaria 2025, por 7 días."),
        Texto("prestamo.rechazado", "Préstamo rechazado", "Se rechaza su solicitud de préstamo.", "Préstamo rechazado", "El expediente está en consulta del comité."),
        // ── Accesos ──
        Texto("acceso.compartido", "Acceso compartido", "Le comparten un documento o expediente, o un acceso por tipo documental.", "Acceso otorgado a un expediente", "Expediente de personal (30 días)."),
        // ── Gestión de archivo ──
        Texto("expediente.cerrado", "Expediente cerrado", "Se cierra un expediente.", "Se cerró el expediente EXP-2026-0142", "Ya no admite documentos nuevos."),
        Texto("expediente.reabierto", "Expediente reabierto", "Se reabre un expediente.", "Se reabrió el expediente EXP-2026-0142", "Vuelve a admitir documentos."),
        Texto("expediente.bloqueo_legal", "Bloqueo legal de expediente", "Se aplica un bloqueo legal a un expediente.", "Bloqueo legal en el expediente EXP-2026-0142", "No se puede eliminar ni transferir."),
        Texto("expediente.bloqueo_levantado", "Bloqueo de expediente levantado", "Se levanta el bloqueo legal de un expediente.", "Se levantó el bloqueo legal del expediente EXP-2026-0142", "Vuelve a seguir su plazo."),
        Texto("plazos.propuesta", "Propuesta de plazos", "Llega una propuesta de tabla de plazos al comité.", "Propuesta de tabla de plazos", "Serie Correspondencia (CORR)."),
        Texto("plazos.aprobada", "Tabla de plazos aprobada", "Se aprueba una tabla de plazos.", "Se aprobó la tabla de plazos", "Rige desde hoy."),
        Texto("comite.convocatoria", "Convocatoria del comité", "Se convoca a sesión del comité de archivo.", "Convocatoria a sesión del comité", "Sesión ordinaria con un acta en agenda."),
        Texto("acta.propuesta", "Acta por aprobar", "Se propone un acta de disposición.", "Acta por aprobar", "Transferencia de correspondencia 2024."),
        Texto("acta.aprobada", "Acta aprobada", "Se aprueba un acta de disposición.", "Acta aprobada en sesión", "Lista para ejecutarse."),
        Texto("acta.rechazada", "Acta rechazada", "Se rechaza un acta de disposición.", "Acta rechazada", "Falta la valoración de la serie."),
        Texto("transferencia.programada", "Transferencia programada", "Se programa una transferencia al archivo central.", "Transferencia programada", "Correspondencia 2024, el 20/01/2027."),
        Texto("transferencia.recibida", "Transferencia recibida", "El archivo central recibe una transferencia.", "Transferencia recibida", "42 expedientes recibidos."),
        // ── Digitalización ──
        Texto("lote.captura", "Lote de captura", "Avance de un lote de captura o digitalización.", "Lote en control de calidad", "Facturas físicas recibidas en noviembre."),
        // ── Administración del sistema ──
        Texto("preservacion.formatos", "Formatos en riesgo", "La revisión de preservación encuentra formatos en riesgo.", "Formatos en riesgo de obsolescencia", "3 archivos en formatos no recomendados."),
        Texto("preservacion.integridad", "Falla de integridad", "Una versión no coincide con su huella.", "Falla de integridad en un archivo", "La huella SHA-256 no coincide."),
        Texto("almacenamiento.sincronizacion", "Copia secundaria", "Resultado de la sincronización con el repositorio secundario.", "Falló la copia secundaria", "2 archivos no se copiaron."),
        new("feriados.proximo_anio", "Feriados del próximo año", "En diciembre, si el próximo año aún no tiene la Semana Santa registrada.",
            "Calendario de {anio}: falta la Semana Santa", "{mensaje}",
            [V("anio", "Año", "2027"), V("jueves", "Jueves Santo", "25/03"), V("viernes", "Viernes Santo", "26/03"), V("mensaje", "Detalle que arma el sistema", "Registre los feriados de 2027.")]),
        new("busqueda.alerta", "Alerta de búsqueda guardada", "Llega un documento que cumple una búsqueda guardada con alerta.",
            "{titulo}", "{mensaje}",
            [V("titulo", "Título que arma el sistema", "«Contraloría»: llegó DFOE-0123-2026"), V("mensaje", "Detalle que arma el sistema", "Documentos nuevos que cumplen su búsqueda guardada."),
             V("busqueda", "Nombre de la búsqueda", "Contraloría"), V("cantidad", "Cuántos documentos", "1"), V("documentos", "Lista", "DFOE-0123-2026 · Solicitud de información")]),
        // ── Resumen ──
        new("resumen.diario", "Resumen diario de pendientes", "Un aviso por la mañana con lo vencido o por vencer.",
            "Resumen de sus pendientes", "{pendientes}.",
            [V("pendientes", "Lista de pendientes", "1 trámite(s) vencido(s) en su bandeja · 2 borrador(es) esperando su revisión")]),
        new("resumen.unidad", "Informe de la unidad a las jefaturas", "Cada semana o cada mes, a las jefaturas: lo recibido, atendido, vencido y por vencer en su unidad.",
            "Informe {frecuencia} de {unidad}", "{detalle}",
            [V("unidad", "Unidad", "Finanzas"), V("frecuencia", "semanal o mensual", "semanal"), V("periodo", "Período", "del 07/12 al 13/12/2026"),
             V("recibidos", "Recibidos en el período", "12"), V("atendidos", "Atendidos en el período", "9"), V("en_plazo", "Atendidos en plazo", "89 %"),
             V("abiertos", "Abiertos hoy", "6"), V("vencidos", "Vencidos hoy", "1"), V("por_vencer", "Por vencer en 3 días", "2"),
             V("detalle", "Resumen completo", "Del período: 12 recibido(s), 9 atendido(s), 89 % en plazo. Hoy: 6 abierto(s), 1 vencido(s), 2 por vencer en 3 días.")]),
        // ── Seguridad de la cuenta ──
        Texto("seguridad.ingreso_firma", "Ingreso con firma digital", "Ingresó a su cuenta con firma digital.", "Ingreso con su firma digital", "Desde Chrome en Windows, a las 08:15."),
        Texto("seguridad.usuario_firma_vinculada", "Firma digital vinculada", "Su cuenta quedó ligada a su firma digital.", "Su firma digital quedó vinculada", "Desde ahora puede ingresar con su tarjeta."),
        Texto("seguridad.usuario_firma_vinculo_no_aprobado", "Vínculo de firma no aprobado", "La administración no aprobó el vínculo de su firma.", "No se aprobó el vínculo de su firma digital", "En Mi perfil verá el motivo."),
        Texto("seguridad.usuario_certificado_nuevo", "Tarjeta de firma distinta", "Se ingresó con un certificado distinto de los usados antes.", "Ingresó con una tarjeta de firma distinta", "Si no fue usted, avise a soporte."),
        Texto("seguridad.invitacion_firma", "Invitación a vincular la firma digital", "Se invita a la persona a vincular su firma digital.", "Vincule su firma digital", "Desde Mi perfil, con su tarjeta y su PIN."),
        Texto("seguridad.usuario_alta", "Cuenta creada", "Se creó su cuenta.", "Se creó su cuenta", "Ya tiene acceso al sistema."),
        Texto("seguridad.contrasena_cambiada", "Contraseña cambiada", "Se cambió la contraseña de su cuenta.", "Se cambió la contraseña de su cuenta", "Se cerraron las demás sesiones."),
        Texto("seguridad.contrasena_restablecida", "Contraseña restablecida", "Una persona administradora restableció su contraseña.", "Se restableció su contraseña", "Cámbiela al ingresar."),
        Texto("seguridad.cuenta_bloqueada", "Cuenta bloqueada", "La cuenta se bloquea por intentos fallidos.", "Su cuenta se bloqueó temporalmente", "Hubo varios intentos de ingreso fallidos."),
        Texto("seguridad.usuario_desbloqueado", "Cuenta desbloqueada", "Se desbloquea su cuenta.", "Se desbloqueó su cuenta", "Ya puede ingresar."),
        Texto("seguridad.usuario_activado", "Cuenta reactivada", "Se reactiva su cuenta.", "Se reactivó su cuenta", "Ya puede ingresar."),
        Texto("seguridad.mfa_activado", "Verificación en dos pasos activada", "Activó la verificación en dos pasos.", "Activó la verificación en dos pasos", "Se le pedirá el código al ingresar."),
        Texto("seguridad.mfa_desactivado", "Verificación en dos pasos desactivada", "Se desactivó la verificación en dos pasos.", "Se desactivó la verificación en dos pasos", "Le recomendamos volver a activarla."),
        Texto("seguridad.mfa_restablecido", "Verificación en dos pasos quitada", "Una persona administradora quitó su verificación.", "Se quitó su verificación en dos pasos", "Configúrela de nuevo."),
        Texto("seguridad.sesiones_revocadas", "Sesiones cerradas", "Se cerraron todas sus sesiones.", "Se cerraron sus sesiones abiertas", "Deberá ingresar de nuevo."),
        Texto("seguridad.usuario_roles_cambiados", "Roles cambiados", "Cambiaron sus roles.", "Cambiaron sus roles en el sistema", "Se actualizaron sus accesos."),
        Texto("seguridad.rol_emergencia_otorgada", "Acceso de emergencia", "Se le otorgó un acceso de emergencia.", "Se le otorgó acceso de emergencia", "Todo lo que haga queda registrado."),
        Texto("seguridad.usuario_identificacion", "Identificación registrada", "Se registró o cambió su identificación.", "Se registró su identificación", "La usa el ingreso con firma digital."),
    ];

    private static readonly Dictionary<string, DefinicionPlantilla> PorTipo = Todas.ToDictionary(d => d.Tipo, StringComparer.Ordinal);

    public static DefinicionPlantilla? De(string tipo) => PorTipo.GetValueOrDefault(tipo);

    /// <summary>Variables que acepta un tipo: las suyas, las comunes y siempre {titulo} y {mensaje}.</summary>
    public static IReadOnlyList<VariablePlantilla> VariablesDe(DefinicionPlantilla d)
    {
        var lista = d.Variables.ToList();
        var propios = d.Variables.ToDictionary(v => v.Codigo, v => (string?)v.Ejemplo);
        if (lista.All(v => v.Codigo != "titulo")) lista.Add(V("titulo", "Título que arma el sistema", Renderizar(d.Titulo, propios)));
        if (lista.All(v => v.Codigo != "mensaje")) lista.Add(V("mensaje", "Detalle que arma el sistema", Renderizar(d.Mensaje, propios)));
        lista.AddRange(Comunes);
        return lista;
    }

    [GeneratedRegex(@"\{([a-z_]+)\}")]
    private static partial Regex Variable();

    /// <summary>Como <see cref="Renderizar"/>, pero null si el texto usa una variable que no se entregó (ni siquiera vacía).</summary>
    public static string? RenderizarCompleto(string plantilla, IReadOnlyDictionary<string, string?> valores)
        => Variable().Matches(plantilla).All(m => valores.ContainsKey(m.Groups[1].Value)) ? Renderizar(plantilla, valores) : null;

    /// <summary>Reemplaza las variables; las que no tienen valor quedan vacías. Colapsa espacios dobles.</summary>
    public static string Renderizar(string plantilla, IReadOnlyDictionary<string, string?> valores)
    {
        var r = Variable().Replace(plantilla, m => valores.TryGetValue(m.Groups[1].Value, out var v) ? v ?? "" : m.Value);
        return Regex.Replace(r, @"[ \t]{2,}", " ").Trim();
    }

    /// <summary>Variables usadas en el texto que el tipo no admite.</summary>
    public static IReadOnlyList<string> Desconocidas(DefinicionPlantilla d, string texto)
    {
        var validas = VariablesDe(d).Select(v => v.Codigo).ToHashSet();
        return Variable().Matches(texto).Select(m => m.Groups[1].Value).Where(c => !validas.Contains(c)).Distinct().ToList();
    }

    /// <summary>Valores de ejemplo para la vista previa.</summary>
    public static Dictionary<string, string?> Ejemplo(DefinicionPlantilla d)
        => VariablesDe(d).GroupBy(v => v.Codigo).ToDictionary(g => g.Key, g => (string?)g.First().Ejemplo);
}
