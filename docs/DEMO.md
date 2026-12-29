# Modo demo

El modo demo prepara una instancia pública de demostración (por ejemplo, `demo-sgdi.crinnovasoft.com`): al arrancar, la API crea
cuentas de ejemplo, una por rol, y una organización ficticia, **Empresa Demo de Servicios S.A.**, con datos en todos los módulos.
Todos los nombres, documentos, personas solicitantes e identificaciones son inventados.

> **No lo active en una instalación real.** Con `Demo:ReiniciarAlIniciar`, la base de datos **se borra** en cada arranque.

## Activación

| Configuración | Valor | Efecto |
|---|---|---|
| `Demo:Activo` | `true` | Activa el modo demo: prepara la base (migración o creación), corre la semilla normal y luego `SemillaDemo`, y publica `GET /api/demo`. |
| `Demo:ReiniciarAlIniciar` | `true` / `false` | Con `true`, antes de todo borra y vuelve a crear la base (PostgreSQL: `EnsureDeleted` y `Migrate`; memoria: `EnsureDeleted` y `EnsureCreated`). La demostración vuelve a su estado inicial en cada reinicio. |
| `Demo:Contrasena` | texto | Contraseña común de las cuentas demo. Por defecto: `Demo-SGDI-2026!`. |

Con `Demo:Activo` la base se prepara aunque `Datos:MigrarAlIniciar` sea `false`. Además se necesitan:

- **Almacenamiento cifrado**: `Almacenamiento:SistemaArchivos:Ruta`, `Almacenamiento:Claves:Activa` y `Almacenamiento:Claves:Lista:{id}`
  (32 bytes en Base64). Sin almacenamiento configurado, el arranque se detiene con un mensaje claro. Se recomienda un volumen propio de la
  demo: al reiniciar la base, los archivos cifrados de la carga anterior quedan huérfanos (sin clave en la base) y se pueden borrar.
- **Firma electrónica** (opcional): `Firma:Claves:Activa` y `Firma:Claves:Lista:{id}`. Sin clave, los tres documentos emitidos de ejemplo
  quedan sin firma y el registro lo advierte.
- `Jwt:Clave` de al menos 32 bytes fuera de `Development`, como en cualquier instalación.

Ejemplo con PostgreSQL (variables de entorno, Docker o `appsettings`):

```bash
Demo__Activo=true
Demo__ReiniciarAlIniciar=true
Demo__Contrasena=Demo-SGDI-2026!
ConnectionStrings__Sgdi=Host=...;Database=sgdi_demo;...
Almacenamiento__SistemaArchivos__Ruta=/datos/demo
Almacenamiento__Claves__Activa=demo
Almacenamiento__Claves__Lista__demo=<32 bytes en Base64>
```

Ejemplo sin base de datos (proveedor en memoria; todo se pierde al detener el proceso):

```bash
Datos__Proveedor=Memoria
Demo__Activo=true
```

### Idempotencia

- Los datos se cargan **una sola vez**: al terminar se registra la marca `demo.datos` en la tabla de tareas programadas. Si la base ya
  la tiene, no se agrega nada (sirve para una demo persistente sin `ReiniciarAlIniciar`).
- Las **cuentas demo** se revisan en cada arranque: si faltan se crean y, si alguien cambió la contraseña, activó el MFA o bloqueó la cuenta,
  se restablecen (contraseña común, activa, sin MFA, sin cambio obligatorio).
- La cuenta `admin` de la semilla normal no cambia.
- La carga no usa SQL ni actualizaciones masivas: funciona igual con PostgreSQL y con el proveedor en memoria. Tarda unos segundos.

## Endpoint público

`GET /api/demo` (anónimo, sin límite de intentos):

- Fuera del modo demo responde **404**.
- En modo demo responde:

```json
{
  "activo": true,
  "contrasena": "Demo-SGDI-2026!",
  "cuentas": [
    { "usuario": "ana.rojas", "nombre": "Ana Rojas Méndez", "rol": "Administrador del sistema", "codigoRol": "administrador",
      "unidad": "Tecnologías de Información", "descripcion": "Acceso total: ..." }
  ]
}
```

La pantalla de ingreso puede usarlo para saber que es una demostración y ofrecer las cuentas.

## Cuentas

Todas usan la contraseña de `Demo:Contrasena` (por defecto `Demo-SGDI-2026!`), sin cambio obligatorio ni verificación en dos pasos.

| Usuario | Nombre | Rol | Unidad | Para probar |
|---|---|---|---|---|
| `ana.rojas` | Ana Rojas Méndez | Administrador del sistema | Tecnologías de Información | Parametrización, integraciones, usuarios y roles, todos los módulos. |
| `carlos.vargas` | Carlos Vargas Solís | Oficial de seguridad | Tecnologías de Información | Usuarios, roles, sesiones, unidades y bitácora. |
| `lucia.mora` | Lucía Mora Castro | Auditor | Auditoría Interna | Bitácora (consulta, exportación y verificación), reportes; préstamo digital vigente y acceso temporal a un expediente de personal. |
| `daniel.quiros` | Daniel Quirós Arias | Gestor documental | Archivo Central | Expedientes, documentos, recepción y distribución, digitalización, versiones públicas; un borrador aprobado listo para firmar. |
| `mariela.jimenez` | Mariela Jiménez Brenes | Jefatura | Finanzas | Revisión de borradores (uno en su bandeja de revisión), firma, bandeja con pendientes. |
| `jose.chaves` | José Chaves Ulate | Colaborador | Finanzas | Registro y consulta, borradores propios (borrador y devuelto), bandeja con un trámite vencido, préstamos. |
| `andrea.salas` | Andrea Salas Monge | Colaborador | Finanzas | Participante para probar la revisión de minutas: propone ajustes que aprueba la jefatura. |
| `pablo.herrera` | Pablo Herrera Vega | Colaborador | Finanzas | Otro participante de Finanzas: varias personas revisando la misma minuta (observaciones, conformidad, plazo). |
| `monica.araya` | Mónica Araya Fallas | Colaborador | Tesorería | Participante de otra unidad en una minuta de Finanzas. |
| `esteban.picado` | Esteban Picado León | Jefatura | Tesorería | En una minuta de Finanzas revisa como cualquier participante; en las de Tesorería aprueba o descarta las observaciones. |
| `sofia.campos` | Sofía Campos Rojas | Archivista | Archivo Central | Cuadro de clasificación, retención y actas, préstamos por aprobar, archivo físico, secretaría del comité (sesión convocada). |
| `ricardo.alfaro` | Ricardo Alfaro Céspedes | Comité de disposición | Asesoría Legal | Presidencia del comité: vota en la sesión convocada; bloqueos legales. |
| `valeria.soto` | Valeria Soto Méndez | Oficial de acceso a la información | Gerencia General | Solicitudes en todos los estados, prórroga, versión pública. |

Además hay cinco personas ficticias **sin acceso** (no tienen contraseña) que aparecen como responsables, destinatarios e integrantes
del comité: Gabriela Ureña Pacheco y Esteban Murillo Vindas (comité), Paola Herrera Lobo, Kevin Araya Monge y Andrea Salas Fonseca.

### Cuenta del portal con permiso de ente externo

En el portal (`/portal/ingresar`, botones de ingreso rápido de la demo) está **Carolina Vargas Montero**
(`carolina.vargas@correo-demo.example`, «Funcionaria municipal con permiso»), encargada de presupuesto de la Municipalidad
de Cartago. Tiene el permiso `PEE-<año>-0001` que le otorgó `mariela.jimenez` (jefatura de Finanzas): **ver y descargar** todos
los expedientes de Finanzas ligados a la Municipalidad de Cartago (dos expedientes), vigente unos cinco meses. En
**Expedientes** del portal le aparecen en «Expedientes de su organización».

Para probar el otorgamiento: `mariela.jimenez` › **Transparencia › Permisos de entes externos** › **Otorgar permiso**, con la
Municipalidad de Heredia y el correo de otra cuenta demo del portal (tiene un expediente de Finanzas ligado).

### Para probar el comité completo

1. `sofia.campos` (secretaría) abre la sesión convocada y registra la asistencia de al menos tres integrantes (quórum 3).
2. `ricardo.alfaro` vota los dos puntos (los demás integrantes con voto no tienen acceso: basta un voto a favor sin votos en contra).
3. `sofia.campos` cierra la sesión: el acta de transferencia queda aprobada y la propuesta de plazos rige.

## Parámetros que cambia la demo

- Nombre de la empresa: «Empresa Demo de Servicios S.A.» (solo si seguía el genérico «Empresa»).
- El comité decide en sesión (comité colegiado): actas y tablas de plazos se aprueban en sesión del comité.
- Las tablas de plazos requieren aprobación (propuestas con historial de versiones).
- La eliminación requiere aval externo (el acta de eliminación ejecutada lo tiene registrado).

## Datos que trae

Fechas repartidas en los últimos tres años, relativas a la fecha del arranque (en días hábiles cuando corresponde).

| Módulo | Contenido |
|---|---|
| Estructura | 5 unidades nuevas (Talento Humano, Servicio al Cliente, Operaciones, Auditoría Interna y Tesorería, subordinada a Finanzas), con su área en la estructura orgánica y responsables; mapa de procesos con 3 macroprocesos y 8 procesos; series asignadas a cada área. |
| Cuadro de clasificación | 7 nodos nuevos: Planes estratégicos (**declaratoria de valor científico-cultural**), Solicitudes de acceso a la información, Incapacidades y salud ocupacional (subserie restringida, **datos sensibles**), sección Servicio al cliente con Quejas y reclamos, sección Gestión tecnológica con Proyectos tecnológicos. Contratos y asuntos legales marcados con datos personales; expedientes de personal con datos sensibles. Plazos y disposiciones distintos (conservación, eliminación y selección). |
| Expedientes | 41: 29 en el archivo de gestión (18 abiertos y 11 cerrados, uno ya «por transferir»), 7 en el central (uno «por disponer»), 2 en el histórico y 3 eliminados. Uno con **bloqueo legal**; tres permisos explícitos de ejemplo (por persona con vencimiento, por unidad y una negación). |
| Documentos | 134: foliados en sus expedientes, 13 sueltos (correspondencia recibida por ventanilla, correo y portal; uno con bloqueo legal), versiones múltiples (un contrato con 3 versiones), **un documento anulado**, 7 eliminados por acta (destrucción criptográfica real de sus versiones), 3 emitidos y firmados, 3 digitalizados y una **versión pública** ligada a su origen. Contenido real pequeño (PDF generados con QuestPDF y algunos .txt), **guardado cifrado** con el mismo servicio de almacenamiento del sistema. |
| Recepción y distribución | 12 envíos: pendientes, recibidos, atendidos con respuesta, uno devuelto, copias informativas; con fechas límite vencidas, por vencer y en plazo. |
| Préstamos | 10, digitales y físicos: solicitados, aprobados (uno vigente y uno vencido), rechazado, entregados (uno vencido), devueltos y cancelado. |
| Archivo físico | 18 ubicaciones (2 edificios, depósitos de gestión, central e histórico, estantes y cajas con capacidad); 19 expedientes con carpeta física y 16 movimientos (ingresos y traslados respaldados por actas). |
| Digitalización | 3 lotes: cerrado con sus documentos registrados, en control de calidad (ítems aprobado, rechazado con observación y pendientes) y abierto. |
| Producción documental | Plantilla adicional «Respuesta a solicitud de información»; 8 borradores (borrador, en revisión, devuelto con observaciones, aprobado para firmar, descartado y 3 emitidos con firma electrónica del sistema). |
| Disposición | 7 actas: 4 ejecutadas (2 transferencias con recepción cotejada, 1 conservación y 1 **eliminación con aval externo**), 1 aprobada por ejecutar, 1 rechazada y 1 por aprobar. |
| Comité | 4 integrantes (presidencia, secretaría y 2 integrantes); una sesión **cerrada** con asistencia, 5 puntos, votos razonados y acuerdos; una sesión **convocada** con 2 puntos. |
| Tablas de plazos | Propuesta aprobada en sesión con aval externo y **historial de versiones** de la serie; otra **en revisión** (en la agenda) y otra en borrador. |
| Transferencias | Cronograma de este año y del siguiente: cumplidas (ligadas al acta), atrasada y pendientes. |
| Transparencia | 17 días no hábiles en un año típico (feriados de Costa Rica como ejemplo y Semana Santa de tres años); 9 solicitudes: recibida en plazo, por vencer, **vencida**, **con prórroga**, atendidas (una con la versión pública entregada y una de acceso a datos personales), rechazada y desistida. |
| Entes externos | Los **93 gobiernos locales** de Costa Rica (84 municipalidades y los concejos municipales de distrito) con su tipo, provincia y cantón, en *Parametrización › Entes externos*. Tres expedientes de Finanzas ligados a una municipalidad (dos a Cartago y uno a Heredia) y un permiso de lectura vigente para la cuenta del portal de Carolina Vargas. |
| Archivo histórico | Los documentos de acceso público de los expedientes históricos publicados se pueden ver y descargar en `/consulta`, sin cuenta. |
| Avisos | 18 notificaciones para las cuentas demo (leídas y sin leer). |
| Bitácora | La generan las operaciones de la carga (como cualquier cambio del sistema). |

El índice electrónico de los expedientes no se genera en la carga: se puede generar desde la pantalla del expediente.

## Sistema conectado de ejemplo

El demo trae el sistema ficticio **Portal de trámites en línea** (*Administración › Sistemas conectados*), con el
**archivado automático** activo: cuatro trámites de quejas y reclamos archivados solos, un expediente por trámite (uno ya
cerrado), metadatos propios (número de trámite y canal) y su pestaña *Recepciones* con envíos archivados, una versión
nueva, un duplicado y dos rechazos con el motivo. Su clave no se guarda: para probar la API, genere una nueva con
**Nueva clave** y use `GET /api/archivo-automatico/esquema`.
