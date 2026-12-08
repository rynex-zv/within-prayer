// End-to-end smoke test of the REAL Windows app (MAUI + WebView2), driven over the Chrome DevTools Protocol.
//
// Prerequisites (Debug only; Release never opens a debugging port):
//   dotnet build ../PrayAdFree/PrayAdFree.csproj -f net10.0-windows10.0.19041.0 -c Debug -p:PrayAutomation=true
// Run:
//   node scripts/test-windows-app.mjs [path-to-PrayAdFree.exe]
//
// The app is started with PRAY_AUTOMATION=true, so it uses its isolated AutomationState data folder and never
// touches the user's real settings. PRAY_WEBVIEW2_DEBUG_PORT exposes CDP on localhost only.
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { chromium } from "playwright-core";

const root = resolve(process.cwd(), "..");
const exe = process.argv[2] ?? resolve(root, "PrayAdFree", "bin", "Debug", "net10.0-windows10.0.19041.0", "win-x64", "PrayAdFree.exe");
const port = Number(process.env.PRAY_WEBVIEW2_DEBUG_PORT ?? 9333);
const out = resolve(process.env.PRAY_E2E_OUT ?? resolve(process.cwd(), "automation-results", "windows-e2e"));
mkdirSync(out, { recursive: true });
if (!existsSync(exe)) throw new Error(`Windows app not found: ${exe}`);

const results = [];
const consoleErrors = [];
const rpcTimings = [];
const record = (name, ok, detail = "") => {
  results.push({ name, ok, detail });
  console.log(`${ok ? "PASS" : "FAIL"} ${name}${detail ? ` — ${detail}` : ""}`);
};

const app = spawn(exe, [], {
  // Tracing off (as in production) so measured latency is the real bridge cost; timings come from in-page events.
  env: { ...process.env, PRAY_AUTOMATION: "true", PRAY_BRIDGE_TRACE: process.env.PRAY_BRIDGE_TRACE ?? "false", PRAY_WEBVIEW2_DEBUG_PORT: String(port) },
  stdio: "ignore",
  detached: false,
});
let browser;
try {
  browser = await connect(port, 90_000);
  const page = await appPage(browser, 60_000);
  page.on("console", (message) => {
    const text = message.text();
    if (message.type() === "error") consoleErrors.push(text);
    if (text.startsWith("[pray.bridge]")) {
      try {
        const detail = JSON.parse(text.slice("[pray.bridge] ".length));
        if (detail.event === "failure" || detail.event === "error") consoleErrors.push(`bridge ${detail.event}: ${detail.method} ${detail.errorCode ?? detail.error ?? ""}`);
      } catch { /* not JSON */ }
    }
  });
  page.on("pageerror", (error) => consoleErrors.push(`pageerror: ${error.message}`));
  page.on("requestfailed", (request) => consoleErrors.push(`request failed: ${request.url()} (${request.failure()?.errorText ?? "?"})`));

  await page.waitForFunction(() => document.getElementById("app")?.childElementCount > 0, null, { timeout: 60_000 });
  // This test taps Tasbih and changes the theme: only ever against the isolated automation data.
  await page.waitForFunction(() => typeof window.prayerCompanion?.call === "function", null, { timeout: 60_000 });
  const bootstrap = await page.evaluate(() => window.prayerCompanion.call("app.bootstrap", {}));
  if (bootstrap?.projections?.capabilities?.automation !== true) {
    throw new Error("Not an automation build (build with -p:PrayAutomation=true). Refusing to run: it would change the user's real settings.");
  }
  await page.evaluate(() => {
    window.__e2eTimings = [];
    window.addEventListener("pray:rpc-timing", (event) => {
      const detail = event.detail ?? {};
      if (detail.event === "success" && typeof detail.elapsedMs === "number") window.__e2eTimings.push({ method: detail.method, ms: detail.elapsedMs, hostMs: detail.hostMs });
      if (detail.event === "failure" || detail.event === "error") window.__e2eErrors = [...(window.__e2eErrors ?? []), `${detail.method} ${detail.errorCode ?? detail.error ?? ""}`];
    });
  });
  record("app renders", true, page.url());
  await shot(page, "01-start");

  // Fresh automation state starts in onboarding: walk it like a user.
  if (page.url().includes("onboarding")) {
    await clickText(page, ["Next"]);
    await clickText(page, ["Next"]);
    await page.waitForTimeout(800);
    const country = page.locator("select").first();
    if (await country.count()) {
      await country.selectOption("NL").catch(() => undefined);
      await page.waitForTimeout(1200);
    }
    await shot(page, "02-onboarding-location");
    await clickText(page, ["Finish"]);
    await page.waitForTimeout(2500);
  }
  record("onboarding completes", !page.url().includes("onboarding"), page.url());

  await go(page, "/");
  const today = await page.locator("body").innerText();
  record("today shows a location", /Netherlands|Amsterdam|Saudi|Makkah|,/.test(today), today.split("\n").slice(0, 3).join(" | "));
  record("today shows prayer rows", /Fajr/.test(today) && /Isha/.test(today));
  await shot(page, "03-today");

  await go(page, "/calendar");
  const calendar = await page.locator("body").innerText();
  record("calendar renders a month", /\b(January|February|March|April|May|June|July|August|September|October|November|December)\b/.test(calendar));
  await shot(page, "04-calendar");

  await go(page, "/qibla");
  await page.waitForTimeout(4000); // let the compass stream (or its absence) settle
  const qibla = await page.locator("body").innerText();
  record("qibla shows a bearing", /\d+°/.test(qibla));
  record("qibla never shows a stale needle without a compass",
    !/Compass: \d+°/.test(qibla) || !/No compass/.test(qibla), qibla.split("\n").find((line) => line.startsWith("Compass")) ?? "");
  await shot(page, "05-qibla");

  await go(page, "/tasbih");
  const counter = page.locator('[data-selector-name="tasbih:increment"]');
  const before = Number((await page.locator("body").innerText()).match(/\n(\d+)\n/)?.[1] ?? 0);
  // Fast taps (no delay) — every tap must count.
  for (let i = 0; i < 5; i += 1) await counter.click({ delay: 0 });
  await page.waitForTimeout(1500);
  await go(page, "/tasbih");
  const after = Number((await page.locator("body").innerText()).match(/\n(\d+)\n/)?.[1] ?? -1);
  record("tasbih counts every fast tap and persists", after === before + 5, `${before} -> ${after}`);
  // Perceived latency: tap -> new count painted (the UI must not wait for the bridge).
  const paintMs = await page.evaluate(async () => {
    const results = [];
    for (let i = 0; i < 10; i++) {
      const counter = document.querySelector('[data-selector-name="tasbih:increment"]');
      const before = counter.getAttribute("aria-label");
      const changed = new Promise((resolve) => {
        const observer = new MutationObserver(() => {
          if (counter.getAttribute("aria-label") !== before) { observer.disconnect(); resolve(performance.now()); }
        });
        observer.observe(counter, { attributes: true, attributeFilter: ["aria-label"] });
      });
      const started = performance.now();
      counter.click();
      results.push((await changed) - started);
      await new Promise((resolve) => setTimeout(resolve, 150));
    }
    return results.sort((x, y) => x - y);
  });
  record("tasbih tap paints without waiting for the bridge", paintMs[Math.floor(paintMs.length / 2)] < 16,
    `p50=${paintMs[Math.floor(paintMs.length / 2)].toFixed(1)}ms max=${paintMs.at(-1).toFixed(1)}ms`);
  await page.locator('[data-selector-name="tasbih:reset"]').click().catch(() => undefined);
  await shot(page, "06-tasbih");

  for (const [route, needle] of [
    ["/settings/locations", /Country|Locations/],
    ["/settings/theme", /Theme|Language/],
    ["/settings/adhan", /Calculation|Adhan/],
    ["/settings/notifications", /Notification|Adhan/],
    ["/alarm/adhkar", /Adhkar|Adhan screen|Alarm/i],
  ]) {
    await go(page, route);
    const text = await page.locator("body").innerText();
    record(`settings ${route} renders`, needle.test(text));
    await shot(page, `07-${route.split("/").pop()}`);
  }

  // A settings write through the native bridge (reverted afterwards).
  await go(page, "/settings/theme");
  const dark = page.locator('[data-selector-name="theme:mode:dark"]');
  if (await dark.count()) {
    await dark.click();
    await page.waitForTimeout(800);
    await go(page, "/settings/theme");
    const isDark = await page.evaluate(() => document.documentElement.classList.contains("dark") || getComputedStyle(document.body).colorScheme.includes("dark"));
    record("theme change persists through the native backend", isDark);
    await page.locator('[data-selector-name="theme:mode:system"]').click().catch(() => undefined);
  } else {
    record("theme change persists through the native backend", false, "Dark button not found");
  }

  rpcTimings.push(...await page.evaluate(() => window.__e2eTimings ?? []));
  consoleErrors.push(...(await page.evaluate(() => window.__e2eErrors ?? [])).map((item) => `bridge failure: ${item}`));
  const perMethod = rpcTimings.reduce((counts, item) => ({ ...counts, [item.method]: (counts[item.method] ?? 0) + 1 }), {});
  const chatty = Object.entries(perMethod).filter(([, count]) => count > 20);
  record("no bridge call storms (any method > 20 calls)", chatty.length === 0, JSON.stringify(perMethod));
  const sorted = rpcTimings.map((item) => item.ms).sort((a, b) => a - b);
  const pct = (p) => (sorted.length ? sorted[Math.min(sorted.length - 1, Math.floor((p / 100) * sorted.length))] : NaN);
  record("bridge calls observed", sorted.length > 0, `n=${sorted.length} p50=${pct(50)}ms p90=${pct(90)}ms max=${sorted.at(-1)}ms`);
  // Split each round trip into host handler time and everything else (serialization, transport, thread hops).
  const split = rpcTimings.filter((item) => typeof item.hostMs === "number");
  const quantile = (values, q) => values.length ? Math.round(values.sort((a, b) => a - b)[Math.min(values.length - 1, Math.floor(values.length * q))]) : "n/a";
  console.log(`  host handler p50=${quantile(split.map((i) => i.hostMs), 0.5)}ms p90=${quantile(split.map((i) => i.hostMs), 0.9)}ms; transport p50=${quantile(split.map((i) => i.ms - i.hostMs), 0.5)}ms p90=${quantile(split.map((i) => i.ms - i.hostMs), 0.9)}ms`);
  for (const item of rpcTimings) console.log(`    ${item.method} total=${Math.round(item.ms)} host=${item.hostMs ?? "?"}`);
  record("no console or bridge errors", consoleErrors.length === 0, consoleErrors.slice(0, 5).join(" || "));
} catch (error) {
  record("run completed", false, error instanceof Error ? error.message : String(error));
} finally {
  writeFileSync(resolve(out, "results.json"), JSON.stringify({ results, consoleErrors, rpcTimings }, null, 2));
  await browser?.close().catch(() => undefined);
  app.kill();
}

const failed = results.filter((item) => !item.ok);
console.log(`\n${results.length - failed.length}/${results.length} passed. Artifacts: ${out}`);
process.exit(failed.length ? 1 : 0);

async function connect(cdpPort, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    try {
      return await chromium.connectOverCDP(`http://127.0.0.1:${cdpPort}`);
    } catch (error) {
      if (Date.now() > deadline) throw new Error(`WebView2 CDP not reachable on ${cdpPort}: ${error.message}`);
      await new Promise((done) => setTimeout(done, 1000));
    }
  }
}

async function appPage(cdp, timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const pages = cdp.contexts().flatMap((context) => context.pages());
    const page = pages.find((candidate) => /app\.prayadfree\.local|index\.html|^file:|^https?:\/\//.test(candidate.url()) && !candidate.url().startsWith("devtools"));
    if (page) return page;
    if (Date.now() > deadline) throw new Error(`No app page in WebView2 (pages: ${pages.map((item) => item.url()).join(", ")})`);
    await new Promise((done) => setTimeout(done, 1000));
  }
}

async function go(page, route) {
  await page.evaluate((target) => { window.location.hash = `#${target}`; }, route);
  await page.waitForTimeout(1500);
}

async function clickText(page, labels) {
  for (const label of labels) {
    const button = page.getByRole("button", { name: label }).first();
    if (await button.count()) {
      await button.click();
      await page.waitForTimeout(800);
      return true;
    }
  }
  return false;
}

async function shot(page, name) {
  await page.screenshot({ path: resolve(out, `${name}.png`) }).catch(() => undefined);
}
