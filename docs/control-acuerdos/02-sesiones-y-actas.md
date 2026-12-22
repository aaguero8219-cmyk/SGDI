# Sesiones y actas de la Junta Directiva

20 de diciembre de 2026 · Sección nueva del módulo de acuerdos: gestión completa de la sesión y de su acta, desde la convocatoria hasta el asiento en el libro legalizado.

## Base normativa que aplica el sistema

| Norma | Qué exige | Cómo lo aplica el SGDI |
| --- | --- | --- |
| LGAP art. 49 | La Presidencia resuelve el empate con voto de calidad | La votación nominal marca quién preside; en empate decide su voto y el acta lo indica |
| LGAP art. 50 (Ley 10379) | La Secretaría graba la sesión y levanta el acta | Intervenciones con el minuto de la grabación; la grabación se vincula a la sesión como apoyo, fuera del expediente (NTN-006 5.6) |
| LGAP art. 52 | Ordinarias sin convocatoria; extraordinarias con 24 h y orden del día; dispensa si asisten todos y lo acuerdan por unanimidad; sesiones virtuales (inc. 5) | Convocatoria sellada con el orden del día; advertencia si faltan 24 h; para iniciar sin convocatoria en regla se exige la asistencia de todos y la dispensa unánime; modalidad presencial, virtual o híbrida |
| LGAP art. 53 | Quórum de mayoría absoluta; segunda convocatoria con la tercera parte; en virtual cuenta quien está conectado con audio y video | Cálculo con los integrantes con voto (los de su ley o los registrados); al iniciar y en cada votación se verifica que haya quórum |
| LGAP art. 54 | Acuerdos por mayoría absoluta de los presentes; asunto fuera del orden del día solo con dos tercios presentes y urgencia declarada por todos | Cómputo en el servidor; «Asunto urgente» exige los dos tercios presentes y la votación unánime, que queda en el acta |
| LGAP art. 55 | Recurso de revisión: se resuelve al conocerse el acta | No se aprueba un acta con recursos de revisión pendientes contra sus acuerdos |
| LGAP art. 56 (Ley 10379) | Contenido del acta (transcripción literal de las intervenciones); aprobación en la siguiente sesión ordinaria; firmeza inmediata por dos tercios de la totalidad; firman la Presidencia y quienes votaron en contra | Acta generada con asistencia, lugar y hora, deliberación, intervenciones, votaciones y acuerdos; la aprobación se vota en una sesión posterior y da firmeza a los acuerdos; firmeza inmediata validada; firmantes calculados |
| LGAP art. 57 | Voto contrario razonado exime de responsabilidad | El razonamiento del voto en contra se consigna como voto salvado |
| LGAP art. 230 | Abstención por impedimento | Un miembro presente no se «abstiene»: vota o se inhibe con su motivo |
| Ley General de Control Interno art. 22 e | La Auditoría Interna autoriza los libros de actas con razón de apertura (y cierre) | Tomos del libro electrónico abiertos y cerrados solo por la Auditoría, con sus razones en PDF para firma digital |
| Ley 8454 | Equivalencia del documento electrónico firmado | El acta aprobada se emite como documento del SGDI y se firma con firma digital (agente, firma remota o RÚBRICA) |
| NTN-006 (actualización 2026) | Estructura del acta: título «SESIÓN ORDINARIA JD-001-2026», encabezado con número, fecha y hora en letras, miembros en orden jerárquico, ausentes con y sin justificación, ubicación de quien asiste a distancia, capítulos en romanos, artículos, acuerdos numerados desde 1 en cada acta, «ACUERDO FIRME», cierre con hora en letras, nota de corrección antes de las firmas, índice electrónico con huella | Plantilla del acta conforme; numeración anual de tres dígitos compartida por ordinarias y extraordinarias; índice electrónico con huella SHA-256 y su verificación |

El proyecto de ley 25.169 propone cambiar la transcripción literal por un «resumen fiel». Cada órgano tiene la opción «Redacción de las intervenciones» para pasar a resumen fiel si la norma cambia, sin tocar el sistema.

## Flujo

1. **Programar** (Secretaría): tipo, fecha, hora, modalidad, lugar o enlace. Se crean los capítulos I (orden del día) y II (actas) y la asistencia con los miembros.
2. **Orden del día**: puntos por capítulo, expositor, documentos de soporte; botón «Seguimiento de acuerdos» agrega un informe con los vencidos, informes periódicos, cumplimientos por validar, prórrogas, recursos y suspensiones.
3. **Convocar**: PDF sellado con el orden del día en el expediente de la sesión, aviso en la aplicación y por correo a miembros e invitados.
4. **Asistencia y quórum**: presentes, ausentes con o sin justificación, invitados y funcionarios, modalidad, ubicación, horas de ingreso y salida, con voto o sin voto.
5. **Iniciar**: verifica quórum, segunda convocatoria, dispensa de convocatoria o constancia de falta de quórum.
6. **Desarrollo**: deliberación e intervenciones por artículo; votaciones nominales (acuerdo, orden del día, aprobación de actas, otras); el acuerdo aprobado se registra en el control de acuerdos con su número, votación, votantes en contra, firmeza y responsable, y los documentos del punto quedan como soporte.
7. **Levantar la sesión**: hora de cierre; los puntos sin tratar quedan pospuestos; el acta pasa a redacción.
8. **Borrador y observaciones**: se circula a los miembros con fecha límite; cada observación se incorpora o se rechaza con respuesta.
9. **Aprobación**: en la sesión siguiente, capítulo II, se vota la aprobación; los acuerdos ordinarios quedan en firme y se comunican.
10. **Emisión y firmas**: el acta aprobada se emite (sin marca de borrador) y se avisa a quien debe firmar; al completarse las firmas queda «Firmada».
11. **Asiento**: se asienta en el tomo abierto con la huella SHA-256 de la versión firmada, siempre que el tomo sea del año de la sesión y su razón de apertura esté firmada digitalmente. Si no, el acta queda «firmada» y espera.
12. **Libro**: la Auditoría abre el tomo (razón de apertura), verifica la integridad y lo cierra (índice electrónico sellado y razón de cierre). Un acta alterada impide el cierre.

### Tomos del libro de actas electrónico

- **Un tomo por año** (NTN-006 5.4). El tomo agrupa las actas de las sesiones de su año; un acta nunca entra en el tomo de un año anterior al de su sesión. Como el acta de diciembre se aprueba en enero, el tomo del año anterior sigue abierto hasta que se asienta su última acta; mientras tanto, la pantalla avisa que debe cerrarse y abrirse el del año nuevo. Al abrir se puede elegir el año en curso o el anterior (para actas atrasadas).
- **Las razones se firman.** El tomo no recibe actas hasta que la Auditoría Interna firma digitalmente la razón de apertura; al firmarla, «Asentar ahora» asienta en orden las actas que esperaban. El tomo cerrado muestra si falta firmar la razón de cierre.
- **Cierre con actas pendientes.** Si al cerrar quedan actas del año sin asentar (en redacción, aprobación o firma), el sistema lo advierte y pide confirmar; esas actas se asentarán en el tomo siguiente y la bitácora lo registra.
- **Numeración continua.** Los tomos nunca reinician. En el primer tomo electrónico del órgano se indica el número que continúa la serie de los libros en papel (por ejemplo, 38 si el último en papel fue el 37); la razón de apertura lo deja consignado.
- **Corrección y anulación de asientos** (NTN-006 5.3.7). La Auditoría consigna sobre un asiento una *razón de corrección* (el acta y su huella no cambian; queda constancia del error) o una *razón de anulación* (el asiento queda marcado en el índice, nunca se borra, y el acta vuelve a quedar por asentar). Cada razón es un documento que la Auditoría firma digitalmente y aparece en el índice electrónico.
- **Índice electrónico** (NTN-006 5.2.2.1.1). Lleva un identificador único: `IDX-<órgano>-<año>-T<tomo>` para el índice de cierre, con `-P<fecha y hora>` si es el parcial de un tomo abierto y `-R<fecha y hora>` si es un índice repuesto. Indica la función resumen (SHA-256), el resultado de verificar cada huella, la fecha de esa verificación y hasta cuándo vale el último sello de tiempo de cada acta. La huella que cita la razón de cierre es la del archivo del índice tal como se guardó, con el sello institucional si está configurado.
- **Verificación periódica.** Una vez al día el sistema verifica todos los tomos con actas: comprueba la huella de cada acta asentada (las anuladas no cuentan) y la del índice de cierre, y guarda el resultado en el tomo. Si aparece una alteración o un acta que no se puede leer, y no estaba en la verificación anterior, avisa a la Auditoría Interna (rol Auditoría del órgano y quienes tienen `acuerdos.auditar`) y lo registra en la bitácora. La pantalla muestra la última verificación y marca el tomo con «Revisar integridad». Se desactiva con `Actas:VerificarLibros=false`.
- **Preservación (resellado).** Las actas, razones e índices firmados con firma certificada o con RÚBRICA entran al inventario de preservación, y el resellado diario los vuelve a sellar (B-LTA) antes de que venza su último sello. El resellado agrega una versión nueva y **no toca la versión asentada**, que es la que se verifica, así que no produce falsas alteraciones. La columna «Sello hasta» muestra el vencimiento; «—» indica que el acta no está en el inventario (por ejemplo, firmada en RÚBRICA sin servicio de validación) y no se volverá a sellar sola.
- **Reposición del tomo.** Si un tomo se pierde o se daña, la Auditoría consigna una *razón de reposición* sobre todo el tomo (no hay norma nacional para el formato electrónico; se sigue el modelo del libro en papel). El sistema verifica cada acta y la razón deja constancia de cuáles siguen íntegras y cuáles quedan sin reponer; además se emite un índice repuesto. Los asientos no cambian: las actas dañadas se restituyen desde el respaldo y se vuelven a verificar.
13. **Certificaciones**: desde la ficha del acuerdo, la Secretaría emite la certificación sellada con su estado de firmeza.

## Transcripción de la grabación

- Es parte de la **redacción**, después de levantar la sesión: en la pestaña **Acta** (mientras el acta no está aprobada), la Secretaría usa «Subir grabación» (MP3, WAV, M4A, MP4, OGG, WebM, FLAC…, hasta 500 MB). La grabación queda cifrada y ligada a la sesión (tipo documental `GRA`), pero **fuera del expediente de la sesión**: la NTN-006 (5.6) la trata como apoyo para redactar y, aprobada el acta, pasa a valoración documental según el plazo que la tabla de plazos fije para el tipo `GRA` y, si la transcripción está configurada, se transcribe sola en segundo plano; también se puede transcribir una grabación ya vinculada.
- El servicio se elige en **Integraciones › Transcripción de audio**:
  - **Azure AI Speech** (recomendado): transcripción rápida con separación de voces, idioma `es-CR`, hasta 5 horas y 500 MB. Usa como vocabulario los nombres de los asistentes, el órgano, los expositores y los títulos de los puntos, más el «Vocabulario propio» (siglas, cantones).
  - **Azure OpenAI**: despliegue `gpt-4o-transcribe-diarize` (separa voces) o `gpt-4o-transcribe`/`whisper`; archivos de hasta 25 MB.
  - **Servidor propio** compatible con la API de OpenAI (faster-whisper, whisper.cpp): el audio no sale de la institución. Es la única opción para grabaciones confidenciales o restringidas.
- Al terminar se avisa a quien la pidió. Si hay **IA configurada** (Azure OpenAI), propone quién es cada voz (entre los asistentes presentes) y en qué artículo empieza cada tema; si no, se asigna a mano.
- **Revisión**: la Secretaría asigna cada voz a un asistente u otra persona, cambia el artículo de un turno (y de los siguientes que estaban en el mismo), corrige el texto y pulsa «Agregar al acta». Cada turno se agrega como intervención con orador y minuto de la grabación. Los turnos sin artículo no se agregan.
- Orden recomendado: transcribir y revisar → depurar en Word → circular el borrador → aprobación en la siguiente sesión. Si el acta ya está en Word, lo agregado no pasa solo al Word; si el borrador ya se circuló, cambia lo que revisan los miembros (la pantalla lo advierte).
- Nada entra al acta sin esa revisión (art. 56.2 LGAP). La grabación se conserva, ligada a la sesión, para cotejar.

## Formato del acta

- Letra de 12 puntos con interlineado exacto de 23 puntos (NTN-006), membrete con el folio en cada página y pie con «página N de M».
- **Renglones numerados**: cada renglón lleva su número en el margen izquierdo, de forma continua en toda el acta (no se reinicia por página). Así se puede citar «folio 3, renglón 47» y no se puede intercalar texto sin que se note. El espacio entre secciones es un renglón en blanco, también numerado; las firmas no se numeran.
- El Word del acta trae la misma numeración (numeración de líneas de Word, continua) y conserva la rejilla de renglones; si se edita en Word, la numeración se recalcula sola y pasa al PDF al convertirlo.

## Acta en Word y publicación en el portal

- **Depurar en Word**: mientras el acta es borrador (en redacción o circulada para observaciones), la Secretaría pulsa «Editar en Word» en la pestaña Acta. El sistema genera el .docx con el mismo texto, membrete, folio, renglones numerados y firmas del PDF, y lo abre en el editor de oficina (ONLYOFFICE) dentro del SGDI; los cambios se guardan solos. También puede descargarlo, trabajarlo en Word de escritorio y volver a subirlo.
- Desde ese momento el borrador que se circula, el acta que se emite para firma y la que se publica salen de ese Word (lo convierte a PDF el servidor de documentos). Lo que se cambie después en asistencia, deliberación o votaciones ya no pasa solo al acta: se escribe en el Word o se vuelve a generar con los datos («Volver a generar» descarta lo editado; «Descartar el Word» regresa al acta armada con los datos).
- La marca «BORRADOR — SIN APROBAR» y la nota de corrección no se escriben en el Word: se agregan al convertirlo.
- **Al aprobarse el acta ya no se edita.** Si el órgano tiene activado «Publicar en el portal», el acta aprobada se publica sola en el portal de transparencia (Acuerdos → pestaña Actas, con su PDF) y, al quedar firmada, se sustituye por la versión firmada. Se publica el acta completa.
- La Secretaría puede volver a publicarla o retirarla del portal con un motivo, que queda en la bitácora.
- Requiere el servidor de documentos configurado (sección `Oficina`); sin él no se ofrece pasar el acta a Word.

## Permisos

| Quién | Qué hace |
| --- | --- |
| Secretaría del órgano (`acuerdos.registrar` y rol Secretaría en el órgano) | Todo el flujo de la sesión y del acta, certificaciones |
| Miembros del órgano | Ven sus sesiones, el borrador y el acta; hacen observaciones; firman |
| Auditoría (`acuerdos.auditar` o rol Auditoría en el órgano) | Abre, verifica y cierra tomos del libro; consigna razones de corrección, anulación y reposición; recibe el aviso de la verificación periódica |
| Administración (`acuerdos.administrar`) | Configura órganos y miembros (cargo, orden, con o sin voto, integrantes, redacción, firma de la Secretaría) |

## Modelo de datos (migración `ActasSesiones`)

- `sesiones_organo`: columnas nuevas de consecutivo, modalidad, lugar, enlace, horas, estado de la sesión y del acta, convocatoria, quórum, quien preside, circulación, nota de corrección, expediente, firma y asiento. Las sesiones existentes se leen como celebradas y sus actas aprobadas como aprobadas.
- `organos_colegiados`: integrantes, redacción de las intervenciones, firma de la Secretaría. `miembros_organo`: cargo, sin voto, orden.
- Tablas nuevas: `puntos_sesion`, `intervenciones_punto`, `asistentes_sesion`, `votaciones_sesion`, `votos_sesion`, `observaciones_acta`, `documentos_sesion`, `libros_actas`, `asientos_libro_actas`.
- Tipos documentales nuevos: `CNV` convocatoria, `CER` certificación, `LIB` razón de libro legal.
- Migración `LibroActasAnualYNotas`: columnas `anulado` y `anulado_en` en `asientos_libro_actas` (el índice único por sesión ahora excluye los anulados) y tabla `notas_asiento_libro`.
- Migración `LibroActasVerificacionPeriodica`: columnas `verificado_en`, `verificacion_alteradas` y `verificacion_sin_leer` en `libros_actas`. La reposición se guarda en `notas_asiento_libro` con tipo `Reposicion` y asiento 0.
- Migración `TranscripcionSesiones`: tabla `transcripciones_sesion` (grabación, servicio, estado, segmentos reconocidos y propuesta de la IA).
- Migración `ActaWordPortal`: en `sesiones_organo`, el Word del acta (`acta_docx_*`, `version_acta_docx`, `acta_docx_guardado_en`) y el PDF publicado en el portal (`acta_publica_*`, `acta_publicada_en`).

## Puesta en marcha

Ejecute `herramientas\actas-sesiones.ps1`: restaura `dotnet-ef`, compila, genera la migración `ActasSesiones` y corre las pruebas de actas y acuerdos. Después:

1. En **Órganos colegiados**, edite la Junta Directiva: integrantes con voto según su ley, redacción de las intervenciones y si firma la Secretaría.
2. A cada miembro, asígnele su cargo y orden; marque «sin voto» al fiscal o a la secretaría de actas que no vota.
3. La Auditoría Interna abre el primer tomo en **Libro de actas** y firma digitalmente la razón de apertura.
