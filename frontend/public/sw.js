/*
 * Service worker de SGDI (aplicación instalable).
 * - Nunca guarda respuestas de /api/, /oficina/, /scim/ ni /cmis/: los documentos y datos no quedan en el dispositivo.
 * - Archivos de la aplicación con huella (.js/.css/fuentes/íconos): primero la caché, así abre rápido y sin red.
 * - Navegación: primero la red; sin conexión muestra la última versión de la aplicación con un aviso.
 * - Notificaciones push: muestra los avisos que envía el servidor (cifrados de extremo a extremo) y al tocarlos abre su enlace.
 * - «Compartir › Portal»: recibe los archivos que otra app comparte, los deja un momento en el celular y abre una
 *   solicitud nueva; el portal los toma y los borra apenas los lee.
 */
const VERSION = 'sgdi-v3';
const COMPARTIDO = 'sgdi-compartido';
const ESTATICOS = `${VERSION}-estaticos`;
const PAGINAS = `${VERSION}-paginas`;
const NUNCA = /^\/(api|oficina|scim|cmis|descargas|salud)(\/|$)/;

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(PAGINAS).then((c) => c.addAll(['/', '/manifest.webmanifest', '/iconos/sgdi-192.png'])).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (e) => {
  e.waitUntil(caches.keys().then((ks) => Promise.all(ks.filter((k) => !k.startsWith(VERSION) && k !== COMPARTIDO).map((k) => caches.delete(k)))).then(() => self.clients.claim()));
});

self.addEventListener('message', (e) => {
  // Al cerrar sesión la aplicación pide borrar todo lo guardado.
  if (e.data === 'limpiar') e.waitUntil(caches.keys().then((ks) => Promise.all(ks.map((k) => caches.delete(k)))));
});

/** Archivos compartidos hacia el portal (share target): se guardan para que la solicitud nueva los adjunte. */
async function recibirCompartido(req) {
  try {
    const datos = await req.formData();
    const cache = await caches.open(COMPARTIDO);
    const archivos = datos.getAll('archivos').filter((f) => f instanceof File && f.size > 0 && f.size <= 10 * 1024 * 1024).slice(0, 3);
    await Promise.all(archivos.map((f, i) => cache.put(`/compartido/${i}`,
      new Response(f, { headers: { 'Content-Type': f.type || 'application/octet-stream', 'X-Nombre': encodeURIComponent(f.name || `archivo-${i + 1}`) } }))));
    const texto = (k) => { const v = datos.get(k); return typeof v === 'string' ? v.slice(0, 2000) : ''; };
    await cache.put('/compartido/meta', new Response(JSON.stringify({ cantidad: archivos.length, titulo: texto('titulo'), texto: texto('texto'), enlace: texto('enlace') }),
      { headers: { 'Content-Type': 'application/json' } }));
  } catch { /* si no se pudo leer, igual se abre el portal */ }
  return Response.redirect('/portal/compartido', 303);
}

const SIN_CONEXION = `<!doctype html><html lang="es"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Sin conexión</title><body style="font-family:system-ui,sans-serif;max-width:34rem;margin:15vh auto;padding:0 1.2rem;color:#1f2937">
<h1 style="font-size:1.4rem">Sin conexión</h1><p>No hay internet en este momento. Cuando vuelva la señal, la app abre sola.</p>
<p>Si estaba escribiendo una solicitud en el portal, el texto quedó guardado en este celular.</p>
<button onclick="location.reload()" style="padding:.6rem 1.1rem;border-radius:999px;border:0;background:#0b1f4b;color:#fff;font:inherit">Reintentar</button></body></html>`;

self.addEventListener('fetch', (e) => {
  const req = e.request;
  const url = new URL(req.url);
  if (req.method === 'POST' && url.origin === self.location.origin && url.pathname === '/portal/compartir') { e.respondWith(recibirCompartido(req)); return; }
  if (req.method !== 'GET') return;
  if (url.origin !== self.location.origin || NUNCA.test(url.pathname)) return;

  if (req.mode === 'navigate') {
    e.respondWith(
      fetch(req)
        .then((r) => { if (r.ok) { const copia = r.clone(); caches.open(PAGINAS).then((c) => c.put('/', copia)); } return r; })
        .catch(() => caches.match('/').then((r) => r || new Response(SIN_CONEXION, { headers: { 'Content-Type': 'text/html; charset=utf-8' } }))),
    );
    return;
  }

  if (/\.(?:js|css|woff2?|png|svg|ico|webmanifest)$/.test(url.pathname)) {
    e.respondWith(
      caches.match(req).then((guardada) => guardada || fetch(req).then((r) => {
        if (r.ok && r.type === 'basic') { const copia = r.clone(); caches.open(ESTATICOS).then((c) => c.put(req, copia)); }
        return r;
      })),
    );
  }
});

self.addEventListener('push', (e) => {
  let d = {};
  try { d = e.data ? e.data.json() : {}; } catch { d = { titulo: e.data ? e.data.text() : '' }; }
  const titulo = d.titulo || 'SGDI';
  e.waitUntil(self.registration.showNotification(titulo, {
    body: d.mensaje || '',
    icon: '/iconos/sgdi-192.png',
    badge: '/iconos/sgdi-192.png',
    tag: d.id || undefined,
    data: { enlace: typeof d.enlace === 'string' && d.enlace.startsWith('/') ? d.enlace : '/' },
  }));
});

self.addEventListener('notificationclick', (e) => {
  e.notification.close();
  const destino = new URL((e.notification.data && e.notification.data.enlace) || '/', self.location.origin).href;
  e.waitUntil(self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((ventanas) => {
    // Si SGDI ya está abierto, se usa esa ventana; si no, se abre una.
    const abierta = ventanas.find((v) => new URL(v.url).origin === self.location.origin);
    if (abierta) return abierta.focus().then((v) => (v && 'navigate' in v ? v.navigate(destino) : undefined));
    return self.clients.openWindow(destino);
  }));
});
