# Preservación digital

*Archivo › Preservación digital* (permiso **Gestionar la preservación digital**, que traen los roles Gestor documental y
Archivista). Reúne lo que asegura que un documento electrónico siga siendo íntegro, legible y transferible a lo largo del
tiempo.

## Verificación periódica de integridad

Cada archivo se guarda cifrado (AES-256-GCM) con la huella SHA-256 de su contenido original. La verificación lo descifra,
autentica el cifrado y compara la huella:

- **Programada**: cada día, a la hora de *Parametrización › Preservación digital › Hora de la verificación* (2:00 por
  defecto), revisa un lote: primero lo nunca verificado y luego lo que lleva más tiempo sin verificarse. El lote se calcula
  para que **todo el acervo se revise al menos una vez en el ciclo** (90 días por defecto; mínimo 100 archivos por día).
- **A pedido**: *Verificar ahora* revisa 200 archivos (`POST /api/preservacion/verificaciones?lote=…`).
- Cada pasada queda en la bitácora (crítica si hay alterados). Un archivo alterado o ilegible (el objeto falta o el cifrado
  no autentica) abre un **fallo de integridad** y avisa a quienes gestionan la preservación.
- **Atender un fallo**: restaure el objeto cifrado desde el respaldo y anote lo que hizo. Antes de cerrar, el sistema vuelve
  a verificar la versión; si sigue alterada, el fallo no se cierra.

Para desactivar la tarea en un servidor: `Preservacion:Verificar=false` (por ejemplo, en una réplica de solo lectura).

## Formatos, obsolescencia y plan de migración

Al verificar, cada archivo se **identifica por su firma interna**, no por su extensión (al estilo de DROID o Siegfried),
con el identificador de [PRONOM](https://www.nationalarchives.gov.uk/PRONOM/): PDF y su versión, PDF/A (por sus metadatos
XMP), Office OOXML y 97-2003, OpenDocument, Outlook MSG, correo EML, imágenes, texto, CSV, XML, RTF, WordPerfect y ZIP.

| Riesgo | Ejemplos | Qué hacer |
| --- | --- | --- |
| Preferente | PDF/A, TIFF, PNG, texto, CSV, XML, ODF | Conservar |
| Aceptable | PDF sin perfil A, Word/Excel/PowerPoint (OOXML), JPEG, HTML, EML | Al transferir al histórico, agregar PDF/A |
| En riesgo | Office 97-2003, MSG, RTF, GIF, WordPerfect, PDF anterior a 1.4, ZIP | Migrar (formato destino recomendado) |
| Desconocido | No reconocido | Revisar a mano |

La pestaña *Formatos y migración* muestra la distribución del acervo y el **plan de migración**: la versión vigente de cada
documento en un formato en riesgo o desconocido, con su prioridad (alta si ya está en el archivo central o histórico), el
formato destino y la acción. Se exporta en CSV. La migración se hace registrando la versión convertida como versión nueva:
la original se conserva.

## Paquetes de preservación (BagIt, METS y PREMIS)

En la ficha del expediente, **Paquete de preservación** descarga un ZIP con:

```
AIP-EXP-2026-0001/
  bagit.txt  bag-info.txt  manifest-sha256.txt  tagmanifest-sha256.txt   (BagIt 1.0, RFC 8493)
  data/EXP-2026-0001/
    documentos/DOC-2026-000001/v1/oficio.pdf                            (originales descifrados)
    mets.xml     (METS: Dublin Core del expediente y de cada documento, fileSec con SHA-256, structMap por folio)
    premis.xml   (PREMIS 3: objetos con fijeza y formato PRONOM; eventos de ingreso, verificación,
                  identificación de formato y creación del paquete; agentes)
```

Al armarlo se vuelve a comparar la huella de cada archivo. Si alguno no coincide, el paquete lo indica (cabecera
`X-Problemas`) y la bitácora lo registra.

## Entregas al Archivo Nacional

*Entregas* reúne las transferencias de conservación permanente (la institución receptora se configura en
Parametrización):

1. **Preparar**: elija expedientes del **archivo histórico** sin bloqueo legal. Se arma el paquete (un BagIt con todos los
   expedientes), se comprueba y se registra su **huella SHA-256**. El paquete es determinista (sin compresión y con fecha
   fija): al descargarlo se vuelve a generar **idéntico** y se compara con la huella registrada; si el contenido cambió, la
   descarga se bloquea.
2. **Registrar la entrega**: medio (disco cifrado, SFTP…) y oficio de remisión.
3. **Registrar la respuesta**: aceptada o rechazada (con el motivo), quién recibió y el número de recibo.

Todo queda en la bitácora. Un expediente no puede estar en dos entregas activas; si una entrega se rechaza, sus
expedientes vuelven a estar disponibles.
