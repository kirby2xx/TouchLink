// Keeps the app shell on the phone so it opens instantly, even before the PC is reachable.
const C = 'touchlink-shell-1';
self.addEventListener('install', e => e.waitUntil(caches.open(C).then(c => c.addAll(['/', '/manifest.webmanifest', '/icon-192.png'])).then(() => self.skipWaiting())));
self.addEventListener('activate', e => e.waitUntil(self.clients.claim()));
self.addEventListener('fetch', e => {
  const u = new URL(e.request.url); if (e.request.method !== 'GET' || u.origin !== location.origin || u.pathname === '/ping') return;
  if (u.pathname.startsWith('/assets/')) e.respondWith(caches.match(e.request).then(h => h || fetch(e.request).then(r => { if (r.ok) { const k = r.clone(); caches.open(C).then(c => c.put(e.request, k)); } return r; })));
  else if (e.request.mode === 'navigate') e.respondWith(Promise.race([fetch(e.request).then(r => { if (r.ok) { const k = r.clone(); caches.open(C).then(c => c.put('/', k)); } return r; }), new Promise((_, j) => setTimeout(j, 2500))]).catch(() => caches.match('/')));
});
