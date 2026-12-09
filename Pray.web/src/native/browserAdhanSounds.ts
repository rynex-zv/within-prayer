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
/**
 * Bumped by every play and stop. Loading a sound takes time (file lookup, cache read); a play whose generation is
 * no longer current when its file is ready never starts, so one page never plays two sounds at once.
 */
let playGeneration = 0;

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
export const BUNDLED_WEB_ADHAN = "adhan_builtin_01";
/** Downloaded adhans live here, outside the versioned app caches, so app updates keep them. */
const DOWNLOAD_CACHE = "pray-adhan-downloads";
/** File and size of each built-in recording (the same as Core's SharedBuiltinCatalog; checked by a test). */
export const BUILTIN_ADHAN_FILES: Record<string, { file: string; bytes: number }> = {
  adhan_builtin_01: { file: "adhan_builtin_01.m4a", bytes: 2921874 },
  adhan_builtin_02: { file: "adhan_builtin_02.mp3", bytes: 369560 },
  adhan_builtin_03: { file: "adhan_builtin_03.mp3", bytes: 489872 },
  adhan_builtin_04: { file: "adhan_builtin_04.m4a", bytes: 2278219 },
  adhan_builtin_05: { file: "adhan_builtin_05.mp3", bytes: 2117341 },
  adhan_builtin_06: { file: "adhan_builtin_06.mp3", bytes: 2378528 },
  adhan_builtin_07: { file: "adhan_builtin_07.m4a", bytes: 2653773 },
  adhan_builtin_08: { file: "adhan_builtin_08.mp3", bytes: 2348776 },
  adhan_builtin_09: { file: "adhan_builtin_09.m4a", bytes: 2104451 },
};
export const builtinAdhanBytes = (id: string) => BUILTIN_ADHAN_FILES[id]?.bytes ?? 0;

const isBuiltinAdhan = (id: string) => id in BUILTIN_ADHAN_FILES;
const builtinAdhanUrl = (id: string) => resolveAppAssetUrl(`adhan/${BUILTIN_ADHAN_FILES[id]?.file ?? `${id}.mp3`}`).href;
// Earlier versions stored every recording as adhan/<id>.mp3; those copies are replaced by the files above.
const legacyAdhanUrl = (id: string) => resolveAppAssetUrl(`adhan/${id}.mp3`).href;

/** True for the bundled adhan and for built-in adhans the user downloaded; custom and other ids are not downloads. */
export function browserAdhanNeedsDownload(id: string): boolean {
  return isBuiltinAdhan(id) && id !== BUNDLED_WEB_ADHAN;
}

export async function downloadedBrowserAdhans(): Promise<Set<string>> {
  const result = new Set<string>();
  if (typeof caches === "undefined") return result;
  const cache = await caches.open(DOWNLOAD_CACHE);
  for (const id of Object.keys(BUILTIN_ADHAN_FILES)) {
    if (legacyAdhanUrl(id) !== builtinAdhanUrl(id)) await cache.delete(legacyAdhanUrl(id));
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
  const generation = playGeneration;
  if (id === "qada_soft_knock") {
    // The qada reminder knock, the same file the native apps use.
    await playUrl(resolveAppAssetUrl(`sounds/${id}.wav`).href, volume, generation);
    return;
  }
  if (isBuiltinAdhan(id) && (!browserAdhanNeedsDownload(id) || (await downloadedBrowserAdhans()).has(id))) {
    await playUrl(builtinAdhanUrl(id), volume, generation);
    return;
  }
  const custom = id.startsWith("adhan_custom_") ? await getSound(id) : undefined;
  if (!custom) {
    // Default, and any adhan that is not on this device: the bundled one.
    await playUrl(builtinAdhanUrl(BUNDLED_WEB_ADHAN), volume, generation);
    return;
  }
  await playBlob(custom.blob, volume, generation);
}

/** Plays from Cache Storage when the file is there (offline, no range requests), else from the server. */
async function playUrl(url: string, volume: number, generation: number): Promise<void> {
  const cached = typeof caches !== "undefined" ? await caches.match(url).catch(() => undefined) : undefined;
  if (cached) {
    await playBlob(await cached.blob(), volume, generation);
    return;
  }
  if (generation !== playGeneration) return; // stopped, or another sound started meanwhile
  const audio = new Audio(url);
  activeAudio = audio;
  audio.volume = clampVolume(volume);
  await audio.play();
}

async function playBlob(blob: Blob, volume: number, generation: number): Promise<void> {
  if (generation !== playGeneration) return; // stopped, or another sound started meanwhile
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
    // Every audio type; the extensions (Core's AudioFileTypeDetector.PickerExtensions) cover browsers that ignore audio/*.
    input.accept = "audio/*,.mp3,.m4a,.aac,.wav,.wave,.ogg,.oga,.opus,.flac,.wma,.amr,.awb,.3gp,.3g2,.mp4,.m4b,.m4r,.aiff,.aif,.aifc,.caf,.alac,.webm,.weba,.mka,.mp2,.mpga,.ac3,.ec3,.mid,.midi,.au,.snd";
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
  playGeneration += 1;
  if (activeAudio) {
    activeAudio.pause();
    activeAudio.src = "";
    activeAudio = undefined;
  }
}

function clampVolume(volume: number): number {
  return Math.max(0, Math.min(1, Number.isFinite(volume) ? volume / 100 : 1));
}
