import type { BridgeResponse } from "./mauiWebberClient";
import { prepareWebPlatformPayload, tryHandleWebPlatformCall, type BrowserCoreCall } from "./webPlatformAdapter";
import { executeWasmCore, getLastWasmCoreLoadError, preloadWasmCore } from "./wasmCoreClient";
import { coreContract } from "../generated/core-contract";
import { automationEnabled } from "../automation/config";
import { isStorePreviewLoad } from "../storePreviewPath";

const APP_DATABASE = import.meta.env.VITE_PRAY_AUTOMATION === "true" && automationEnabled()
  ? "prayer-companion-automation"
  : "prayer-companion";
// The showcase (/secret/preview) seeds demo data; it must never land in the visitor's own app storage.
const DATABASE = isStorePreviewLoad ? "prayer-companion-showcase" : APP_DATABASE;
const STORE = "repositories";
const STATE_KEY = "core-state";
const SCHEMA_VERSION = 4;
let ready: Promise<void> | undefined;
let operationQueue = Promise.resolve();
let volatileState: string | undefined;
let repositoryNeedsUpgrade = false;
let preloadedBootstrap: BridgeResponse<unknown> | undefined;
const kinds = new Map<string, string>(coreContract.rpcContracts.map((item) => [item.name, item.kind]));

export async function callBrowserBackend<T>(method: string, payload?: unknown): Promise<BridgeResponse<T> | undefined> {
  const started = performance.now();
  await (ready ??= migrateLegacyState());
  if (method === "app.bootstrap" && preloadedBootstrap) {
    const response = preloadedBootstrap as BridgeResponse<T>;
    preloadedBootstrap = undefined;
    console.info(`[pray.rpc] ${JSON.stringify({ method, backend: "browser", totalMs: Math.round((performance.now() - started) * 10) / 10, preloaded: true })}`);
    return response;
  }
  if (isPlatformOperation(method)) {
    const operationId = readOperationId(payload);
    if (!operationId) return { ok: false, error: `${method} requires an operationId.` };
    window.setTimeout(() => {
      void executeQueuedOperation<T>(method, payload, performance.now()).then(
        (response) => publishPlatformCompletion(operationId, response),
        (error) => publishPlatformFailure(operationId, error),
      );
    }, 0);
    return { ok: true, data: { accepted: true, status: "pending", operationId } as T };
  }
  return executeQueuedOperation<T>(method, payload, started);
}

async function executeQueuedOperation<T>(method: string, payload: unknown, started: number): Promise<BridgeResponse<T> | undefined> {
  // Permission dialogs, GPS acquisition, and reverse-geocoding must not hold the
  // repository lock. Only the deterministic state transition is serialized.
  const preparationState = volatileState ?? await readRecord();
  const readOnlyCoreCall: BrowserCoreCall = (innerMethod, innerPayload) =>
    executeWasmCore(preparationState, innerMethod, withPlatformContext(innerPayload));
  const preparedPayload = await prepareWebPlatformPayload(method, payload, readOnlyCoreCall);
  const operation = operationQueue.then(() => executeOperation<T>(method, preparedPayload), () => executeOperation<T>(method, preparedPayload));
  operationQueue = operation.then(() => undefined, () => undefined);
  const response = await operation;
  const totalMs = performance.now() - started;
  console.info(`[pray.rpc] ${JSON.stringify({ method, backend: "browser", totalMs: Math.round(totalMs * 10) / 10 })}`);
  if (totalMs > 300 && !isInteractiveOperation(method)) console.error(`[pray.rpc] budget_exceeded method=${method} totalMs=${totalMs.toFixed(1)} budgetMs=300`);
  return response;
}

/**
 * The browser's program keeps the interface texts in memory only (there is no file to keep them in), so it starts
 * every page load without them. Give them before the bootstrap is built, or its snapshots carry raw keys
 * (e.g. the Home editor's "homeDevice_phone").
 */
export async function preloadBrowserBackend(labels: unknown, prepare?: () => Promise<void>): Promise<void> {
  await Promise.all([ready ??= migrateLegacyState(), preloadWasmCore()]);
  await executeOperation("app.setLabels", labels);
  await prepare?.();
  preloadedBootstrap ??= await executeOperation("app.bootstrap", {});
}

export { getLastWasmCoreLoadError };

/** Forces the next operation to re-read the committed repository (another tab may have written it). */
export function invalidateBrowserStateCache(): void {
  // A change of this tab that is still being written is merged by the compare-and-swap replay instead.
  if (pendingState === undefined && !persistRunning) volatileState = undefined;
}

async function executeOperation<T>(method: string, payload?: unknown): Promise<BridgeResponse<T> | undefined> {
  let state = volatileState ?? await readRecord();
  const events: unknown[] = [];
  const operations: PendingOperation[] = [];
  let stateChanged = false;

  // Every Core call that changes the state is recorded with its exact payload, including the inner calls of
  // platform operations (location, permissions), so any write can be replayed on another tab's committed state.
  const coreCall: BrowserCoreCall = async <TResult>(innerMethod: string, innerPayload?: unknown) => {
    const contextual = withPlatformContext(innerPayload);
    const response = await executeWasmCore<TResult>(state, innerMethod, contextual);
    if (response?.ok && response.state) {
      if (response.state !== state) {
        stateChanged = true;
        operations.push({ method: innerMethod, payload: contextual });
      }
      state = response.state;
      if (response.events) events.push(...response.events);
    }
    return response;
  };

  const platform = await tryHandleWebPlatformCall<T>(method, payload, coreCall);
  const response = platform ?? await coreCall<T>(method, payload);
  if (!response) return undefined;

  if (response.ok && state && (stateChanged || isMutation(method) || repositoryNeedsUpgrade)) {
    // Write-behind: the new state is the live state at once and the caller gets its answer now (a tap used to
    // wait 12-50 ms for IndexedDB). The write follows immediately in the background, coalesced, in order.
    volatileState = state;
    schedulePersist(state, operations);
  }
  return response.ok && events.length > 0 ? { ...response, events } : response;
}

type PendingOperation = { method: string; payload: unknown };
let persistedState: string | null | undefined; // last state known to be in IndexedDB (undefined: not read yet)
let pendingState: string | undefined;
let pendingOperations: PendingOperation[] = [];
/** Operations of the batch being written; they stay replayable until the write commits. */
let inflightOperations: PendingOperation[] = [];
let persistRunning: Promise<void> | undefined;

/**
 * Crash journal, one per page load: the committed state this tab built on (`base`), every operation not yet in
 * IndexedDB, and the resulting state. Startup applies the journals of tabs that are gone: the state when nothing
 * changed since `base`, otherwise the operations replayed on what is stored. It is never written blindly, so a
 * stale journal can no longer overwrite newer data (it used to replace the whole repository on the next load).
 */
type Journal = { base: string | null; operations: PendingOperation[]; state: string; updatedAt: number };
const JOURNAL_PREFIX = `${DATABASE}:journal:`;
const LEGACY_JOURNAL_KEY = `${DATABASE}:pending-state`;
const TAB_ID = typeof crypto !== "undefined" && "randomUUID" in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random().toString(36).slice(2)}`;
const JOURNAL_KEY = `${JOURNAL_PREFIX}${TAB_ID}`;
const TAB_LOCK_PREFIX = "prayer-companion:tab:";
const STALE_JOURNAL_MS = 60_000;

function writeJournal(): void {
  const operations = [...inflightOperations, ...pendingOperations];
  const state = pendingState ?? volatileState;
  try {
    if (!operations.length || state === undefined || persistedState === undefined) {
      localStorage.removeItem(JOURNAL_KEY);
      return;
    }
    const journal: Journal = { base: persistedState, operations, state, updatedAt: Date.now() };
    localStorage.setItem(JOURNAL_KEY, JSON.stringify(journal));
  } catch { /* quota/private mode: the IndexedDB write still follows */ }
}

/**
 * Queues `state` for IndexedDB. Several quick mutations become one write (only the newest state is stored).
 * Every write is a compare-and-swap against the last persisted state. On a conflict (another tab wrote) all of
 * this tab's uncommitted operations are replayed on the committed state, so neither tab's changes are lost.
 */
function schedulePersist(state: string, operations: PendingOperation[]): void {
  pendingState = state;
  pendingOperations.push(...operations);
  // Durable before the answer: survives an immediate reload, tab close or crash while IndexedDB is writing.
  writeJournal();
  persistRunning ??= (async () => {
    try {
      while (pendingState !== undefined) {
        const value = pendingState;
        inflightOperations = [...inflightOperations, ...pendingOperations];
        pendingOperations = [];
        pendingState = undefined;
        if (persistedState === undefined) persistedState = (await readStoredRecord()) ?? null;
        const committed = await writeRecord(value, { expected: persistedState });
        if (committed) {
          persistedState = value;
          inflightOperations = [];
          repositoryNeedsUpgrade = false;
          writeJournal();
          continue;
        }
        console.warn(`[pray.storage] conflict; replaying ${inflightOperations.length + pendingOperations.length} operation(s) on the committed state`);
        await replayOnCommittedState();
      }
    } catch (error) {
      console.error("[pray.storage] persist failed", error);
      window.dispatchEvent(new CustomEvent("pray:repository-persist-failed", { detail: String(error) }));
    } finally {
      persistRunning = undefined;
      if (pendingState !== undefined) schedulePersist(pendingState, []);
    }
  })();
}

/**
 * Rebuilds this tab's state as "committed state + every operation of this tab not yet committed". Runs in the
 * operation queue, so no new operation can read the old state while the replay is in progress.
 */
function replayOnCommittedState(): Promise<void> {
  const run = operationQueue.then(async () => {
    const committed = (await readStoredRecord()) ?? null;
    const operations = [...inflightOperations, ...pendingOperations];
    let replayed = committed ?? undefined;
    const kept: PendingOperation[] = [];
    for (const item of operations) {
      const result = await executeWasmCore(replayed, item.method, item.payload);
      if (result?.ok && result.state) {
        if (result.state !== replayed) kept.push(item);
        replayed = result.state;
      }
    }
    persistedState = committed;
    inflightOperations = [];
    pendingOperations = kept;
    volatileState = replayed;
    pendingState = kept.length && replayed !== undefined ? replayed : undefined;
    writeJournal();
    window.dispatchEvent(new CustomEvent("pray:repository-replayed"));
  });
  operationQueue = run.then(() => undefined, () => undefined);
  return run;
}

/** Holds this page's tab lock for its lifetime, so other pages know its journal is still live. */
function holdTabLock(): void {
  try {
    void navigator.locks?.request(`${TAB_LOCK_PREFIX}${TAB_ID}`, () => new Promise<void>(() => undefined));
  } catch { /* no Web Locks: journals fall back to their age */ }
}

async function liveTabIds(): Promise<Set<string> | undefined> {
  try {
    const snapshot = await navigator.locks?.query();
    if (!snapshot) return undefined;
    return new Set((snapshot.held ?? []).map((lock) => lock.name ?? "").filter((name) => name.startsWith(TAB_LOCK_PREFIX)).map((name) => name.slice(TAB_LOCK_PREFIX.length)));
  } catch {
    return undefined;
  }
}

/** Resolves once every queued state is in IndexedDB (used before the page is hidden or closed). */
export function flushBrowserPersistence(): Promise<void> {
  return persistRunning ?? Promise.resolve();
}

if (typeof window !== "undefined") {
  const flush = () => { void flushBrowserPersistence(); };
  window.addEventListener("pagehide", flush);
  document.addEventListener("visibilitychange", () => { if (document.visibilityState === "hidden") flush(); });
}

/** Applies the journals of closed or crashed pages (never a live tab's), then reads the committed state. */
async function applyPendingJournals(): Promise<void> {
  const live = await liveTabIds();
  holdTabLock();
  const legacy = localStorage.getItem(LEGACY_JOURNAL_KEY);
  if (legacy !== null) {
    // The old journal had no base, so it cannot be merged safely; it only restores a repository that is empty.
    if ((await readStoredRecord()) === undefined) await writeRecord(legacy, { expected: null });
    localStorage.removeItem(LEGACY_JOURNAL_KEY);
  }
  for (let index = localStorage.length - 1; index >= 0; index--) {
    const key = localStorage.key(index);
    if (!key?.startsWith(JOURNAL_PREFIX) || key === JOURNAL_KEY) continue;
    let journal: Journal;
    try {
      journal = JSON.parse(localStorage.getItem(key) ?? "") as Journal;
    } catch {
      localStorage.removeItem(key);
      continue;
    }
    const owner = key.slice(JOURNAL_PREFIX.length);
    const ownerAlive = live ? live.has(owner) : Date.now() - (journal.updatedAt ?? 0) < STALE_JOURNAL_MS;
    if (ownerAlive) continue;
    for (let attempt = 0; attempt < 3; attempt++) {
      const stored = (await readStoredRecord()) ?? null;
      let next: string | undefined = journal.base === stored ? journal.state : stored ?? undefined;
      if (journal.base !== stored) {
        for (const item of journal.operations ?? []) {
          const result = await executeWasmCore(next, item.method, item.payload);
          if (result?.ok && result.state) next = result.state;
        }
      }
      if (next === undefined || next === stored || await writeRecord(next, { expected: stored })) break;
    }
    localStorage.removeItem(key);
    console.info(`[pray.storage] recovered journal operations=${journal.operations?.length ?? 0}`);
  }
}

async function migrateLegacyState(): Promise<void> {
  await applyPendingJournals();
  const existing = await readRecord();
  persistedState = (await readStoredRecord()) ?? null;
  console.info(`[pray.storage] hydrate source=${existing ? "indexeddb" : "empty"}`);
  if (existing) {
    retireLegacyKeys();
    return;
  }

  let state = localStorage.getItem("pray.web.core.state") ?? undefined;
  const legacyAppState = localStorage.getItem("prayer-companion:app-state:v1");
  try {
    if (legacyAppState) {
      const legacy = JSON.parse(legacyAppState) as {
        language?: string;
        themeMode?: string;
        accentColor?: string;
        textSize?: number;
        onboardingCompleted?: boolean;
      };
      const apply = async (method: string, payload: unknown) => {
        const response = await executeWasmCore(state, method, payload);
        if (response?.ok && response.state) state = response.state;
      };
      if (legacy.language) await apply("app.setLanguage", { language: legacy.language });
      if (legacy.themeMode) await apply("app.setTheme", { theme: legacy.themeMode });
      if (legacy.accentColor !== undefined) await apply("settings.update", { section: "theme", field: "accentColor", value: legacy.accentColor });
      if (legacy.textSize !== undefined) await apply("settings.update", { section: "theme", field: "textSize", value: legacy.textSize });
      if (legacy.onboardingCompleted) await apply("onboarding.complete", {});
    } else if (state) {
      const normalized = await executeWasmCore(state, "app.getShellSnapshot", {});
      if (normalized?.ok && normalized.state) state = normalized.state;
    }
    if (state) await writeRecord(state);
  } finally {
    retireLegacyKeys();
  }
}

function retireLegacyKeys(): void {
  localStorage.removeItem("pray.web.core.state");
  localStorage.removeItem("prayer-companion:app-state:v1");
}

function isMutation(method: string): boolean {
  const kind = kinds.get(method);
  return kind === "command" || kind === "compatibilityAdapter";
}

function isPlatformOperation(method: string): boolean {
  return kinds.get(method) === "platformOperation";
}

function readOperationId(payload: unknown): string | undefined {
  if (!payload || typeof payload !== "object" || Array.isArray(payload)) return undefined;
  const value = (payload as { operationId?: unknown }).operationId;
  return typeof value === "string" && value.length > 0 ? value : undefined;
}

function publishPlatformCompletion<T>(operationId: string, response: BridgeResponse<T> | undefined): void {
  if (!response) {
    publishPlatformFailure(operationId, new Error("Platform operation returned no result."));
    return;
  }
  if (response.ok) {
    for (const event of response.events ?? []) {
      window.dispatchEvent(new CustomEvent("mauiwebber:app-event", { detail: event }));
    }
  }
  const detail = response.ok
    ? { type: "platform.operation.completed", payload: { operationId, data: response.data } }
    : { type: "platform.operation.failed", payload: { operationId, error: response.error } };
  window.dispatchEvent(new CustomEvent("mauiwebber:app-event", { detail }));
}

function publishPlatformFailure(operationId: string, error: unknown): void {
  window.dispatchEvent(new CustomEvent("mauiwebber:app-event", {
    detail: {
      type: "platform.operation.failed",
      payload: { operationId, error: error instanceof Error ? error.message : String(error) },
    },
  }));
}

function isInteractiveOperation(method: string): boolean {
  return /^(permissions\.|location\.|adhan\.sound\.|external\.|mauiWebber\.(pullRemote|clearSiteData))/.test(method);
}

let database: Promise<IDBDatabase> | undefined;

/** One connection for the page's lifetime (opening one per call cost several ms per tap). */
function openDatabase(): Promise<IDBDatabase> {
  database ??= new Promise<IDBDatabase>((resolve, reject) => {
    const request = indexedDB.open(DATABASE, 1);
    request.onupgradeneeded = () => {
      if (!request.result.objectStoreNames.contains(STORE)) request.result.createObjectStore(STORE);
    };
    request.onsuccess = () => {
      const db = request.result;
      db.onclose = () => { database = undefined; };
      db.onversionchange = () => { db.close(); database = undefined; };
      resolve(db);
    };
    request.onerror = () => { database = undefined; reject(request.error); };
  });
  return database;
}

/** The record exactly as stored (for compare-and-swap), without touching the live state. */
async function readStoredRecord(): Promise<string | undefined> {
  const db = await openDatabase();
  return new Promise<string | undefined>((resolve, reject) => {
    const request = db.transaction(STORE, "readonly").objectStore(STORE).get(STATE_KEY);
    request.onsuccess = () => {
      const value = request.result as string | { data?: string } | undefined;
      resolve(typeof value === "string" ? value : typeof value?.data === "string" ? value.data : undefined);
    };
    request.onerror = () => reject(request.error);
  });
}

class RepositorySchemaError extends Error {}

async function readRecord(): Promise<string | undefined> {
  try {
    const db = await openDatabase();
    return await new Promise<string | undefined>((resolve, reject) => {
      const request = db.transaction(STORE, "readonly").objectStore(STORE).get(STATE_KEY);
      request.onsuccess = () => {
        const value = request.result as string | { schemaVersion?: number; data?: string } | undefined;
        if (typeof value === "string") {
          repositoryNeedsUpgrade = true;
          volatileState = value;
          resolve(value);
        } else if (typeof value?.data === "string" && (value.schemaVersion ?? 1) <= SCHEMA_VERSION) {
          repositoryNeedsUpgrade ||= value.schemaVersion !== SCHEMA_VERSION;
          volatileState = value.data;
          resolve(value.data);
        } else if ((value?.schemaVersion ?? 0) > SCHEMA_VERSION) {
          reject(new RepositorySchemaError(`Browser repository schema ${value?.schemaVersion} is newer than supported schema ${SCHEMA_VERSION}.`));
        } else {
          resolve(undefined);
        }
      };
      request.onerror = () => reject(request.error);
    });
  } catch (error) {
    throw new Error("Browser repository could not be read; refusing volatile-storage fallback.", { cause: error });
  }
}

/**
 * Persists `value`. With `check`, the write happens only if the stored state is still `check.expected` (null: no
 * record yet), inside the same readwrite transaction; otherwise nothing is written, the cache takes the committed
 * state and `false` is returned.
 */
async function writeRecord(value: string, check?: { expected: string | null }): Promise<boolean> {
  try {
    const db = await openDatabase();
    const committed = await new Promise<boolean>((resolve, reject) => {
      const transaction = db.transaction(STORE, "readwrite");
      const store = transaction.objectStore(STORE);
      let written = true;
      const put = () => store.put({ schemaVersion: SCHEMA_VERSION, data: value }, STATE_KEY);
      if (check) {
        const current = store.get(STATE_KEY);
        current.onsuccess = () => {
          const record = current.result as string | { data?: string } | undefined;
          const stored = typeof record === "string" ? record : typeof record?.data === "string" ? record.data : null;
          if (stored === check.expected) {
            put();
          } else {
            written = false;
          }
        };
      } else {
        put();
      }
      transaction.oncomplete = () => resolve(written);
      transaction.onerror = () => reject(transaction.error);
      transaction.onabort = () => reject(transaction.error);
    });
    return committed;
  } catch (error) {
    throw new Error("Browser repository could not persist; refusing to report a successful mutation.", { cause: error });
  }
}

function withPlatformContext(payload: unknown): Record<string, unknown> {
  const body = payload && typeof payload === "object" && !Array.isArray(payload)
    ? payload as Record<string, unknown>
    : {};
  const timeZoneId = Intl.DateTimeFormat().resolvedOptions().timeZone;
  if (!timeZoneId) throw new Error("Browser time zone is unavailable; prayer calculation cannot continue safely.");
  // `language` is only used by Core when the user has not chosen one ("auto"), mirroring the native device language.
  return { ...body, _platform: { timeZoneId, language: navigator.language } };
}
