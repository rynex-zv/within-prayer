// What counts as a major performance problem. Pure: no timers, no storage, no imports, so it costs a few numbers
// per method and node tests can load it directly. Windows are fixed 10 s buckets reset on the next event.

export type PerformanceIssue = {
  issue: "slow-call" | "call-timeout" | "call-storm" | "request-storm" | "freeze" | "slow-start";
  subject: string;
  measuredMs: number;
  thresholdMs?: number;
  count?: number;
  limit?: number;
};

export const WINDOW_MS = 10_000;
export const CALL_STORM_PER_METHOD = 60;
export const CALL_STORM_TOTAL = 300;
export const REQUEST_STORM_PER_ADDRESS = 30;
export const SLOW_CALL_MS = 8_000;
export const SLOW_CATALOGUE_CALL_MS = 20_000;
export const FREEZE_MS = 5_000;
export const SLOW_START_MS = 20_000;
const MAX_TRACKED_KEYS = 64;

// Calls that wait on the person or on a large download: slow by nature, never a bug.
const WAITS_ON_PERSON = /^(permissions\.|location\.|external\.|adhan\.sound\.|alarm\.test$|notification\.|mauiWebber\.(pullRemote|clearSiteData|useEmbedded|trace)$|widgets\.(pin$|companion\.)|qada\.(export|importBackup|previewBackup)$|home\.(export|import)$)/;

export function slowCallThreshold(method: string): number | undefined {
  if (!method || WAITS_ON_PERSON.test(method)) return undefined;
  return method.startsWith("geo.") ? SLOW_CATALOGUE_CALL_MS : SLOW_CALL_MS;
}

export function checkCallTiming(method: string, elapsedMs: number, errorCode?: string): PerformanceIssue | undefined {
  const threshold = slowCallThreshold(method);
  if (threshold === undefined) return undefined;
  if (errorCode === "timeout") return { issue: "call-timeout", subject: method, measuredMs: Math.round(elapsedMs) };
  if (elapsedMs >= threshold) return { issue: "slow-call", subject: method, measuredMs: Math.round(elapsedMs), thresholdMs: threshold };
  return undefined;
}

/** Counts per key in a fixed window. Fires once per key when the limit is first reached in a window. */
export class BurstCounter {
  private windowStart = 0;
  private total = 0;
  private totalFired = false;
  private readonly counts = new Map<string, number>();

  private readonly perKeyLimit: number;
  private readonly totalLimit: number;

  constructor(perKeyLimit: number, totalLimit = Number.POSITIVE_INFINITY) {
    this.perKeyLimit = perKeyLimit;
    this.totalLimit = totalLimit;
  }

  /** Returns the key that just crossed its limit ("*" for the total), or undefined. */
  hit(key: string, now: number): { key: string; count: number; limit: number } | undefined {
    if (now - this.windowStart >= WINDOW_MS || now < this.windowStart) {
      this.windowStart = now;
      this.total = 0;
      this.totalFired = false;
      this.counts.clear();
    }
    this.total += 1;
    if (!this.counts.has(key) && this.counts.size >= MAX_TRACKED_KEYS) {
      // Bounded memory: past 64 distinct keys only the total is counted.
    } else {
      const count = (this.counts.get(key) ?? 0) + 1;
      this.counts.set(key, count);
      if (count === this.perKeyLimit) return { key, count, limit: this.perKeyLimit };
    }
    if (!this.totalFired && this.total >= this.totalLimit) {
      this.totalFired = true;
      return { key: "*", count: this.total, limit: this.totalLimit };
    }
    return undefined;
  }
}

/** "host/path" of a request, without query or fragment. Undefined for data:, blob: and similar. */
export function requestAddress(url: string): string | undefined {
  try {
    const parsed = new URL(url);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return undefined;
    return `${parsed.host}${parsed.pathname}`.slice(0, 160);
  } catch {
    return undefined;
  }
}
