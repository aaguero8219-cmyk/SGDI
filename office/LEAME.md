# Complementos de Microsoft 365 para SGDI

Dos complementos de Office que usan la misma aplicación web de SGDI. No requieren servidor aparte: el panel se sirve
desde `https://<dominio-sgdi>/office/outlook` y `https://<dominio-sgdi>/office/word`.

| Complemento | Qué hace | Archivo |
|---|---|---|
| **SGDI para Outlook** | Botón «Archivar en SGDI» en la lectura de un correo. Guarda el correo completo (.eml, con encabezados) y, si se elige, cada adjunto como documento, en un expediente abierto o en una serie. | `outlook/manifest.xml` |
| **SGDI para Word** | Botón «Guardar en SGDI» en la pestaña Inicio. Guarda el documento abierto (.docx) como documento nuevo, con título, tipo documental, nivel de acceso y destino. | `word/manifest.xml` |

Ambos usan los mismos permisos, controles de acceso y bitácora que la aplicación: quien no puede registrar documentos
en un expediente tampoco puede hacerlo desde Office.

## Preparar los manifiestos

Los manifiestos traen el dominio `sgdi.ejemplo.go.cr`. Antes de distribuirlos, reemplácelo por el dominio real:

```powershell
.\preparar.ps1 -Dominio sgdi.miinstitucion.go.cr
```

El script crea `salida/outlook-manifest.xml` y `salida/word-manifest.xml` con el dominio y un identificador (GUID)
propio de la institución, de modo que no choque con otras instalaciones.

## Distribuir a la institución (recomendado)

1. Entrar al **Centro de administración de Microsoft 365** → *Configuración* → *Aplicaciones integradas* →
   *Cargar aplicaciones personalizadas*.
2. Elegir *Proporcionar un vínculo o cargar el archivo de manifiesto* y subir cada manifiesto de `salida/`.
3. Asignarlo a toda la organización o a grupos (por ejemplo, Archivo Central y Recepción de documentos).
4. Los botones aparecen en Outlook (web, nuevo Outlook y clásico para Windows/Mac) y en Word en unas horas.

Para probar en un solo buzón: Outlook → *Obtener complementos* → *Mis complementos* → *Agregar complemento
personalizado* → *Agregar desde archivo*.

## Requisitos

- SGDI publicado con HTTPS válido (los clientes de Office no cargan paneles en HTTP).
- Outlook con el conjunto de requisitos **Mailbox 1.14** (Outlook en la web, nuevo Outlook para Windows y Outlook
  clásico actualizado). En versiones anteriores el panel lo indica y ofrece registrar el .eml a mano.
- Word 2016 o posterior, Word en la web o Word para Mac.
- El `nginx.conf` de SGDI ya permite que solo la ruta `/office/` se muestre dentro de los clientes de Microsoft y
  cargue `office.js`; el resto de la aplicación sigue con `frame-ancestors 'none'`.

## Inicio de sesión

El panel usa la sesión normal de SGDI. Si no hay sesión, muestra la pantalla de ingreso dentro del panel. Con
inicio de sesión de Microsoft (Entra ID) configurado, la persona entra con su cuenta institucional.

> En Outlook en la web, algunos navegadores bloquean las cookies de terceros dentro del marco. Si la sesión no se
> conserva entre correos, use el nuevo Outlook o el clásico (el panel corre en su propia ventana y no se ve afectado).
