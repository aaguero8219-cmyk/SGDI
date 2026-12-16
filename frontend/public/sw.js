/*
 * Service worker de SGDI (aplicación instalable).
 * - Nunca guarda respuestas de /api/, /oficina/, /scim/ ni /cmis/: los documentos y datos no quedan en el dispositivo.
 * - Archivos de la aplicación con huella (.js/.css/fuentes/íconos): primero la caché, así abre rápido y sin red.
 * - Navegación: primero la red; sin conexión muestra la última versión de la aplicación con un aviso.
 * - Notificaciones push: muestra los avisos que envía el servidor (cifrados de extremo a extremo) y al tocarlos abre su enlace.
 */
const VERSION = 'sgdi-v2';
const ESTATICOS = `${VERSION}-estaticos`;
const PAGINAS = `${VERSION}-paginas`;
const NUNCA = /^\/(api|oficina|scim|cmis|descargas|salud)(\/|$)/;

self.addEventListener('install', (e) => {
  e.waitUntil(caches.open(PAGINAS).then((c) => c.addAll(['/', '/manifest.webmanifest', '/iconos/sgdi-192.png'])).then(() => self.skipWaiting()));
});

self.addEventListener('activate', (e) => {
  e.waitUntil(caches.keys().then((ks) => Promise.all(ks.filter((k) => !k.startsWith(VERSION)).map((k) => caches.delete(k)))).then(() => self.clients.claim()));
});

self.addEventListener('message', (e) => {
  // Al cerrar sesión la aplicación pide borrar todo lo guardado.
  if (e.data === 'limpiar') e.waitUntil(caches.keys().then((ks) => Promise.all(ks.map((k) => caches.delete(k)))));
});

self.addEventListener('fetch', (e) => {
  const req = e.request;
  if (req.method !== 'GET') return;
  const url = new URL(req.url);
  if (url.origin !== self.location.origin || NUNCA.test(url.pathname)) return;

  if (req.mode === 'navigate') {
    e.respondWith(
      fetch(req)
        .then((r) => { if (r.ok) { const copia = r.clone(); caches.open(PAGINAS).then((c) => c.put('/', copia)); } return r; })
        .catch(() => caches.match('/').then((r) => r || new Response('<h1>Sin conexión</h1><p>Conéctese para usar SGDI.</p>', { headers: { 'Content-Type': 'text/html; charset=utf-8' } }))),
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
