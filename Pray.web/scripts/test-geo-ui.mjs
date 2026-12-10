import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { createHash } from "node:crypto";
import { gzipSync } from "node:zlib";
import { chromium } from "playwright-core";

const native = process.argv.includes("--native");
const out = resolve("../artifacts/geo-verification", native ? "windows" : "browser");
mkdirSync(out, { recursive: true });
const errors = [], results = [], apiRequests = [];
const version = "c".repeat(64), geoBase = "/api/v1/geo/";
const place = (id, region) => ({ id, name: "Twin Village", countryCode: "NL", countryName: "Netherlands", region,
  latitude: id === 900000011 ? 52.2 : 52.3, longitude: 5.2, timeZoneId: "Europe/Amsterdam" });
const mockPlaces = [place(900000011, "North"), place(900000012, "South")];
const files = mockPlaces.map((p, index) => {
  const raw = JSON.stringify({ schemaVersion: 1, datasetVersion: version, countries: [["NL", "Netherlands"]],
    regions: [p.region], timezones: [p.timeZoneId], rows: [[p.id, p.name, 0, 0, p.latitude, p.longitude, 0]] });
  const bytes = gzipSync(raw);
  return { bytes, info: { url: `${geoBase}files/${version}/NL-${index}.json.gz`, recordCount: 1, compressedBytes: bytes.length,
    uncompressedBytes: Buffer.byteLength(raw), sha256: createHash("sha256").update(bytes).digest("hex") } };
});
const app = native
  ? spawn(resolve("../WithinPrayer/bin/Debug/net10.0-windows10.0.19041.0/win-x64/WithinPrayer.exe"), [], {
      windowsHide: true, stdio: "ignore", env: { ...process.env, PRAY_AUTOMATION: "true", PRAY_WEBVIEW2_DEBUG_PORT: "9941", PRAY_BRIDGE_TRACE: "false" } })
  : spawn(process.execPath, ["node_modules/vite/bin/vite.js", "preview", "--host", "127.0.0.1", "--port", "4381", "--strictPort"], { windowsHide: true, stdio: "ignore" });
let browser, context, page;
const record = (name, detail) => { results.push({ name, detail }); console.log(`PASS ${name}${detail ? `: ${detail}` : ""}`); };
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
try {
  if (native) {
    const deadline = Date.now() + 60_000;
    while (Date.now() < deadline) {
      try { browser = await chromium.connectOverCDP("http://127.0.0.1:9941"); break; } catch { await wait(300); }
    }
    if (!browser) throw new Error("Native app did not expose CDP");
    context = browser.contexts()[0];
    const deadlinePage = Date.now() + 30_000;
    while (Date.now() < deadlinePage) {
      page = context.pages().find(p => p.url().includes("app.prayadfree.local"));
      if (page) break; await wait(200);
    }
    if (!page) throw new Error("Native app page not found");
    // Isolate this feature from the existing About-page native-download endpoint's CORS configuration.
    await context.route("https://pray.rynex.nl/downloads/**", route => route.fulfill({ status: 200,
      headers: { "Access-Control-Allow-Origin": "*" }, json: { files: [] } }));
  } else {
    const executablePath = ["C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", "C:/Program Files/Google/Chrome/Application/chrome.exe"].find(existsSync);
    browser = await chromium.launch({ executablePath, headless: true });
    context = await browser.newContext({ serviceWorkers: "block", viewport: { width: 430, height: 932 } });
    await context.route("https://api-app.rynex.nl/**", async route => {
      const url = new URL(route.request().url()); apiRequests.push(url.pathname);
      const headers = { "Access-Control-Allow-Origin": "*", "Content-Type": "application/json" };
      if (url.pathname.endsWith("/countries")) return route.fulfill({ status: 200, headers, body: JSON.stringify({ datasetVersion: version, countries: [{ code: "NL", name: "Netherlands" }] }) });
      if (url.pathname.endsWith("/manifest")) return route.fulfill({ status: 200, headers, body: JSON.stringify({ schemaVersion: 1, datasetVersion: version, coverage: { NL: 2 }, files: files.map(f => f.info) }) });
      if (url.pathname.endsWith("/places")) return route.fulfill({ status: 200, headers, body: JSON.stringify({ datasetVersion: version, places: mockPlaces, hasMore: false }) });
      const file = files.find(f => f.info.url === url.pathname);
      if (file) return route.fulfill({ status: 200, headers: { ...headers, "Content-Type": "application/gzip" }, body: file.bytes });
      return route.fulfill({ status: 404, headers, body: "{}" });
    });
    await context.route("https://api.ipify.org/**", route => route.fulfill({ json: { ip: "203.0.113.1" } }));
    await context.route("https://ipapi.co/**", route => route.fulfill({ json: { city: "Amsterdam", country_name: "Netherlands", country_code: "NL", latitude: 52.3676, longitude: 4.9041, timezone: "Europe/Amsterdam" } }));
    page = await context.newPage();
  }
  page.on("pageerror", error => errors.push(error.message));
  page.on("console", message => { if (message.type() === "error") errors.push(message.text()); });
  if (!native) {
    for (let i = 0; i < 80; i++) { try { if ((await fetch("http://127.0.0.1:4381")).ok) break; } catch {} await wait(200); }
    await page.goto("http://127.0.0.1:4381", { waitUntil: "domcontentloaded" });
  }
  await page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60_000 });
  const initialUrl = page.url();
  if (native) {
    const bootstrap = await page.evaluate(() => window.prayerCompanion.call("app.bootstrap", {}));
    assert.equal(bootstrap.projections.capabilities.automation, true, "Native writes require isolated automation storage");
  }
  if (page.url().includes("onboarding")) {
    await page.locator('[data-selector-name="onboarding:next"]').click();
    await page.locator('[data-selector-name="onboarding:next"]').click();
    const country = page.locator('[data-selector-name="onboarding:location:country"]');
    await country.waitFor();
    assert.ok(await country.locator("option").count() > 200);
    if (!native) assert.equal(apiRequests.filter(p => p.includes("/files/")).length, 0, "No country packs on first run");
    await country.selectOption("NL");
    if (!native) {
      await page.locator('[data-selector-name="onboarding:location:city"] option[value="id:900000011"]').waitFor({ state: "attached" });
      await page.locator('[data-selector-name="onboarding:location:city"]').selectOption("id:900000011");
      await page.waitForFunction(async () => (await window.prayerCompanion.call("settings.getSnapshot", { section: "locations" })).placeId === 900000011);
    }
    await page.screenshot({ path: resolve(out, "onboarding.png"), fullPage: true });
    await page.locator('[data-selector-name="onboarding:next"]').click();
    await page.waitForFunction(() => !window.location.href.includes("onboarding"), null, { timeout: 30_000 });
    await page.waitForTimeout(800); // Finish handler commits location and schedules its final navigation after the redirect.
  }
  record("onboarding/local country selection", initialUrl);
  await page.evaluate(() => window.prayerCompanion.navigate("/settings/locations"));
  const country = page.locator('[data-selector-name="locations:country"]'); await country.waitFor();
  assert.ok(await country.locator("option").count() > 200);
  await country.selectOption("NL");
  if (!native) {
    const city = page.locator('[data-selector-name="locations:city"]');
    await page.locator('[data-selector-name="locations:city"] option[value="id:900000012"]').waitFor({ state: "attached" });
    assert.equal(await city.locator("option").filter({ hasText: "Twin Village" }).count(), 2);
    await city.selectOption("id:900000012");
    await page.waitForFunction(async () => (await window.prayerCompanion.call("settings.getSnapshot", { section: "locations" })).placeId === 900000012);
    await page.locator('[data-selector-name="locations:place-search"]').fill("alias");
    await page.locator('[data-selector-name="locations:search-result:900000012"]').waitFor();
    assert.equal(await page.locator('[data-selector-name="locations:search-results"] [role="option"]').filter({ hasText: "Twin Village" }).count(), 2, "Alias results must not be discarded by local name filtering");
    record("all country chunks, duplicate names and alias search", apiRequests.filter(p => p.includes("/files/")).join(", "));
    await page.locator('[data-selector-name="locations:place-search"]').fill("");
    // Simulate API disappearance while retaining local runtime assets for a real page reload.
    await context.unroute("https://api-app.rynex.nl/**");
    await context.route("https://api-app.rynex.nl/**", route => route.fulfill({ status: 503, headers: { "Access-Control-Allow-Origin": "*", "Retry-After": "60" }, json: { error: "catalogue_unavailable" } }));
    await page.reload({ waitUntil: "domcontentloaded" });
    await page.locator('[data-selector-name="locations:country"]').waitFor();
    await page.locator('[data-selector-name="locations:city"] option[value="id:900000012"]').waitFor({ state: "attached" });
    const snapshot = await page.evaluate(() => window.prayerCompanion.call("settings.getSnapshot", { section: "locations" }));
    assert.equal(snapshot.placeId, 900000012); assert.equal(snapshot.latitude, 52.3); assert.equal(snapshot.timeZoneId, "Europe/Amsterdam");
    const data = await page.evaluate(() => window.prayerCompanion.call("geo.getSnapshot", { country: "NL" }));
    assert.equal(data.complete, true);
    record("API outage reload preserves country cache, ID, coordinates and timezone");
  } else {
    const snapshot = await page.evaluate(() => window.prayerCompanion.call("settings.getSnapshot", { section: "locations" }));
    assert.ok(snapshot.places.some(p => p.city === "Amsterdam"));
    const wire = await page.evaluate(() => window.prayerCompanion.call("geo.transport", { action: "request", path: "/api/v1/geo/countries", id: "geo-runtime-verification" }));
    assert.ok([200, 503].includes(wire.status));
    record("native HTTP port and bundled fallback", String(wire.status));
  }
  await page.screenshot({ path: resolve(out, "locations.png"), fullPage: true });
  await page.evaluate(() => window.prayerCompanion.navigate("/settings/about"));
  await page.locator('[data-selector-name="about:third-party-credits"]').click();
  await page.locator('[data-selector-name="credits:page"]').waitFor();
  assert.match(await page.locator("body").innerText(), /GeoNames/);
  assert.match(await page.locator("body").innerText(), /CC BY 4.0/);
  await page.screenshot({ path: resolve(out, "credits.png"), fullPage: true });
  record("About credits button and third-party resources page");
  if (!native) {
    await page.evaluate(() => window.prayerCompanion.call("app.setLanguage", { language: "ar" }));
    await page.reload({ waitUntil: "domcontentloaded" });
    await page.locator('[data-selector-name="credits:page"]').waitFor();
    assert.match(await page.locator('[data-selector-name="settings:title"]').innerText(), /المصادر/);
    await page.screenshot({ path: resolve(out, "credits-arabic.png"), fullPage: true });
    record("Arabic credits survive reload");
  }
  await page.waitForFunction(() => (window.__prayRpcPendingCalls?.size ?? 0) === 0, null, { timeout: 30_000 });
  const meaningfulErrors = errors.filter(e => !e.includes("503") && !e.includes("429") && !e.includes("ipapi.co") && !e.includes("ipify"));
  assert.deepEqual(meaningfulErrors, []);
  const runtime = await page.evaluate(async () => {
    const urls = performance.getEntriesByType("resource").map(entry => entry.name).filter(url => /\/assets\/(main-|chunk-main).*\.js$/.test(url));
    const bundles = [];
    for (const url of new Set(urls)) {
      const bytes = await (await fetch(url)).arrayBuffer();
      const sha256 = [...new Uint8Array(await crypto.subtle.digest("SHA-256", bytes))].map(b => b.toString(16).padStart(2, "0")).join("");
      bundles.push({ url, sha256 });
    }
    const version = await (await fetch(new URL("/version.web.info", location.origin))).text();
    return { bundles, version: version.trim() };
  });
  assert.ok(runtime.bundles.length > 0);
  writeFileSync(resolve(out, "results.json"), JSON.stringify({ native, results, errors, apiRequests, runtime,
    scripts: await page.locator("script[src]").evaluateAll(nodes => nodes.map(n => n.src)) }, null, 2));
} catch (error) {
  if (page) {
    await page.screenshot({ path: resolve(out, "failure.png"), fullPage: true }).catch(() => {});
    writeFileSync(resolve(out, "failure.txt"), `${error.stack}\n${errors.join("\n")}\n${await page.locator("body").innerText().catch(() => "")}`);
  }
  throw error;
} finally {
  if (!native) await browser?.close();
  else await browser?.close().catch(() => {});
  if (app.pid && app.exitCode === null) app.kill();
}
