# SGDI · Manual de usuario

Guía para las personas que registran, consultan, redactan y archivan documentos en el Sistema de Gestión Documental
(SGDI). Lo que cada persona ve depende de sus permisos: si una opción de este manual no aparece en su menú, su rol no
la incluye; solicítela a quien administra el sistema.

## Contenido

1. [Ingresar al sistema](#1-ingresar-al-sistema)
2. [La pantalla principal](#2-la-pantalla-principal)
3. [Registrar un documento](#3-registrar-un-documento)
4. [Buscar y consultar documentos](#4-buscar-y-consultar-documentos)
5. [La ficha del documento](#5-la-ficha-del-documento)
6. [Expedientes](#6-expedientes)
7. [Redactar, revisar y firmar documentos](#7-redactar-revisar-y-firmar-documentos)
8. [Firma digital certificada](#8-firma-digital-certificada)
9. [Recepción, distribución y Mi bandeja](#9-recepcion-distribucion-y-mi-bandeja)
10. [Préstamos](#10-prestamos)
11. [Funciones de archivo](#11-funciones-de-archivo)
12. [Solicitudes de información y versiones públicas](#12-solicitudes-de-informacion-y-versiones-publicas)
13. [Trámites con plazo legal, notificaciones y copias certificadas](#13-tramites-con-plazo-legal-notificaciones-y-copias-certificadas)
14. [Mi perfil y seguridad de la cuenta](#14-mi-perfil-y-seguridad-de-la-cuenta)
15. [Preguntas frecuentes](#15-preguntas-frecuentes)

---

## 1. Ingresar al sistema

SGDI ofrece hasta tres formas de ingreso; la organización decide cuáles habilita:

- **Usuario y contraseña.** Escriba su usuario (o correo) y su contraseña. La primera vez el sistema le pide cambiar
  la contraseña temporal. Si la organización lo exige, también configura la **verificación en dos pasos**: escanee el
  código con una aplicación autenticadora (Microsoft Authenticator, Google Authenticator u otra) y, en cada ingreso,
  digite el código de seis dígitos que muestra.
- **Proveedor de la organización** (por ejemplo Microsoft Entra ID). Use el botón «Ingresar con …»: el ingreso se hace
  en la página del proveedor y vuelve a SGDI.
- **Firma digital.** Con su tarjeta de firma digital y el agente de firma instalado: el navegador muestra un código de
  6 caracteres, el agente se abre, usted digita ese código y su PIN **en el agente** (nunca en el navegador). Use el
  certificado de **autenticación** de la tarjeta.
  Después de cada ingreso con firma recibe un aviso de seguridad (también por correo). Si no fue usted, retire la
  tarjeta, cambie su PIN y avise a la persona administradora.

Después de varios intentos fallidos la cuenta se bloquea temporalmente. La sesión se cierra sola tras un tiempo sin
actividad: un aviso le permite seguir conectado antes de que ocurra.

## 2. La pantalla principal

- **Menú lateral**, agrupado en *Trabajo*, *Archivo*, *Seguridad y auditoría*, *Administración* y *Mi cuenta*. En el
  teléfono se abre con el botón de menú.
- **Campana de avisos**: documentos por revisar o firmar, préstamos, actas, sesiones del comité y otros avisos. Un clic
  en el aviso lleva a la pantalla correspondiente.
- **Apariencia**: tema claro u oscuro, alto contraste, tamaño del texto y la opción de reducir el movimiento.
- **Inicio**: resumen de su trabajo pendiente (borradores, bandeja, préstamos).

**Ir rápido (Ctrl+K).** Escriba el nombre de una pantalla, una acción («nuevo», «registrar», «bandeja») o el código de
un documento o expediente (DOC-2026-…, OFI-0001-2026, EXP-…) y pulse Enter para abrirlo.

## 3. Registrar un documento

**Trabajo › Registrar documento.**

1. Arrastre el archivo a la zona de carga o haga clic para elegirlo. Se aceptan los tipos y el tamaño que defina la
   organización (se indican debajo de la zona).
2. Complete los datos:
   - **Tipo documental** (oficio, informe, contrato…). Debajo aparecen **los que más usa**, para elegirlos con un clic,
     y la descripción del tipo. Si el tipo tiene datos propios (número de factura, monto…), se piden ahí mismo.
   - **Título** y asunto: el título es opcional; si lo deja vacío, se usa el asunto. Luego remitente, destinatario y
     unidades destino.
   - **Más opciones** (plegado, con un resumen como «Uso interno · Sin expediente · Electrónico»): nivel de acceso,
     fecha, soporte, expediente, área y proceso productor, serie y palabras clave. Ya vienen con valores razonables; se
     abre solo si alguno necesita corrección.
     - El **nivel de acceso** (*Público*, *Interno*, *Confidencial* o *Restringido*) clasifica el documento. Lo ven quienes
       participan en él, la jefatura y la asistencia de la unidad, y la administración del sistema.
     - **Expediente**: si el documento pertenece a un trámite, elíjalo; recibe el folio siguiente y hereda su productor
       y su serie. Si la organización exige expediente, este campo queda a la vista.
     - **Serie documental** (para documentos sueltos): define cuánto tiempo se conserva.
3. Pulse **Registrar documento**. El archivo se cifra antes de guardarse y el documento recibe un código consecutivo
   (por ejemplo `DOC-2026-000123`).

**Con IA.** Si la organización activó la IA, el botón **Sugerir datos con IA** propone el título, el asunto, el tipo, la
serie y los demás datos. Solo llena lo que está vacío. Dos cosas más:
- **Puede ir en un expediente abierto.** Si un expediente abierto que usted ve comparte palabras con el documento (y
  mejor si es de la misma serie), aparece con el botón **Usar EXP-…**. Al usarlo, el documento queda en ese expediente.
- **Sugerir apenas elija el archivo.** Marque esta casilla y la sugerencia se pide sola cada vez que elige un archivo,
  sin apretar el botón. Se recuerda en ese navegador.

La IA solo analiza documentos públicos o de uso interno. El texto del archivo se envía a Azure OpenAI.

Los campos marcados con * son obligatorios. Si falta algo, el sistema lo indica junto al campo y lleva el cursor al
primero que debe corregir.

**Registrar varios** sigue el mismo orden: el tipo común primero (con «Los que más usa»), el título de cada archivo es
opcional si tiene asunto, y lo demás está en «Más opciones». **Correspondencia entrante** usa el mismo formulario que
«Registrar documento».

## 4. Buscar y consultar documentos

**Trabajo › Documentos.**

- **Datos del documento**: busque por título, código, asunto, remitente o palabras clave y filtre por tipo, nivel,
  estado, fechas, área productora o proceso. Al elegir un **tipo**, aparecen también sus **datos propios**: por
  ejemplo, «Monto desde / hasta» para facturas o «Ámbito: Internacional» para oficios. El filtro se puede guardar
  como cualquier búsqueda.
- **Dentro del archivo**: busca en el **contenido** de PDF, Word, Excel, texto e imágenes escaneadas (si la
  organización activó el reconocimiento de texto). Use comillas para una frase exacta. Los resultados muestran el
  fragmento donde aparece.

Solo aparecen los documentos en que usted participó (los registró, le llegaron, los redactó, revisó o firmó, o están
en un expediente a su cargo) o que se le compartieron; la jefatura y la asistencia ven además todo lo de su unidad. Cada consulta de una ficha queda
registrada en la bitácora.

**Preguntar en lenguaje natural.** En la barra **Ir a…** (Ctrl + K), escriba una frase de tres palabras o más, por
ejemplo «oficios de Grecia sobre caminos en 2026». La primera opción es **Preguntar: «…»**, que la lleva a la
**Búsqueda inteligente**. Ahí la IA convierte la frase en filtros que usted puede corregir, y respeta sus permisos.

**Ver agrupado.** En Documentos y en Expedientes, el botón **Agrupada** muestra a la izquierda un árbol con cuántos hay
en cada grupo, organizado por **área productora**, **proceso productor** o **serie documental** (las dos estructuras de
clasificación y el cuadro). Al elegir un grupo, la lista muestra lo que contiene, incluido lo que está debajo. «Sin…»
reúne lo que aún no tiene ese dato. En el teléfono, el árbol se abre con **Elegir grupo** También funciona con
**Dentro del archivo**: el árbol cuenta los documentos cuyo contenido coincide con lo que escribió.

**Filtros.** El botón **Filtros** abre todos los criterios (estado, archivo, nivel, serie, área, proceso, fechas y, en
expedientes, «donde soy responsable», con bloqueo legal o con carpeta física). Los filtros activos aparecen como
etiquetas que se quitan con la ✕, y **Limpiar todo** los borra. La lista se puede ordenar, y los filtros quedan en la
dirección de la página: puede guardarla como favorito o compartirla, y el botón Atrás vuelve a la misma vista.

## 5. La ficha del documento

Al abrir un documento verá:

- **Datos** (incluido su productor, su expediente y su folio) y **versiones**. Cada versión guarda su huella SHA-256:
  el botón *Verificar integridad* comprueba que el archivo no se alteró.
- **Visor integrado** para PDF e imágenes, y **comparación de versiones** (texto añadido y quitado).
- **Nueva versión**: suba el archivo corregido; las anteriores se conservan.
- **Editar la ficha**: corrige los datos. Cambiar el nivel de acceso o la unidad es una **reclasificación**: exige nivel
  *Administrar* sobre el documento y un motivo, y queda en la bitácora de seguridad.
- **Mover a otro expediente** o dejarlo suelto (con motivo; el folio anterior no se reutiliza).
- **Compartir**: otorga acceso *Ver*, *Descargar*, *Editar* o *Administrar* a una persona, unidad o rol, con
  vencimiento opcional; también se puede **negar** el acceso de forma explícita.
- **Distribuir** a otras unidades o personas (ver sección 9).
- **Historial**: todo lo que se hizo con el documento, según la bitácora.
- **Anular** (con motivo): el documento queda anulado pero no se borra.
- **Borrar** (permiso *Borrar documentos*): solo para documentos **sin valor de registro**. Quien lo registró lo borra con
  nivel *Editar*; cualquier otra persona necesita *Administrar*. El sistema revisa antes y explica por qué no se puede
  cuando el documento:
  - tiene firmas o sellos, número oficial, o bloqueo o congelamiento legal;
  - se transfirió del archivo de gestión, tiene declaratoria de valor o pertenece a un expediente cerrado;
  - forma parte del libro de actas o es una certificación (actas, asientos, índices, razones);
  - es el índice de un expediente, tiene respuestas, ya se distribuyó o está ligado a una solicitud de información.

  Lo que tiene valor de registro se **anula**, o se elimina por disposición documental.

### Papeleras

**Mi trabajo › Papelera.** Un documento borrado desaparece de búsquedas, listas, expedientes y reportes.

1. **Papelera** (de quien lo borró): durante el plazo del parámetro «Días para recuperar lo anulado o descartado»
   (30 por omisión) se puede **Restaurar** o **Eliminar**.
2. **Papelera de la administración**: recibe lo eliminado de la primera papelera y lo que venció en ella. Solo la ve
   quien tiene *Administrar la segunda papelera* (el rol Administrador funcional). Los documentos se quedan ahí hasta
   que la administración decida:
   - **Recuperar**: vuelve a estar vigente donde estaba;
   - **Eliminar definitivamente**, con motivo: se destruyen el archivo, sus copias de respaldo y el texto indexado.
     La ficha y la bitácora quedan como constancia.

Cada paso queda en la bitácora: borrado, restauración, paso a la segunda papelera, recuperación y eliminación definitiva
(esta última con severidad crítica).

## 6. Expedientes

**Trabajo › Expedientes.** Un expediente agrupa los documentos de un mismo trámite.

- **Abrir expediente**: título, serie documental (define su retención), nivel de acceso, unidad y productor. El código
  se asigna solo.
- Los documentos se **folian** en orden. Al **cerrar** el expediente se genera su **índice electrónico**: un PDF sellado
  con cada documento, su fecha, páginas, folios y la huella de su versión vigente. Un expediente cerrado no admite
  documentos nuevos (se puede reabrir mientras esté en el archivo de gestión).
- Cambiar el nivel de acceso, la unidad o el responsable de un expediente exige nivel *Administrar* y un motivo.
- **Exportar inventario** descarga en CSV la lista filtrada, con su productor.

## 7. Redactar, revisar y firmar documentos

**Trabajo › Redactar documento.**

1. **Nuevo documento**: elija el **tipo documental** (oficio, memorando, informe…). Arriba aparecen los que usted más
   usa, y con muchos tipos puede buscarlos por nombre. Si el tipo tiene una sola plantilla, o una **predeterminada**,
   el borrador se abre directo; con **Otra plantilla** escoge una distinta. También puede empezar **en blanco**.
2. En **Datos** llene destinatarios, asunto y los **datos propios del tipo** (los mismos que se piden al registrarlo:
   quedan en la ficha y sirven en «Buscar por datos del tipo»). El **título es opcional**: si lo deja vacío, se usa
   el asunto. El borrador se guarda automáticamente.
3. En **Quién firma** elija los remitentes. Si usted no tiene permiso de firma, el sistema propone de entrada a la
   jefatura de su unidad; puede cambiarla. Nivel de acceso, expediente y productor están en **Más opciones**, plegado
   con un resumen de lo elegido: ábralo solo si necesita cambiarlos.
4. **Enviar a revisión** a una persona revisora: ella lo **aprueba** o lo **devuelve** con observaciones.
5. Quien firma lo **emite y firma** (o **aprueba y firma**): el sistema asigna el consecutivo, genera el PDF con un
   **código de verificación** y lo registra. **Enseguida se abre la firma digital** (con la tarjeta o en RÚBRICA, según
   lo que tenga habilitado la organización). Si la deja para después, el pendiente queda en sus avisos y se marca como
   atendido cuando firma.

**Usar como base.** Para los documentos que se repiten (el informe mensual, la misma circular a otras unidades), abra
un borrador o la ficha de un documento emitido desde la redacción y pulse **Usar como base**: se crea un borrador nuevo
con el mismo tipo, plantilla, destinatarios, datos y cuerpo, listo para ajustar. No copia el número, las firmas ni el
historial de revisión.

**Mis modelos.** Con **Guardar como modelo** (en el borrador o en la ficha) le pone un nombre, por ejemplo «Informe
mensual a Finanzas». Sus modelos aparecen primero al pulsar **Nuevo documento**: un clic abre un borrador listo para
ajustar. Si guarda otro con el mismo nombre, lo reemplaza; la «x» lo quita de la lista.

Cualquier persona puede comprobar un documento emitido en la página pública de verificación, con el código impreso o
subiendo el archivo.

### Minutas de reunión con grabación e IA

**Trabajo › Redactar documento › Minuta de reunión** (o **Producción documental › Minutas de reunión**). Sirve para las
reuniones de unidades, comisiones y equipos; las sesiones de Junta Directiva o Concejo siguen en **Sesiones y actas**.

1. **Preparar**: nombre de la reunión, fecha, hora, lugar y modalidad. Marque a los **participantes** en la lista de
   **usuarios del sistema**: aparecen primero los de su unidad, se filtran por nombre, cargo o unidad, y **Agregar a toda
   mi unidad** los suma de una vez. A quien no tiene cuenta (invitados, proveedores, otras instituciones) agréguelo a
   mano en **Persona externa**, con nombre, cargo e institución. Indique la asistencia de cada persona. Anote los **puntos de agenda**: escriba cada uno y pulse **Enter**; puede pegar una lista (un punto por línea), y
   reordenarlos con las flechas. La IA ordena la minuta según ellos. Si quiere un
   desarrollo detallado, casi literal, marque la casilla correspondiente; si no, la IA resume cada punto.
2. **Grabar**: confirme que avisó a los participantes que la reunión se graba y pulse el **botón rojo**. Funciona en la
   computadora y en el celular. Puede **pausar** y **reanudar**; el contador, el medidor del micrófono y las partes
   subidas se ven en pantalla. La grabación se guarda en **partes de 30 segundos**, primero en su equipo y luego en el
   sistema: si se cae la red, se reintenta sola, y si se cierra la pestaña, al volver el sistema ofrece **subir lo que
   quedó**. Al terminar pulse **Terminar y transcribir**.
   - También puede **subir el audio** (grabación del celular o de Teams) o **pegar la transcripción** de Teams o Zoom
     («[00:01:05] Nombre: texto») o sus notas.
3. **Revisar**: a la izquierda, la transcripción por voces. Indique **quién es cada voz** si la IA no lo dedujo, y pulse
   cualquier **marca de tiempo** para escuchar ese momento. A la derecha, la **propuesta de la minuta**: resumen, **acuerdos
   con responsable y plazo**, desarrollo por punto y temas pendientes. El recuadro **Datos por completar** muestra lo que
   no se dijo en la reunión (la IA no inventa datos). Todo es editable; **Volver a proponer** rehace la propuesta.
4. **Firmas y documento**: marque quiénes firman (o **Todos los presentes** con permiso de firma) y el
   orden. **Pasar al documento y revisar** abre la minuta en la redacción, ya armada con los datos, los
   participantes, la agenda, el desarrollo y la tabla de acuerdos. Desde ahí se revisa, se emite y se firma como
   cualquier documento.

**Observaciones de los participantes.** El cuerpo de la minuta lo modifica directamente **solo la jefatura** de la
unidad. Las demás personas proponen sus ajustes y la jefatura decide:

1. Quien preparó la minuta (o la jefatura) pulsa **Enviar a revisión**. El botón aparece en el aviso amarillo de la
   pantalla del documento, en el encabezado de la minuta y en su paso 4. Desde ese momento los participantes tienen
   **3 días hábiles** para revisarla (sin fines de semana ni feriados); la revisión muestra hasta qué día y cuántos días
   quedan. El último día, quien no ha respondido recibe un recordatorio. Los participantes del personal reciben un aviso con el enlace a la **revisión de la minuta**. También la encuentran
   en **Minutas de reunión › Para su revisión**.
2. Cada participante hace **clic en un párrafo**, un punto de lista o una celda y elige **Reescribir**, **Agregar
   después** o **Quitar**. Puede anotar el motivo. Antes de enviar ve el cambio marcado: en rojo lo que se quita y en
   verde lo que se pone. Para algo que no es de un párrafo concreto está la **Observación general**. Mientras la
   observación siga pendiente, quien la hizo puede **retirarla**. Si no tiene nada que corregir, pulsa **Revisé: sin
   observaciones**.
3. La jefatura recibe un aviso por cada observación. En la revisión ve el texto con los párrafos observados marcados en
   dorado, y la lista de observaciones con las diferencias resaltadas:
   - **Aprobar**: el cambio pasa al documento tal como se propuso.
   - **Ajustar y aprobar**: la jefatura corrige el texto propuesto antes de aplicarlo, y puede dejar una nota.
   - **Descartar**: el cambio no se aplica. El motivo es opcional y le llega a quien observó.
   - **Editar el cuerpo directamente**: la jefatura escribe sobre el documento sin pasar por observaciones.
4. Quien observó recibe un aviso con el resultado. Si el párrafo cambió desde que se observó, el sistema lo busca por
   su texto. Si ya no lo encuentra, avisa a la jefatura para que incorpore el cambio a mano y la marque como aprobada.
5. **Envío a firma.** Cuando vence el plazo, o antes si todos respondieron, la jefatura recibe un aviso y en la revisión
   aparece **Enviar a firma**. Quien no respondió en el plazo se entiende sin observaciones. Vencido el plazo ya no se
   reciben observaciones. La minuta **nunca se envía a firma ni se emite** con observaciones pendientes, ni antes de
   haberla enviado a los participantes. Una vez enviada a firma, ya no recibe observaciones.

**Agregar participantes después.** Con la minuta ya en el documento se pueden agregar o quitar participantes en el
paso 1 (**Agregar participantes** desde el documento). Al pulsar **Guardar y actualizar el documento**, la tabla de
participantes y los datos de la reunión se actualizan solos en el cuerpo, sin tocar lo demás. Si la minuta ya estaba
en revisión, las personas agregadas reciben el aviso y, si hace falta, el plazo se amplía para que también tengan sus
3 días hábiles.

En la redacción del documento, el editor del cuerpo aparece bloqueado para quien no es jefatura, con un enlace a la
revisión. Si la unidad no tiene jefatura vigente, quien preparó la minuta hace sus veces.

**Plantilla ajustable.** La minuta es un tipo documental propio, **Minuta de reunión**, con su plantilla en
**Administración › Tipos documentales › Plantillas**. Ahí se ajustan el encabezado y el texto, y se ordenan los bloques
que el sistema llena: `{{minuta_participantes}}`, `{{minuta_agenda}}`, `{{minuta_acuerdos}}` y los demás. Un título en
negrita justo antes de un bloque se vuelve encabezado y desaparece si el bloque queda vacío.

**Micrófono.** La primera vez, el navegador pregunta si permite el micrófono: elija **Permitir**. Si lo bloqueó, pulse
el candado de la barra de direcciones, cambie **Micrófono** a **Permitir** y recargue la página.

**Archivo automático.** La primera minuta del año abre el expediente **«Minutas de reunión {año} · {unidad}»**. Al emitirse,
la minuta queda ahí con la **grabación** y la **transcripción** como anexos **confidenciales**. Los participantes del
personal reciben aviso y acceso; si alguna persona firmante es de otra unidad, recibe acceso al expediente para poder
emitirla.

> La transcripción usa el servicio configurado en **Integraciones › Transcripción de audio**, y la propuesta usa la IA
> de la organización. Una minuta **confidencial o restringida** solo se transcribe con un servidor propio y no se envía a
> la IA. En el sitio de demostración, la transcripción y la propuesta son de ejemplo.

### Tipos documentales (administración)

**Administración › Tipos documentales** reúne en una ficha por tipo todo lo que antes estaba en pantallas separadas:

- **General**: nombre, **para qué sirve** (se muestra al elegir el tipo al redactar), plazo de atención y si está activo.
- **Datos propios**: los datos que se piden al **registrar y al redactar** ese tipo (n.º de factura, monto, ámbito…),
  con su tipo de dato y si son obligatorios. Se ven en la ficha del documento y sirven para buscar.
- **Plantillas**: con qué modelos se redacta; desde aquí se crea una nueva o se edita una existente. En la plantilla,
  los datos del tipo aparecen fijos y solo se agregan los **datos extra** propios de esa plantilla.
- **Accesos**: a quién más se le da acceso a todos los documentos de ese tipo.

El recuadro **Para dejarlo listo** indica lo que falta: una descripción, una plantilla activa o, con varias, cuál es la
predeterminada. **Nuevo tipo documental** lo crea y lleva directo a definir su plantilla.

- En la pestaña **Plantillas**, **Hacer predeterminada** deja la plantilla que se abre directo al elegir el tipo.
- Si un dato del tipo no tiene lugar en el diseño de una plantilla, el editor lo avisa y ofrece ubicarlo con un clic.
  Si no se ubica, el dato igual se imprime: se agrega solo al inicio del cuerpo del documento.

## 8. Firma digital certificada

Si la organización la habilitó, en la ficha de un documento aparece **Firmar con firma digital**:

1. Elija si firma o da visto bueno.
2. El navegador muestra un código de 6 caracteres y abre el **agente de firma**.
3. En el agente revise **qué** va a firmar, digite el código del navegador y luego el **PIN** de su tarjeta (lo pide
   el agente o el lector, nunca la página web). Use el certificado de **firma**.
4. El documento recibe una nueva versión firmada (PAdES en PDF, XAdES en XML o CAdES en los demás formatos) y la ficha
   muestra el resultado de la validación.

También se puede **firmar por lote** desde la lista de documentos (marque varios y use *Firmar lote*) y, si la
organización contrató un proveedor, usar **firma remota** sin tarjeta. **Validar firmas** comprueba las firmas de
cualquier versión.

## 9. Recepción, distribución y Mi bandeja

- **Recepción y distribución**: quien recibe la correspondencia la registra (canal, remitente, fecha) y la
  **distribuye** a unidades o personas, *para trámite* o *copia*, con instrucción y fecha límite.
- **Mi bandeja**: lo que le distribuyeron a usted o a su unidad. Marque **recibido** y, cuando lo resuelva,
  **atendido** con su respuesta. Lo vencido se resalta. Con varios pendientes, marque las casillas (o «Seleccionar
  todos») para **acusar recibo**, **atender o archivar** con una misma respuesta, o **devolver** con un mismo motivo,
  todos de una vez. También puede **archivarlos en un expediente** (y marcarlos como atendidos) o **redistribuirlos**
  a otras unidades o personas con los mismos destinos. Si alguno falla, el diálogo queda abierto solo con esos para
  reintentar.
- **Los que más usa**: al redactar o distribuir, las unidades y personas a las que usted envía más aparecen primero;
  un clic las agrega.

## 10. Préstamos

**Archivo › Préstamos.**

- **Solicitar** un expediente que no puede ver o una carpeta física, con motivo y plazo.
- Un préstamo **digital** aprobado le da acceso de lectura mientras esté vigente; puede devolverlo antes.
- Un préstamo **físico** registra la entrega y la devolución de la carpeta.

## 11. Funciones de archivo

Para quienes gestionan el archivo (permisos de archivista, comité o gestión documental):

| Pantalla | Para qué |
| --- | --- |
| **Cuadro de clasificación** | Secciones, series y subseries con sus plazos de retención y disposición final; qué áreas producen cada serie; historial de plazos. |
| **Estructura archivística** | Áreas productoras y procesos, sus niveles, vigencia, responsable y series; pendientes sin productor; carga masiva por CSV. |
| **Tablas de plazos** | Proponer cambios de plazos y disposición; los aprueba el comité y quedan en el historial. |
| **Comité de selección** | Sesiones del comité: agenda, asistencia, votos, acuerdos y minuta. |
| **Retención y disposición** | Expedientes por transferir, conservar o eliminar; actas de disposición; bloqueo legal. |
| **Transferencias** | Cronograma anual, lista de remisión, recepción en el archivo central, inventarios y guía del fondo. |
| **Archivo físico** | Edificios, depósitos, estantes y cajas; ubicación y movimientos de las carpetas. |
| **Digitalización** | Lotes de escaneo con control de calidad por otra persona antes de registrarlos. |

Flujo de una **transferencia**:

1. La transferencia se programa en el cronograma.
2. Se propone el **acta**.
3. El comité la aprueba, en sesión o por una persona, según la organización.
4. Se **ejecuta**: los expedientes pasan al archivo central.
5. El archivo central coteja la **lista de remisión** y registra la **recepción**.

Una **eliminación** sigue el mismo camino y, al ejecutarse, destruye de forma criptográfica todas las versiones: el
acta y los metadatos se conservan como evidencia. Si la organización lo exige, antes de ejecutarla el archivo registra
en el detalle del acta el **aval externo**: la entidad, el número y la fecha de la resolución que autoriza la
eliminación y, si está registrada en SGDI, el código del documento.

## 12. Solicitudes de información y versiones públicas

**Trabajo › Solicitudes de información** (si su rol lo permite):

- Verá las solicitudes asignadas a usted o a su unidad, con un semáforo de plazo en **días hábiles**: en plazo, por
  vencer o vencida.
- En la ficha de la solicitud agregue los **documentos que se entregan**: solo de nivel público o versiones públicas.
- Si necesita más tiempo, pida la **prórroga** antes del vencimiento (una sola vez, con motivo).
- Registre la **respuesta**: si no se concede todo, indique el fundamento legal.

**Versión pública.** En la ficha de un PDF, el botón **Versión pública** abre cada página para marcar lo que no se puede
entregar (nombres, identificaciones, datos de salud…). Use **Buscar y marcar** para que el sistema proponga zonas y
revíselas página por página. Al generar, lo marcado se pinta de negro en la imagen de la página y no se puede recuperar
de la copia. La copia es un documento público nuevo, ligado al original.

Si la ficha de un documento advierte que su serie **contiene datos personales**, prepare una versión pública antes de
entregarlo a terceros.

### Accesos de municipalidades a expedientes

Las personas de gobiernos locales (las 84 municipalidades y los concejos municipales de distrito) pueden consultar expedientes de la empresa desde el portal y, si se les permite, subirles documentos.

- **Cómo lo pide la persona:** con su cuenta del portal entra a **Gobiernos locales** (o **Expedientes** en el menú del portal), elige su municipalidad, indica su cargo, el código del expediente y el motivo. Los expedientes restringidos no se pueden pedir.
- **Quién lo resuelve:** la jefatura de la unidad dueña del expediente (o su responsable, o quien gestiona el expediente con nivel Administrar) recibe el aviso y lo resuelve en **Transparencia › Accesos de municipalidades**: aprueba con una fecha de vencimiento (máximo un año), decide si incluye los confidenciales y si la persona **puede subir documentos**, o rechaza con un motivo. Puede revocarlo en cualquier momento.
- **Habilitar directamente:** quien gestiona el expediente puede habilitar a una persona sin que ella lo pida: en la ficha del expediente, botón **Municipalidades** (o **Habilitar persona** en la pantalla). Se busca la cuenta por el correo exacto con el que la persona se registró en el portal.
- **Qué ve la persona:** los documentos vigentes del expediente, en solo lectura, hasta la fecha de vencimiento. Cada consulta queda en la bitácora.
- **Documentos que suben:** entran como borrador, fuera del expediente. En la pestaña **Documentos subidos**, el responsable los ve, completa el título, el tipo documental, el nivel de acceso y la fecha, y pulsa **Aprobar e incorporar**: quedan registrados en el expediente con su folio, como correspondencia de la municipalidad dirigida a la unidad. También puede **No incorporar** con un motivo. La persona recibe el aviso por correo en ambos casos.
- **Revisión al subir:** cada archivo se analiza con el antivirus antes de recibirlo (si el antivirus no responde, se pide intentar más tarde) y se rechazan los PDF con contenido activo: JavaScript, acciones que ejecutan programas, archivos incrustados o formularios que envían datos. La revisión abre también los objetos comprimidos del PDF, donde suele esconderse ese contenido; un PDF con objetos comprimidos dañados, en un formato que no se puede revisar o que se inflan de forma desmedida también se rechaza. Lo que se detecta queda en la bitácora de seguridad y se avisa a los administradores.
- **Exigir firma digital:** al aprobar o habilitar un acceso con carga de documentos puede marcar «Exigir firma digital». En ese caso los documentos sin firma se rechazan en vez de anotarse (útil en expedientes legales o de contratación). La ficha del acceso muestra «Solo con firma digital».
- **Comprobante de recibido:** por cada documento que sube, la persona puede descargar desde el portal un comprobante en PDF con el número de recibo, la fecha y hora, quién lo presentó, el archivo y su huella SHA-256 y el resultado de la firma. Sirve como prueba de qué se entregó y cuándo.
- **Canal de recepción:** al incorporarse, el documento queda con el canal «Portal web» (código WEB). Si el catálogo de canales no lo tiene, se crea solo; si la organización lo desactivó, el documento queda sin canal.
- **Firma digital:** si el PDF trae firma, se valida contra la jerarquía nacional de certificadores (Ley 8454). Una firma no válida (vencida, revocada, alterada o de un certificador no reconocido) impide subirlo; con firma válida se recibe y se anota quién firmó; sin firma también se recibe y queda anotado «Sin firma digital», a la vista del responsable antes de incorporarlo.
- **La lista de municipalidades** se mantiene en **Parametrización › Catálogos › Municipalidades y gobiernos locales** (agregar, renombrar o desactivar).

### Permisos de lectura para entes externos

La jefatura de un área puede darle a una persona de una organización externa (una municipalidad, un concejo municipal de
distrito, otra institución) acceso de lectura a los expedientes de esa organización. La persona los ve en el portal, sin
tener que pedir expediente por expediente.

- **Entes externos:** se mantienen en **Parametrización › Entes externos**, con su tipo (municipalidad, concejo municipal de
  distrito, institución pública, empresa, organización o persona), provincia y cantón. Se pueden filtrar por tipo («Gobiernos
  locales» reúne municipalidades y concejos) y por provincia.
- **Ligar el expediente a su organización:** al crear o editar un expediente, campo **Organización externa (ente)**.
- **Otorgar el permiso:** **Transparencia › Permisos de entes externos › Otorgar permiso**. Se indica:
  - la organización y el área que custodia los expedientes (la jefatura solo ve sus áreas; la administración, todas);
  - el correo con que la persona se registró en el portal (la cuenta debe tener el correo confirmado) y su cargo;
  - la **vigencia**, desde y hasta (máximo un año; al vencer deja de verlos sin que nadie haga nada);
  - si puede **solo ver** los documentos en pantalla o **ver y descargarlos**;
  - si son **todos los expedientes** del ente en esa área (también los que se abran después) o **solo los que elija**;
  - el **motivo o fundamento** (convenio, trámite, auditoría…).
- **Qué ve la persona:** en el portal, **Expedientes › Expedientes de su organización**, cada expediente con sus documentos
  registrados de acceso público o interno. Los expedientes **confidenciales y restringidos nunca** se incluyen.
- **Control:** el permiso se puede **revocar** en cualquier momento con un motivo. La persona recibe un correo al otorgarlo y al
  revocarlo. Cada consulta y cada descarga queda en la bitácora con el código del permiso.

### Documentos públicos del archivo histórico

En el portal, **Archivo histórico** (`/consulta`) muestra la sección **Documentos públicos**: los documentos de acceso público y
registrados de los expedientes de conservación permanente que el archivo publicó. Cualquiera puede buscarlos por título, código
o tipo, **verlos** en el navegador o **descargarlos**, sin crear una cuenta. También aparecen dentro de cada expediente y en los
resultados de búsqueda. El archivo se entrega solo si pasa la verificación de integridad (huella SHA-256) y cada consulta o
descarga queda en la bitácora.

## 13. Trámites con plazo legal, notificaciones y copias certificadas

### Prevención de una solicitud (Ley 10554)

Si una solicitud de información no se entiende o le falta algo, ábrala y use **Prevenir** dentro de los **3 días hábiles**
siguientes a su ingreso. El plazo de respuesta se detiene y la persona tiene **5 días hábiles** para aclarar desde el portal
(«Requiere su aclaración»). Cuando aclara, o usted registra la subsanación recibida por otro medio, el plazo se reinicia
completo. Si vence sin respuesta, el sistema la archiva por desistimiento y le avisa. La **prórroga** no puede pasar de un mes.

La pestaña **Estadística anual** da, por tipo de solicitud, las recibidas, atendidas, rechazadas, desistidas, en plazo y fuera
de plazo, prórrogas, prevenciones y el promedio de días hábiles: es la base del informe anual que pide la ley.

### Notificación formal de un documento

En la ficha de un documento registrado, la tarjeta **Notificación formal** lo envía al correo que la persona señaló para
notificaciones, con el archivo adjunto y un enlace personal. Queda:

- la **constancia de transmisión** con la huella SHA-256 del documento;
- la fecha en que **se tiene por notificada**: el día hábil siguiente al envío (Ley 8687, art. 38);
- el **acuse**: la fecha, la hora y la IP en que la persona abrió el enlace, si lo abre.

El botón **Constancia** descarga todo eso en PDF para agregarlo al expediente.

### Copia certificada del expediente y tomos

En el expediente, **Copia certificada** arma un solo PDF con la certificación, la relación de documentos (folio, fecha, huella)
y cada documento. Va con el sello electrónico de la institución si está configurado. Los expedientes grandes se dividen solos
en **tomos** de hasta 200 folios, sin partir un documento entre dos tomos. Con la lista **Por tomo…** se certifica un tomo a la vez.

### Atender la bandeja en orden

En **Mi bandeja**, **Atender en orden** abre el primer pendiente. Al terminar, **Siguiente pendiente** abre el próximo sin volver
a la lista. Sirve sobre todo desde el celular, con el sistema instalado como aplicación.

### Correos que entran solos

Si su unidad tiene un **buzón de captura**, los correos que llegan a esa cuenta se registran solos cada pocos minutos, con sus
adjuntos. Si el asunto o el cuerpo traen un número de expediente (por ejemplo `EXP-2026-0042`), quedan archivados ahí. Los
que parecen urgentes (un recurso de amparo, la Contraloría, «urgente») llevan la palabra clave «urgente», y la persona
responsable recibe un aviso.

### El portal como aplicación del celular

Las personas usuarias del portal pueden instalarlo en el celular como una aplicación propia, separada de la del personal:

- **Android (Chrome, Edge, Samsung Internet):** al entrar al portal aparece la franja **Instale el portal como app**; con
  **Instalar** queda en la pantalla de inicio con el nombre y los colores de la empresa.
- **iPhone y iPad (Safari):** la franja explica cómo hacerlo: tocar **Compartir** y luego **«Agregar a inicio»**.
- La franja se puede cerrar; en el pie del portal queda el enlace **Instalar en el celular**.
- Instalada, abre en pantalla completa en el portal y, al mantener presionado el ícono, ofrece accesos directos a
  **Solicitar información**, **Mis solicitudes**, **Consultar una solicitud** y **Verificar un documento**.
- En pantallas de celular, el portal muestra abajo una barra con **Inicio**, **Solicitar**, **Mis trámites** (o **Ingresar**),
  **Consultar** y **Más**.
- Como en la aplicación del personal, en el celular no se guardan datos ni documentos: solo los archivos de la aplicación.
  La única excepción es el borrador de la solicitud, que se explica más abajo.

**Mi cuenta en este celular.** En **Mis solicitudes**, la tarjeta **Mi cuenta en este celular** ofrece dos opciones:

- **Activar avisos.** Llega una notificación al celular cuando un trámite cambia de estado, igual que el correo. Al tocar
  la notificación se abre la solicitud. **Probar** envía un aviso de prueba. Al cerrar la sesión, el celular deja de
  recibir los avisos de esa cuenta. En iPhone y iPad, los avisos solo funcionan con el portal instalado en la pantalla
  de inicio.
- **Agregar este celular.** Crea una llave de acceso. A partir de entonces, en **Ingresar** se puede usar **Ingresar con
  huella o rostro**, o el PIN del celular, sin escribir la contraseña. Se admiten hasta cinco llaves por cuenta y se
  pueden quitar desde la misma tarjeta.

**Adjuntar con la cámara.** Al presentar una solicitud, con cuenta o sin ella, se puede adjuntar de dos maneras:

- **Elegir archivo:** un PDF, JPG o PNG.
- **Fotografiar un documento:** se abre la cámara trasera. Se pueden tomar varias fotos, y cada foto queda como una
  página de un mismo PDF. Las fotos se reducen en el celular antes de enviarse. Admite hasta 20 fotos por documento.

Cada archivo se revisa con el antivirus antes de guardarse. Con cuenta se admiten hasta tres adjuntos al enviar la
solicitud.

**Borrador sin conexión.** Mientras se escribe una solicitud nueva, el tipo, el asunto y el detalle se guardan en el
celular. Si se cierra la app o se pierde la señal, al volver aparece **Recuperamos el borrador que dejó en este celular**.
Lo que no se guarda:

- los datos personales;
- los adjuntos.

Si se pulsa **Enviar solicitud** sin conexión y no hay adjuntos, la solicitud se envía sola cuando vuelve la señal, con
el portal abierto.

**Compartir con el portal.** Con el portal instalado en Android, desde otra aplicación (Archivos, Galería, correo) se puede
tocar **Compartir › Portal**. Se abre una solicitud nueva con los archivos ya adjuntos, hasta tres, y el texto compartido
en el detalle. Sin sesión iniciada, abre **Presentar sin cuenta**, y los archivos se adjuntan al confirmar el correo.

### Trámites, historial, notificaciones y Firma Digital en el portal

**Trámites del portal.** Al pulsar **Nueva solicitud**, el portal muestra arriba los trámites que la organización publicó
(por ejemplo, «Constancia de no adeudo»), y al final **Otra solicitud** para información pública, petición o datos
personales. Al elegir un trámite aparecen:

- sus **requisitos**;
- la unidad que lo atiende y el plazo de respuesta en días hábiles;
- los **datos propios** del trámite (texto, número, fecha o lista de opciones), con asterisco los obligatorios;
- los **documentos obligatorios**, cada uno con su botón **Adjuntar** (PDF, JPG o PNG de hasta 10 MB).

El asunto se llena con el nombre del trámite y el detalle pasa a ser **Observaciones**, opcional. No se puede enviar
mientras falte un dato o un documento obligatorio. La solicitud llega directo a la unidad del trámite, con los datos
escritos en el detalle.

**Historial de la solicitud.** En el detalle de cada solicitud, la tarjeta **Recorrido** muestra:

- **Lo que sigue:** en una frase, qué pasa ahora y qué debe hacer la persona, si le toca algo;
- cada paso con su fecha: recibida, en estudio (con la unidad que la atiende), plazo ampliado, aclaración pedida y
  respondida, documentos que agregó la persona o que le enviaron;
- al final, la fecha límite de respuesta o el cierre (atendida, parcial, denegada, rechazada o desistida).

Nunca muestra quién la atiende por nombre ni notas internas.

**Mis notificaciones.** Con la sesión iniciada, el menú del portal trae **Notificaciones**: las notificaciones formales
que la organización envió al correo de la cuenta. Las que no se han abierto dicen **Sin abrir**. **Abrir documento**
descarga el archivo y deja el mismo acuse que el enlace del correo: fecha, hora e IP. Si no se abre, igual se tiene por
notificada el día hábil siguiente al envío, y la tarjeta lo indica.

**Ingresar con Firma Digital.** Si la organización lo habilitó, **Ingresar** ofrece **Ingresar con Firma Digital**:

1. El portal lleva a RÚBRICA, que muestra un código de 4 dígitos y abre el Agente RÚBRICA.
2. La persona escribe el código en el agente y su PIN en la ventana de Windows.
3. La primera vez, el portal pide **vincular la firma**: con el correo y la contraseña de la cuenta que ya tiene, o
   **Créela con su Firma Digital** (el nombre y la cédula salen del certificado; se confirma el correo con el código
   de siempre). Hay 15 minutos para terminar.
4. Las siguientes veces entra directo con la tarjeta, sin contraseña.

Una firma se vincula a una sola cuenta, y una cuenta a una sola firma. La cédula que se escribe a mano al crear la cuenta
no sirve para entrar con la tarjeta: solo la que comprueba RÚBRICA.

### Datos de entes externos desde Hacienda

Al agregar un ente externo nuevo, escriba su cédula física o jurídica y pulse **Traer de Hacienda**. El nombre se llena solo y
se muestra su situación tributaria.

## 14. Mi perfil y seguridad de la cuenta

**Mi cuenta › Mi perfil**:

- **Contraseña.** Puede cambiarla; el medidor indica su fortaleza.
- **Verificación en dos pasos.** Actívela o vuelva a configurarla.
- **Sesiones.** Verá sus sesiones abiertas en otros equipos y podrá cerrarlas.
- **Avisos por correo.** Indique si los quiere recibir.
- **Firma digital.** Pulse **Vincular mi firma digital** para entrar después con su tarjeta y su PIN, sin contraseña.
  Pasará por RÚBRICA con su tarjeta. Si el nombre del certificado coincide con el de su cuenta, queda lista de una vez.
  Si no, la administración aprueba el vínculo; la tarjeta muestra que está **Por aprobar** y, si lo rechazan, el
  motivo. Si su cuenta ya tiene la cédula, la tarjeta lo indica y no hace falta vincular nada. Si entra con una tarjeta
  distinta de la de siempre (por ejemplo, porque la renovó), le llega un aviso de seguridad: si no fue usted, avise a
  soporte.

Si pierde el teléfono de la verificación en dos pasos, pida a la persona administradora que la restablezca.

## 15. Preguntas frecuentes

**No veo un documento que sé que existe.** No ha participado en él ni se lo han compartido. Pida que se lo compartan o
solicite el expediente en préstamo.

**El sistema me pide un área productora.** La organización exige que todo documento esté ligado a su productor. Elija
el área (o el proceso) que lo produce; si no aparece, la estructura no la tiene vigente: avise a la persona archivista.

**No puedo cambiar la serie o los plazos.** Con tablas de plazos aprobadas, los plazos solo cambian mediante una
propuesta que aprueba el comité.

**Al firmar dice que el código no coincide.** Digite en el agente el código que muestra **su** navegador. Si no inició
usted la firma o el ingreso, cancele: alguien podría estar intentando suplantarle.

**Al entrar me avisa que pronto solo podré ingresar con firma digital.** La organización exigirá la firma a su rol
o a su unidad a partir de esa fecha. Si su cuenta no tiene su cédula, vincule su firma en **Mi perfil** antes de ese
día; después, use **Ingresar con firma digital** en la pantalla de acceso.

**Un documento dice «Indeterminada» al validar la firma.** No se pudo confirmar con el certificador la vigencia del
certificado en ese momento; vuelva a validar más tarde.
