# Firma digital certificada (Costa Rica)

SGDI firma PDF con **firma digital certificada** en el sentido de la Ley 8454: con el certificado de **firma** de la persona,
emitido por la Jerarquía Nacional de Certificadores Registrados, en formato **PAdES B-LTA**. También permite **ingresar** con
el certificado de **autenticación** y **verificar** cualquier PDF firmado.

> Las afirmaciones normativas de este documento se basan en la Ley 8454 (arts. 8, 9, 10 y 17) y en la Política de Formatos
> Oficiales del MICITT (versión 2.0). Antes de usar el módulo en producción, confirme con la asesoría legal y con la Dirección
> de Certificadores de Firma Digital (MICITT): la versión vigente de la política, los OID de política de los certificados y el
> formato exacto del número de serie para personas extranjeras y jurídicas.

## Piezas

| Pieza | Qué hace |
| --- | --- |
| `firma-servicio/` | Servicio **interno** (Java, DSS 6.5.1 de la Comisión Europea, LGPL). Prepara lo que se firma, arma el PAdES B-LTA (sello de tiempo, cadena, revocación, sello de archivo), vuelve a sellar y valida. Solo lo llama la API, con una clave compartida. |
| `agente/SgdiFirmador/` | Agente de escritorio para Windows (.NET). Se abre con enlaces `sgdi-firma://`, muestra el sitio y la acción, pide el código del navegador y firma con el certificado de la tarjeta o del almacén de Windows. El PIN lo pide el controlador de la tarjeta. |
| API (`FirmaDigitalApi`) | Sesiones de firma de un solo uso, protocolo del agente, versiones firmadas, inventario de sellos, ingreso y verificación pública. |
| Web | Botón **Firma digital** en cada PDF, **Validar firmas**, **Ingresar con firma digital**, verificación pública de PDF y panel de administración en *Almacenamiento*. |

## Cómo funciona una firma

1. La persona pulsa **Firma digital** en la versión más reciente de un PDF. La API crea una sesión (vida corta, un solo uso)
   y devuelve un enlace `sgdi-firma://firmar?...` y un **código de 6 caracteres**.
2. El navegador abre el agente. El agente comprueba que el servidor esté en su lista, muestra **qué se firma y para qué sitio** y
   pide el código que se ve en el navegador. Así nadie puede reenviar el enlace a otra persona.
3. El agente envía el certificado público. La API exige el uso **no repudio** (certificado de firma) y que la identificación del
   certificado (atributo `SERIALNUMBER`, normalizado) sea la de la cuenta que pidió la firma. Luego el servicio valida el
   certificado **en ese momento** (cadena hasta las anclas, vigencia y revocación por CRL u OCSP tomados del propio certificado).
   Si algo no se puede confirmar, no se firma.
4. El servicio calcula los atributos firmados. El agente los firma con la llave del certificado; Windows o el controlador de la
   tarjeta piden el PIN en su propio diálogo.
5. El servicio arma el PAdES, pide el sello de tiempo, incrusta la validación y el sello de archivo (B-LTA). La API valida el
   resultado con la misma política del verificador y solo entonces guarda el PDF como **versión nueva** (`…-firmado.pdf`).
   Cada firma siguiente se agrega por actualización incremental, sin romper las anteriores.

Las firmas del sistema que ya existían (sello ECDSA de SGDI) se rotulan **«Firma electrónica simple»**: sirven para pasos
internos, pero no son firma digital certificada (art. 9: los documentos públicos electrónicos requieren firma certificada).

## Ingreso con firma digital

El navegador pide un reto atado a una cookie `HttpOnly` y `SameSite=Strict`. El agente firma el reto con el certificado de
**autenticación** (`digitalSignature`). La API verifica la firma, valida el certificado ahora (si la revocación no se puede
confirmar, **niega el ingreso**), normaliza la identificación y exige **exactamente una** cuenta activa con ella. Solo el
navegador que tiene la cookie recibe la sesión, una sola vez.

## Verificación

**Validar firmas** (en la ficha) y la página pública **/verificar** devuelven, por firma: **válida**, **no válida** o
**indeterminada**, con la explicación en palabras simples, el nivel (B-B, B-T, B-LT, B-LTA) y los sellos de tiempo.
Indeterminada nunca se presenta como válida. La página pública muestra solo los tres últimos dígitos de la identificación,
salvo que la organización lo cambie en Parametrización.

## Conservación: volver a sellar

Cada documento con firmas certificadas entra al **inventario de sellos** con la fecha de vencimiento de su último sello. Una
tarea diaria vuelve a sellar (B-LTA) los que vencen dentro del margen parametrizado (180 días por omisión) y guarda el
resultado como versión nueva. El panel de *Almacenamiento → Firma digital certificada* muestra el inventario y permite
volver a sellar de inmediato.

## Instalación

### Servicio de firma

```powershell
docker compose --profile firma up -d --build firma
```

Variables (en `.env`):

| Variable | Uso |
| --- | --- |
| `SGDI_FIRMA_SERVICIO_CLAVE` | Clave compartida entre la API y el servicio (obligatoria, 16+ caracteres). |
| `SGDI_FIRMA_TSA_URL` | Autoridad de sellado de tiempo de la jerarquía nacional (RFC 3161). |
| `SGDI_FIRMA_PRUEBAS` | `true` solo en desarrollo: genera una PKI y una TSA **de pruebas**. En producción, `false`. |

**Anclas de confianza:** copie en `firma-servicio/anclas/` los certificados raíz oficiales (cadena anterior y nueva) descargados
de la publicación del BCCR o del MICITT y compare sus huellas SHA-256 con las publicadas. El panel de administración muestra las
huellas cargadas. No se usa la lista de confianza europea.

La API necesita `FirmaDigital:Servicio` (por ejemplo `http://firma:8095`) y `FirmaDigital:Clave` (user-secrets o variables de
entorno). Active **Firma digital certificada** e **Ingresar con firma digital** en *Parametrización → Firma digital* y registre
la **identificación** de cada persona en *Usuarios* (debe coincidir con la de su certificado).

### Agente de firma (cada equipo)

```powershell
dotnet publish agente/SgdiFirmador -c Release -r win-x64 --self-contained
```

1. Copie la carpeta publicada al equipo y fije la lista de servidores permitidos en
   `%ProgramData%\SGDI\firmador.json` (solo el dominio de la organización, con HTTPS).
2. Registre el protocolo para el usuario: `SgdiFirmador.exe --registrar` (no requiere permisos de administrador).
3. Instale el controlador (middleware) de la tarjeta de firma digital del BCCR.

Para distribuirlo en producción, **firme el ejecutable** con el certificado de firma de código de la organización y publique
la huella para verificar las actualizaciones.

## Pruebas en desarrollo

El modo pruebas genera certificados de personas en `/datos/pki-pruebas/personas/` (dentro del volumen del servicio), con dos
certificados por persona (firma y autenticación) y una persona revocada. Para probar el agente real, importe un `.p12` de
pruebas en el almacén personal de Windows; **nunca** cargue la raíz de pruebas en un servidor de producción.

## Límites conocidos

- Solo PDF (PAdES). XML (XAdES) y otros formatos (CAdES) quedan para una fase posterior.
- El agente es para Windows; macOS y Linux necesitarían su propia versión.
- La firma con el certificado en el teléfono (GAUDI Móvil) y la firma remota dependen de la oferta del BCCR: el diseño separa
  «calcular lo que se firma» de «quién lo firma» para integrarlas sin cambiar el flujo PAdES.
- La confirmación reforzada con tarjeta para cambios sensibles (por ejemplo, la identificación de una persona administradora)
  todavía no está implementada: hoy esos cambios exigen otra persona administradora y quedan en la bitácora de seguridad.
