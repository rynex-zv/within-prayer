// The only place diagnostics touch device storage. Not app state: a device-local privacy choice (off when missing),
// a short health answer, at most 5 waiting reports and the last 30 steps. Clearing site data resets all of it to off.
// Every call swallows its errors: a full or blocked storage must never break the app.

const PREFIX = "pray.diag.";

export function readDiagnostic<T>(key: string, fallback: T): T {
  try {
    const raw = globalThis.localStorage?.getItem(PREFIX + key);
    return raw ? (JSON.parse(raw) as T) : fallback;
  } catch {
    return fallback;
  }
}

export function writeDiagnostic(key: string, value: unknown): void {
  try {
    globalThis.localStorage?.setItem(PREFIX + key, JSON.stringify(value));
  } catch {
    // Quota or private mode: diagnostics simply keep less.
  }
}

export function removeDiagnostic(key: string): void {
  try {
    globalThis.localStorage?.removeItem(PREFIX + key);
  } catch {
    // ignore
  }
}
