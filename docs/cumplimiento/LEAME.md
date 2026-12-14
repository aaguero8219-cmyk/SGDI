# Matrices de cumplimiento de SGDI

| Dato | Valor |
| --- | --- |
| Sistema | SGDI — Sistema de Gestión Documental Institucional |
| Versión del documento | 1.0 |
| Fecha | 2026-12-12 |
| Alcance | Código fuente del repositorio (API .NET, web Angular, servicio de firma, kit de despliegue `deploy/`) |
| Naturaleza | Autoevaluación técnica. No sustituye una auditoría ni una certificación independiente. |

## 1. Propósito

Esta carpeta reúne las matrices con las que se demuestra, requisito por requisito, cómo SGDI atiende las normas que
suelen exigirse en un concurso público o en una auditoría de gestión documental y de seguridad de la información. Cada
afirmación de cumplimiento remite al archivo de código, de configuración o a la pantalla donde se puede comprobar.
Cuando una función no existe o está incompleta, se dice expresamente.

Las matrices **no repiten** la documentación funcional: la enlazan. Para el detalle de cada función consulte:

| Tema | Documento |
| --- | --- |
| Arquitectura, seguridad de la aplicación y bitácora | [../ARQUITECTURA.md](../ARQUITECTURA.md) |
| Revisión de seguridad previa a producción | [../SEGURIDAD.md](../SEGURIDAD.md) |
| Accesibilidad (WCAG 2.2 AA) | [../ACCESIBILIDAD.md](../ACCESIBILIDAD.md) |
| Comité, tablas de plazos y transferencias | [../NORMATIVA-ARCHIVISTICA.md](../NORMATIVA-ARCHIVISTICA.md) |
| Estructura archivística y productor | [../ESTRUCTURA-ARCHIVISTICA.md](../ESTRUCTURA-ARCHIVISTICA.md) |
| Preservación digital | [../PRESERVACION.md](../PRESERVACION.md) |
| Firma digital certificada | [../FIRMA-DIGITAL.md](../FIRMA-DIGITAL.md) |
| Transparencia y datos personales | [../TRANSPARENCIA.md](../TRANSPARENCIA.md) |
| Despliegue, respaldos y monitoreo | [../../deploy/LEAME.md](../../deploy/LEAME.md) |

## 2. Contenido de la carpeta

| Archivo | Norma o tema | Uso típico |
| --- | --- | --- |
| [iso-15489.md](iso-15489.md) | ISO 15489-1:2016, gestión de documentos | Requisitos archivísticos de un cartel; auditoría del Archivo Central |
| [iso-27001-anexo-a.md](iso-27001-anexo-a.md) | ISO/IEC 27001:2022, Anexo A | Declaración de aplicabilidad (SoA) de la institución; auditoría de TI |
| [moreq2010.md](moreq2010.md) | MoReq2010, servicios centrales | Comparación con sistemas de gestión de documentos electrónicos de archivo |
| [seguridad-asvs.md](seguridad-asvs.md) | OWASP ASVS 4.0.3, nivel 2, y preparación de la prueba de penetración | Requisitos de seguridad de la aplicación; contratación del *pentest* |
| [continuidad-respaldos.md](continuidad-respaldos.md) | Continuidad del servicio, respaldo y restauración | Plan de continuidad; simulacros de restauración |
| [accesibilidad-wcag.md](accesibilidad-wcag.md) | WCAG 2.2 nivel AA | Informe de accesibilidad (Ley 7600 y Ley 8661) |

## 3. Leyenda de estados

| Estado | Significado |
| --- | --- |
| **Cumple** | La función existe en el código y se indica dónde verificarla. Puede requerir que la institución la active en Parametrización; cuando es así, se señala. |
| **Parcial** | Existe una parte del requisito, o se cumple con limitaciones conocidas que se describen en la misma fila. |
| **Pendiente** | No está implementado en el sistema. Se describe la brecha y, cuando procede, la medida recomendada. |
| **Responsabilidad de la institución** | El requisito depende de la organización, de su infraestructura o de sus procedimientos, no del software. SGDI puede aportar evidencia o apoyo, pero no lo cumple por sí mismo. |

## 4. Cómo usar las matrices en un concurso o una auditoría

1. **Delimite el alcance.** Indique qué componentes se ofrecen (por ejemplo, con o sin firma digital certificada, editor
   en línea, inteligencia artificial o portal ciudadano) y en qué infraestructura se instalarán. Varias filas cambian de
   estado según esa elección.
2. **Copie la fila, no la resuma.** Cada fila trae la cláusula, el requisito, cómo se cumple, la evidencia y el estado.
   Para responder un requisito de cartel, cite la fila completa y la ruta de la evidencia.
3. **Prepare la evidencia en vivo.** Las columnas *Evidencia* señalan archivos del repositorio y pantallas. En una
   demostración, recorra la pantalla indicada (por ejemplo, *Seguridad › Bitácora › Verificar integridad*) y conserve
   capturas o exportaciones como anexo.
4. **Trate los estados «Parcial» y «Pendiente» con transparencia.** Inclúyalos en la oferta con su plan de atención; no
   los presente como cumplidos.
5. **Complete lo que corresponde a la institución.** Las filas marcadas como *Responsabilidad de la institución* deben
   cubrirse con políticas, procedimientos o contratos propios; la declaración de aplicabilidad de ISO/IEC 27001 es de la
   institución, no del producto.
6. **Actualice la matriz con cada versión.** Si una función cambia, actualice la fila, la evidencia, la versión y la fecha
   de este documento.

## 5. Limitaciones de esta autoevaluación

- Se basa en la revisión del código fuente y de la configuración del repositorio a la fecha indicada. No se ejecutaron
  pruebas de penetración, auditorías externas ni pruebas con personas usuarias de tecnologías de apoyo.
- Los números de cláusula se citan según las ediciones indicadas en cada matriz; verifíquelos contra la copia licenciada
  de la norma que tenga la institución.
- Ninguna matriz contiene credenciales ni valores de secretos. Las variables de configuración se citan solo por su
  nombre.

## 6. Control de versiones

| Versión | Fecha | Cambio |
| --- | --- | --- |
| 1.0 | 2026-12-12 | Primera edición de las seis matrices. |
