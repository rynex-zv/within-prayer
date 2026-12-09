// Personal-data cleaning for diagnostic reports. Pure functions: no imports, so node tests can load them directly.
// Rule of thumb: when in doubt, cut it out. A report that lost a detail is fine; a report that carries a person's data is not.

const MAX_MESSAGE = 500;
const MAX_FRAME = 300;
const MAX_FRAMES = 30;
const MAX_NAME = 80;

export function scrubText(value: unknown, max = MAX_MESSAGE): string {
  let text = typeof value === "string" ? value : value === undefined || value === null ? "" : String(value);
  if (text.length > max * 4) text = text.slice(0, max * 4);
  text = text
    .replace(/[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/gi, "[email]")
    // URLs: keep scheme, host and path; drop query and fragment (tokens, places, coordinates live there).
    .replace(/\b((?:https?|file|wss?):\/\/[^\s?#"')]*)[?#][^\s"')]*/gi, "$1")
    .replace(/([A-Za-z]:\\(?:Users|Documents and Settings)\\)[^\\/\s"']+/gi, "$1[user]")
    .replace(/(\/(?:Users|home)\/)[^/\s"']+/g, "$1[user]")
    .replace(/\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi, "[id]")
    .replace(/\b\d{1,3}(?:\.\d{1,3}){3}\b/g, "[ip]")
    .replace(/-?\b\d{1,3}\.\d{3,}\b/g, "[num]")
    .replace(/\d{7,}/g, "[digits]");
  return text.length > max ? `${text.slice(0, max - 1)}…` : text;
}

export function scrubStack(stack: unknown): string[] {
  if (typeof stack !== "string" || !stack) return [];
  return stack
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line.length > 0)
    .slice(0, MAX_FRAMES + 1)
    .map((line) => scrubText(line, MAX_FRAME))
    .slice(0, MAX_FRAMES);
}

/** A control's selector name or a route: fixed code names only. Ids become [id]; anything that looks typed becomes [text]. */
export function scrubName(value: unknown): string {
  if (typeof value !== "string" || !value) return "";
  const cleaned = value
    .replace(/\b[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\b/gi, "[id]")
    .replace(/\b[0-9a-z]*\d[0-9a-z]{7,}\b/gi, "[id]");
  const parts = cleaned.split(/([:/])/);
  const out: string[] = [];
  for (const part of parts) {
    if (part === ":" || part === "/" || /^[A-Za-z0-9._\-[\]]*$/.test(part)) {
      out.push(part);
      continue;
    }
    out.push("[text]");
    break;
  }
  const joined = out.join("");
  return joined.length > MAX_NAME ? joined.slice(0, MAX_NAME) : joined;
}

/** Same bug, same value on every device: type, message with numbers flattened, first frame without line numbers. */
export function fingerprintOf(...parts: unknown[]): string {
  const text = parts
    .map((part) => String(part ?? ""))
    .join("|")
    .replace(/:\d+:\d+/g, "")
    .replace(/\d+/g, "#");
  let hash = 0x811c9dc5;
  for (let index = 0; index < text.length; index += 1) {
    hash ^= text.charCodeAt(index);
    hash = Math.imul(hash, 0x01000193);
  }
  return (hash >>> 0).toString(16).padStart(8, "0");
}

export function minuteIso(epochMs: number): string {
  const date = new Date(Math.floor(epochMs / 60000) * 60000);
  return date.toISOString().replace(/\.\d{3}Z$/, "Z");
}

/** "Android 15", "Windows", "iOS 18", "macOS", "Linux": never a model or a build. */
export function osOf(userAgent: string): string {
  const android = /Android (\d+)/i.exec(userAgent);
  if (android) return `Android ${android[1]}`;
  const ios = /(?:iPhone|iPad|iPod).*? OS (\d+)/i.exec(userAgent);
  if (ios) return `iOS ${ios[1]}`;
  if (/Windows/i.test(userAgent)) return "Windows";
  if (/Mac OS X/i.test(userAgent)) return "macOS";
  if (/Linux|CrOS/i.test(userAgent)) return "Linux";
  return "other";
}

export function formFactorOf(width: number): "phone" | "tablet" | "desktop" {
  if (width < 600) return "phone";
  if (width < 1024) return "tablet";
  return "desktop";
}

const RAM_SIZES = [0.5, 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64];

/** Total memory as a common size (4, 6, 8 GB...), never the exact amount. */
export function ramBucketGb(value: unknown): number | null {
  const gb = typeof value === "number" && Number.isFinite(value) && value > 0 ? value : undefined;
  if (gb === undefined) return null;
  let best = RAM_SIZES[0];
  for (const size of RAM_SIZES) if (Math.abs(size - gb) < Math.abs(best - gb)) best = size;
  return gb > 80 ? 96 : best;
}

export type HardwareProfile = { ramGb: number | null; cores: number | null; arch: string | null; cpu: string | null; osVersion: string | null };

/** Cleans what the app or the browser says about the hardware. Processor names keep only plain characters. */
export function hardwareProfile(raw: { ramGb?: unknown; cores?: unknown; arch?: unknown; cpu?: unknown; osVersion?: unknown }): HardwareProfile {
  const cores = typeof raw.cores === "number" && Number.isFinite(raw.cores) && raw.cores > 0 ? Math.min(Math.round(raw.cores), 256) : null;
  const plain = (value: unknown, max: number, clean = true) => {
    if (typeof value !== "string") return null;
    const text = value.replace(/\(R\)|\(TM\)|®|™/gi, "").replace(/[^A-Za-z0-9 .,_\-+@/]/g, "").replace(/\s+/g, " ").trim();
    if (!text) return null;
    return clean ? scrubText(text, max) : text.slice(0, max);
  };
  return { ramGb: ramBucketGb(raw.ramGb), cores, arch: plain(raw.arch, 16), cpu: plain(raw.cpu, 60), osVersion: plain(raw.osVersion, 24, false) };
}

/** "Chrome 131", "Edge 131", "Firefox 133", "Safari 18", "Samsung 27": name and major version only. */
export function browserOf(userAgent: string): string {
  const rules: [RegExp, string][] = [
    [/SamsungBrowser\/(\d+)/, "Samsung"],
    [/Edg(?:e|A|iOS)?\/(\d+)/, "Edge"],
    [/OPR\/(\d+)/, "Opera"],
    [/Firefox\/(\d+)|FxiOS\/(\d+)/, "Firefox"],
    [/CriOS\/(\d+)|Chrome\/(\d+)/, "Chrome"],
    [/Version\/(\d+).*Safari/, "Safari"],
  ];
  for (const [pattern, name] of rules) {
    const match = pattern.exec(userAgent);
    if (match) return `${name} ${match[1] ?? match[2]}`;
  }
  return "other";
}
