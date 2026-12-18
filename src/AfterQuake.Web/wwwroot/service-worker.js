const CACHE_VERSION = 'v2';
const STATIC_CACHE = `afterquake-static-${CACHE_VERSION}`;
const API_CACHE = `afterquake-api-${CACHE_VERSION}`;
const PAGE_CACHE = `afterquake-pages-${CACHE_VERSION}`;

const CRITICAL_PAGES = [
  '/',
  '/Emergency/Report',
  '/Person',
  '/HelpRequest/Create',
  '/Shelter/Map',
  '/Account/Login',
  '/Account/Register',
  '/Guide',
  '/Directory'
];

const STATIC_ASSETS = [
  '/css/site.css',
  '/js/site.js',
  '/offline.html',
  '/favicon.ico'
];

const CDN_ASSETS = [
  'https://cdn.jsdelivr.net/npm/bootstrap-icons@1.11.3/font/bootstrap-icons.min.css',
  'https://cdn.tailwindcss.com?plugins=typography',
  'https://unpkg.com/leaflet@1.9.4/dist/leaflet.js',
  'https://unpkg.com/leaflet@1.9.4/dist/leaflet.css',
  'https://cdn.jsdelivr.net/npm/@microsoft/signalr@8.0.7/dist/browser/signalr.min.js'
];

// Public, non-personal API data that is useful offline (shelters, alerts, contacts).
const CACHEABLE_API = [/^\/api\/(shelters|alerts|map|directory|services)(\/|$)/i];

const API_PATTERNS = [/^\/api\//];

const OFFLINE_PAGE = '/offline.html';

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(STATIC_CACHE).then((cache) => {
      // One unreachable asset used to make addAll reject, so the worker never installed.
      // Cache what can be cached; the offline page is the one that must succeed.
      return Promise.allSettled(STATIC_ASSETS.concat(CDN_ASSETS).map((url) => cache.add(url)))
        .then(() => cache.match(OFFLINE_PAGE))
        .then((offline) => offline || cache.add(OFFLINE_PAGE));
    }).then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) => {
      return Promise.all(
        keys
          .filter((key) => key !== STATIC_CACHE && key !== API_CACHE && key !== PAGE_CACHE)
          .map((key) => caches.delete(key))
      );
    }).then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', (event) => {
  const { request } = event;
  const url = new URL(request.url);

  if (request.method !== 'GET') return;

  if (url.pathname.startsWith('/hubs/')) return;

  if (url.pathname === OFFLINE_PAGE) {
    event.respondWith(caches.match(request).then((cached) => cached || fetch(request)));
    return;
  }

  const isStatic = STATIC_ASSETS.some((asset) => url.pathname === asset) ||
    CDN_ASSETS.some((cdn) => url.href.startsWith(cdn)) ||
    url.pathname.startsWith('/css/') ||
    url.pathname.startsWith('/js/') ||
    url.pathname.startsWith('/lib/') ||
    url.pathname.startsWith('/fonts/') ||
    url.pathname.startsWith('/images/');

  // Only cache public API data: personal data (phone numbers, own reports) must never be
  // left in the cache of a shared phone.
  const isApi = url.origin === self.location.origin &&
    API_PATTERNS.some((pattern) => pattern.test(url.pathname)) &&
    CACHEABLE_API.some((pattern) => pattern.test(url.pathname)) &&
    !request.headers.has('Authorization');

  const isCriticalPage = url.origin === self.location.origin &&
    CRITICAL_PAGES.some((page) => url.pathname === page || url.pathname === page + '/');

  if (isStatic) {
    event.respondWith(cacheFirst(request, STATIC_CACHE));
  } else if (isApi) {
    event.respondWith(networkFirst(request, API_CACHE));
  } else if (isCriticalPage) {
    event.respondWith(networkFirst(request, PAGE_CACHE));
  }
});

async function cacheFirst(request, cacheName) {
  const cached = await caches.match(request);
  if (cached) return cached;
  try {
    const response = await fetch(request);
    if (response.ok) {
      const cache = await caches.open(cacheName);
      cache.put(request, response.clone());
    }
    return response;
  } catch {
    if (request.mode === 'navigate') return caches.match(OFFLINE_PAGE);
    return new Response('', { status: 503 });
  }
}

async function networkFirst(request, cacheName) {
  try {
    const response = await fetch(request);
    const cacheControl = response.headers.get('Cache-Control') || '';
    if (response.ok && response.type !== 'opaqueredirect' && !response.redirected && !/no-store|private/i.test(cacheControl)) {
      const cache = await caches.open(cacheName);
      cache.put(request, response.clone());
    }
    return response;
  } catch {
    const cached = await caches.match(request, { ignoreVary: true });
    if (cached) return cached;
    if (request.mode === 'navigate') {
      return caches.match(OFFLINE_PAGE);
    }
    return new Response('Offline', { status: 503 });
  }
}
