# Control de Acuerdos: análisis de integración con el SGDI

17 de diciembre de 2026 · Paso 1 y 2 del paquete (análisis y modelo de datos). Sin código todavía.

## Resumen

El SGDI ya tiene casi todo lo que el módulo necesita: usuarios y unidades, doble factor, documentos con niveles de acceso, expedientes con cuadro de clasificación, redacción de oficios con plantillas, numeración y firma digital, avisos en la aplicación y por correo, cálculo de días hábiles con feriados, bitácora encadenada e inalterable, extracción de texto con OCR y un cliente de IA. El módulo se construye como una capa nueva que **reutiliza esas piezas** en lugar de duplicarlas.

Lo que **no existe** y hay que crear: el catálogo de **órganos colegiados**, sus **miembros con rol por órgano** y las **sesiones con su acta**. El SGDI solo tiene sesiones para el comité de selección y eliminación documental, que es un caso particular y no sirve como base general.

Hay **cuatro choques** con el paquete que conviene decidir antes del Sprint 1 (sección 4). Para cada uno se propone una salida.

## 1. Cómo encaja cada parte del paquete

| Necesidad del paquete | Qué hay en el SGDI | Cómo se integra |
| --- | --- | --- |
| Lenguaje y framework | .NET 11 Minimal API, EF Core con PostgreSQL (Npgsql, nombres en snake_case), Angular 22 con signals | Igual que el resto: archivos `AcuerdosApi.cs`, entidades en `Sgdi.Dominio/Acuerdos`, pantallas en `features/acuerdos` |
| Base de datos y migraciones | 61 migraciones de EF Core | Una migración por sprint (`AcuerdosRegistro`, `AcuerdosSeguimiento`…) |
| Inicio de sesión único (HU-29) | JWT propio, doble factor TOTP, llaves de acceso, OIDC y SCIM | Ya cumplido; el módulo usa la sesión actual |
| Usuarios y unidades | `Usuario`, `Unidad` (con unidad superior y `DiasEscalamiento`); la jefatura es el rol `jefatura` dentro de la unidad | Responsables = persona + unidad. «Sugerir jefatura» = quien tenga el rol jefatura en esa unidad. El escalamiento (HU-20) usa el mismo `DiasEscalamiento` |
| Documentos de soporte (HU-05) | `Documento` con nivel de acceso (PUB, INT, CON, RES) y verificación de permisos en el servidor | Tabla de vínculos acuerdo↔documento; nunca se copia el archivo; al mostrarlo se aplica el permiso del documento |
| Confidencialidad (HU-06) | Niveles de acceso del SGDI | El acuerdo usa el mismo campo `NivelAcceso`; los confidenciales se filtran en listas, búsqueda y reportes |
| Expediente de seguimiento (HU-28) | Expedientes con cuadro de clasificación, modelos de expediente y plazos de conservación | Al comunicar un acuerdo de ejecución se crea su expediente en la serie que defina el órgano; la evidencia se registra ahí |
| Oficio o certificación firmada (HU-10) | Redacción con plantillas y variables, revisión, firma digital (Rúbrica/BCCR), numeración consecutiva y emisión al expediente | Plantilla «Comunicación de acuerdo» con variables nuevas (`{{acuerdo.numero}}`, `{{acuerdo.texto}}`…). Al emitirse el oficio firmado, el acuerdo queda «comunicado» |
| Bandeja del funcionario (HU-41) | «Mi bandeja» (documentos recibidos por distribución), avisos (`Notificacion`) en la aplicación, por correo, push y ventana emergente | Sección «Acuerdos asignados» dentro de Mi bandeja más avisos con el mecanismo existente (`ServicioNotificaciones`) |
| Correo | Servicio central Correo InnovaSoft y plantillas de notificación editables | Códigos nuevos: `acuerdo.asignado`, `acuerdo.recordatorio`, `acuerdo.por_vencer`, `acuerdo.vencido`, `acuerdo.devuelto`, `acuerdo.escalado`, `acuerdo.resumen_semanal` |
| Días hábiles (HU-09) | `CalendarioHabil` (`Sumar`, `Dias`, `EsHabil`) y tabla `Feriado` con los feriados de Costa Rica precargados | Se reutiliza; **no se crea** `calendario_inhabil` |
| Tareas programadas (HU-18 a HU-21) | Ciclo en segundo plano que ya revisa alertas, préstamos y sobres de firma | Se agrega «revisar acuerdos» al mismo ciclo: recordatorios a 5 y 1 días hábiles, vencimiento, escalamiento y resumen semanal |
| Bitácora inalterable (HU-37) | `EventoBitacora` con huella encadenada (cada evento sella al anterior) y sellado periódico; consulta y exportación | Se reutiliza con eventos `acuerdo.*`; **no se crea** `acuerdo_bitacora`. La línea de tiempo de la ficha se arma desde ahí |
| Permisos por rol (HU-38) | Permisos globales por rol, segregación de funciones y suplencias | Permisos nuevos más **membresía por órgano** (sección 3), porque una persona puede ser Secretaría en un órgano y solo miembro en otro |
| IA para extraer acuerdos (HU-02) | `ClienteIa` compatible con Azure OpenAI (chat con JSON), `ExtractorTexto` para PDF y Word con OCR (Tesseract), validación de salida | Servicio en el servidor con la instrucción de la guía (sección 8), validación del JSON contra esquema y registro del texto enviado y de la respuesta |
| Tablero de cumplimiento (HU-22, HU-24) | Tablero de cumplimiento recién publicado, informes en PDF (QuestPDF) y exportación a Excel | Grupo «Acuerdos» en el tablero general más pantalla propia de indicadores; informe al órgano en PDF y Excel |
| Transparencia (HU-31, Release 3) | Portal de transparencia público | Publicación de acuerdos no confidenciales al quedar en firme |
| Seguridad de la aplicación | Encabezados de seguridad, límite de intentos, antivirus (ClamAV), UUID, verificación de tipo de archivo por contenido, permisos en el servidor | Se cumple con lo existente; cada historia se verifica contra la lista del documento 04 |

## 2. Qué falta en el SGDI

1. **Órganos colegiados**: Concejo, Junta Directiva, comisiones. Hoy no existen.
2. **Miembros por órgano con su rol**: Secretaría, Presidencia, miembro, auditoría.
3. **Sesiones**: número, tipo, fecha, acta (documento del SGDI) y aprobación del acta. Lo que dispara la firmeza.
4. **Variables de plantilla** para acuerdos en Redacción.
5. **Sección de acuerdos** en Mi bandeja y en la vista móvil.

## 3. Modelo de datos propuesto (PostgreSQL, EF Core)

Tablas nuevas, con la convención del SGDI (Guid, `creado_en`, `modificado_en`, snake_case). Se ligan a las tablas existentes `usuarios`, `unidades`, `documentos`, `expedientes`, `series` y `plantillas`.

| Tabla | Campos principales | Sprint |
| --- | --- | --- |
| `organos_colegiados` | codigo (CM, JD, único), nombre, unidad_secretaria_id → unidades, plazo_dias_defecto, dias_escalamiento, serie_id → series (para el expediente), plantilla_comunicacion_id → plantillas, activo | 1 |
| `miembros_organo` | organo_id, usuario_id → usuarios, rol (secretaria, presidencia, miembro, auditoria), activo. Único (órgano, usuario) | 1 |
| `sesiones_organo` | organo_id, numero («15-2026»), tipo (ordinaria, extraordinaria), fecha, acta_documento_id → documentos, acta_aprobada, acta_aprobada_en, aprobada_en_sesion_id | 1 |
| `temas_acuerdo` | nombre, activo (catálogo administrable) | 1 |
| `acuerdos` | numero (único, ÓRGANO-ARTÍCULO-SESIÓN-AÑO), organo_id, sesion_id, articulo, titulo, texto, considerandos, tipo (ejecucion, seguimiento_periodico, informativo, traslado_comision), tema_id, votos_favor, votos_contra, votantes_contra, aprobacion (ordinaria, definitiva, dispensa_tramite), firme, firme_en, estado, avance, plazo_tipo (fecha_fija, dias_habiles, sin_plazo), plazo_dias, vence_en, vence_original, cumplido_en, nivel_acceso, expediente_id → expedientes, oficio_documento_id → documentos, comunicado_en, recordatorios, origen (manual, ia), importacion_id, creado_por_id, creado_en, modificado_en | 1 (campos de plazo y comunicación se usan desde el 2) |
| `vinculos_acuerdo` | acuerdo_id, documento_id → documentos, relacion (soporte, acta, oficio, evidencia), vinculado_por_id | 1 |
| `asignaciones_acuerdo` | acuerdo_id, usuario_id, unidad_id, principal, notificado_en, acuse_en, activa | 2 |
| `avances_acuerdo` | acuerdo_id, usuario_id, porcentaje, comentario, documento_id (evidencia), tipo (avance, finalizacion) | 3 |
| `prorrogas_acuerdo` | acuerdo_id, solicitante_id, fecha_actual, fecha_propuesta, motivo, estado, resuelto_por_id, resuelto_en | 3 |
| `validaciones_acuerdo` | acuerdo_id, resultado (aprobado, devuelto), motivo, usuario_id | 3 |
| `recordatorios_acuerdo` | acuerdo_id, enviado_por_id (nulo si automático), destinatario_id, copia_jefatura, mensaje, tipo (manual, automatico, escalamiento) | 4 |
| `importaciones_acta` | organo_id, sesion_id, documento_id, estado (procesando, en_revision, aceptada, descartada, error), modelo_ia, texto_enviado, respuesta_ia, creado_por_id, revisado_por_id, aceptado_en | 5 |
| `borradores_acuerdo` | importacion_id, articulo, titulo, texto, tipo, unidad_sugerida_id, responsable_id, plazo_dias, firme, votacion, confianza, cita, incluir, acuerdo_id | 5 |

**Diferencias con la guía 02**
- `acuerdo_bitacora` no se crea: se reutiliza la bitácora encadenada.
- `calendario_inhabil` no se crea: se reutiliza `feriados`.
- Se agregan `miembros_organo`, `sesiones_organo` y `vinculos_acuerdo`, que la guía da por existentes.

**Estados (en el servidor, con pruebas)**

`pendiente_firmeza` → `en_firme` → `por_iniciar` (comunicado) → `en_proceso` → `en_validacion` → `cumplido`; `archivado` para informativos y traslados; `suspendido` en el Release 2.

Se calculan sin guardarse: atrasado, días de atraso, semáforo y «cumplido fuera de plazo».

**Permisos nuevos**

| Permiso | Para qué |
| --- | --- |
| `acuerdos.ver` | Ver acuerdos según la membresía y las asignaciones |
| `acuerdos.registrar` | Secretaría: registrar, comunicar y validar, en los órganos donde es Secretaría |
| `acuerdos.administrar` | Catálogos, órganos y reglas |

La Auditoría usa el permiso de auditor que ya existe (lectura total). Al responsable le basta con estar asignado.

## 4. Choques con el paquete y propuesta

| # | Choque | Propuesta |
| --- | --- | --- |
| 1 | El paquete supone que las **sesiones y actas ya existen** en el SGDI y que el acta se «aprueba» ahí. No hay flujo de aprobación de actas. | Crear sesiones dentro del módulo; el acta es un documento del SGDI (tipo Acta). La Secretaría marca «Acta aprobada en la sesión N»; con eso los acuerdos pendientes pasan a en firme. Opcional: también automático cuando el acta queda firmada digitalmente. |
| 2 | **Comunicación inmediata o con oficio firmado**: el documento 00 dice que los firmes se comunican de inmediato; HU-10 pide oficio firmado. | Al quedar firme, el responsable recibe aviso en la bandeja y por correo, y el plazo empieza. El oficio formal se genera con Redacción y se firma con el flujo actual, sin frenar el plazo. Cada órgano decide si el oficio es obligatorio. |
| 3 | **Bandeja**: «Mi bandeja» del SGDI es para documentos distribuidos, no para tareas. | Agregar una sección «Acuerdos asignados» a Mi bandeja y avisos con el mecanismo actual, sin mezclar acuerdos con la distribución de documentos. |
| 4 | **Infraestructura**: el plan 04 y los costos 05 suponen Azure Container Apps con red privada. Hoy el SGDI corre en Docker propio con túnel de Cloudflare, y Azure Blob como repositorio principal. | El módulo no depende de la infraestructura. La migración a Azure es una decisión aparte que no bloquea los sprints. |

## 5. Plan del Sprint 1 (para aprobar)

**Historias:** HU-01, HU-03, HU-04, HU-05, HU-29 (ya cumplida), HU-36, HU-37, HU-38.

**Backend**
- Migración `AcuerdosRegistro` con `organos_colegiados`, `miembros_organo`, `sesiones_organo`, `temas_acuerdo`, `acuerdos` y `vinculos_acuerdo`.
- Servicios de catálogos (órganos, miembros, temas), sesiones y registro manual del acuerdo:
  - número automático y único;
  - votación y tipo de aprobación;
  - firmeza inicial;
  - borrador.
- Vínculo con documentos respetando sus permisos.
- Permisos nuevos con alcance por órgano.
- Eventos `acuerdo.*` en la bitácora.

**Frontend**
- Administración de órganos, miembros y temas.
- Sesiones del órgano.
- «Registrar acuerdo».
- Lista de acuerdos con filtros básicos.
- Ficha en modo lectura.
- Todo con los componentes y el estilo del SGDI.

**Pruebas**
- Número único y su formato.
- Definitivamente aprobado → en firme; ordinario → pendiente de firmeza.
- Solo la Secretaría del órgano registra.
- Un miembro de otro órgano no ve los acuerdos.
- Confidencial filtrado en la lista.
- Vínculo bloqueado si no hay permiso sobre el documento.
- Bitácora registrada.

**Cierre:** verificación de los criterios de aceptación en la demo local, informe y espera de aprobación antes del Sprint 2.

## 6. Pendientes del paquete que afectan el diseño

- Órganos que usarán el módulo: se resuelve con el catálogo, no bloquea.
- Plazo estándar cuando el órgano no fija uno: campo `plazo_dias_defecto` por órgano; se propone 10 días hábiles.
- Quién aprueba prórrogas: se propone la Secretaría, con opción de vincular el acuerdo del órgano.
- Proveedor de IA autorizado: el SGDI ya funciona con Azure OpenAI; hay que confirmar si la institución lo autoriza para actas (Sprint 5).
- Migración de la matriz de Excel y publicación en transparencia: Release 2 y 3.
