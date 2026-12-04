import { resolveAppAssetUrl } from "../lib/appAssetUrl";
const DATABASE = "prayer-companion-adhan-sounds";
const STORE = "sounds";
const SCHEMA_VERSION = 1;

type StoredAdhanSound = {
  id: string;
  label: string;
  fileName: string;
  mimeType: string;
  size: number;
  createdAt: number;
  blob: Blob;
};

let activeAudio: HTMLAudioElement | undefined;

export type BrowserAdhanSoundInfo = {
  id: string;
  label: string;
};

export async function pickAndStoreBrowserAdhanSound(labels: Record<string, string>): Promise<BrowserAdhanSoundInfo | null> {
  const file = await pickAudioFile();
  if (!file) return null;

  const generatedId = globalThis.crypto?.randomUUID?.() ?? `${Date.now()}_${Math.random().toString(16).slice(2)}`;
  const id = `adhan_custom_${generatedId}`.replace(/-/g, "");
  const fallbackLabel = file.name.replace(/\.[^.]+$/, "").trim() || labels.addCustomSound || "Custom sound";
  const label = window.prompt(labels.CustomAdhanNamePrompt || labels.addCustomSound || "Name this sound", fallbackLabel)?.trim() || fallbackLabel;
  await putSound({
    id,
    label,
    fileName: file.name,
    mimeType: file.type || "audio/*",
    size: file.size,
    createdAt: Date.now(),
    blob: file,
  });
  return { id, label };
}

/** The one adhan the web app ships (precached by the service worker). Default and every fallback play it. */
export const BUNDLED_WEB_ADHAN = "adhan_builtin_03";
/** Downloaded adhans live here, outside the versioned app caches, so app updates keep them. */
const DOWNLOAD_CACHE = "pray-adhan-downloads";
/** File sizes of the built-in recordings, shown on the download buttons. */
export const BUILTIN_ADHAN_BYTES: Record<string, number> = {
  adhan_builtin_01: 7230102,
  adhan_builtin_02: 369560,
  adhan_builtin_03: 489872,
  adhan_builtin_04: 4495998,
  adhan_builtin_05: 2117341,
  adhan_builtin_06: 2378528,
  adhan_builtin_07: 6566058,
  adhan_builtin_08: 2348776,
  adhan_builtin_09: 3121511,
};

const isBuiltinAdhan = (id: string) => /^adhan_builtin_\d{2}$/.test(id);
const builtinAdhanUrl = (id: string) => resolveAppAssetUrl(`adhan/${id}.mp3`).href;

/** True for the bundled adhan and for built-in adhans the user downloaded; custom and other ids are not downloads. */
export function browserAdhanNeedsDownload(id: string): boolean {
  return isBuiltinAdhan(id) && id !== BUNDLED_WEB_ADHAN;
}

export async function downloadedBrowserAdhans(): Promise<Set<string>> {
  const result = new Set<string>();
  if (typeof caches === "undefined") return result;
  const cache = await caches.open(DOWNLOAD_CACHE);
  for (const id of Object.keys(BUILTIN_ADHAN_BYTES)) {
    if (browserAdhanNeedsDownload(id) && await cache.match(builtinAdhanUrl(id))) result.add(id);
  }
  return result;
}

export async function downloadBrowserAdhan(id: string): Promise<void> {
  if (!browserAdhanNeedsDownload(id)) return;
  const response = await fetch(builtinAdhanUrl(id), { cache: "no-store" });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  await (await caches.open(DOWNLOAD_CACHE)).put(builtinAdhanUrl(id), response);
}

export async function removeBrowserAdhanDownload(id: string): Promise<void> {
  if (typeof caches === "undefined") return;
  await (await caches.open(DOWNLOAD_CACHE)).delete(builtinAdhanUrl(id));
}

export async function playBrowserAdhanSound(id: string, volume = 100): Promise<void> {
  stopActiveBrowserAdhanSound();
  if (id === "qada_soft_knock") {
    // The qada reminder knock, the same file the native apps use.
    await playUrl(resolveAppAssetUrl(`sounds/${id}.wav`).href, volume);
    return;
  }
  if (isBuiltinAdhan(id) && (!browserAdhanNeedsDownload(id) || (await downloadedBrowserAdhans()).has(id))) {
    await playUrl(builtinAdhanUrl(id), volume);
    return;
  }
  const custom = id.startsWith("adhan_custom_") ? await getSound(id) : undefined;
  if (!custom) {
    // Default, and any adhan that is not on this device: the bundled one.
    await playUrl(builtinAdhanUrl(BUNDLED_WEB_ADHAN), volume);
    return;
  }
  await playBlob(custom.blob, volume);
}

/** Plays from Cache Storage when the file is there (offline, no range requests), else from the server. */
async function playUrl(url: string, volume: number): Promise<void> {
  const cached = typeof caches !== "undefined" ? await caches.match(url).catch(() => undefined) : undefined;
  if (cached) {
    await playBlob(await cached.blob(), volume);
    return;
  }
  const audio = new Audio(url);
  activeAudio = audio;
  audio.volume = clampVolume(volume);
  await audio.play();
}

async function playBlob(blob: Blob, volume: number): Promise<void> {
  const url = URL.createObjectURL(blob);
  const audio = new Audio(url);
  activeAudio = audio;
  audio.volume = clampVolume(volume);
  audio.onended = () => URL.revokeObjectURL(url);
  audio.onerror = () => URL.revokeObjectURL(url);
  await audio.play();
}

export async function removeBrowserAdhanSound(id: string): Promise<void> {
  const db = await openDatabase();
  await new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(STORE, "readwrite");
    transaction.objectStore(STORE).delete(id);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error);
  }).finally(() => db.close());
}

function pickAudioFile(): Promise<File | null> {
  return new Promise((resolve) => {
    const input = document.createElement("input");
    input.type = "file";
    input.accept = "audio/*,.mp3,.wav,.m4a,.aac,.ogg,.flac,.opus,.amr,.3gp,.mp4,.aiff,.aif,.caf";
    input.style.position = "fixed";
    input.style.left = "-10000px";
    input.style.top = "-10000px";
    document.body.appendChild(input);
    input.addEventListener("change", () => {
      const file = input.files?.[0] ?? null;
      input.remove();
      resolve(file);
    }, { once: true });
    input.addEventListener("cancel", () => {
      input.remove();
      resolve(null);
    }, { once: true });
    input.click();
  });
}

function putSound(sound: StoredAdhanSound): Promise<void> {
  return openDatabase().then((db) => new Promise<void>((resolve, reject) => {
    const transaction = db.transaction(STORE, "readwrite");
    transaction.objectStore(STORE).put(sound, sound.id);
    transaction.oncomplete = () => resolve();
    transaction.onerror = () => reject(transaction.error);
    transaction.onabort = () => reject(transaction.error);
  }).finally(() => db.close()));
}

function getSound(id: string): Promise<StoredAdhanSound | undefined> {
  return openDatabase().then((db) => new Promise<StoredAdhanSound | undefined>((resolve, reject) => {
    const request = db.transaction(STORE, "readonly").objectStore(STORE).get(id);
    request.onsuccess = () => resolve(request.result as StoredAdhanSound | undefined);
    request.onerror = () => reject(request.error);
  }).finally(() => db.close()));
}

function openDatabase(): Promise<IDBDatabase> {
  return new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(DATABASE, SCHEMA_VERSION);
    request.onupgradeneeded = () => {
      if (!request.result.objectStoreNames.contains(STORE)) request.result.createObjectStore(STORE);
    };
    request.onsuccess = () => resolve(request.result);
    request.onerror = () => reject(request.error);
  });
}

export function stopActiveBrowserAdhanSound(): void {
  if (activeAudio) {
    activeAudio.pause();
    activeAudio.src = "";
    activeAudio = undefined;
  }
}

function clampVolume(volume: number): number {
  return Math.max(0, Math.min(1, Number.isFinite(volume) ? volume / 100 : 1));
}
