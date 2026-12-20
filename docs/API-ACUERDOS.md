# API de control de acuerdos

Servicios REST para que otros sistemas consulten, registren y den seguimiento a los acuerdos de los órganos colegiados: el sistema de actas, el sitio web institucional, el ERP o un tablero propio. Es la HU-30 del módulo. Usa los mismos servicios que la pantalla, con las mismas reglas de permisos y de ámbito.

## Especificación OpenAPI

| Entorno | Dirección | Acceso |
| --- | --- | --- |
| Producción | `GET /openapi/acuerdos.json` | Con sesión o clave de API |
| Desarrollo | `GET /openapi/acuerdos.json` y `GET /openapi/v1.json` (todo el sistema) | Abierto |

El documento `acuerdos` reúne:

- las rutas `/api/acuerdos/…`, `/api/mis-acuerdos` y `/api/actas/importaciones/…`;
- el portal público `/api/publico/acuerdos`.

## Autenticación

1. En **Administración → Sistemas conectados**, conecte el sistema como tipo **API**.
2. Asígnele un rol con los permisos que necesite:
   - `acuerdos.ver` para consultar;
   - `acuerdos.registrar` para registrar y dar seguimiento;
   - `acuerdos.administrar` para órganos, miembros y temas.
3. Envíe la clave en cada solicitud con uno de estos encabezados:
   - `X-Api-Key: sgdi_…`
   - `Authorization: Bearer sgdi_…`

La identidad es la **cuenta de servicio** del sistema conectado. Por eso se aplica el mismo ámbito que a una persona:

- Para registrar o dar seguimiento en un órgano, la cuenta de servicio debe ser miembro con rol **Secretaría** de ese órgano (**Acuerdos → Órganos → Miembros**).
- Un rol **Auditoría** ve todos los órganos.
- Los acuerdos **confidenciales** y **restringidos** solo los ven los miembros del órgano, los responsables asignados, la administración y la auditoría.

La clave puede limitarse por IP y tener fecha de vencimiento. Cada uso queda registrado en la bitácora.

## Servicios principales

### Consulta

| Método | Ruta | Para qué |
| --- | --- | --- |
| GET | `/api/acuerdos?organo=&sesion=&responsable=&unidad=&tema=&estado=&atrasado=&q=` | Búsqueda y listados (tablero, lista) |
| GET | `/api/acuerdos/{id}` | Ficha completa: responsables, documentos, avances, prórrogas, recursos, relaciones, versiones, informes periódicos y estado en el portal |
| GET | `/api/mis-acuerdos` | Acuerdos asignados a la cuenta |
| GET | `/api/acuerdos/indicadores?organo=&desde=&hasta=` | Indicadores de cumplimiento |
| GET | `/api/acuerdos/informe?formato=pdf\|xlsx` | Informe de estado para el órgano |
| GET | `/api/acuerdos/orden-del-dia?organo=&formato=pdf` | Puntos de seguimiento para el orden del día de la próxima sesión |
| GET | `/api/acuerdos/auditoria?organo=&desde=&hasta=` | Libro Excel para Auditoría interna (solo con rol de auditoría o administración) |
| GET | `/api/acuerdos/organos`, `/api/acuerdos/organos/{id}/sesiones`, `/api/acuerdos/temas` | Catálogos |

### Registro y seguimiento

| Método | Ruta | Para qué |
| --- | --- | --- |
| POST | `/api/acuerdos/organos/{id}/sesiones` | Registrar una sesión |
| POST | `/api/acuerdos` | Registrar un acuerdo |
| POST | `/api/actas/importaciones` | Subir un acta para que la IA extraiga los acuerdos como borradores |
| POST | `/api/acuerdos/sesiones/{sid}/aprobar-acta` | Aprobar el acta: los acuerdos quedan en firme y se comunican |
| POST | `/api/acuerdos/{id}/comunicar` | Comunicar a los responsables (genera el oficio) |
| POST | `/api/acuerdos/{id}/avances` | Avance o finalización, con evidencia |
| POST | `/api/acuerdos/{id}/validacion` | Validar el cumplimiento o devolverlo |
| POST | `/api/acuerdos/{id}/prorrogas` | Pedir una prórroga |
| POST | `/api/acuerdos/{id}/periodicidad` | Programar los informes de un acuerdo de seguimiento periódico |
| POST | `/api/acuerdos/{id}/informes/{iid}` | Presentar un informe periódico |
| POST | `/api/acuerdos/{id}/informes/{iid}/revision` | Aceptar o devolver un informe periódico |
| POST | `/api/acuerdos/{id}/recursos` | Registrar un recurso o un veto |
| POST | `/api/acuerdos/{id}/relaciones` | Indicar que el acuerdo modifica, aclara, revoca o deroga otro |
| POST | `/api/acuerdos/{id}/portal` | Retirar el acuerdo del portal de transparencia (con justificación) o volver a publicarlo |

### Portal de transparencia (sin autenticación)

| Método | Ruta | Para qué |
| --- | --- | --- |
| GET | `/api/publico/acuerdos?organo=&anio=&estado=&q=&pagina=` | Acuerdos públicos en firme de los órganos que publican, sin los retirados. Solo campos públicos: unidad responsable, nunca la persona. |

## Errores

Se responde con `application/problem+json`, con los mensajes en español:

| Código | Significado |
| --- | --- |
| `400` | Error de validación. Trae `errors.{campo}` con el problema de cada campo. |
| `403` | No tiene permiso o el órgano está fuera de su ámbito. |
| `404` | El recurso no existe o no es visible para la cuenta. |
| `409` | La operación no es posible en el estado actual del acuerdo. |

## Eventos (webhooks)

En **Sistemas conectados → Webhooks**, el sistema puede suscribirse a estos eventos:

| Evento | Cuándo ocurre |
| --- | --- |
| `acuerdo.registro` | Se registró un acuerdo |
| `acuerdo.comunicado` | Se comunicó a sus responsables |
| `acuerdo.informe_presentado` | Se presentó un informe periódico |
| `acuerdo.cumplido` | Quedó cumplido |
| `acuerdo.suspendido` / `acuerdo.reactivado` | Se suspendió o se reactivó |
| `acuerdo.recurso` | Se registró un recurso o un veto en su contra |
| `acuerdo.corregido` | Se corrigió un error material |
| `acuerdo.sin_efecto` | Un acuerdo posterior lo revocó o derogó, o un recurso lo dejó sin efecto |

**Contenido del aviso.** Trae el evento, el tipo de entidad (`Acuerdo`), su identificador y la fecha. No trae el contenido del acuerdo: el sistema lo consulta con su clave, y así siguen aplicando los permisos y la confidencialidad.

**Firma.** Cada entrega lleva los encabezados `X-Sgdi-Evento` y `X-Sgdi-Entrega`, y la firma en `X-Sgdi-Firma: t={unix},v1={hex}`. La firma es el HMAC-SHA256 de `{t}.{cuerpo}` con el secreto de la suscripción.

**Reintentos.** Si la entrega falla, se reintenta con espera creciente.

## Ejemplo

```bash
curl -H "X-Api-Key: sgdi_…" "https://sgdi.ejemplo.go.cr/api/acuerdos?atrasado=true"
```
