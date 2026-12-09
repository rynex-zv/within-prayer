import { useSyncExternalStore } from "react";
import { rememberStartTheme } from "@/lib/startTheme";
import { executeCommand, nativeBackendReady, platformIntents } from "@/client/applicationClient";
import { appClient, type BootstrapResult } from "@/client/appClient";
import { readBrowserPermissionStates, watchBrowserPermissionChanges, type BrowserPermissionStates } from "@/native/webPlatformAdapter";
import bundledEnglishLabels from "../i18n/en.json";
import bundledArabicLabels from "../i18n/ar.json";
import bundledFrenchLabels from "../i18n/fr.json";
import bundledSpanishLabels from "../i18n/es.json";
import bundledTurkishLabels from "../i18n/tr.json";
import bundledIndonesianLabels from "../i18n/id.json";
import { resolveInterfaceLabels } from "@/lib/interfaceLabels";

// One language system, one source of truth: the interface owns every language and every text and ships them with
// each web update. On first launch and after every update it sends all of them to the program (app.setLabels), so
// every backend works the same; the program only keeps a few replaceable basics of its own.
export const interfaceLanguages: { code: string; name: string; direction: Direction }[] = [
  { code: "en", name: "English", direction: "ltr" },
  { code: "ar", name: "العربية", direction: "rtl" },
  { code: "fr", name: "Français", direction: "ltr" },
  { code: "tr", name: "Türkçe", direction: "ltr" },
  { code: "es", name: "Español", direction: "ltr" },
  { code: "id", name: "Bahasa Indonesia", direction: "ltr" },
];

export type Direction = "rtl" | "ltr";
export type SyncStatus = "clean" | "dirty" | "syncing" | "saved" | "error";

export type LanguageObject = {
  code: string;
  direction: Direction;
  labels: Record<string, string>;
  updatedAt: number;
};

export type FieldSync = {
  status: SyncStatus;
  updatedAt: number;
  error?: string;
};

export type AppState = {
  schemaVersion: 1;
  source: "default" | "storage";
  bootstrapStatus: "idle" | "ready" | "error";
  languageObject: LanguageObject;
  language: string;
  direction: Direction;
  themeMode: "system" | "light" | "dark";
  accentColor: string;
  textSize: number;
  onboardingCompleted: boolean;
  startupRoute: string;
  startupIntent?: string;
  languages: { code: string; name: string; direction?: Direction }[];
  settings: Record<string, unknown>;
  fieldSync: Record<string, FieldSync>;
  locationRuntime: {
    status: "idle" | "checking" | "refreshing" | "ready" | "choice-required" | "error";
    source?: "gps" | "ip" | "manual";
    error?: string;
    permissions?: BrowserPermissionStates;
  };
};

type ShellSnapshot = {
  language: string;
  isRtl: boolean;
  themeMode: "system" | "light" | "dark";
  accentColor?: string;
  textSize?: number;
  onboardingCompleted: boolean;
  /** Version of the languages the program holds; empty before the first launch, missing on older programs. */
  labelsVersion?: string;
};

type ConfirmedField<T = unknown> = {
  ok?: boolean;
  section: string;
  field: string;
  value: T;
  calculated?: Record<string, unknown>;
  error?: string;
};

type LocationSnapshot = {
  useGps?: boolean;
  latitude?: number;
  longitude?: number;
  country?: string;
  city?: string;
  locationSource?: "gps" | "ip" | "manual" | "";
};

const defaultLanguageObject: LanguageObject = {
  code: "en",
  direction: "ltr",
  labels: bundledEnglishLabels,
  updatedAt: 0,
};

const defaultState: AppState = {
  schemaVersion: 1,
  source: "default",
  bootstrapStatus: "idle",
  languageObject: defaultLanguageObject,
  language: defaultLanguageObject.code,
  direction: defaultLanguageObject.direction,
  themeMode: "system",
  accentColor: "teal",
  textSize: 100,
  onboardingCompleted: false,
  startupRoute: "/",
  startupIntent: undefined,
  languages: interfaceLanguages,
  settings: {},
  fieldSync: {},
  locationRuntime: { status: "idle" },
};

let state = defaultState;
const listeners = new Set<() => void>();
let languageTarget = state.languageObject;
let systemThemeListenerAttached = false;
let permissionWatcherAttached = false;
let lastLocationPermission: BrowserPermissionStates["location"] | undefined;

export const languageProxy = new Proxy({} as LanguageObject & Record<string, string>, {
  get(_target, prop) {
    if (prop === "code") return languageTarget.code;
    if (prop === "direction") return languageTarget.direction;
    if (prop === "labels") return languageTarget.labels;
    if (prop === "updatedAt") return languageTarget.updatedAt;
    if (typeof prop !== "string") return undefined;
    return languageTarget.labels[prop] ?? prop;
  },
});

applyDocumentState(state);

export function getAppState() {
  return state;
}

export function subscribeAppState(listener: () => void) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useAppStore<T>(selector: (state: AppState) => T): T {
  const snapshot = useSyncExternalStore(
    subscribeAppState,
    getAppState,
    getAppState,
  );
  return selector(snapshot);
}

export function getLabel(key: string) {
  return languageTarget.labels[key] ?? key;
}

export function setLanguageObject(languageObject: LanguageObject) {
  updateState({
    languageObject: normalizeLanguageObject(languageObject),
  });
}

let bootstrapPromise: Promise<void> | undefined;

export function bootstrapAppState(): Promise<void> {
  bootstrapPromise ??= performBootstrap();
  return bootstrapPromise;
}

export function retryBootstrapAppState(): Promise<void> {
  bootstrapPromise = undefined;
  updateState({ bootstrapStatus: "idle" });
  return bootstrapAppState();
}

async function performBootstrap() {
  const response = await appClient.bootstrap<BootstrapResult>({ domain: "app", projectionKey: "app.bootstrap" });
  if (!response.ok) {
    updateState({
      bootstrapStatus: "error",
      fieldSync: {
        ...state.fieldSync,
        "shell.bootstrap": { status: "error", updatedAt: Date.now(), error: response.error.message },
      },
    });
    return;
  }

  const backend = response.data.projections.shell as ShellSnapshot;
  const backendLanguage = interfaceLanguageObject(backend.language);
  // The program learns this update's languages before any page asks it for data, once per update.
  if (backend.labelsVersion !== interfaceLanguagesVersion()) {
    await sendInterfaceLanguages();
    // The snapshots that came with this bootstrap were built before the program had these texts, so any new key
    // showed raw (e.g. the Home editor's device names) until a restart. Fetch them once more, now translated.
    await appClient.bootstrap<BootstrapResult>({ domain: "app", projectionKey: "app.bootstrap" });
  }

  updateState({
    source: "storage",
    bootstrapStatus: "ready",
    languageObject: backendLanguage,
    themeMode: backend.themeMode,
    accentColor: backend.accentColor ?? state.accentColor,
    textSize: backend.textSize ?? state.textSize,
    onboardingCompleted: backend.onboardingCompleted,
    startupRoute: response.data.startup?.route ?? "/",
    startupIntent: response.data.startup?.intent,
    fieldSync: {
      ...state.fieldSync,
      "shell.bootstrap": { status: "saved", updatedAt: Date.now() },
    },
  });

  installPermissionWatcher();
  void synchronizeLocationAfterBootstrap();
}

async function synchronizeLocationAfterBootstrap(): Promise<"refreshed" | "blocked"> {
  return await refreshAutomaticLocation() ? "refreshed" : "blocked";
}

let resumePromise: Promise<void> | undefined;
export function resumeAppState(): Promise<void> {
  if (resumePromise) return resumePromise;
  resumePromise = (async () => {
    if (state.bootstrapStatus !== "ready") return;
    await synchronizeLocationAfterBootstrap();
  })().finally(() => { resumePromise = undefined; });
  return resumePromise;
}

let locationRefreshPromise: Promise<boolean> | undefined;
// Same rule as the native host (PrayerDataService.GpsRefreshInterval): an automatic refresh runs at most every
// 15 minutes. Navigating between screens used to start one each time, which got the IP service rate-limited (429).
// A failed attempt may retry after a minute; user actions (permission grant, "Use GPS") pass `force`.
const AUTOMATIC_LOCATION_REFRESH_MS = 15 * 60 * 1000;
const FAILED_LOCATION_RETRY_MS = 60 * 1000;
let lastAutomaticRefresh = { at: 0, ok: false };

/**
 * Background refresh (app start, resume, every 5 minutes). A place the user chose by hand is never replaced by
 * an automatic GPS/IP result on any platform; only an explicit "Use GPS"/"Refresh" action changes it.
 */
export function refreshAutomaticLocation(options?: { force?: boolean }): Promise<boolean> {
  if (locationRefreshPromise) return locationRefreshPromise;
  const sinceLast = Date.now() - lastAutomaticRefresh.at;
  if (!options?.force && lastAutomaticRefresh.at > 0 &&
      sinceLast < (lastAutomaticRefresh.ok ? AUTOMATIC_LOCATION_REFRESH_MS : FAILED_LOCATION_RETRY_MS)) {
    return Promise.resolve(lastAutomaticRefresh.ok);
  }
  locationRefreshPromise = (async () => {
    const current = await appClient.query<{ locationSource?: string; latitude?: number; longitude?: number }>({
      name: "settings.getSnapshot",
      payload: { section: "locations" },
      domain: "settings",
      projectionKey: "settings.locations",
      ifRevision: 0,
    });
    if (current.ok && current.data?.locationSource === "manual" && hasUsableCoordinates(current.data.latitude, current.data.longitude)) {
      updateState({ locationRuntime: { ...state.locationRuntime, status: "ready", source: "manual", error: undefined } });
      return true;
    }
    return refreshAppLocation("auto");
  })().then((ok) => {
    lastAutomaticRefresh = { at: Date.now(), ok };
    return ok;
  }).finally(() => { locationRefreshPromise = undefined; });
  return locationRefreshPromise;
}

export async function refreshAppLocation(source: "auto" | "gps" | "ip"): Promise<boolean> {
  const previousRuntime = state.locationRuntime;
  const requestedSource = source === "auto" ? state.locationRuntime.source : source;
  updateState({ locationRuntime: { ...state.locationRuntime, status: "refreshing", source: requestedSource, error: undefined } });
  const response = await platformIntents.refreshLocation({ source });
  if (!response.ok) {
    // A transient resume/GPS failure must not discard a previously confirmed
    // location and replace the whole Today page with a source chooser.
    updateState({ locationRuntime: previousRuntime.status === "ready"
      ? { ...previousRuntime, status: "ready", error: undefined }
      : { ...state.locationRuntime, status: "error", source: requestedSource, error: response.error } });
    return false;
  }
  const payload = response.data as { location?: LocationSnapshot; changed?: boolean } | undefined;
  const location = payload?.location ?? response.data as LocationSnapshot | undefined;
  if (!nativeBackendReady() && (!location?.country || !location?.city)) {
    updateState({ locationRuntime: { ...state.locationRuntime, status: "error", source: requestedSource, error: getLabel("locationAddressUnavailable") } });
    return false;
  }
  const actualSource = location?.locationSource || (location?.useGps ? "gps" : source === "ip" ? "ip" : "manual");
  updateState({ locationRuntime: { ...state.locationRuntime, status: "ready", source: actualSource, error: undefined } });
  if (payload?.changed !== false) await refreshTodayForLocation();
  return true;
}

export async function confirmAppLocation(location: Pick<LocationSnapshot, "latitude" | "longitude">): Promise<boolean> {
  if (!hasUsableCoordinates(location.latitude, location.longitude)) {
    updateState({ locationRuntime: { ...state.locationRuntime, status: "choice-required" } });
    return false;
  }
  updateState({ locationRuntime: { ...state.locationRuntime, status: "ready", error: undefined } });
  await refreshTodayForLocation();
  return true;
}

async function refreshTodayForLocation(): Promise<void> {
  const refreshed = await appClient.command({ name: "today.refresh", domain: "today", projectionKey: "today.snapshot" });
  if (!refreshed.ok) {
    if (state.locationRuntime.status !== "ready") {
      updateState({ locationRuntime: { ...state.locationRuntime, status: "error", error: refreshed.error.message } });
    }
  }
}

function installPermissionWatcher() {
  if (permissionWatcherAttached) return;
  permissionWatcherAttached = true;
  if (nativeBackendReady()) {
    // Native: the host pushes a fresh permissions snapshot on resume and after every permission request.
    // Location allowed -> GPS, not allowed -> IP, switched as soon as the state changes (same rule as the browser).
    appClient.subscribe((event) => {
      const payload = event.payload as { projectionKey?: string; data?: { items?: { id?: string; isGranted?: boolean }[] } } | undefined;
      if (payload?.projectionKey !== "settings.permissions") return;
      const location = payload.data?.items?.find((item) => item.id?.toLowerCase() === "location");
      if (!location) return;
      const current: PermissionState = location.isGranted ? "granted" : "denied";
      const previous = lastLocationPermission;
      lastLocationPermission = current;
      if (previous !== undefined && previous !== current) void refreshAutomaticLocation({ force: true });
    });
    // Baseline, so the first change after launch is already detected.
    void appClient.query<{ items?: { id?: string; isGranted?: boolean }[] }>({ name: "settings.getSnapshot", payload: { section: "permissions" }, domain: "settings", projectionKey: "settings.permissions" })
      .then((result) => {
        if (!result.ok || result.notModified || lastLocationPermission !== undefined) return;
        const location = result.data.items?.find((item) => item.id?.toLowerCase() === "location");
        if (location) lastLocationPermission = location.isGranted ? "granted" : "denied";
      });
    return;
  }
  watchBrowserPermissionChanges((permissions) => {
    const previous = lastLocationPermission;
    lastLocationPermission = permissions.location;
    updateState({ locationRuntime: { ...state.locationRuntime, permissions } });
    if (previous !== undefined && previous !== permissions.location) {
      void refreshAutomaticLocation({ force: true });
    }
  });
}

function hasUsableCoordinates(latitude?: number, longitude?: number): boolean {
  return Number.isFinite(latitude) && Number.isFinite(longitude)
    && Math.abs(latitude ?? 0) <= 90 && Math.abs(longitude ?? 0) <= 180
    && (Math.abs(latitude ?? 0) > 0.000001 || Math.abs(longitude ?? 0) > 0.000001);
}

const bundledLabelsByLanguage: Record<string, Record<string, string>> = {
  en: bundledEnglishLabels,
  ar: bundledArabicLabels,
  fr: bundledFrenchLabels,
  es: bundledSpanishLabels,
  tr: bundledTurkishLabels,
  id: bundledIndonesianLabels,
};

export async function setLanguage(code: string): Promise<boolean> {
  markField("theme.language", "dirty");
  const previous = state.languageObject;
  setLanguageObject(interfaceLanguageObject(code));
  const saved = await syncField("theme", "language", code);
  if (!saved) setLanguageObject(previous);
  return saved;
}

function interfaceLanguageObject(code: string | undefined): LanguageObject {
  const base = (code || "en").toLowerCase().split(/[-_]/)[0];
  const language = interfaceLanguages.find((item) => item.code === base) ?? interfaceLanguages[0];
  return {
    code: language.code,
    direction: language.direction,
    labels: resolveInterfaceLabels(language.code, bundledLabelsByLanguage),
    updatedAt: Date.now(),
  };
}

let languagesVersion: string | undefined;

/** A fingerprint of every shipped language; it changes whenever a text, key or language changes. */
function interfaceLanguagesVersion(): string {
  if (languagesVersion) return languagesVersion;
  const text = JSON.stringify([interfaceLanguages, interfaceLanguages.map((item) => bundledLabelsByLanguage[item.code])]);
  let hash = 0x811c9dc5;
  for (let i = 0; i < text.length; i++) {
    hash ^= text.charCodeAt(i);
    hash = Math.imul(hash, 0x01000193);
  }
  languagesVersion = `${(hash >>> 0).toString(16)}-${text.length}`;
  return languagesVersion;
}

/** Every language of this update, as app.setLabels takes it. */
export function interfaceLabelsPayload() {
  return {
    version: interfaceLanguagesVersion(),
    languages: interfaceLanguages,
    labels: Object.fromEntries(interfaceLanguages.map((item) => [item.code, bundledLabelsByLanguage[item.code]])),
  };
}

/** Sends every language of this update to the program. A program built before app.setLabels ignores it. */
async function sendInterfaceLanguages() {
  await executeCommand("app.setLabels", interfaceLabelsPayload());
}

export async function setThemeField<T>(field: "themeMode" | "accentColor" | "textSize", value: T) {
  updateState({ [field]: value } as Partial<AppState>);
  await syncField("theme", field, value);
}

export function setSettingsSection<T>(section: string, value: T) {
  updateState({
    settings: {
      ...state.settings,
      [section]: value,
    },
  });
}

export function setOnboardingCompleted(onboardingCompleted: boolean) {
  updateState({ onboardingCompleted });
}

export async function syncField<T>(section: string, field: string, value: T, retry = true) {
  const key = `${section}.${field}`;
  markField(key, "syncing");
  const response = await executeCommand<ConfirmedField<T>>("settings.update", { section, field, value });
  if (!response.ok) {
    markField(key, "error", response.error);
    return false;
  }

  if (!sameValue(response.data.value, value)) {
    if (retry) {
      return syncField(section, field, value, false);
    }

    console.error("Prayer Companion setting sync mismatch", { section, field, expected: value, actual: response.data.value });
    markField(key, "error", "confirmed value mismatch");
    return false;
  }

  markField(key, "saved");
  return true;
}

function sameValue(a: unknown, b: unknown) {
  if (Object.is(a, b)) {
    return true;
  }

  try {
    return JSON.stringify(canonicalValue(a)) === JSON.stringify(canonicalValue(b));
  } catch {
    return false;
  }
}

function canonicalValue(value: unknown): unknown {
  if (Array.isArray(value)) return value.map(canonicalValue);
  if (value && typeof value === "object") {
    return Object.fromEntries(Object.entries(value as Record<string, unknown>)
      .sort(([left], [right]) => left.localeCompare(right))
      .map(([key, item]) => [key, canonicalValue(item)]));
  }
  return value;
}

function markField(key: string, status: SyncStatus, error?: string) {
  updateState({
    fieldSync: {
      ...state.fieldSync,
      [key]: { status, updatedAt: Date.now(), error },
    },
  });
}

function updateState(patch: Partial<AppState>) {
  const nextLanguageObject = patch.languageObject ? normalizeLanguageObject(patch.languageObject) : state.languageObject;
  state = {
    ...state,
    ...patch,
    languageObject: nextLanguageObject,
    language: nextLanguageObject.code,
    direction: nextLanguageObject.direction,
  };
  languageTarget = state.languageObject;
  applyDocumentState(state);
  listeners.forEach((listener) => listener());
}

function normalizeLanguageObject(value: LanguageObject): LanguageObject {
  return { ...interfaceLanguageObject(value.code), updatedAt: value.updatedAt || Date.now() };
}

function applyDocumentState(value: AppState) {
  if (typeof document === "undefined") {
    return;
  }

  const root = document.documentElement;
  const prefersDark = typeof window !== "undefined" &&
    typeof window.matchMedia === "function" &&
    window.matchMedia("(prefers-color-scheme: dark)").matches;
  const isDark = value.themeMode === "dark" || (value.themeMode === "system" && prefersDark);
  const textScale = Math.min(1.5, Math.max(0.75, value.textSize / 100));

  root.dir = value.languageObject.direction;
  root.lang = value.languageObject.code;
  root.classList.toggle("dark", isDark);
  rememberStartTheme(isDark);
  root.style.setProperty("--app-text-scale", `${textScale}`);
  root.style.setProperty("--app-family-font-size", `${16 * textScale}px`);
  root.dataset.accent = value.accentColor;
  document.body?.style.setProperty("--app-text-scale", `${textScale}`);
  document.body?.style.setProperty("--app-family-font-size", `${16 * textScale}px`);
  document.body?.dataset && (document.body.dataset.accent = value.accentColor);

  if (!systemThemeListenerAttached && typeof window !== "undefined" && typeof window.matchMedia === "function") {
    systemThemeListenerAttached = true;
    const media = window.matchMedia("(prefers-color-scheme: dark)");
    const updateSystemTheme = () => {
      applyDocumentState(state);
    };
    if (typeof media.addEventListener === "function") {
      media.addEventListener("change", updateSystemTheme);
    } else {
      media.addListener(updateSystemTheme);
    }
  }
}
