import { createHash } from 'node:crypto';
import { readdir, readFile, writeFile } from 'node:fs/promises';
import { join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const distDir = process.env.PRAY_WEB_DIST_DIR || 'dist';
const root = new URL(`../${distDir}/`, import.meta.url);
const rootPath = fileURLToPath(root);
const target = process.argv.includes('--phone') ? 'phone' : 'web';
const versionPath = resolve(rootPath, '..', 'version.web.info');
const contractPath = resolve(rootPath, '..', 'src', 'generated', 'core-contract.json');

async function nextBuildVersion() {
  const requested = Number.parseInt(process.env.PRAY_WEB_BUILD_VERSION ?? '', 10);
  if (Number.isFinite(requested) && requested > 0) {
    await writeFile(versionPath, `${requested}\n`, 'utf8');
    return String(requested);
  }

  let current = 0;
  try {
    const raw = (await readFile(versionPath, 'utf8')).trim();
    current = Number.parseInt(raw, 10);
  } catch {
    current = 0;
  }

  const next = Number.isFinite(current) && current >= 0 ? current + 1 : 1;
  await writeFile(versionPath, `${next}\n`, 'utf8');
  return String(next);
}

async function walk(dir) {
  const entries = await readdir(dir, { withFileTypes: true });
  const files = [];
  for (const entry of entries) {
    const path = join(dir, entry.name);
    if (entry.isDirectory()) {
      files.push(...await walk(path));
    } else if (
      entry.name !== 'webber-manifest.json' &&
      entry.name !== 'pray-sw.js' &&
      entry.name !== 'version.web.info' &&
      entry.name !== 'version.web.json' &&
      entry.name !== 'web.config' &&
      !entry.name.endsWith('.br') &&
      !entry.name.endsWith('.gz')
    ) {
      files.push(path);
    }
  }
  return files;
}

const build = await nextBuildVersion();
const release = JSON.parse(await readFile(resolve(rootPath, '..', 'release.web.json'), 'utf8'));
const cacheEpoch = Number.parseInt(process.env.PRAY_WEB_CACHE_EPOCH ?? String(release.cacheEpoch), 10);
const safeCacheEpoch = Number.isFinite(cacheEpoch) && cacheEpoch >= 0 ? cacheEpoch : 1;
// A GitHub build (PRAY_WEB_GIT_BUILD = the workflow's run number) is numbered on top of the committed build, which
// CI never advances: shown as 0.0.3.1111.git-005, newer than 1111 and every earlier GitHub build, older than 1112.
// Apps installed before that form existed read only digits: they get the same number as 0.0.3.1111.5 (displayVersion)
// and 1111.005 (version, compared as text by their updater; the padding keeps .010 after .009).
const gitBuild = Number.parseInt(process.env.PRAY_WEB_GIT_BUILD ?? '', 10);
const gitSuffix = Number.isFinite(gitBuild) && gitBuild > 0 ? String(gitBuild).padStart(3, '0') : '';
const numericVersion = `0.0.${safeCacheEpoch}.${build}${gitSuffix ? `.${gitBuild}` : ''}`;
const displayVersion = process.env.PRAY_WEB_VERSION || (gitSuffix ? `0.0.${safeCacheEpoch}.${build}.git-${gitSuffix}` : numericVersion);
const manifestVersion = gitSuffix ? `${build}.${gitSuffix}` : build;
// fetch(file://...) is unsupported by Android WebView. Keep the downloaded
// interface's own version readable without network or a newer native API.
const entryPath = join(rootPath, 'index.html');
const entryHtml = (await readFile(entryPath, 'utf8'))
  .replace(/\s*<meta name="pray-web-version"[^>]*>/g, '');
await writeFile(entryPath, entryHtml.replace('</head>', `    <meta name="pray-web-version" content="${displayVersion}" />\n  </head>`));
// A website served from a folder (GitHub Pages: PRAY_SITE_BASE=/within-prayer/) links /within-prayer/assets/ in
// index.html. Installed apps download the bundle and open the manifest's entry from that copy after turning "/x"
// links into "x", which leaves "within-prayer/assets/" (not in the copy). They get app.html instead: the same page
// with root links, which that rewrite turns into the copy's own assets/. The website itself keeps index.html.
const siteFolder = String(process.env.PRAY_SITE_BASE ?? '/').replace(/^\/+|\/+$/g, '');
const appEntry = target === 'web' && siteFolder ? 'app.html' : 'index.html';
if (appEntry !== 'index.html') {
  const folderPrefix = `/${siteFolder}/`.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const siteHtml = await readFile(entryPath, 'utf8');
  await writeFile(join(rootPath, appEntry), siteHtml.replace(new RegExp(`((?:src|href)=["'])${folderPrefix}`, 'g'), '$1/'));
}
const minimumSupportedVersion = process.env.PRAY_WEB_MIN_VERSION || `0.0.${safeCacheEpoch}.0`;
const contract = JSON.parse(await readFile(contractPath, 'utf8'));
const versionMetadata = {
  version: displayVersion,
  build: Number(build),
  legacyVersion: build,
  cacheEpoch: safeCacheEpoch,
  minimumSupportedVersion,
  manifest: `/webber-manifest.json?v=${encodeURIComponent(build)}`,
  generatedAt: new Date().toISOString(),
  ...(target === 'web' ? { serviceWorker: `/pray-sw.js?v=${encodeURIComponent(displayVersion)}` } : {})
};
await writeFile(join(rootPath, 'version.web.info'), `${build}\n`, 'utf8');
await writeFile(join(rootPath, 'version.web.json'), `${JSON.stringify(versionMetadata, null, 2)}\n`, 'utf8');

const files = [];
for (const file of await walk(rootPath)) {
  const bytes = await readFile(file);
  files.push({
    path: relative(rootPath, file).replaceAll('\\', '/'),
    sha256: createHash('sha256').update(bytes).digest('hex')
  });
}

files.sort((a, b) => a.path.localeCompare(b.path));
// Downloads and the adhan recordings (17 MB) are fetched on demand, never precached or part of an app update.
// The one exception is the web app's own adhan (2.9 MB): Default, and the fallback for any adhan not downloaded.
const BUNDLED_WEB_ADHAN = 'adhan/adhan_builtin_01.m4a';
const crawlFiles = ['robots.txt', 'sitemap.xml'];
const bundleFiles = files.filter((file) => !crawlFiles.includes(file.path) && !file.path.startsWith('downloads/') &&
  (!file.path.startsWith('adhan/') || file.path === BUNDLED_WEB_ADHAN));

await writeFile(
  join(rootPath, 'webber-manifest.json'),
  JSON.stringify({
    version: manifestVersion,
    displayVersion: process.env.PRAY_WEB_VERSION ? displayVersion : numericVersion,
    // GitHub builds only: the root site's (pray.rynex.nl) manifest stays exactly as before.
    ...(gitSuffix ? { releaseVersion: displayVersion } : {}),
    cacheVersion: displayVersion,
    minimumSupportedVersion,
    contractVersion: contract.schemaVersion,
    target,
    entry: appEntry,
    files: bundleFiles
  }, null, 2)
);

if (target === 'web') {
  const precacheUrls = bundleFiles.map((file) => `/${file.path}`);
  if (!precacheUrls.includes('/index.html')) precacheUrls.unshift('/index.html');
  const worker = `const VERSION = ${JSON.stringify(displayVersion)};
const LEGACY_VERSION = ${JSON.stringify(build)};
const CACHE_NAME = "pray-web-" + VERSION;
const CACHE_PREFIX = "pray-web-";
// A full release changes the cache epoch; subversions in the same epoch wait for acceptance.
const FULL_RELEASE_EPOCH = ${safeCacheEpoch};
const previousWorkerVersion = self.registration.active
  ? new URL(self.registration.active.scriptURL).searchParams.get("v") || "" : "";
const previousEpoch = previousWorkerVersion.split(".").length >= 3 ? Number(previousWorkerVersion.split(".")[2]) : 0;
const fullReleaseUpgrade = !!previousWorkerVersion && previousEpoch < FULL_RELEASE_EPOCH;
// The site may live in a folder (GitHub Pages: /within-prayer/). Every path below is written from the site's root
// ("/index.html") and is resolved inside the worker's own scope, which is the site's folder.
const BASE = new URL(self.registration.scope).pathname;
const atBase = (path) => BASE + path.replace(/^\\/+/, "");
const inSite = (pathname) => pathname.startsWith(BASE) ? "/" + pathname.slice(BASE.length) : pathname;
const PRECACHE_URLS = ${JSON.stringify(precacheUrls, null, 2)};

// A version in use that can no longer load (its saved files are gone and the server no longer has them) is replaced
// at once by this one instead of waiting for Update, which that broken page can never offer.
let previousBroken = false;
self.addEventListener("install", (event) => event.waitUntil(precacheVersion().then(async () => {
  if (fullReleaseUpgrade) return self.skipWaiting();
  previousBroken = await previousShellIsBroken().catch(() => false);
  if (previousBroken) return self.skipWaiting();
})));
// When Update is pressed in one tab, that tab reloads itself and every other open tab is reloaded here, so no page
// keeps running (and offering) an older version. A same-site reload keeps a tapped tab allowed to play sound.
// The reloads start only after activation has finished: a reloading page's request is held until this worker is
// active, so waiting for the reloads inside activation would deadlock (the page hangs loading, Update on "applying").
let updatingClientId = "";
self.addEventListener("activate", (event) => {
  const claimed = self.clients.claim();
  event.waitUntil(claimed);
  if (!fullReleaseUpgrade && !previousBroken && !updatingClientId) return;
  void claimed.then(() => new Promise((resolve) => setTimeout(resolve, 0))).then(async () => {
    const windows = await self.clients.matchAll({ type: "window" });
    for (const client of windows) {
      if (fullReleaseUpgrade || previousBroken || client.id !== updatingClientId) client.navigate(client.url).catch(() => undefined);
    }
  });
});
self.addEventListener("message", (event) => {
  if (event.data?.type === "PRAY_SOURCE_PING" || event.data?.type === "PRAY_SOURCE_CHANGED") {
    const changed = event.data.type === "PRAY_SOURCE_CHANGED";
    if (changed) sourceState = undefined;
    event.ports?.[0]?.postMessage({ ok: true });
    // Every other open tab starts the build now in use, so none keeps running (and offering) the previous one.
    if (changed) event.waitUntil(self.clients.matchAll({ type: "window" }).then((windows) => {
      for (const client of windows) if (client.id !== event.source?.id) client.navigate(client.url).catch(() => undefined);
    }));
  }
  if (event.data?.type === "SKIP_WAITING") {
    updatingClientId = event.source?.id || "";
    self.skipWaiting();
  }
  if (event.data?.type === "COMMIT_VERSION" && event.data.version === VERSION) {
    // A newer version that is installed and waiting for Update keeps its saved files: deleting them here left the
    // waiting version without files, so the page broke again on every reload once the server had removed the old ones.
    const keep = new Set([CACHE_NAME]);
    for (const worker of [self.registration.installing, self.registration.waiting]) {
      const version = worker ? new URL(worker.scriptURL).searchParams.get("v") : "";
      if (version) keep.add(CACHE_PREFIX + version);
    }
    // A worker the browser found by itself keeps the old ?v= in its address, so also keep every cache made after
    // this version's own (caches are listed in the order they were made).
    event.waitUntil(caches.keys().then((keys) => {
      const own = keys.indexOf(CACHE_NAME);
      return Promise.all(keys.filter((key, index) => key.startsWith(CACHE_PREFIX) && !keep.has(key) && own >= 0 && index < own)
        .map((key) => caches.delete(key)));
    }));
  }
});

// Stop / Snooze on a ringing alert (and closing it) are handled by the open app, which plays the adhan.
self.addEventListener("notificationclick", (event) => {
  event.notification.close();
  event.waitUntil(notifyAlertAction(event.notification, event.action || "open"));
});
self.addEventListener("notificationclose", (event) => {
  event.waitUntil(notifyAlertAction(event.notification, "close"));
});

async function notifyAlertAction(notification, action) {
  const ring = notification.data;
  const windows = await self.clients.matchAll({ type: "window", includeUncontrolled: true });
  // Only one open window records "Prayed it", so two tabs never count it twice.
  const targets = action === "prayed" ? windows.slice(0, 1) : windows;
  for (const client of targets) client.postMessage({ type: "pray-alert-action", action, ring });
  // With no window open the app cannot record it here: open the tracker instead.
  if (action === "prayed" && !windows.length) {
    await self.clients.openWindow(atBase("/qada")).catch(() => undefined);
    return;
  }
  if (action !== "open") return;
  const focused = windows.find((client) => "focus" in client);
  if (focused) await focused.focus().catch(() => undefined);
  else await self.clients.openWindow(BASE).catch(() => undefined);
}

self.addEventListener("fetch", (event) => {
  const request = event.request;
  if (request.method !== "GET") return;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return;
  const path = inSite(url.pathname);
  // Serve standalone documents directly, even on a navigation controlled by the app's service worker.
  if (${JSON.stringify(['/privacy.html', ...crawlFiles.map((path) => `/${path}`)])}.includes(path)) return;
  // The showcase (/secret/preview, embedded on other sites) always loads the live release, never a saved shell.
  if (path === "/secret/preview" || path.startsWith("/secret/preview/")) return;
  if (path === "/version.web.info" || path === "/version.web.json" || path === "/pray-sw.js" || path === "/webber-manifest.json") {
    event.respondWith(fetch(request, { cache: "no-store" }));
    return;
  }
  const navigation = request.mode === "navigate" || path === "/" || path === "/index.html";
  const appFile = path.startsWith("/assets/") || path.startsWith("/wasm/_framework/");
  // Updates from another website: its downloaded build is served in place of this site's own (browserSource.ts).
  if (navigation || appFile || sourceState?.files.includes(path)) {
    event.respondWith(fromSource(request, path, navigation).then((response) => response
      || (navigation ? shellFirst(request) : appFile ? cacheFirst(request) : fetch(request))));
  }
});

// The other website's build in use: saved by the page in "pray-source-state", its files in state.cache. Undefined
// until read; null when this site runs its own build.
const SOURCE_STATE_CACHE = "pray-source-state";
let sourceState;
async function currentSourceState() {
  if (sourceState !== undefined) return sourceState;
  let state = null;
  try {
    if (await caches.has(SOURCE_STATE_CACHE)) {
      const saved = await (await caches.open(SOURCE_STATE_CACHE)).match(atBase("/__pray-source/state.json"));
      if (saved) state = await saved.json();
    }
    if (state && (!Array.isArray(state.files) || !(await caches.has(state.cache)))) state = null;
  } catch (_) {
    state = null;
  }
  sourceState = state;
  return state;
}

async function fromSource(request, path, navigation) {
  // ?pray-fresh: the page could not start; it is answered by this site's own server (shellFirst).
  if (new URL(request.url).searchParams.has("pray-fresh")) return undefined;
  const state = await currentSourceState();
  if (!state) return undefined;
  const cache = await caches.open(state.cache);
  if (navigation) return (await cache.match(state.entry)) || undefined;
  const saved = await cache.match(atBase(path));
  if (saved) return saved;
  if (!state.files.includes(path)) return undefined;
  try {
    const response = await fetch(state.source + path.slice(1), { mode: "cors", credentials: "omit" });
    if (!response.ok) return undefined;
    const type = response.headers.get("content-type");
    const copy = new Response(await response.arrayBuffer(), { status: 200, headers: type ? { "Content-Type": type } : {} });
    cache.put(atBase(path), copy.clone()).catch(() => {});
    return copy;
  } catch (_) {
    return undefined;
  }
}

async function shellFirst(request) {
  // ?pray-fresh: the page could not load with the saved shell (its files are gone from the server and from every
  // saved version). Answer from the server once, without saving it under this worker's version.
  const url = new URL(request.url);
  if (url.searchParams.has("pray-fresh")) {
    url.searchParams.delete("pray-fresh");
    try {
      const response = await fetch(url.href, { cache: "no-store", credentials: "same-origin" });
      if (response.ok) return response;
    } catch (_) {
      // Offline: the saved shell below is still the best answer.
    }
  }
  const cached = await findShellInVersionCaches(request, true);
  if (cached) return cached;
  try {
    const response = await fetch(request, { cache: "no-store" });
    if (response.ok) (await caches.open(CACHE_NAME)).put(request, response.clone()).catch(() => {});
    return response;
  } catch (error) {
    const cached = await findInVersionCaches(request) || await findShellInVersionCaches(request, false);
    if (cached) return cached;
    throw error;
  }
}

// Whether the shell saved by the version in use points at a script or style that neither a saved version nor the
// server has any more. Offline (the server cannot be asked) counts as not broken.
async function previousShellIsBroken() {
  if (!previousWorkerVersion || previousWorkerVersion === VERSION) return false;
  const previousCache = CACHE_PREFIX + previousWorkerVersion;
  if (!(await caches.has(previousCache))) return true;
  const cache = await caches.open(previousCache);
  const shell = await cache.match(BASE) || await cache.match(atBase("/index.html"));
  if (!shell) return true;
  const html = await shell.text();
  const files = new Set();
  for (const match of html.matchAll(/<(?:script|link)\\s[^>]*?(?:src|href)="([^"]+)"/g)) {
    const url = new URL(match[1], self.registration.scope);
    if (url.origin === self.location.origin && inSite(url.pathname).startsWith("/assets/")) files.add(url.href);
  }
  for (const file of files) {
    // The version in use looks only in its own saved files before asking the server.
    if (await cache.match(file, { ignoreVary: true })) continue;
    const response = await fetch(file, { method: "HEAD", cache: "no-store" });
    if (response.status === 404 || response.status === 410) return true;
  }
  return false;
}

async function precacheVersion() {
  const cache = await caches.open(CACHE_NAME);
  for (const path of PRECACHE_URLS) {
    const response = await fetch(atBase(path), { cache: "reload" });
    if (!response.ok) throw new Error("Precache failed: " + path + " HTTP " + response.status);
    await cache.put(new Request(atBase(path)), response.clone());
    if (path === "/index.html") await cache.put(new Request(BASE), response.clone());
  }
}

async function cacheFirst(request) {
  const current = await caches.open(CACHE_NAME);
  const cached = await current.match(request);
  if (cached) return withCacheStatus(cached, "hit");
  try {
    const response = await fetch(request);
    if (response.ok) {
      current.put(request, response.clone()).catch(() => {});
      return withCacheStatus(response, "miss");
    }
    // Gone from the server (GitHub Pages replaces the whole site on every release): an earlier saved version may have it.
    const previous = await findInVersionCaches(request);
    if (previous) return withCacheStatus(previous, "stale");
    return withCacheStatus(response, "miss");
  } catch (error) {
    const previous = await findInVersionCaches(request);
    if (previous) return withCacheStatus(previous, "stale");
    throw error;
  }
}

function withCacheStatus(response, value) {
  const headers = new Headers(response.headers);
  headers.set("X-Pray-Cache", value);
  return new Response(response.body, {
    status: response.status,
    statusText: response.statusText,
    headers
  });
}

async function findInVersionCaches(request) {
  const keys = await versionCacheKeys(true);
  for (const key of keys) {
    const match = await (await caches.open(key)).match(request, { ignoreVary: true });
    if (match) return match;
  }
  return undefined;
}

async function findShellInVersionCaches(request, preferCurrent) {
  const url = new URL(request.url);
  const path = inSite(url.pathname);
  if (request.mode !== "navigate" && path !== "/" && path !== "/index.html") return undefined;
  const keys = await versionCacheKeys(preferCurrent);
  for (const key of keys) {
    const cache = await caches.open(key);
    const match = await cache.match(BASE) || await cache.match(atBase("/index.html"));
    if (match) return match;
  }
  return undefined;
}

async function versionCacheKeys(preferCurrent) {
  const keys = (await caches.keys()).filter((key) => key.startsWith(CACHE_PREFIX));
  if (!preferCurrent) return keys.reverse();
  return [
    ...keys.filter((key) => key === CACHE_NAME),
    ...keys.filter((key) => key !== CACHE_NAME).reverse()
  ];
}
`;
  await writeFile(join(rootPath, 'pray-sw.js'), worker, 'utf8');
}
