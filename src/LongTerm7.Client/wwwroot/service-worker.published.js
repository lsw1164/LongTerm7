// LongTerm7 서비스 워커 (publish 빌드). 오프라인 모드, docs/design.md D13.
// - 앱 파일: 설치할 때 이 버전의 파일을 모두 받아 둔다. 요청은 네트워크 우선이고, 실패하면 받아 둔 파일을 준다.
// - /api GET: 네트워크 우선. 성공한 JSON 응답은 캐시에 둔다. 네트워크가 실패하거나 5xx이면 캐시를 주고,
//   캐시가 있는데 네트워크가 늦으면 오래 기다리지 않고 캐시를 준다 (지하철처럼 연결이 늘어질 때).
// - 로그인 경로는 건드리지 않는다. 로그아웃하거나 401이 오면 /api 캐시를 지운다. 같은 기기의 다른 계정에게 보이지 않게 하려는 것이다.
// - 새 버전은 설치만 해 두고 기다린다. 쓰던 답을 지키려고, 사용자가 스낵바의 "새로고침"을 누를 때(SKIP_WAITING)만 바꾼다.
self.importScripts('./service-worker-assets.js');

const APP_CACHE_PREFIX = 'lt7-app-';
const APP_CACHE = `${APP_CACHE_PREFIX}${self.assetsManifest.version}`;
const API_CACHE = 'lt7-api';
const API_PATIENCE_MS = 4000;
const OFFLINE_ASSETS = [/\.dll$/, /\.wasm$/, /\.html$/, /\.js$/, /\.json$/, /\.css$/, /\.woff2$/, /\.png$/, /\.ico$/, /\.dat$/, /\.blat$/, /\.webmanifest$/];
const SKIP_ASSETS = [/^service-worker\.js$/, /\.br$/, /\.gz$/];
const LOGIN_PATHS = [/^\/api\/auth\/login/, /^\/api\/auth\/dev-login/, /^\/signin-oidc/, /^\/signout/];

self.addEventListener('install', (event) => event.waitUntil(precache()));
self.addEventListener('activate', (event) => event.waitUntil(activate()));
self.addEventListener('message', (event) => {
  if (event.data?.type === 'SKIP_WAITING') self.skipWaiting();
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  if (url.pathname === '/api/auth/logout') {
    event.respondWith(logout(request));
    return;
  }
  if (request.method !== 'GET' || LOGIN_PATHS.some((p) => p.test(url.pathname))) return;
  if (url.pathname.startsWith('/api/')) event.respondWith(api(event));
  else if (request.mode === 'navigate') event.respondWith(page(request));
  else event.respondWith(appFile(request));
});

async function precache() {
  const requests = self.assetsManifest.assets
    .filter((a) => OFFLINE_ASSETS.some((p) => p.test(a.url)) && !SKIP_ASSETS.some((p) => p.test(a.url)))
    .map((a) => new Request(a.url, { integrity: a.hash, cache: 'no-cache' }));
  const cache = await caches.open(APP_CACHE);
  await cache.addAll(requests);
}

async function activate() {
  const keys = await caches.keys();
  await Promise.all(keys.filter((k) => k.startsWith(APP_CACHE_PREFIX) && k !== APP_CACHE).map((k) => caches.delete(k)));
  await self.clients.claim(); // 처음 설치했을 때 새로고침 없이 바로 오프라인을 받친다
}

// 앱 파일: 네트워크 우선, 실패하면 이 버전에 받아 둔 파일
async function appFile(request) {
  try {
    return await fetch(request);
  } catch (error) {
    const cached = await (await caches.open(APP_CACHE)).match(request);
    if (cached) return cached;
    throw error;
  }
}

// 화면 이동(새로고침, 주소 입력): 네트워크 우선, 실패하면 받아 둔 index.html. 어느 화면인지는 Blazor가 주소를 보고 고른다.
async function page(request) {
  try {
    return await fetch(request);
  } catch (error) {
    const cached = await (await caches.open(APP_CACHE)).match('index.html');
    if (cached) return cached;
    throw error;
  }
}

async function api(event) {
  const request = event.request;
  // 읽기만 할 때는 캐시를 열지 않는다. 열면 로그아웃 뒤에 빈 캐시가 다시 생긴다.
  const cached = await caches.match(request, { cacheName: API_CACHE });
  const network = fetch(request).then(async (response) => {
    if (response.status === 401) await caches.delete(API_CACHE);
    else if (response.ok && (response.headers.get('Content-Type') ?? '').includes('json')) await (await caches.open(API_CACHE)).put(request, response.clone());
    return response;
  });
  if (!cached) return network;
  event.waitUntil(network.catch(() => {})); // 늦게 와도 캐시는 새것으로 바꾼다
  const response = await Promise.race([network.catch(() => null), wait(API_PATIENCE_MS)]);
  return response && response.status < 500 ? response : cached;
}

async function logout(request) {
  try {
    return await fetch(request);
  } finally {
    await caches.delete(API_CACHE);
  }
}

function wait(ms) {
  return new Promise((resolve) => setTimeout(() => resolve(null), ms));
}
