# Comité, tablas de plazos y transferencias

Funciones para trabajar según la práctica archivística de un sistema nacional de archivos: un comité colegiado que
valora y decide, tablas de plazos que solo cambian por acuerdo y transferencias documentadas entre las fases de archivo.
Todo es parametrizable; con los parámetros desactivados, SGDI sigue funcionando como antes (aprobación por una persona).

## Comité de selección y eliminación (colegiado)

Parámetros (**Parametrización › Archivo**):

| Parámetro | Efecto |
| --- | --- |
| `archivo.comite_colegiado` | Las actas de disposición y las propuestas de tabla de plazos se deciden por acuerdo en sesión; deja de existir la aprobación directa |
| `archivo.comite_quorum` | Integrantes presentes necesarios para votar (por defecto 3) |

En **Archivo › Comité de selección**:

- **Integrantes.** La secretaría (permiso `comite.secretaria`, incluido en el rol Archivista) agrega a las personas con
  el permiso *Aprobar disposición* y les asigna un cargo (presidencia, integrante…). Las bajas quedan registradas.
- **Convocatoria.** La secretaría arma la agenda con las actas por aprobar y las propuestas de plazos en revisión. Un
  mismo punto no puede estar en dos sesiones abiertas. Los integrantes reciben un aviso.
- **Apertura y asistencia.** Al abrir la sesión se registra quién está presente; solo ellos votan.
- **Votación.** Cada integrante presente vota *a favor*, *en contra* o *abstención*, con un razonamiento opcional, y
  puede cambiar su voto mientras la sesión esté abierta. Quien propuso un punto solo puede abstenerse (segregación de
  funciones).
- **Cierre y acuerdos.** Al cerrar:
  - **Con quórum**, cada punto se **aprueba** si tiene más votos a favor que en contra (y al menos uno a favor) y recibe
    un número de acuerdo (`SES-2026-0010-A1`).
  - El acta queda aprobada (se revalida antes: bloqueos legales u otras actas) o rechazada.
  - La propuesta de plazos rige o se rechaza.
  - **Sin quórum**, los puntos quedan pendientes para otra sesión.
- **Minuta.** El acta de la sesión se descarga en PDF/A, con la asistencia, el quórum, los votos razonados y los
  acuerdos.

## Tablas de plazos con aprobación

Parámetro `archivo.tablas_requieren_aprobacion`: con él activo, los plazos (gestión y central) y la disposición final
de una serie **no se editan directamente** en el cuadro de clasificación. La edición directa responde 409 y remite a la
propuesta. Los demás datos de la serie sí se pueden editar, y crear series nuevas sigue permitido.

En **Archivo › Tablas de plazos**:

1. Quien gestiona el cuadro redacta una **propuesta** con la justificación (valor administrativo, legal o histórico)
   y, para cada serie, los plazos y la disposición propuestos. El sistema guarda lo que regía al proponer.
2. La **envía al comité**.
3. La aprueba el comité: en sesión si es colegiado, o una persona con *Aprobar disposición* distinta de quien la redactó.
4. Al aprobarse **rige desde ese día**. Cada serie suma una versión a su historial (plazos, disposición, desde cuándo y
   por qué acuerdo). La primera vez que una serie cambia, lo que regía antes queda como versión 1.

El historial de una serie se consulta en `GET /api/clasificacion/{id}/historial`.

## Aval externo de la tabla de plazos

Parámetro `archivo.tablas_requieren_aval_externo`: con él activo, una propuesta que aprueba el comité (por una persona
o en sesión) queda **por aval externo** y no rige hasta registrar la resolución del ente rector (la comisión nacional de
selección y eliminación de documentos u otro):

- Se registra en **Archivo › Tablas de plazos**, en la propuesta: entidad, número, fecha (no futura) y, si está en SGDI,
  el código del documento.
- Al registrarla, los plazos **rigen desde ese día** y la versión del historial de cada serie guarda la resolución.
- Sin el parámetro, el aval se puede registrar igual sobre una propuesta aprobada, como respaldo.

## Declaratorias de valor científico-cultural

- **Serie.** En el cuadro de clasificación (permiso `clasificacion.gestionar`), con número y fecha de la resolución. La
  disposición pasa a **conservación** y queda una versión en el historial con la declaratoria. Mientras rija, ni la
  edición ni una propuesta pueden cambiarla a eliminación o selección.
- **Expediente o documento suelto.** Desde su ficha (permiso `disposicion.gestionar`). No se registra si está en un acta
  de eliminación en curso.
- Lo declarado **no puede entrar en un acta de eliminación**: la tabla de retención le propone conservación.
- Levantar una declaratoria exige motivo y queda en la bitácora con severidad alta; la disposición de la serie no cambia
  sola (eso es una propuesta).
- El informe anual de desarrollo archivístico lista las declaratorias ([TRANSPARENCIA.md](TRANSPARENCIA.md)).

## Aval externo de la eliminación

Parámetro `archivo.eliminacion_requiere_aval`: con él activo, un acta de **eliminación** aprobada no se puede ejecutar
(409) hasta que se registre el **aval externo**, es decir, la resolución o el acuerdo del ente rector que autoriza
eliminar.

- Se registra en el detalle del acta (**Retención y disposición › Actas**) una vez aprobada: entidad, número de
  resolución, fecha (no futura) y, opcionalmente, el código del documento de SGDI que contiene la resolución.
- Se puede corregir mientras el acta no se haya ejecutado. Cada registro queda en la bitácora (`disposicion.aval`).
- El aval aparece en el detalle del acta y en su inventario de remisión (PDF/A).
- Sin el parámetro, el aval es opcional: se puede registrar igual como evidencia.

## Transferencias y recepción

En **Archivo › Transferencias**:

- **Cronograma anual.** Para cada área productora se programa la fecha de transferencia al archivo central. La tabla
  muestra cuántos expedientes del área ya están **listos**: cerrados en gestión, sin bloqueo legal y con el plazo
  vencido. Cada fila se vincula con su acta y su estado avanza solo: *programada*, *atrasada*, *en curso*,
  *transferida*, *recibida*.
- **Lista de remisión.** Al proponer un acta se guarda, por expediente, el inventario de remisión:
  - serie y productor;
  - fechas extremas (de los documentos);
  - número de documentos;
  - folios (páginas);
  - soporte (electrónico, papel o híbrido);
  - ubicación física.

  Se descarga en PDF/A (con espacios para firmar la entrega y la recepción) o en CSV.
- **Recepción.** Con la transferencia ejecutada, el archivo central coteja la lista expediente por expediente. Lo que
  no llega o llega con diferencias exige una observación, y queda en el acta y en la bitácora con severidad alta. Una
  transferencia se recibe una sola vez.

## Inventarios y guía del fondo

- **Inventario documental.** Por área o proceso, con todo lo que está debajo y opcionalmente por fase, en PDF/A o CSV.
  Solo incluye los expedientes que la persona puede ver.
- **Guía del fondo.** Recorre la estructura orgánica y la de procesos. De cada nodo muestra:
  - sus funciones;
  - las series que produce;
  - el número de expedientes y documentos;
  - las fechas extremas;
  - la distribución por fase (gestión, central, histórico).

  Solo cifras: no incluye títulos.

## API

| Método | Ruta | Permiso |
| --- | --- | --- |
| GET, POST, PUT | `/api/comite/miembros` | `comite.secretaria` (consulta también `disposicion.aprobar`) |
| GET | `/api/comite/pendientes`, `/api/comite/sesiones`, `/api/comite/sesiones/{id}` | `comite.secretaria` o `disposicion.aprobar` |
| POST | `/api/comite/sesiones`, `…/{id}/abrir`, `…/{id}/cerrar`, `…/{id}/anular` | `comite.secretaria` |
| POST | `/api/comite/sesiones/{id}/puntos/{punto}/voto` | `disposicion.aprobar` (integrante presente) |
| GET | `/api/comite/sesiones/{id}/minuta` | `comite.secretaria` o `disposicion.aprobar` |
| GET, POST, PUT, DELETE | `/api/plazos`, `/api/plazos/{id}` | `clasificacion.gestionar` (consulta también `disposicion.aprobar`) |
| POST | `/api/plazos/{id}/enviar` | `clasificacion.gestionar` |
| POST | `/api/plazos/{id}/aprobar`, `…/rechazar` | `disposicion.aprobar` (sin comité colegiado) |
| GET | `/api/clasificacion/{id}/historial` | `expedientes.ver` |
| GET, POST, PUT, DELETE | `/api/transferencias/cronograma` | `disposicion.gestionar` |
| GET | `/api/transferencias/actas/{id}/remision?formato=pdf\|csv` | `disposicion.gestionar` o `disposicion.aprobar` |
| POST | `/api/transferencias/actas/{id}/recepcion` | `disposicion.gestionar` |
| POST | `/api/disposicion/actas/{id}/aval` | `disposicion.gestionar` |
| POST | `/api/plazos/{id}/aval` | `clasificacion.gestionar` |
| POST | `/api/clasificacion/{id}/declaratoria` | `clasificacion.gestionar` |
| POST | `/api/expedientes/{id}/declaratoria`, `/api/documentos/{id}/declaratoria` | `disposicion.gestionar` |
| GET | `/api/inventarios/productor?area=&proceso=&fase=&formato=` | `expedientes.ver` |
| GET | `/api/inventarios/guia` | `expedientes.ver` |
