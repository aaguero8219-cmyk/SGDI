# Requerimiento: Minuta de reunión asistida

**Estado:** fase 1 desarrollada · **Módulo:** Producción documental · **Tipo documental:** MIN (Minuta de reunión), con plantilla ajustable

## 1. Objetivo

Que cualquier unidad redacte, firme y archive la minuta de una reunión en minutos, sin transcribir a mano ni pasar en
limpio, y sin pasos manuales de archivo. El sistema graba la reunión y transcribe las intervenciones por voces. La IA
extrae los acuerdos y la información relevante. La persona revisa y elige quiénes firman, y la minuta queda archivada sola
en su expediente.

## 2. Alcance

- **Incluye:** reuniones de unidades, comisiones y equipos de trabajo.
- **No incluye:** las sesiones de Junta Directiva o Concejo, que siguen en **Sesiones y actas**. Ese módulo tiene libro
  de actas foliado, transcripción literal (LGAP art. 56), votaciones y firmeza de acuerdos.

## 3. Flujo

| Paso | Qué hace la persona | Qué hace el sistema |
|---|---|---|
| 1. Preparar | Nombre, fecha, hora, lugar, modalidad; usuarios del sistema marcados en una lista (primero los de la unidad) y personas externas agregadas a mano y su asistencia; agenda. | Crea el borrador ACT con la plantilla del tipo y lo liga al expediente anual de actas de la unidad, que abre si no existe. |
| 2. Grabar | Confirma el aviso de grabación a los participantes y graba desde el navegador o el celular. También puede subir un audio o pegar la transcripción de Teams o Zoom. | Graba en partes de 30 s que guarda primero en el equipo (IndexedDB) y sube con reintento automático. Muestra el medidor de nivel y mantiene la pantalla encendida. Al terminar, une las partes y encola la transcripción. |
| 3. Revisar | Asigna cada voz a un participante, escucha cualquier momento desde su marca de tiempo y corrige la propuesta. | Transcribe por voces (Azure AI Speech, Azure OpenAI o Whisper propio). La IA propone resumen, desarrollo por punto, acuerdos con responsable y plazo, pendientes y los datos que faltan. |
| 4. Firmas y documento | Marca quiénes firman y su orden (uno a uno o «Todos los presentes»). | Pone a los firmantes como remitentes del borrador y escribe la minuta en el cuerpo: datos, tabla de participantes, agenda, desarrollo, tabla de acuerdos y pendientes. |
| 4 b. Observaciones | Quien preparó la minuta o la jefatura la envía a los participantes, que tienen 3 días hábiles para revisarla. Los participantes proponen cambios por párrafo o comentarios generales; la jefatura los aprueba, los ajusta o los descarta. | Avisa a los participantes, a la jefatura por cada observación y a quien observó con el resultado. Aplica al cuerpo los cambios aprobados. Recuerda el último día a quien no respondió y avisa a la jefatura al terminar la revisión; no deja enviar a firma con observaciones pendientes ni antes de que termine la revisión. |
| 5. Emisión | Revisa, emite y firma desde la redacción, como cualquier documento. | Archiva la minuta en el expediente, con la grabación y la transcripción como anexos confidenciales. Da acceso y avisa a los participantes del personal. |

## 4. Reglas

1. **Revisión humana obligatoria.** Nada de la IA entra a la minuta sin que la persona la pase al documento, y la emisión
   sigue la revisión y las firmas habituales.
2. **La IA no inventa datos.** Si no se dijo un responsable, un plazo o una cifra, queda en blanco («Por definir») y
   aparece en «Datos por completar».
3. **Política de IA.** Una minuta confidencial o restringida solo se transcribe con un servidor propio y no se envía a la
   IA: recibe la agenda para redactar a mano.
4. **Consentimiento.** Para empezar a grabar hay que confirmar que se avisó a los participantes; queda la fecha y hora
   en la minuta y en la bitácora.
5. **Firmantes.** Personas del personal con permiso de firma, hasta 10, en orden o a la vez. Quien firma recibe acceso
   de edición al expediente de minutas para poder emitir.
6. **Expediente anual.** «Minutas de reunión {año} · {unidad}», de nivel interno, con la serie «ACTA» si existe en el cuadro
   de clasificación.
7. **Anexos.** Grabación y transcripción (texto con «[mm:ss] Nombre: texto»), confidenciales, con acceso para los
   participantes del personal y los firmantes.
8. **Bitácora.** Creación, inicio y fin de la grabación, subida de audio, paso al documento, archivo y apertura del
   expediente.

## 5. Observaciones de los participantes

1. **Quién cambia el cuerpo.** Solo la jefatura vigente de la unidad de la minuta, incluida quien tiene esa unidad como
   adicional. Si la unidad no tiene jefatura vigente, quien preparó la minuta. La regla vale en la revisión, en la
   redacción del documento (el cuerpo que envía otra persona se ignora y el editor aparece bloqueado) y en Word de
   escritorio.
2. **Envío y plazo.** Quien preparó la minuta o la jefatura la envía a los participantes del personal. Tienen **3 días
   hábiles** para revisarla, contados desde el día siguiente al envío, sin sábados, domingos ni los días no hábiles del
   calendario institucional. Cada reenvío abre un plazo nuevo. Vencido el plazo ya no se reciben observaciones ni
   conformidades. Una vez enviada, ya no se puede «volver a pasar la propuesta», porque reemplazaría lo aprobado.
   El botón **Enviar a revisión** está en la pantalla del documento (aviso destacado), en el encabezado de la minuta y en
   su paso 4.
   - **Participantes que se agregan después.** Con la minuta en el documento y en redacción se pueden agregar o quitar
     participantes; al guardar, la tabla de participantes (encabezado «Nombre · Cargo o entidad · Asistencia») y el
     párrafo de datos («Fecha: …») se reemplazan en el cuerpo sin tocar lo demás. Si la tabla no está, se inserta
     después de los datos; si no hay ninguno de los dos, se avisa que la jefatura debe agregarla. Si ya se envió a
     revisión, las personas del personal agregadas reciben el aviso y el plazo se amplía, si hace falta, a 3 días
     hábiles desde ese día.
3. **Tipos de observación.**
   - Reescribir un párrafo, un punto de lista o una celda.
   - Agregar un párrafo o un punto después de otro (no dentro de una tabla).
   - Quitar un párrafo, o vaciar una celda.
   - Observación general: la jefatura la acepta y la incorpora a mano.
4. **Ubicación del párrafo.** Se guarda su posición y su texto. Al aprobar, si la posición ya no coincide, se busca por
   el texto. Si no aparece una única vez, se avisa de un conflicto y la jefatura puede incorporarla a mano y marcarla
   como aprobada, o descartarla.
5. **Resolución.** Aprobar (tal cual o ajustada, con nota opcional) o descartar (con motivo opcional). Quien observó
   puede retirar su observación mientras esté pendiente.
6. **Conformidad.** Cada participante puede dejar constancia de que revisó el texto sin observaciones. La jefatura ve
   quién revisó, quién observó y quién no respondió.
7. **Firma.** Si la minuta tiene participantes del personal que revisar (además de la jefatura y de quien la preparó):
   - no se envía a firma ni se emite sin haberla enviado antes a los participantes;
   - mientras el plazo corre, se espera a quien no ha respondido (responder es dar la conformidad o presentar al menos
     una observación). Si respondieron todos, la revisión termina antes;
   - vencido el plazo, **la jefatura puede enviarla a firma** desde la revisión aunque alguien no haya respondido: se
     entiende que no tiene observaciones. Lo hace en nombre de quien la preparó; si la jefatura es remitente, después la
     emite y firma desde el documento;
   - nunca con observaciones pendientes. Al salir de la redacción, la minuta deja de recibirlas.
8. **Avisos y bitácora.** Avisos `acta_reunion.observaciones`, `acta_reunion.observacion` y
   `acta_reunion.observacion_resuelta`; el último día del plazo, `acta_reunion.plazo` a quien no ha respondido; al
   terminar la revisión, `acta_reunion.revision_terminada` a la jefatura (una sola vez por envío). En la bitácora quedan el envío, cada observación, su resolución y cada edición
   directa del cuerpo.

## 6. Plantilla ajustable

La plantilla «Minuta de reunión» (tipo MIN) ordena el contenido con bloques que el sistema llena al pasar la propuesta al
documento: `{{minuta_datos}}`, `{{minuta_participantes}}`, `{{minuta_agenda}}`, `{{minuta_resumen}}`,
`{{minuta_desarrollo}}`, `{{minuta_acuerdos}}`, `{{minuta_pendientes}}` y `{{minuta_cierre}}`. Además hay datos sueltos
(título, fecha, horas, lugar, modalidad). La organización la ajusta en Tipos documentales › Plantillas. Si la plantilla
no trae bloques, se usa el modelo predeterminado.

## 7. Componentes técnicos

- **Dominio:** `ActaReunion` y `ParteGrabacionActa` (tablas `actas_reunion` y `partes_grabacion_acta`, migración
  `ActasReunion`).
- **Observaciones:** `ObservacionMinuta` (tabla `observaciones_minuta`, migración `ObservacionesMinuta`) y
  `BloquesCuerpo`, que ubica y aplica los cambios por párrafo. Pantalla `/actas-reunion/:id/revision`.
- **API:** `/api/actas-reunion` (crear, ver, guardar, personas, servicios, grabación por partes, subida, audio, texto,
  propuesta, documento).
- **Procesamiento:** servicio en segundo plano `ProcesadorActasReunion`. Transcribe, pide la propuesta a la IA y avisa
  a quien grabó; reintenta lo que quedó a medias tras un reinicio.
- **Archivo:** se engancha a la emisión del borrador (`Redaccion.Emitir` → `ActasReunionApi.AlEmitirAsync`). Si falla,
  no deshace la emisión y queda registrado en el log.
- **Pantallas:** `/actas-reunion` (lista y nueva minuta) y `/actas-reunion/:id` (asistente de cuatro pasos). Hay acceso
  desde «Redactar documento», desde el diálogo «Nuevo documento» y desde la paleta de comandos.
- **Demostración:** con `Demo:Activo` y sin servicios configurados, la transcripción y la propuesta son de ejemplo; no
  se envía audio a ningún servicio.

## 8. Criterios de aceptación (fase 1)

1. Una reunión de una hora se graba en el navegador sin perder audio aunque se caiga la red: las partes se guardan en
   el equipo y se reintentan; si se cierra la pestaña, se recuperan al volver.
2. El borrador con acuerdos está listo para revisar en pocos minutos después de terminar la grabación.
3. La minuta firmada queda archivada en su expediente, con sus anexos, sin ningún paso manual.
4. Cada acuerdo tiene responsable y plazo, o queda señalado como «Por definir».

## 9. Fase 2 (propuesta)

- Firmantes externos por enlace de firma externa.
- Acuerdos convertidos en tareas de seguimiento con vencimientos y alertas.
- Transcripción en vivo durante la reunión.
- Convocatoria desde Outlook o Teams, e importación automática de la grabación de Teams.
- Plazo configurable para conservar la grabación y borrarla después, dejando solo la minuta y la transcripción.
