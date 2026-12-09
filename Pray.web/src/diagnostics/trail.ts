// Steps to reproduce: the last 30 things the person did (pages, control names, program calls). Fixed-size ring,
// written to storage at most every 5 s and when the app goes to the background, so a native crash still has it.
import { readDiagnostic, removeDiagnostic, writeDiagnostic } from "./diagnosticsStorage";
import { scrubName } from "./scrub";

export type TrailEntry = { at: number; type: "route" | "tap" | "call" | "app"; name: string; ok?: boolean; ms?: number; n?: number };
export type ReportTrailEntry = Omit<TrailEntry, "at"> & { t: number };

const MAX_ENTRIES = 30;
const SAVE_DELAY_MS = 5_000;
const STORAGE_KEY = "trail";

let entries: TrailEntry[] = [];
let previousSession: TrailEntry[] = [];
let saveTimer: ReturnType<typeof setTimeout> | undefined;

/** Called once when reporting starts: keeps the last session's trail for a native crash that ended it. */
export function loadTrail(): void {
  const saved = readDiagnostic<TrailEntry[]>(STORAGE_KEY, []);
  previousSession = Array.isArray(saved) ? saved.slice(-MAX_ENTRIES) : [];
  entries = [];
}

export function addTrail(type: TrailEntry["type"], rawName: string, extra?: { ok?: boolean; ms?: number }): void {
  const name = type === "call" || type === "app" ? rawName.slice(0, 80) : scrubName(rawName);
  if (!name) return;
  const at = Date.now();
  const last = entries[entries.length - 1];
  // Repeats of the same call in a row are one entry with a count: a loop must not push everything else out.
  if (last && last.type === type && last.name === name && type === "call" && last.ok === extra?.ok) {
    last.n = (last.n ?? 1) + 1;
    last.at = at;
    if (extra?.ms !== undefined) last.ms = Math.max(last.ms ?? 0, Math.round(extra.ms));
  } else {
    entries.push({ at, type, name, ...(extra?.ok === undefined ? {} : { ok: extra.ok }), ...(extra?.ms === undefined ? {} : { ms: Math.round(extra.ms) }) });
    if (entries.length > MAX_ENTRIES) entries.splice(0, entries.length - MAX_ENTRIES);
  }
  scheduleSave();
}

function scheduleSave(): void {
  if (saveTimer !== undefined) return;
  saveTimer = setTimeout(() => {
    saveTimer = undefined;
    saveTrailNow();
  }, SAVE_DELAY_MS);
}

export function saveTrailNow(): void {
  if (saveTimer !== undefined) {
    clearTimeout(saveTimer);
    saveTimer = undefined;
  }
  writeDiagnostic(STORAGE_KEY, entries);
}

export function clearTrail(): void {
  if (saveTimer !== undefined) clearTimeout(saveTimer);
  saveTimer = undefined;
  entries = [];
  previousSession = [];
  removeDiagnostic(STORAGE_KEY);
}

export function currentTrail(endAt: number): ReportTrailEntry[] {
  return toReport(entries, endAt);
}

/** The trail of the session a native crash ended: entries up to the crash time. */
export function previousTrail(endAt: number): ReportTrailEntry[] {
  return toReport(previousSession.filter((entry) => entry.at <= endAt + 1000), endAt);
}

function toReport(list: TrailEntry[], endAt: number): ReportTrailEntry[] {
  return list.slice(-MAX_ENTRIES).map(({ at, ...rest }) => ({ t: Math.min(0, Math.round(at - endAt)), ...rest }));
}
