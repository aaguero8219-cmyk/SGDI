# Matriz de cumplimiento — MoReq2010 (servicios centrales)

**Modular Requirements for Records Systems, volumen 1: servicios centrales y requisitos no funcionales (DLM Forum)**

| Dato | Valor |
| --- | --- |
| Versión | 1.0 |
| Fecha | 2026-12-12 |
| Leyenda de estados | Ver [LEAME.md](LEAME.md#3-leyenda-de-estados) |

## Alcance y advertencias

- MoReq2010 define un modelo de servicios (usuarios y grupos, roles, clasificación, registro, metadatos, programación de
  la disposición, retenciones, búsqueda y reportes, exportación) y un esquema XML de exportación. SGDI **no ha sido
  sometido a pruebas de conformidad MoReq2010** ni está certificado; esta matriz es una comparación funcional.
- SGDI no usa la terminología ni los identificadores del modelo MoReq2010. La columna *Cómo lo cumple SGDI* indica la
  equivalencia: **agregación** = expediente; **documento de archivo** (*record*) = documento; **componente** = versión
  del archivo; **clase** = serie o subserie del cuadro; **programa de disposición** = tabla de plazos de la serie;
  **retención** (*hold*) = bloqueo legal; **grupo** = unidad organizacional.
- Los números de sección se citan según MoReq2010 v1.1; verifíquelos contra la edición que use la institución.

## 1. Entidades, metadatos e historial de eventos (secciones 2 y 7)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 2 | Cada entidad tiene un identificador único e inmutable | Identificadores GUID internos y códigos legibles consecutivos (`EXP-2026-0001`, `DOC-2026-000001`) asignados de forma atómica | `backend/src/Sgdi.Dominio/Documentos/Documento.cs`, `backend/src/Sgdi.Infraestructura/Documentos/ServicioNumeracion.cs` | Cumple |
| 2 | Historial de eventos de cada entidad (quién, qué, cuándo) que no se puede alterar | Bitácora central de solo inserción con huella encadenada; captura automática de altas, cambios y bajas con valores anteriores y nuevos; el historial de cada documento y expediente se arma desde ella | `backend/src/Sgdi.Infraestructura/Datos/InterceptorAuditoria.cs`, `backend/src/Sgdi.Infraestructura/Bitacora/CadenaBitacora.cs`, `backend/src/Sgdi.Infraestructura/Datos/BitacoraInmutable.cs` | Cumple |
| 2 | Lista de control de acceso por entidad, con herencia | Permisos explícitos por persona, unidad o rol sobre expediente o documento, con vencimiento, motivo y negación; los documentos heredan los del expediente (la herencia se puede desactivar) | `backend/src/Sgdi.Dominio/Documentos/Accesos.cs`, `backend/src/Sgdi.Api/Funciones/Accesos.cs`; [ARQUITECTURA.md](../ARQUITECTURA.md#permisos-por-documento-y-por-expediente) | Cumple |
| 7 | Servicio de modelo de metadatos: definiciones de elementos con tipo, obligatoriedad y validación | Los metadatos del sistema están definidos y validados contra catálogos; los metadatos adicionales por documento son pares clave–valor libres, **sin definiciones tipadas ni plantillas de metadatos por tipo documental** | `backend/src/Sgdi.Dominio/Documentos/Documento.cs` (`DocumentoMetadato`), `backend/src/Sgdi.Dominio/Parametrizacion/CatalogosSistema.cs` | Parcial |

## 2. Servicio de usuarios y grupos (sección 3)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 3 | Alta, modificación y desactivación de usuarios, sin borrar su historial | Cuentas nominales que se desactivan, no se borran; la autoría en bitácora y documentos se conserva | `backend/src/Sgdi.Api/Funciones/Usuarios.cs` | Cumple |
| 3 | Grupos de usuarios | Unidades organizacionales jerárquicas (cada persona pertenece a una unidad); los roles agrupan permisos. No hay grupos ad hoc independientes de la estructura | `backend/src/Sgdi.Dominio/Seguridad/Usuario.cs`, `backend/src/Sgdi.Api/Funciones/EstructuraApi.cs` | Parcial |
| 3 | Integración con el directorio de la organización | SCIM 2.0 para aprovisionar y dar de baja; OIDC (Entra ID, Google, Keycloak) para el ingreso | `backend/src/Sgdi.Api/Funciones/ScimApi.cs`, `backend/src/Sgdi.Api/Funciones/Oidc.cs`; [INTEGRACIONES.md](../INTEGRACIONES.md#aprovisionamiento-desde-el-directorio-scim-20) | Cumple |

## 3. Servicio de modelo de roles (sección 4)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 4 | Roles definidos como conjuntos de funciones permitidas | Catálogo de permisos atómicos definido en el código; roles parametrizables que los combinan; roles del sistema sincronizados al iniciar | `backend/src/Sgdi.Dominio/Seguridad/Permisos.cs`, `backend/src/Sgdi.Dominio/Seguridad/Rol.cs`, `backend/src/Sgdi.Dominio/Seguridad/Segregacion.cs` (`RolesSistema`) | Cumple |
| 4 | Asignación de roles a usuarios o grupos, con alcance | Roles por persona con vigencia opcional; permisos explícitos por unidad o rol sobre recursos concretos | `backend/src/Sgdi.Api/Funciones/Roles.cs`, `backend/src/Sgdi.Api/Funciones/Accesos.cs` | Cumple |
| 4 | Restricciones administrativas sobre los roles | Nadie modifica sus propios roles ni los permisos de un rol que tiene; reglas de segregación críticas no asignables; no se otorga más de lo que se tiene | `backend/src/Sgdi.Dominio/Seguridad/Segregacion.cs`; [SEGURIDAD.md](../SEGURIDAD.md#revisado-y-correcto) | Cumple |

## 4. Servicio de clasificación (sección 5)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 5 | Esquema de clasificación jerárquico de clases | Cuadro de clasificación: secciones, series y subseries, sin ciclos; activación y desactivación sin borrar | `backend/src/Sgdi.Api/Funciones/Clasificacion.cs`; *Archivo › Cuadro de clasificación* | Cumple |
| 5 | Cada clase tiene un programa de disposición por defecto | Cada serie o subserie lleva su tabla de retención (gestión, central, disposición final, acceso sugerido) | `backend/src/Sgdi.Infraestructura/Archivo/Retencion.cs` | Cumple |
| 5 | Reclasificación con registro | Mover un documento a otro expediente asigna folio nuevo y queda en la bitácora con ambos folios; cambiar la serie de un expediente se registra con valores anteriores y nuevos | `backend/src/Sgdi.Api/Funciones/Expedientes.cs`; [ARQUITECTURA.md](../ARQUITECTURA.md#funciones-de-archivo-fase-7) | Cumple |
| 5 | Exportación del esquema | El cuadro se exporta en CSV; las descripciones ISAD(G) en EAD | `backend/src/Sgdi.Api/Funciones/Clasificacion.cs` (`/exportar`), `backend/src/Sgdi.Api/Funciones/DescripcionApi.cs` | Cumple |

## 5. Servicio de registro de documentos (sección 6)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 6 | Captura de documentos dentro de agregaciones | Documentos registrados en expedientes, con folio consecutivo; documentos sueltos admitidos con serie propia | `backend/src/Sgdi.Api/Funciones/Documentos.cs`, `backend/src/Sgdi.Api/Funciones/Expedientes.cs` | Cumple |
| 6 | Componentes: el contenido no se modifica una vez capturado | Cada cambio de contenido es una versión nueva; la anterior se conserva cifrada con su huella; anulación con motivo en lugar de borrado; solo se borra lo que no tiene valor de registro (sin firmas, número oficial ni retención, en gestión), pasando por dos papeleras | `backend/src/Sgdi.Infraestructura/Documentos/ServiciosDocumentos.cs`, `backend/src/Sgdi.Infraestructura/Almacenamiento/CifradoEnvolvente.cs` | Cumple |
| 6 | Cierre de agregaciones | Un expediente cerrado no admite documentos ni versiones; al cerrar se genera el índice electrónico sellado | `backend/src/Sgdi.Infraestructura/Produccion/GeneradorIndice.cs` | Cumple |
| 6 | Integridad comprobable de los componentes | Huella SHA-256 comprobada al descifrar y en la verificación periódica del acervo | `backend/src/Sgdi.Infraestructura/Preservacion/ServicioPreservacion.cs` | Cumple |

## 6. Servicio de programación de la disposición (sección 8)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 8 | Programa con disparador, período y acción (conservar, revisar, transferir, destruir) | Disparador: cierre del expediente o fecha de un evento; períodos en gestión y central; disposición final: conservación, eliminación o selección (revisión) | `backend/src/Sgdi.Infraestructura/Archivo/Retencion.cs`, `backend/tests/Sgdi.Pruebas/PruebasRetencion.cs`; [FUNCIONES-AVANZADAS.md](../FUNCIONES-AVANZADAS.md#retención-desde-un-evento) | Cumple |
| 8 | Cambios al programa controlados y con historial | Propuestas de plazos aprobadas por el comité (y aval externo opcional), historial de versiones por serie | `backend/src/Sgdi.Api/Funciones/PlazosApi.cs`; [NORMATIVA-ARCHIVISTICA.md](../NORMATIVA-ARCHIVISTICA.md#tablas-de-plazos-con-aprobación) | Cumple |
| 8 | Confirmación antes de destruir | Acta de eliminación: propuesta → aprobación por otra persona o el comité → aval externo opcional → ejecución, con revalidación en cada paso | `backend/src/Sgdi.Api/Funciones/Disposicion.cs`, `backend/src/Sgdi.Api/Funciones/ComiteApi.cs` | Cumple |
| 8 | Destrucción con entidad residual | Eliminación criptográfica del contenido; se conservan metadatos, acta y bitácora; la descarga responde 410 | `backend/src/Sgdi.Infraestructura/Almacenamiento/ServicioAlmacenamiento.cs` | Cumple |
| 8 | Sobrescritura del programa para un documento concreto | Declaratoria de valor científico-cultural por expediente o documento (fuerza conservación). No hay un programa distinto al de la serie para un documento individual fuera de ese caso | `backend/src/Sgdi.Api/Funciones/ValoracionApi.cs` | Parcial |

## 7. Servicio de retenciones (*disposal holding*, sección 9)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 9 | Suspender la disposición de documentos mientras dure una retención | Bloqueo legal en expediente o documento: impide transferir y eliminar; activar y levantar exige motivo y queda con severidad alta | `backend/src/Sgdi.Api/Funciones/Disposicion.cs` (`/api/expedientes/{id}/bloqueo`, `/api/documentos/{id}/bloqueo`) | Cumple |
| 9 | La retención es una entidad propia (con identificador, descripción, autoridad) que se aplica a muchos documentos y se levanta en bloque | El bloqueo es un atributo de cada expediente o documento con su motivo; **no existe la retención como entidad compartida** que agrupe varios objetos (por ejemplo, «Litigio 123») | `backend/src/Sgdi.Dominio/Documentos/Documento.cs` (`BloqueoLegal`, `MotivoBloqueo`) | Parcial |

## 8. Servicio de búsqueda y reportes (sección 10)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 10 | Búsqueda por metadatos y por contenido, respetando el control de acceso | Búsqueda por metadatos; texto completo con OCR y sin distinguir tildes; búsqueda por significado (opcional); todos los resultados pasan por el filtro de acceso | `backend/src/Sgdi.Api/Funciones/BusquedaReportes.cs`, `backend/src/Sgdi.Api/Funciones/BusquedaInteligente.cs`, `backend/src/Sgdi.Infraestructura/Busqueda/ContenidoTexto.cs` | Cumple |
| 10 | Reportes sobre el acervo y la actividad | Producción, tipos, niveles, fases, préstamos, distribución, almacenamiento, indexación, bitácora; inventarios y guía del fondo; exportación auditada en CSV y PDF/A | `backend/src/Sgdi.Api/Funciones/BusquedaReportes.cs`, `backend/src/Sgdi.Api/Funciones/ExploracionArchivo.cs` | Cumple |

## 9. Servicio de exportación (sección 11)

| Sección | Requisito | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- | --- |
| 11 | Exportar entidades con su contenido, metadatos e historial | Paquete de preservación por expediente (BagIt 1.0 + METS con Dublin Core + PREMIS 3 con eventos y fijeza); entregas al Archivo Nacional; EAD y EAC-CPF; CSV; CMIS de lectura | `backend/src/Sgdi.Infraestructura/Preservacion/ServicioPreservacion.cs`, `backend/src/Sgdi.Api/Funciones/CmisApi.cs`; [PRESERVACION.md](../PRESERVACION.md#paquetes-de-preservación-bagit-mets-y-premis) | Cumple |
| 11 | Formato de exportación MoReq2010 (esquema XML del modelo) | No se genera el XML de exportación de MoReq2010; se usan los estándares BagIt, METS, PREMIS, EAD y EAC-CPF | — | Pendiente |
| 11 | Exportación completa del sistema (todas las entidades, roles, ACL, programas) para migrar a otro sistema | Se exportan expedientes, cuadro, descripciones e inventarios; no hay una exportación única de todo el modelo (roles, permisos, programas e historial completo) | — | Parcial |

## 10. Requisitos no funcionales relevantes

| Tema | Cómo lo cumple SGDI | Evidencia (archivo/pantalla) | Estado |
| --- | --- | --- | --- |
| Preservación a largo plazo | Verificación periódica de integridad, identificación de formatos PRONOM, plan de migración, re-sellado de firmas | [PRESERVACION.md](../PRESERVACION.md), [FIRMA-DIGITAL.md](../FIRMA-DIGITAL.md#conservación-volver-a-sellar) | Cumple |
| Seguridad | Ver [iso-27001-anexo-a.md](iso-27001-anexo-a.md) y [seguridad-asvs.md](seguridad-asvs.md) | — | Parcial |
| Accesibilidad | Ver [accesibilidad-wcag.md](accesibilidad-wcag.md) | — | Parcial |
| Respaldo y recuperación | Ver [continuidad-respaldos.md](continuidad-respaldos.md) | — | Cumple |

## 11. Resumen de brechas

| Servicio | Brecha | Medida sugerida |
| --- | --- | --- |
| Modelo de metadatos | Metadatos adicionales sin definiciones tipadas | Definiciones de metadatos por tipo documental, con tipo, obligatoriedad y validación |
| Usuarios y grupos | Sin grupos ad hoc fuera de la estructura | Grupos de trabajo como sujetos de permisos |
| Retenciones | Bloqueo legal como atributo, no como entidad compartida | Entidad «retención» con autoridad, alcance y levantamiento en bloque |
| Exportación | Sin XML MoReq2010 ni exportación completa del modelo | Evaluar si un cartel lo exige; de lo contrario, documentar la equivalencia con BagIt/METS/PREMIS |
