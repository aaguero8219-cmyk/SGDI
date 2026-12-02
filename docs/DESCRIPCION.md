# Descripción archivística y portal de consulta

*Archivo › Descripción archivística* (permiso **Describir el archivo**, que traen los roles Gestor documental y Archivista).

## ISAD(G)

Se describen cinco niveles: el **fondo**, las **secciones, series y subseries** del cuadro de clasificación y los
**expedientes**. La ficha sigue las siete áreas de la ISAD(G) (2.ª ed.).

Lo que el sistema ya sabe se completa solo y se muestra como «Calculado»; basta escribir para precisarlo:

| Elemento | Se calcula con |
| --- | --- |
| 3.1.1 Código de referencia | Código de país y de la institución (Parametrización › Portal de consulta), serie y código del expediente |
| 3.1.2 Título | Nombre de la empresa, de la serie o título del expediente |
| 3.1.3 Fechas | Fechas extremas de los documentos |
| 3.1.4 Nivel | Fondo, sección, serie, subserie o expediente |
| 3.1.5 Volumen y soporte | Expedientes, documentos, folios y soporte (electrónico o híbrido) |
| 3.2.1 Productor y 3.2.2 Historia | Registro de autoridad elegido o el del área productora |
| 3.3.2 Valoración | Plazos y disposición final de la tabla de retención, declaratoria |
| 3.3.3 Nuevos ingresos | Serie abierta o cerrada |
| 3.4.1 Condiciones de acceso | Nivel de acceso y datos personales de la serie o el expediente, bloqueo legal |

Cada descripción tiene estado (**borrador** o **revisada**) y puede **publicarse** en el portal. Del nivel expediente solo
se publican los del **archivo histórico** y de **acceso público**. En la ficha de un expediente, el botón
*Descripción ISAD(G)* abre su descripción.

## ISAAR(CPF)

La pestaña *Autoridades* reúne los registros de autoridad de los productores: la empresa, sus áreas o personas. Cada
registro cubre las cuatro áreas de la norma: identificación, descripción, relaciones y control. Se puede vincular a un
nodo de la estructura orgánica o de procesos; así, las descripciones de ese productor lo toman solas.

Las relaciones se escriben una por línea: `nombre | asociativa, jerárquica o temporal | fechas | descripción`.

## Exportación

- **EAD 2002** (`GET /api/descripcion/ead`): guía del fondo con el `archdesc` del fondo y un `dsc` con las secciones,
  series y subseries anidadas y, debajo, los expedientes como `c level="file"`.
  - `expedientes=historico` (por defecto), `todos` o `ninguno`.
  - `publico=true` exporta solo lo publicado.
  - La nota del archivero va en `processinfo`.
- **EAC-CPF 2010** (`GET /api/descripcion/autoridades/{id}/eac`): un registro de autoridad con su control, identidad,
  descripción y relaciones.

## Portal público de consulta

Con *Parametrización › Portal de consulta › Portal público del archivo histórico* activado, cualquiera puede consultar
`/consulta` **sin cuenta**:

- el fondo y su descripción;
- las secciones y series publicadas;
- los expedientes publicados de cada serie;
- los productores (registros de autoridad publicados);
- una búsqueda en títulos y en el alcance y contenido.

El portal muestra la descripción, pero no la nota del archivero. De cada expediente muestra solo la **lista** de sus
documentos de acceso público (folio, título, tipo y fecha), **no su contenido**: para consultarlo, la persona lo solicita
al archivo. Las consultas pasan por el límite de solicitudes de las rutas públicas. Con el portal apagado, las rutas
responden «no encontrado».
