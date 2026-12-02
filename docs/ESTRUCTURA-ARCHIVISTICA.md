# Estructura archivística y productor de documentos

Todo documento y todo expediente de SGDI queda ligado a quien lo produce: el **área productora** (estructura
orgánica), el **proceso productor** (estructura por procesos) o ambos. Es la base del principio de procedencia: permite
saber de dónde viene cada documento, aplicar el cuadro de clasificación por productor y conservar la trazabilidad
aunque la organización cambie.

La organización decide cómo funciona el sistema; nada de lo que sigue está fijo en el código.

## Las dos estructuras

| | Estructura orgánica | Estructura por procesos |
| --- | --- | --- |
| Qué representa | Las áreas de la organización (quién produce) | Los procesos (para qué se produce) |
| Niveles de ejemplo | Fondo › Subfondo › Sección › Subsección | Macroproceso › Proceso › Subproceso › Procedimiento |
| Liga con unidades | Sí: cada nodo puede corresponder a una unidad administrativa | No |

En **Archivo › Estructura archivística** se administra cada estructura:

- **Niveles**: de 1 a 8, con nombre y orden propios. En cada nivel se indica si **admite documentos**; los niveles
  superiores (por ejemplo, Fondo) suelen ser solo agrupadores. No se puede quitar un nivel que tenga nodos.
- **Nodos**: código único por estructura, nombre, funciones u objetivo, nodo superior, responsable y, en la orgánica,
  la unidad administrativa. Un nodo va siempre en un nivel inferior al de su superior y no puede quedar debajo de sí mismo.
- **Vigencia**: ante una reestructuración el nodo **se cierra** (fecha y motivo, en la bitácora) y se crea el nuevo.
  Lo ya producido conserva su productor; lo nuevo ya no puede usar el nodo cerrado. No se cierra un nodo con nodos
  vigentes debajo, y al cerrar se informa cuántos expedientes abiertos lo tienen.
- **Series que produce**: relación con las series y subseries del cuadro de clasificación. Si el parámetro
  `archivo.validar_serie_productor` está activo, solo se aceptan esas series para ese productor. Al registrar un
  documento, abrir un expediente o crear un lote, las series del área o proceso elegido se ofrecen primero (o solas, si
  el parámetro está activo), y el cuadro de clasificación muestra qué áreas y procesos producen cada serie.
- **Carga masiva**: un CSV (UTF-8, «;» o «,») con las columnas
  `dimension;codigo;nombre;nivel;padre;unidad;responsable;descripcion;vigente_desde` (nivel por su nombre, padre y
  unidad por su código, responsable por su nombre de usuario). Crea los nodos nuevos y actualiza los existentes por
  código; primero se simula y, si hay un solo error, no se guarda nada. La plantilla se descarga desde la pantalla.

Al instalarse, la estructura orgánica se siembra a partir de las unidades administrativas (un fondo y una sección o
subsección por unidad) y lo existente recibe el área de su unidad; los documentos de un expediente toman la del
expediente.

## Modelo de trabajo

Parámetro `archivo.modelo_productor` (también se cambia desde la misma pantalla, con el permiso de parámetros):

| Modelo | Qué se exige a cada documento y expediente |
| --- | --- |
| `Organico` (predeterminado) | Área productora |
| `Procesos` | Proceso productor |
| `Ambos` | Área y proceso |
| `Cualquiera` | Al menos uno de los dos |

## Reglas

- **Herencia**: un documento dentro de un expediente toma el productor del expediente; no se elige aparte. Si se
  mueve a otro expediente toma el del nuevo; si queda suelto conserva el que tenía. Si cambia el productor de un
  expediente, cambia el de todos sus documentos (queda en la bitácora con el antes y el después).
- **Sugerencia**: si no se indica el área, se usa la que corresponde a la unidad de la persona (o a la unidad superior
  más cercana que tenga un área).
- **Validación**: el nodo debe existir, ser de la estructura correcta, estar vigente y estar en un nivel que admita
  documentos. Al editar, lo ya asignado se conserva aunque el nodo haya cerrado su vigencia.
- **Puntos de entrada**: registro y edición de documentos, apertura y edición de expedientes, lotes de digitalización,
  emisión de documentos redactados y migración (columnas `area` y `proceso` con el código del nodo; en la migración se
  aceptan nodos cerrados, porque lo histórico conserva su productor).
- **Pendientes**: al cambiar de modelo, lo existente que no lo cumpla aparece en la pestaña *Pendientes*, donde se
  asigna en bloque (hasta 500 por vez; a un expediente se le asigna junto con sus documentos).
- **Filtros**: las listas de expedientes y documentos y la búsqueda dentro de los archivos filtran por área o proceso,
  incluyendo todo lo que está debajo.

## Dónde aparece el productor

- **Vista agrupada**: en Expedientes y Documentos, un árbol con conteos por área productora, proceso productor o serie
  (`GET /api/expedientes/grupos?por=area|proceso|serie` y `/api/documentos/grupos`, con los mismos filtros de la lista).
  Cada grupo suma lo que está debajo; `sin=area|proceso|serie` lista lo que no tiene ese dato y
  `serie=…&subseries=true` incluye las subseries.
- **Fichas** de expediente y documento, con la ruta completa (Fondo › Sección › Subsección).
- **Índice electrónico del expediente** (PDF sellado): área y proceso productor en el encabezado.
- **Actas de disposición**: cada expediente y documento del acta guarda su productor como texto al proponerla, de modo
  que la evidencia no cambia aunque luego se reestructure la organización.
- **Reportes**: tabla «Por área y proceso productor» con expedientes, abiertos, documentos y expedientes *por
  transferir* (cerrados en gestión con el plazo vencido); cada nodo suma lo que está debajo. Se exporta en CSV.
- **Exportaciones**: inventario de expedientes en CSV (con los filtros de la lista, incluido el productor) y la tabla de
  retención con la columna *Productores*.

## API

| Método | Ruta | Permiso |
| --- | --- | --- |
| GET | `/api/estructura?dimension=` | `expedientes.ver` |
| GET | `/api/estructura/opciones` | sesión iniciada |
| PUT | `/api/estructura/niveles/{Organica\|Procesos}` | `estructura.gestionar` |
| POST / PUT | `/api/estructura/nodos`, `/api/estructura/nodos/{id}` | `estructura.gestionar` |
| POST | `/api/estructura/nodos/{id}/cerrar` | `estructura.gestionar` |
| PUT | `/api/estructura/nodos/{id}/series` | `estructura.gestionar` |
| GET | `/api/estructura/pendientes` | `estructura.gestionar` |
| POST | `/api/estructura/asignar` | `estructura.gestionar` |
| GET | `/api/estructura/personas` | `estructura.gestionar` |
| GET | `/api/estructura/plantilla` | `estructura.gestionar` |
| POST | `/api/estructura/importar?simular=` (multipart, campo `archivo`) | `estructura.gestionar` |
| GET | `/api/expedientes/exportar?estado=&serie=&fase=&area=&proceso=` | `expedientes.ver` |
| GET | `/api/reportes/exportar?seccion=productores` | `reportes.ver` |

Expedientes, documentos, lotes y borradores aceptan `areaProductoraId` y `procesoProductorId`; las listas de
expedientes y documentos y `/api/busqueda` aceptan `area` y `proceso` como filtros. Cuando falta lo que exige el modelo, la respuesta es
400 con el campo (`areaProductoraId` o `procesoProductorId`) y el motivo.
