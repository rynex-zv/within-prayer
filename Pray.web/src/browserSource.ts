import { siteBase, sitePath } from "./siteBase";
import { isUpdateOver } from "./native/versionParts";

/**
 * Updates from another website in a browser ("Website updates from" in About → Advanced).
 *
 * A browser keeps a site's settings and records (localStorage, IndexedDB) per address, so opening the other website
 * would start from nothing. Instead this site keeps its own address and its service worker runs the other site's
 * build: the files of that site's webber-manifest.json are downloaded here (checked against their sha256), saved in a
 * "pray-source-build-<version>" cache, and served in place of this site's own files. Its updates come from that
 * site's manifest. Choosing this site again goes back to its own version, with every setting and record kept.
 *
 * Only a choice made in a browser counts (localStorage "pray.web.updateSource"); the apps keep their own setting.
 */

const SOURCE_KEY = "pray.web.updateSource";
export const SOURCE_STATE_CACHE = "pray-source-state";
export const SOURCE_BUILD_PREFIX = "pray-source-build-";
const STATE_PATH = "__pray-source/state.json";
const ENTRY_PATH = "__pray-source/entry.html";

export type SourceFile = { path: string; sha256: string };
export type SourceRelease = {
  /** The other site, ending in "/". */
  source: string;
  /** The version people see and compare: releaseVersion, else displayVersion, else version. */
  version: string;
  entry: string;
  files: SourceFile[];
};
/** What the service worker serves: saved in SOURCE_STATE_CACHE, read by pray-sw.js. */
export type SourceState = {
  source: string;
  version: string;
  cache: string;
  entry: string;
  files: string[];
};

/** This website's own address, ending in "/". */
export function ownSiteUrl(): string {
  return `${location.origin}${siteBase}`;
}

/** A website address as saved and compared: https (http only for a site that is itself http), ending in "/". */
export function normalizeSourceUrl(value: string): string | null {
  let url: URL;
  try { url = new URL(value.trim()); }
  catch { return null; }
  if (url.protocol !== "https:" && !(url.protocol === "http:" && location.protocol === "http:")) return null;
  url.search = "";
  url.hash = "";
  url.username = "";
  url.password = "";
  url.pathname = url.pathname.replace(/\/(?:index\.html|app\.html|webber-manifest\.json)$/i, "/");
  if (!url.pathname.endsWith("/")) url.pathname += "/";
  return url.href;
}

/** The website chosen for updates, or "" for this website itself. */
export function chosenSource(): string {
  let saved = "";
  try { saved = localStorage.getItem(SOURCE_KEY) ?? ""; }
  catch { return ""; }
  const source = normalizeSourceUrl(saved);
  return source && source !== ownSiteUrl() ? source : "";
}

/** Saves the chosen website; this website's own address (or nothing) means its own updates. Null when invalid. */
export function saveChosenSource(value: string): string | null {
  const source = value.trim() ? normalizeSourceUrl(value) : ownSiteUrl();
  if (!source) return null;
  try {
    if (source === ownSiteUrl()) localStorage.removeItem(SOURCE_KEY);
    else localStorage.setItem(SOURCE_KEY, source);
  } catch { return null; }
  return source;
}

/** The version of the page running now (both this site's builds and other sites' builds carry it). */
export function runningVersion(): string {
  return document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content?.trim() ?? "";
}

/** The other website whose build is running now (the service worker marks its page), or "" for this site's own. */
export function runningSource(): string {
  return document.querySelector<HTMLMetaElement>('meta[name="pray-web-source"]')?.content?.trim() ?? "";
}

/** `latest` replaces `running`: the update rule of every updater (a switch between sources, else only newer). */
export function isSourceUpdate(latest: string, running: string): boolean {
  if (!latest || latest === running) return false;
  return isUpdateOver(latest, running) ?? true;
}

export async function fetchSourceRelease(source: string): Promise<SourceRelease> {
  const response = await fetch(`${source}webber-manifest.json?check=${Date.now()}`, { cache: "no-store", mode: "cors", credentials: "omit" });
  if (!response.ok) throw new Error(`${source}webber-manifest.json: HTTP ${response.status}`);
  const value = await response.json() as Record<string, unknown>;
  const text = (key: string) => typeof value[key] === "string" ? (value[key] as string).trim() : "";
  const version = text("releaseVersion") || text("displayVersion") || text("version");
  const entry = text("entry") || "index.html";
  const files = Array.isArray(value.files)
    ? (value.files as Array<Record<string, unknown>>)
      .filter((file) => typeof file?.path === "string" && typeof file?.sha256 === "string")
      .map((file) => ({ path: String(file.path).replace(/^\/+/, ""), sha256: String(file.sha256).toLowerCase() }))
      .filter((file) => file.path && !file.path.split("/").includes(".."))
    : [];
  if (!version || !files.some((file) => file.path === entry)) throw new Error(`${source}webber-manifest.json is not a website build`);
  return { source, version, entry, files };
}

export function sourceBuildCacheName(release: SourceRelease): string {
  return SOURCE_BUILD_PREFIX + encodeURIComponent(`${release.source}|${release.version}`);
}

/**
 * Downloads every file of the other site's build into its own cache and checks each one. Files already saved there
 * (an earlier try that stopped half way) are kept. Throws when a file cannot be downloaded or does not match.
 */
export async function downloadSourceRelease(release: SourceRelease, onProgress?: (done: number, total: number) => void): Promise<string> {
  const name = sourceBuildCacheName(release);
  const cache = await caches.open(name);
  let done = 0;
  const queue = [...release.files];
  const worker = async () => {
    for (let file = queue.shift(); file; file = queue.shift()) {
      const key = sitePath(file.path);
      if (!(await cache.match(key))) {
        const response = await fetch(release.source + file.path, { cache: "no-store", mode: "cors", credentials: "omit" });
        if (!response.ok) throw new Error(`${file.path}: HTTP ${response.status}`);
        const bytes = await response.arrayBuffer();
        if (await sha256(bytes) !== file.sha256) throw new Error(`${file.path}: the download does not match the release`);
        // A response made here has no address of its own, so the page resolves its imports from this site.
        const type = response.headers.get("content-type");
        await cache.put(key, new Response(bytes, { status: 200, headers: type ? { "Content-Type": type } : {} }));
      }
      onProgress?.(++done, release.files.length);
    }
  };
  await Promise.all(Array.from({ length: 6 }, worker));

  // The build's start page, made to load its files from this site: root links ("/assets/x.js") are moved into this
  // site's folder, and the page is marked with the site it came from.
  const entry = await cache.match(sitePath(release.entry));
  if (!entry) throw new Error(`${release.entry} is missing`);
  let html = await entry.text();
  if (siteBase !== "/") html = html.replace(/((?:src|href)=["'])\/(?!\/)/g, `$1${siteBase}`);
  html = html.replace(/\s*<meta name="pray-web-source"[^>]*>/g, "")
    .replace("</head>", `  <meta name="pray-web-source" content="${escapeAttribute(release.source)}" />\n  </head>`);
  await cache.put(sitePath(ENTRY_PATH), new Response(html, { headers: { "Content-Type": "text/html; charset=utf-8" } }));
  return name;
}

/** Makes the downloaded build the one this site runs, and removes other downloaded builds. */
export async function useSourceRelease(release: SourceRelease, cacheName: string): Promise<void> {
  const state: SourceState = {
    source: release.source,
    version: release.version,
    cache: cacheName,
    entry: sitePath(ENTRY_PATH),
    files: release.files.map((file) => `/${file.path}`),
  };
  const stateCache = await caches.open(SOURCE_STATE_CACHE);
  await stateCache.put(sitePath(STATE_PATH), new Response(JSON.stringify(state), { headers: { "Content-Type": "application/json" } }));
  await tellWorker();
  await removeSourceBuilds(cacheName);
}

/** Goes back to this site's own build. Only downloaded app files are removed: settings and records are kept. */
export async function stopUsingSourceRelease(): Promise<void> {
  await caches.delete(SOURCE_STATE_CACHE);
  await tellWorker();
  await removeSourceBuilds("");
}

async function removeSourceBuilds(keep: string): Promise<void> {
  const keys = await caches.keys();
  await Promise.all(keys.filter((key) => key.startsWith(SOURCE_BUILD_PREFIX) && key !== keep).map((key) => caches.delete(key)));
}

/** Whether the service worker in control serves other sites' builds (one from before this feature does not). */
export function workerServesSources(timeoutMs = 3000): Promise<boolean> {
  return askWorker({ type: "PRAY_SOURCE_PING" }, timeoutMs);
}

async function tellWorker(): Promise<void> {
  await askWorker({ type: "PRAY_SOURCE_CHANGED" }, 3000);
}

function askWorker(message: Record<string, unknown>, timeoutMs: number): Promise<boolean> {
  const worker = navigator.serviceWorker?.controller;
  if (!worker) return Promise.resolve(false);
  return new Promise((resolve) => {
    const channel = new MessageChannel();
    const timer = window.setTimeout(() => resolve(false), timeoutMs);
    channel.port1.onmessage = () => {
      window.clearTimeout(timer);
      resolve(true);
    };
    worker.postMessage(message, [channel.port2]);
  });
}

async function sha256(bytes: ArrayBuffer): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", bytes);
  return Array.from(new Uint8Array(digest), (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function escapeAttribute(value: string): string {
  return value.replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/</g, "&lt;");
}
