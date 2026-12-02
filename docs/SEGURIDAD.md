# Revisión de seguridad antes de producción

Revisión del código (API, web, servicio de firma y agentes) hecha al preparar la salida a producción. Se buscaron fallas
explotables en:

- autenticación y autorización;
- acceso por objeto;
- archivos;
- SSRF;
- inyección;
- secretos;
- cabeceras web;
- el protocolo del agente de firma.

## Corregido

| # | Severidad | Hallazgo | Corrección |
| --- | --- | --- | --- |
| 1 | Alta | Con nivel *Editar* sobre un expediente se podía cambiar su responsable (hacerse responsable = *Administrar*), su unidad o su nivel de acceso | Cambiar nivel, unidad o responsable es una reclasificación: exige *Administrar* y un motivo, y queda en la bitácora de seguridad |
| 2 | Alta | Ingreso con firma digital por relevo: un atacante iniciaba el ingreso en su navegador y engañaba a otra persona para completarlo con su tarjeta | El agente debe completar el ingreso desde la misma IP donde se inició; si no, se rechaza y queda en la bitácora como posible suplantación |
| 3 | Alta | Verificación pública sin límite de tamaño (agotar la memoria del servidor) | Tope de 30 MB por solicitud en los dos endpoints públicos |
| 4 | Media-alta | Un borrador aceptaba cualquier expediente, revelaba su título y al emitirse insertaba documentos en él | Se exige *Editar* sobre el expediente al crear, guardar y emitir |
| 5 | Media | La identidad del ingreso con firma se tomaba de la respuesta del servicio de validación | La cédula sale del certificado que firmó el reto y debe coincidir con la del servicio |
| 6 | Media | Restablecer la contraseña o quitar el MFA de una cuenta con más privilegios (escalada) | Solo sobre cuentas sin permisos que quien actúa no tenga; con la confirmación reforzada activa, exige la tarjeta |
| 7 | Media | SSRF a través de la verificación pública: certificados con direcciones AIA, CRL u OCSP internas | El servicio de firma solo descarga de la jerarquía nacional y de la TSA configurada (`SGDI_FIRMA_HOSTS`) |
| 8 | Media | Un préstamo de expediente daba acceso a sus documentos restringidos sin el permiso de restringidos | El préstamo no abre documentos restringidos a quien no tiene ese permiso |
| 9 | Media | El índice del expediente revelaba títulos de documentos confidenciales o restringidos | El índice se clasifica con el nivel más alto entre el expediente y sus documentos |
| 10 | Media-baja | Lotes de digitalización sin control por objeto ni por nivel | Solo se ven los lotes del nivel que la persona puede ver; solo quien los abrió (o puede editar el expediente destino) los modifica |
| 11 | Media-baja | Inyección de fórmulas en los CSV exportados | Escape común (`CsvSeguro`) en todas las exportaciones |
| 12 | Baja | Bomba ZIP en los CSV de la migración | Tope de 50 MB sin comprimir por CSV |
| 13 | Baja | Claves de Data Protection guardadas sin cifrar en la base | Se cifran con la KEK (AES-256-GCM); las ya existentes se siguen leyendo |
| 14 | Baja | Cabeceras `X-Forwarded-*` aceptadas de cualquier origen | Solo de proxies en redes privadas; nginx pasa la IP real del cliente |
| 15 | Baja | Agente de firma: servidores `localhost` y posible degradación de versión al actualizarse | Servidores locales solo en modo de pruebas; la actualización exige `.msi`, tope de tamaño y que la versión del instalador sea la anunciada |
| — | Baja | El tipo de contenido de los archivos lo declaraba quien los subía | Se deduce de la extensión; HTML, SVG y JavaScript se guardan como binarios |

## Revisado y correcto

- **Sesiones (JWT):** comprueba el sello, que la sesión esté activa y que la clave tenga 32 bytes o más.
- **Cookie de renovación:** `HttpOnly`, `SameSite=Strict` y ruta acotada; la rotación detecta la reutilización.
- **OIDC:**
  - Usa PKCE, `state` y `nonce`.
  - No hay redirección abierta.
  - Solo vincula cuentas por correo verificado.
- **Claves de API:** se comparan en tiempo constante, y las claves SCIM van separadas de las demás.
- **Webhooks:** solo HTTPS, sin redirecciones y con bloqueo de IP privadas, también ante *DNS rebinding*.
- **Cabeceras web:** CSP y cabeceras de seguridad en nginx; CORS vacío por defecto.
- **Límites de intentos:** en el ingreso y en los endpoints públicos.
- **Búsqueda de texto:** pasa por el filtro de acceso.
- **Accesos:** no se puede otorgar más de lo que se tiene.

## Pendiente o aceptado

- **Ingreso con firma:** la defensa contra relevo se basa en la IP. Detrás de una misma NAT (oficina) no distingue
  equipos. Para compensarlo, cada ingreso con firma genera un **aviso de seguridad** a la persona (fecha, hora e IP), que
  va por correo aunque haya desactivado los avisos (parámetro `firma_digital.aviso_ingreso`, activo por defecto). A
  futuro conviene además un canal local que valide el origen.
- **Servicio de firma:** el canal entre la API y el servicio va por HTTP en la red interna de Docker. Si el servicio
  corre en otro servidor, póngalo detrás de TLS.
- **Verificación pública:** la verificación por código muestra la huella y el firmante del documento. Es por diseño:
  quien tiene el código lo tiene impreso en el documento.
- **Sello PAdES:** la validación local de sellos PAdES (`FirmaPades.Verificar`) comprueba la integridad de la firma,
  no la cadena del certificado. La cadena se valida con el servicio de firma.
- **Revisión externa:** antes de exponer el sistema a Internet, contrate una prueba de penetración externa.
