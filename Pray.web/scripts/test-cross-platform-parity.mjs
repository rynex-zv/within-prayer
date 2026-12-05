// Cross-platform parity on the REAL runtimes: the same scripted scenario runs through the production web build
// (WASM Core in Edge) and the Windows app (native host in WebView2), and every projection is compared.
// In-process parity tests prove the shared services agree; this catches runtime differences (ICU culture data,
// time zone data, serialization) that only show up in the shipped apps.
//
// Usage (from Pray.web):
//   1. npm run build, serve dist (any static server) at WEB_URL (default http://127.0.0.1:4173/)
//   2. dotnet build ../PrayAdFree/PrayAdFree.csproj -f net10.0-windows10.0.19041.0 -c Debug -p:PrayAutomation=true
//   3. node scripts/test-cross-platform-parity.mjs [WEB_URL] [path-to-PrayAdFree.exe]
// The Windows run uses the isolated automation data folder; its settings file is backed up and restored.
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, renameSync, rmSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { chromium } from "playwright-core";

const webUrl = process.argv[2] ?? "http://127.0.0.1:4173/";
const root = resolve(process.cwd(), "..");
const exe = process.argv[3] ?? resolve(root, "PrayAdFree", "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64", "PrayAdFree.exe");
const port = 9334;
const automationState = join(process.env.LOCALAPPDATA ?? "", "User Name", "com.rynex.prayercompanion", "Data", "AutomationState");
const out = resolve(process.cwd(), "automation-results", "parity");
mkdirSync(out, { recursive: true });

// Catalog city (fixed zone), a daylight-saving zone with a 12-hour clock, and a high-latitude point where the
// high-latitude rule decides Fajr/Isha (numerically the most sensitive case).
const scenarios = [
  { name: "makkah-en", language: "en", location: { useGps: false, country: "SA", countryName: "Saudi Arabia", city: "Makkah", locationSource: "manual" } },
  { name: "makkah-ar", language: "ar", location: { useGps: false, country: "SA", countryName: "Saudi Arabia", city: "Makkah", locationSource: "manual" } },
  { name: "amsterdam-en-12h", language: "en", clockFormat: "12h", location: { useGps: false, country: "NL", countryName: "Netherlands", city: "Amsterdam", locationSource: "manual" } },
  // Norway has no automatic method (MethodResolver refuses to guess), so the method is chosen explicitly.
  { name: "tromso-ar", language: "ar", adhan: { calculationMethod: "MuslimWorldLeague", highLatitudeRule: "SeventhOfTheNight" }, location: { useGps: false, country: "NO", countryName: "Norway", city: "Tromsø", latitude: 69.6492, longitude: 18.9553, timeZoneId: "Europe/Oslo", locationSource: "manual" } },
];
const reads = [
  ["app.getShellSnapshot", {}],
  ["today.getSnapshot", {}],
  ["calendar.getSnapshot", {}],
  ["calendar.nextMonth", {}],
  ["qibla.getSnapshot", {}],
  ["tasbih.getSnapshot", {}],
  ["settings.getSnapshot", { section: "locations" }],
  ["settings.getSnapshot", { section: "theme" }],
  ["settings.getSnapshot", { section: "adhan" }],
  ["settings.getSnapshot", { section: "notifications" }],
  ["settings.getSnapshot", { section: "alarmReminders" }],
  ["widgets.getCatalog", {}],
];

// Values that legitimately differ between two runs seconds apart, or by design between platforms.
const VOLATILE = new Set(["currentTime", "countdown", "nextFastingCountdown", "updatedAt", "lastSync", "revision", "revisions",
  "requestId", "commandId", "generatedAtUnixMilliseconds", "remainingSeconds", "progress", "progressPercent", "elapsedPercent",
  "_rpc", "_query", "events"]);
const PLATFORM = new Set(["platform", "capabilities", "permissions", "supportsExactAlarms", "platformNotes", "showWindowsControls"]);
// Native hosts bundle 28 MB of adhan recordings; the browser offers default/silent/custom only (PrayerAlertPlatform.Browser).
const isBundledRecording = (item) => typeof item?.id === "string" && item.id.startsWith("adhan_builtin_");

function normalize(value, path = "") {
  if (Array.isArray(value)) return value.filter((item) => !isBundledRecording(item)).map((item, index) => normalize(item, `${path}[${index}]`));
  // Magnetic declination follows the clock (WMM secular variation); runs seconds apart differ in the 9th decimal.
  if (typeof value === "number" && path.endsWith(".declination")) return Math.round(value * 1e4) / 1e4;
  if (value && typeof value === "object") {
    const result = {};
    for (const key of Object.keys(value).sort()) {
      if (VOLATILE.has(key) || PLATFORM.has(key)) continue;
      result[key] = normalize(value[key], `${path}.${key}`);
    }
    return result;
  }
  // Relative "in 3h 12m" texts move with the clock.
  if (typeof value === "string" && /\b\d+h \d+m\b|\d+:\d{2}:\d{2}/.test(value)) return "<clock>";
  return value;
}

function diff(a, b, path = "", out = []) {
  if (out.length > 40) return out;
  if (typeof a !== typeof b || Array.isArray(a) !== Array.isArray(b)) { out.push(`${path}: ${JSON.stringify(a)?.slice(0, 80)} ≠ ${JSON.stringify(b)?.slice(0, 80)}`); return out; }
  if (a && typeof a === "object") {
    for (const key of new Set([...Object.keys(a), ...Object.keys(b)])) diff(a[key], b[key], `${path}.${key}`, out);
    return out;
  }
  if (a !== b) out.push(`${path}: ${JSON.stringify(a)?.slice(0, 80)} ≠ ${JSON.stringify(b)?.slice(0, 80)}`);
  return out;
}

/** Refuses to continue unless the app runs on the isolated automation data (never the user's real settings). */
async function assertAutomationData(page) {
  const bootstrap = await page.evaluate(() => window.prayerCompanion.call("app.bootstrap", {}));
  if (bootstrap?.projections?.capabilities?.automation !== true) {
    throw new Error("The Windows app is not an automation build (build with -p:PrayAutomation=true). Refusing to write: it would change the user's real settings.");
  }
}

async function runScenario(page, { language, location, clockFormat, adhan = {} }) {
  await page.waitForFunction(() => window.prayerCompanion?.isReady?.() === true && typeof window.prayerCompanion.call === "function", null, { timeout: 60_000 });
  const call = (name, payload) => page.evaluate(([n, p]) => window.prayerCompanion.call(n, p), [name, payload]);
  for (const [field, value] of Object.entries(adhan)) await call("settings.update", { section: "adhan", field, value });
  await call("settings.update", { section: "locations", field: "value", value: location });
  await call("settings.update", { section: "theme", field: "language", value: language });
  if (clockFormat) await call("settings.update", { section: "adhan", field: "clockFormat", value: clockFormat });
  const results = {};
  for (const [name, payload] of reads) results[`${name}${payload.section ? `:${payload.section}` : ""}`] = normalize(await call(name, payload));
  return results;
}

async function web(scenario) {
  const browser = await chromium.launch({ channel: "msedge", headless: true });
  try {
    const page = await (await browser.newContext({ serviceWorkers: "block", locale: "en-US", timezoneId: "Europe/Amsterdam" })).newPage();
    await page.route("https://ipapi.co/**", (route) => route.abort());
    await page.goto(webUrl);
    return await runScenario(page, scenario);
  } finally {
    await browser.close();
  }
}

async function windows(scenario) {
  const settings = join(automationState, "app_settings.json");
  const backup = `${settings}.parity-backup`;
  if (existsSync(settings)) renameSync(settings, backup);
  const app = spawn(exe, [], { env: { ...process.env, PRAY_AUTOMATION: "true", PRAY_BRIDGE_TRACE: "false", PRAY_WEBVIEW2_DEBUG_PORT: String(port) }, stdio: "ignore" });
  let browser;
  try {
    const deadline = Date.now() + 90_000;
    for (;;) {
      try { browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`); break; } catch (error) {
        if (Date.now() > deadline) throw error;
        await new Promise((r) => setTimeout(r, 1000));
      }
    }
    let page;
    while (!page && Date.now() < deadline) {
      page = browser.contexts().flatMap((context) => context.pages()).find((item) => /app\.prayadfree\.local|index\.html/.test(item.url()));
      if (!page) await new Promise((r) => setTimeout(r, 500));
    }
    if (!page) throw new Error("Windows app page not found");
    await page.waitForFunction(() => window.prayerCompanion?.isReady?.() === true, null, { timeout: 60_000 });
    await assertAutomationData(page);
    return await runScenario(page, scenario);
  } finally {
    await browser?.close().catch(() => undefined);
    app.kill();
    await new Promise((r) => setTimeout(r, 1500));
    rmSync(settings, { force: true });
    if (existsSync(backup)) renameSync(backup, settings);
  }
}

if (!existsSync(exe)) throw new Error(`Windows app not found: ${exe}`);
let failures = 0;
for (const scenario of scenarios) {
  const [w, n] = [await web(scenario), await windows(scenario)];
  writeFileSync(join(out, `web-${scenario.name}.json`), JSON.stringify(w, null, 2));
  writeFileSync(join(out, `windows-${scenario.name}.json`), JSON.stringify(n, null, 2));
  for (const key of Object.keys(w)) {
    const differences = diff(w[key], n[key]);
    console.log(`${differences.length ? "DIFF" : "SAME"} [${scenario.name}] ${key}`);
    for (const line of differences) console.log(`     ${line}`);
    failures += differences.length ? 1 : 0;
  }
}
console.log(failures ? `\n${failures} projection(s) differ between web and Windows. Details: ${out}` : `\nAll projections identical. Details: ${out}`);
process.exitCode = failures ? 1 : 0;
