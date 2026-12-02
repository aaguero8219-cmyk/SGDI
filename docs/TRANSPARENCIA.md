# Transparencia, datos personales y rendición de cuentas

Funciones para cumplir el derecho de acceso a la información, el derecho de petición y la protección de los datos
personales, y para rendir cuentas al ente rector de archivos. Están pensadas para el marco costarricense (por ejemplo, la
ley de protección de la persona frente al tratamiento de sus datos personales, la ley de regulación del derecho de
petición y la ley del sistema nacional de archivos), pero los plazos y los textos son parametrizables.

> Este documento describe lo que hace el sistema; no sustituye el criterio legal de la organización. Confirme los plazos y
> las normas técnicas vigentes con la asesoría legal y con el ente rector.

## Solicitudes de información

En **Trabajo › Solicitudes de información** (permisos `solicitudes.gestionar` y `solicitudes.atender`):

| Tipo | Plazo por defecto (días hábiles) | Parámetro |
| --- | --- | --- |
| Información pública | 10 | `solicitudes.plazo_informacion` |
| Derecho de petición | 10 | `solicitudes.plazo_peticion` |
| Acceso, rectificación, cancelación u oposición sobre datos personales | 5 | `solicitudes.plazo_datos` |

- **Registro.** Persona solicitante, medio para notificar, canal, asunto, detalle y, si ya está registrado, el escrito
  como documento de SGDI. La fecha de recepción puede ser anterior (hasta un año), nunca futura.
- **Plazo en días hábiles.** Corre desde el día hábil siguiente a la recepción. No cuentan sábados, domingos ni los
  **días no hábiles** registrados en la pestaña del mismo nombre: los anuales (feriados de fecha fija) se repiten cada año y
  los demás solo esa fecha (feriados móviles, asuetos).
- **Semáforo.** En plazo, por vencer (margen de `solicitudes.aviso_dias`), vencida o cerrada. La pantalla muestra
  abiertas, por vencer, vencidas y atendidas en el mes.
- **Asignación.** A una unidad o una persona, que recibe un aviso. Quien solo tiene `solicitudes.atender` ve las
  solicitudes asignadas a ella o a su unidad.
- **Prórroga.** Una sola vez, antes del vencimiento, con motivo y hasta `solicitudes.prorroga_maxima` días hábiles (0
  la deshabilita).
- **Documentos que se entregan.** Solo documentos de **nivel público** o **versiones públicas**. Si el documento es de
  otro nivel, el sistema pide preparar su versión pública.
- **Respuesta.** Concedida, concedida en parte, denegada o inadmisible. Salvo la concedida, exige el **fundamento
  legal**. Se puede ligar el oficio de respuesta. La solicitud queda cerrada y la bitácora indica si se respondió fuera de
  plazo.
- **Desistimiento.** Cierra la solicitud con su motivo.
- **Exportación.** CSV con todas las solicitudes, su plazo, su resultado y si se atendieron en plazo.

Prefijo del consecutivo: `solicitudes.prefijo` (por defecto `SOL-2026-0001`).

## Versiones públicas (tachado irreversible)

En la ficha de un documento en PDF, **Versión pública** (permiso `documentos.version_publica` y nivel *Descargar* sobre
el documento):

1. Se ve cada página y se marcan con el mouse o el dedo las zonas a tachar, o la página completa.
2. **Sugerencias automáticas** sobre la capa de texto: números de identificación, correos, teléfonos y los nombres o
   términos que se indiquen (sin distinguir mayúsculas ni tildes, también de varias palabras). Las páginas escaneadas sin
   texto se marcan a mano.
3. Se indica el **fundamento legal** del tachado (hay textos frecuentes para elegir).
4. Al generar, cada página se convierte en imagen a 150 ppp, las zonas se pintan de negro **sobre los píxeles** y con las
   imágenes se arma un PDF/A nuevo. El resultado no conserva capa de texto, objetos ocultos ni metadatos del original:
   lo tachado no se puede recuperar.

La copia es un documento nuevo (`VPU`), de nivel **público**, ligado a su origen y a la versión de la que salió, con el
fundamento y el número de zonas tachadas. El original lista sus versiones públicas. Todo queda en la bitácora.

Requiere **Poppler** (`pdftoppm`) en el servidor; la imagen de Docker ya lo trae. Sin él, la pantalla lo advierte y no
genera. Máximo 300 páginas por documento.

## Datos personales

- En el **cuadro de clasificación**, cada serie indica si sus documentos contienen **datos personales** o **datos
  sensibles**.
- La ficha del documento y la del expediente lo advierten, y recomiendan preparar una versión pública antes de entregar
  el documento a terceros.
- **Inventario de datos personales** (**Administración › Reportes**, PDF/A o CSV): las series que los contienen, su nivel,
  quién las produce, el acceso sugerido, la retención y cuántos expedientes y documentos hay. Sirve como registro de los
  tratamientos de datos.
- Las solicitudes de acceso, rectificación, cancelación u oposición se tramitan como solicitudes, con su plazo propio.

## Informe anual de desarrollo archivístico

En **Administración › Reportes › Informes archivísticos**, por año, en PDF/A o CSV:

1. Producción documental: documentos por tipo, expedientes abiertos y cerrados, versiones públicas.
2. Estado del fondo por fase, bloqueos legales y carpetas físicas.
3. Tablas de plazos: series por disposición y propuestas resueltas con su acuerdo y su aval externo.
4. Declaratorias de valor científico-cultural.
5. Transferencias ejecutadas y su recepción.
6. Eliminaciones ejecutadas con su aval.
7. Conservaciones (paso al archivo histórico).
8. Sesiones del comité.
9. Préstamos.
10. Digitalización.
11. Solicitudes de información: recibidas, atendidas, en plazo, prorrogadas y vencidas.

La descarga queda en la bitácora.

## API

| Método | Ruta | Permiso |
| --- | --- | --- |
| GET | `/api/solicitudes?vista=&tipo=&estado=&q=`, `/api/solicitudes/{id}`, `/api/solicitudes/resumen` | `solicitudes.gestionar` o `solicitudes.atender` (solo lo asignado) |
| POST | `/api/solicitudes`, `…/{id}/asignar`, `…/{id}/desistir` | `solicitudes.gestionar` |
| POST, DELETE | `/api/solicitudes/{id}/prorroga`, `…/documentos`, `…/documentos/{doc}`, `…/responder` | `solicitudes.gestionar` o asignada |
| GET | `/api/solicitudes/exportar?anio=` | `solicitudes.gestionar` |
| GET, POST, DELETE | `/api/feriados` | consulta: sesión; cambios: `solicitudes.gestionar` o `parametros.gestionar` |
| GET | `/api/calendario/vencimiento?desde=&dias=&tipo=` | sesión |
| GET | `/api/documentos/{id}/versiones/{n}/paginas`, `…/paginas/{p}` | `documentos.version_publica` + nivel Descargar |
| POST | `/api/documentos/{id}/versiones/{n}/sugerencias`, `/api/documentos/{id}/versiones-publicas` | `documentos.version_publica` + nivel Descargar |
| GET | `/api/documentos/{id}/versiones-publicas` | `documentos.ver` |
| GET | `/api/inventarios/datos-personales?formato=` | `reportes.ver`, `clasificacion.gestionar` o `solicitudes.gestionar` |
| GET | `/api/inventarios/informe-anual?anio=&formato=` | `reportes.ver` o `disposicion.gestionar` |

El rol del sistema **Oficial de acceso a la información** reúne los permisos de este módulo.
