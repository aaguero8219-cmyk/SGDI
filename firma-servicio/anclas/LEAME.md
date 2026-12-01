# Anclas de confianza

Coloque aquí los certificados raíz **oficiales** de la Jerarquía Nacional de Certificadores Registrados (archivos `.cer`,
`.crt` o `.pem`), descargados de la publicación oficial del BCCR o del MICITT.

- Cargue a la vez la **cadena anterior y la nueva** (la CA de Políticas de Persona Física 2026–2038 convive con la anterior).
- Antes de copiarlos, compare la huella SHA-256 de cada archivo con la que publica el BCCR. El servicio muestra las huellas
  cargadas en `GET /estado` y en la pantalla de Parametrización → Firma digital.
- No use la lista de confianza europea: estas son las únicas anclas que el servicio acepta.

En modo pruebas (`SGDI_FIRMA_PRUEBAS=true`) el servicio agrega además la raíz de PRUEBAS que genera; esa raíz nunca debe
estar presente en producción.
