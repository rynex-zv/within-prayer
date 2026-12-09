// READ-ONLY bridge probe for the Android app on a real phone (adb). It never calls a command, so the user's data
// on the device is untouched. It checks:
//   1. which response channel the host uses (WebMessagePort vs evaluateJavascript fallback),
//   2. round-trip latency of read-only queries (p50/p95/max) and the host-side share (hostMs),
//   3. that saved settings survive a force-stop + relaunch (same projections before and after).
// Usage (from Pray.web): node scripts/test-android-bridge.mjs [adb-serial] [label]
// The pre-restart projections are saved to automation-results/android-settings-<label>.json, so runs before and
// after an app update can be compared (an update must never reset the user's data).
import { execFileSync } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { chromium } from "playwright-core";

const serial = process.argv[2];
const pkg = "com.rynex.withinprayer";
const port = 9335;
const adb = (...args) => execFileSync("adb", [...(serial ? ["-s", serial] : []), ...args], { encoding: "utf8" }).trim();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function attach() {
  const deadline = Date.now() + 60_000;
  for (;;) {
    try {
      const pid = adb("shell", "pidof", pkg).split(/\s+/)[0];
      if (!pid) throw new Error("app not running");
      try { adb("forward", "--remove", `tcp:${port}`); } catch { /* none */ }
      adb("forward", `tcp:${port}`, `localabstract:webview_devtools_remote_${pid}`);
      const browser = await chromium.connectOverCDP(`http://127.0.0.1:${port}`);
      const page = browser.contexts().flatMap((c) => c.pages()).find((p) => /index\.html|appassets|file:/.test(p.url()));
      if (!page) { await browser.close(); throw new Error("page not found"); }
      await page.waitForFunction(() => window.prayerCompanion?.isReady?.() === true && (typeof window.prayerCompanion.call === "function" || typeof window.mauiWebber?.call === "function"), null, { timeout: 30_000 });
      return { browser, page };
    } catch (error) {
      if (Date.now() > deadline) throw error;
      await sleep(1000);
    }
  }
}

async function launch() {
  const launcher = adb("shell", "cmd", "package", "resolve-activity", "--brief", "-a", "android.intent.action.MAIN",
    "-c", "android.intent.category.LAUNCHER", pkg).split(/\r?\n/).find((line) => /^\S+\/\S+$/.test(line));
  if (!launcher) throw new Error(`Could not resolve the launcher activity for ${pkg}.`);
  adb("shell", "am", "start", "-W", "-a", "android.intent.action.MAIN", "-c", "android.intent.category.LAUNCHER", "-n", launcher);
  return attach();
}

// Older builds have no prayerCompanion.call; their raw bridge (mauiWebber.call) answers the same read-only queries.
const CALL = async (n, p) => {
  if (typeof window.prayerCompanion?.call === "function") return window.prayerCompanion.call(n, p);
  const r = await window.mauiWebber.call(n, p);
  return r && typeof r === "object" && "ok" in r ? r.data : r;
};

const READS = [["app.getShellSnapshot", {}], ["today.getSnapshot", {}], ["settings.getSnapshot", { section: "locations" }],
  ["settings.getSnapshot", { section: "adhan" }], ["tasbih.getSnapshot", {}]];
const VOLATILE = /^(currentTime|countdown|nextFastingCountdown|updatedAt|generatedAtUnixMilliseconds|remainingSeconds|progress\w*|elapsedPercent|_rpc|_query|events|revision|revisions)$/;
const strip = (v) => Array.isArray(v) ? v.map(strip) : v && typeof v === "object"
  ? Object.fromEntries(Object.keys(v).sort().filter((k) => !VOLATILE.test(k)).map((k) => [k, strip(v[k])]))
  : typeof v === "string" && /\b\d+h \d+m\b|\d+:\d{2}:\d{2}/.test(v) ? "<clock>" : v;

async function snapshot(page) {
  const out = {};
  for (const [name, payload] of READS) {
    out[`${name}${payload.section ? `:${payload.section}` : ""}`] = strip(await page.evaluate(([src, n, p]) => (0, eval)(`(${src})`)(n, p), [CALL.toString(), name, payload]));
  }
  return out;
}

async function latency(page, rounds = 60) {
  return page.evaluate(async ([n, src]) => {
    const call = (0, eval)(`(${src})`);
    const samples = [];
    for (let i = 0; i < n; i++) {
      const t = performance.now();
      await call("tasbih.getSnapshot", {});
      samples.push(performance.now() - t);
    }
    samples.sort((a, b) => a - b);
    const q = (p) => +samples[Math.min(samples.length - 1, Math.floor(p * samples.length))].toFixed(2);
    return { channel: window.__mauiWebberPort ? "WebMessagePort" : "evaluateJavascript", p50: q(0.5), p95: q(0.95), max: q(1) };
  }, [rounds, CALL.toString()]);
}

let { browser, page } = await attach().catch(() => launch());
const before = await snapshot(page);
mkdirSync("automation-results", { recursive: true });
writeFileSync(`automation-results/android-settings-${process.argv[3] ?? "latest"}.json`, JSON.stringify(before, null, 2));
console.log("latency (warm)", JSON.stringify(await latency(page)));
await browser.close();

adb("shell", "am", "force-stop", pkg);
await sleep(1500);
({ browser, page } = await launch());
const after = await snapshot(page);
console.log("latency (after cold start)", JSON.stringify(await latency(page)));
await browser.close();

let same = true;
for (const key of Object.keys(before)) {
  const equal = JSON.stringify(before[key]) === JSON.stringify(after[key]);
  same &&= equal;
  console.log(`${equal ? "SAME" : "DIFF"} ${key}`);
}
const loc = before["settings.getSnapshot:locations"];
console.log(`location: ${loc?.city ?? "?"}, ${loc?.country ?? "?"} (gps=${loc?.useGps}) method=${before["settings.getSnapshot:adhan"]?.calculationMethod}`);
console.log(same ? "Settings survived restart." : "Settings CHANGED across restart.");
process.exitCode = same ? 0 : 1;
