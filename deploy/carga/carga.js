// Prueba de carga de SGDI con k6 (https://k6.io). Simula personas consultando y registrando documentos.
//
//   docker run --rm -i --network host -e SGDI_URL=https://sgdi-pruebas.empresa.com \
//     -e SGDI_USUARIO=carga -e SGDI_CLAVE=… grafana/k6:0.57.0 run - < deploy/carga/carga.js
//
// Úsela contra un ambiente de PRUEBAS con datos de volumen real (no contra producción): registra documentos.
// La cuenta debe tener permisos de consulta y registro, sin MFA. Escenarios y umbrales ajustables por variables:
//   SGDI_USUARIOS (personas simultáneas, 50), SGDI_DURACION (10m), SGDI_REGISTRAR (1 = también registra, 0 = solo lectura).
import http from 'k6/http';
import { check, group, sleep } from 'k6';
import { Trend } from 'k6/metrics';

const BASE = __ENV.SGDI_URL || 'http://localhost:8096';
const USUARIOS = parseInt(__ENV.SGDI_USUARIOS || '50', 10);
const DURACION = __ENV.SGDI_DURACION || '10m';
const REGISTRAR = (__ENV.SGDI_REGISTRAR || '1') === '1';

const tLista = new Trend('sgdi_lista_documentos', true);
const tBusqueda = new Trend('sgdi_busqueda_contenido', true);
const tFicha = new Trend('sgdi_ficha_documento', true);
const tRegistro = new Trend('sgdi_registro_documento', true);

export const options = {
  scenarios: {
    oficina: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [
        { duration: '2m', target: USUARIOS },      // llegan a trabajar
        { duration: DURACION, target: USUARIOS },  // jornada
        { duration: '1m', target: 0 },
      ],
      gracefulRampDown: '30s',
    },
  },
  thresholds: {
    http_req_failed: ['rate<0.01'],                // menos de 1 % de errores
    sgdi_lista_documentos: ['p(95)<800'],          // 95 % de las listas en menos de 0,8 s
    sgdi_ficha_documento: ['p(95)<600'],
    sgdi_busqueda_contenido: ['p(95)<1500'],
    sgdi_registro_documento: ['p(95)<3000'],
  },
};

// Un solo ingreso para toda la prueba (el ingreso tiene límite de intentos por IP).
export function setup() {
  const r = http.post(`${BASE}/api/auth/ingresar`, JSON.stringify({ usuario: __ENV.SGDI_USUARIO, contrasena: __ENV.SGDI_CLAVE }),
    { headers: { 'Content-Type': 'application/json' } });
  if (r.status !== 200 || !r.json('token')) throw new Error(`No se pudo ingresar (${r.status}). Revise SGDI_USUARIO y SGDI_CLAVE.`);
  return { token: r.json('token') };
}

const PALABRAS = ['contrato', 'oficio', 'informe', 'acta', 'solicitud', 'resolución', 'pago', 'proveedor'];

export default function (datos) {
  const h = { headers: { Authorization: `Bearer ${datos.token}` } };
  let ids = [];

  group('lista de documentos', () => {
    const r = http.get(`${BASE}/api/documentos?pagina=1&tamano=25`, h);
    tLista.add(r.timings.duration);
    check(r, { 'lista 200': (x) => x.status === 200 });
    if (r.status === 200) ids = (r.json('elementos') || []).map((d) => d.id);
  });
  sleep(1 + Math.random() * 2);

  if (ids.length) group('ficha de un documento', () => {
    const r = http.get(`${BASE}/api/documentos/${ids[Math.floor(Math.random() * ids.length)]}`, h);
    tFicha.add(r.timings.duration);
    check(r, { 'ficha 200': (x) => x.status === 200 });
  });
  sleep(1 + Math.random() * 3);

  if (Math.random() < 0.3) group('búsqueda en el contenido', () => {
    const q = PALABRAS[Math.floor(Math.random() * PALABRAS.length)];
    const r = http.get(`${BASE}/api/busqueda?q=${encodeURIComponent(q)}&pagina=1&tamano=20`, h);
    tBusqueda.add(r.timings.duration);
    check(r, { 'búsqueda 200': (x) => x.status === 200 });
  });

  if (Math.random() < 0.1) group('expedientes', () => {
    check(http.get(`${BASE}/api/expedientes?pagina=1&tamano=25`, h), { 'expedientes 200': (x) => x.status === 200 });
  });

  if (REGISTRAR && Math.random() < 0.05) group('registro de un documento', () => {
    const contenido = `Documento de prueba de carga ${__VU}-${__ITER} ${new Date().toISOString()}\n`.repeat(200);
    const r = http.post(`${BASE}/api/documentos`, {
      datos: JSON.stringify({ titulo: `Carga ${__VU}-${__ITER}`, tipoDocumental: 'OFI', nivelAcceso: 'INT', soporte: 'ELE' }),
      archivo: http.file(contenido, `carga-${__VU}-${__ITER}.txt`, 'text/plain'),
    }, h);
    tRegistro.add(r.timings.duration);
    check(r, { 'registro 201': (x) => x.status === 201 });
  });
  sleep(2 + Math.random() * 4);
}
