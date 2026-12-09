// Anonymous crash and performance reports, sent only when the person turned the option on AND the API says it is ready.
// Contract: docs/api/within-prayer-reports.md. Everything here swallows its own errors: reporting must never break the
// app, and never reports itself.
import { readDiagnostic, removeDiagnostic, writeDiagnostic } from "./diagnosticsStorage";
import { browserOf, formFactorOf, hardwareProfile, minuteIso, osOf, type HardwareProfile } from "./scrub";
import type { ReportTrailEntry } from "./trail";
import type { PerformanceIssue } from "./watchdogRules";

export const REPORTS_BASE = "https://api-app.rynex.nl/api/within-prayer/reports";
export const HEALTH_PATH = "health";
export const CRASH_PATH = "crashes";
export const PERFORMANCE_PATH = "mager-preformance-bugs";

const HEALTH_OK_TTL_MS = 6 * 60 * 60 * 1000;
const HEALTH_FAIL_TTL_MS = 60 * 60 * 1000;
const HEALTH_TIMEOUT_MS = 5_000;
const SEND_TIMEOUT_MS = 8_000;
const MAX_BODY_BYTES = 24 * 1024;
const MAX_QUEUE = 5;
const MAX_PER_SESSION = 5;
const MAX_PER_DAY = 20;
const MAX_SEEN = 50;
const MAX_RETRY_AFTER_MS = 24 * 60 * 60 * 1000;

export type Availability = "unknown" | "checking" | "available" | "unavailable";
export type DiagnosticsState = { consent: boolean; availability: Availability };

export type CrashDetail = {
  source: "web" | "native";
  fatal: boolean;
  mechanism: string;
  type: string;
  message: string;
  stack: string[];
};

type Health = { at: number; ok: boolean; accepts: string[] };
type Limits = { day: string; sent: number; blockedUntil?: number; seen: Record<string, { n: number; day?: string }> };
type QueuedReport = { path: string; fingerprint: string; body: Record<string, unknown> };

let state: DiagnosticsState = { consent: readDiagnostic<boolean>("consent", false) === true, availability: "unknown" };
let accepts = new Set<string>();
let healthCheck: Promise<void> | undefined;
let flushing = false;
let flushTimer: ReturnType<typeof setTimeout> | undefined;
let sessionCount = 0;
let sessionBlocked = false;
let nativeVersion: string | null = null;
let nativeHardware: HardwareProfile | undefined;
const listeners = new Set<() => void>();

export function getDiagnosticsState(): DiagnosticsState {
  return state;
}

export function subscribeDiagnostics(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function setState(next: Partial<DiagnosticsState>): void {
  const merged = { ...state, ...next };
  if (merged.consent === state.consent && merged.availability === state.availability) return;
  state = merged;
  listeners.forEach((listener) => {
    try { listener(); } catch { /* a listener must not stop the others */ }
  });
}

/** Reporting really happens only when both are true. */
export function reportingActive(): boolean {
  return state.consent && state.availability === "available";
}

export function setConsent(on: boolean): void {
  writeDiagnostic("consent", on);
  if (!on) {
    // Off means nothing kept on the device either.
    removeDiagnostic("queue");
    removeDiagnostic("limits");
  }
  setState({ consent: on });
  if (on) void checkHealth();
}

export function setNativeVersion(version: string | null | undefined): void {
  if (typeof version === "string" && version.trim()) nativeVersion = version.trim().slice(0, 40);
}

/** Hardware from the native app (RAM, cores, processor, OS version); the browser's own numbers fill in without it. */
export function setNativeHardware(raw: unknown): void {
  if (raw && typeof raw === "object") nativeHardware = hardwareProfile(raw as Record<string, unknown>);
}

/** Asks /health, at most once per 6 h when it answered ok and once per hour otherwise. */
export function checkHealth(force = false): Promise<void> {
  if (healthCheck) return healthCheck;
  const cached = readDiagnostic<Health | null>("health", null);
  if (!force && cached && typeof cached.at === "number") {
    const age = Date.now() - cached.at;
    if (age >= 0 && age < (cached.ok ? HEALTH_OK_TTL_MS : HEALTH_FAIL_TTL_MS)) {
      applyHealth(cached);
      return Promise.resolve();
    }
  }
  setState({ availability: state.availability === "available" ? "available" : "checking" });
  healthCheck = (async () => {
    let health: Health = { at: Date.now(), ok: false, accepts: [] };
    try {
      const response = await timedFetch(`${REPORTS_BASE}/${HEALTH_PATH}`, { method: "GET", cache: "no-store" }, HEALTH_TIMEOUT_MS);
      if (response.ok) {
        const body = await response.json() as { status?: unknown; accepts?: unknown };
        const list = Array.isArray(body?.accepts) ? body.accepts.filter((item): item is string => typeof item === "string") : [CRASH_PATH, PERFORMANCE_PATH];
        health = { at: Date.now(), ok: body?.status === "ok", accepts: list };
      }
    } catch {
      // No network, no API yet, bad JSON: unavailable, and the option stays off.
    }
    writeDiagnostic("health", health);
    applyHealth(health);
  })().finally(() => { healthCheck = undefined; });
  return healthCheck;
}

function applyHealth(health: Health): void {
  accepts = new Set(health.ok ? health.accepts : []);
  setState({ availability: health.ok ? "available" : "unavailable" });
  if (health.ok) scheduleFlush();
}

export function submitCrash(crash: CrashDetail, fingerprint: string, route: string, trail: ReportTrailEntry[], occurredAt = Date.now()): void {
  submit(CRASH_PATH, "crash", fingerprint, route, trail, occurredAt, { crash });
}

export function submitPerformance(issue: PerformanceIssue, fingerprint: string, route: string, trail: ReportTrailEntry[]): void {
  submit(PERFORMANCE_PATH, "performance", fingerprint, route, trail, Date.now(), { performance: issue });
}

function submit(path: string, kind: string, fingerprint: string, route: string, trail: ReportTrailEntry[], occurredAt: number, detail: Record<string, unknown>): void {
  try {
    if (!state.consent || state.availability === "unavailable") return;
    if (state.availability === "available" && !accepts.has(path)) return;
    const limits = readLimits();
    const today = dayOf(Date.now());
    const seen = limits.seen[fingerprint] ?? { n: 0 };
    seen.n += 1;
    limits.seen[fingerprint] = seen;
    // One report per bug per day; later ones only raise its count.
    if (seen.day === today || sessionCount >= MAX_PER_SESSION || limits.sent >= MAX_PER_DAY) {
      bumpQueued(fingerprint, seen.n);
      writeLimits(limits);
      return;
    }
    seen.day = today;
    limits.sent += 1;
    sessionCount += 1;
    const body: Record<string, unknown> = {
      schema: 1,
      reportId: createId(),
      kind,
      occurredAt: minuteIso(occurredAt),
      fingerprint,
      occurrences: seen.n,
      app: appInfo(),
      device: deviceInfo(),
      route: route.slice(0, 120),
      trail,
      ...detail,
    };
    seen.n = 0;
    writeLimits(limits);
    const fitted = fitBody(body);
    if (!fitted) return;
    const queue = readQueue();
    queue.push({ path, fingerprint, body: fitted });
    writeDiagnostic("queue", queue.slice(-MAX_QUEUE));
    scheduleFlush();
  } catch {
    // never let a report break the app
  }
}

function bumpQueued(fingerprint: string, occurrences: number): void {
  const queue = readQueue();
  const waiting = queue.find((item) => item.fingerprint === fingerprint);
  if (!waiting) return;
  waiting.body.occurrences = Math.max(Number(waiting.body.occurrences) || 1, occurrences);
  writeDiagnostic("queue", queue);
}

function fitBody(body: Record<string, unknown>): Record<string, unknown> | undefined {
  const sizes = [30, 15, 5, 0];
  for (const keep of sizes) {
    const trail = Array.isArray(body.trail) ? (body.trail as unknown[]).slice(-keep) : [];
    const candidate = { ...body, trail: keep === 0 ? [] : trail };
    if (byteLength(JSON.stringify(candidate)) <= MAX_BODY_BYTES) return candidate;
  }
  const crash = body.crash as CrashDetail | undefined;
  if (crash) {
    const trimmed = { ...body, trail: [], crash: { ...crash, stack: crash.stack.slice(0, 8) } };
    if (byteLength(JSON.stringify(trimmed)) <= MAX_BODY_BYTES) return trimmed;
  }
  return undefined;
}

function scheduleFlush(): void {
  if (flushTimer !== undefined || flushing || !reportingActive()) return;
  // Sent a little later and one at a time, so a burst of errors never competes with the screen.
  flushTimer = setTimeout(() => {
    flushTimer = undefined;
    void flush();
  }, 3_000);
}

async function flush(): Promise<void> {
  if (flushing || !reportingActive() || sessionBlocked) return;
  const limits = readLimits();
  if (limits.blockedUntil && limits.blockedUntil > Date.now()) return;
  flushing = true;
  try {
    for (let guard = 0; guard < MAX_QUEUE; guard += 1) {
      const queue = readQueue();
      const next = queue[0];
      if (!next || !reportingActive()) break;
      const outcome = await send(next);
      if (outcome === "retry-later") break;
      writeDiagnostic("queue", readQueue().filter((item) => item.body.reportId !== next.body.reportId));
      if (outcome === "gone") {
        writeDiagnostic("health", { at: Date.now(), ok: false, accepts: [] } satisfies Health);
        applyHealth({ at: Date.now(), ok: false, accepts: [] });
        break;
      }
    }
  } catch {
    // ignore
  } finally {
    flushing = false;
  }
}

async function send(report: QueuedReport): Promise<"done" | "retry-later" | "gone"> {
  try {
    const response = await timedFetch(`${REPORTS_BASE}/${report.path}`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(report.body),
      keepalive: true,
    }, SEND_TIMEOUT_MS);
    if (response.ok || response.status === 400 || response.status === 413 || response.status === 422) return "done";
    if (response.status === 404 || response.status === 410) return "gone";
    if (response.status === 429) {
      sessionBlocked = true;
      const seconds = Number(response.headers.get("Retry-After"));
      if (Number.isFinite(seconds) && seconds > 0) {
        const limits = readLimits();
        limits.blockedUntil = Date.now() + Math.min(seconds * 1000, MAX_RETRY_AFTER_MS);
        writeLimits(limits);
      }
    }
    return "retry-later";
  } catch {
    return "retry-later";
  }
}

async function timedFetch(url: string, init: RequestInit, timeoutMs: number): Promise<Response> {
  const controller = typeof AbortController !== "undefined" ? new AbortController() : undefined;
  const timer = setTimeout(() => controller?.abort(), timeoutMs);
  try {
    return await fetch(url, { ...init, credentials: "omit", mode: "cors", referrerPolicy: "no-referrer", signal: controller?.signal });
  } finally {
    clearTimeout(timer);
  }
}

function readQueue(): QueuedReport[] {
  const queue = readDiagnostic<QueuedReport[]>("queue", []);
  return Array.isArray(queue) ? queue.filter((item) => item && typeof item.path === "string" && item.body) : [];
}

function readLimits(): Limits {
  const today = dayOf(Date.now());
  const stored = readDiagnostic<Limits | null>("limits", null);
  const limits: Limits = stored && typeof stored === "object" && stored.seen ? stored : { day: today, sent: 0, seen: {} };
  if (limits.day !== today) {
    limits.day = today;
    limits.sent = 0;
  }
  return limits;
}

function writeLimits(limits: Limits): void {
  const keys = Object.keys(limits.seen);
  if (keys.length > MAX_SEEN) {
    for (const key of keys.slice(0, keys.length - MAX_SEEN)) delete limits.seen[key];
  }
  writeDiagnostic("limits", limits);
}

export function webVersion(): string {
  try {
    return document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content?.slice(0, 40) || "unknown";
  } catch {
    return "unknown";
  }
}

function appInfo(): Record<string, unknown> {
  const native = typeof window !== "undefined" && Boolean(window.mauiWebber);
  const agent = typeof navigator !== "undefined" ? navigator.userAgent : "";
  const platform = !native ? "web" : /Android/i.test(agent) ? "android" : /iPhone|iPad|iPod/i.test(agent) ? "ios" : /Windows/i.test(agent) ? "windows" : "other";
  return { web: webVersion(), native: native ? nativeVersion : null, backend: native ? "maui" : "browser", platform };
}

function deviceInfo(): Record<string, unknown> {
  const agent = typeof navigator !== "undefined" ? navigator.userAgent : "";
  const width = typeof window !== "undefined" ? Math.min(window.screen?.width || window.innerWidth, window.screen?.height || window.innerHeight) : 0;
  const language = typeof document !== "undefined" ? (document.documentElement.lang || "").slice(0, 8) : "";
  const browser = typeof navigator === "undefined" ? undefined : navigator as Navigator & { deviceMemory?: number };
  const fallback = hardwareProfile({ ramGb: browser?.deviceMemory, cores: browser?.hardwareConcurrency });
  const hardware = nativeHardware ?? fallback;
  const os = hardware.osVersion ? `${osOf(agent).split(" ")[0]} ${hardware.osVersion}` : osOf(agent);
  return {
    os,
    formFactor: formFactorOf(width),
    ramGb: hardware.ramGb ?? fallback.ramGb,
    cores: hardware.cores ?? fallback.cores,
    arch: hardware.arch,
    cpu: hardware.cpu,
    // Web version only: the browser matters there; in the apps it is always the system WebView.
    ...(typeof window !== "undefined" && window.mauiWebber ? {} : { browser: browserOf(agent) }),
    language,
    online: browser ? browser.onLine : true,
  };
}

function dayOf(epochMs: number): string {
  return new Date(epochMs).toISOString().slice(0, 10);
}

function byteLength(text: string): number {
  try { return new TextEncoder().encode(text).length; } catch { return text.length * 3; }
}

function createId(): string {
  return globalThis.crypto?.randomUUID?.() ?? `${Date.now().toString(16)}-${Math.random().toString(16).slice(2)}`;
}
