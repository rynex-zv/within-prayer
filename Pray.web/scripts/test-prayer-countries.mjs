import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { chromium } from "playwright-core";

const native = process.argv.includes("--native");
const live = process.argv.includes("--live");
const baseUrl = live ? "https://pray.rynex.nl" : "http://127.0.0.1:4382";
const out = resolve("../artifacts/prayer-country-audit", native ? "windows" : live ? "live" : "browser");
mkdirSync(out, { recursive: true });
const processHandle = live ? null : native
  ? spawn(resolve("../WithinPrayer/bin/Debug/net10.0-windows10.0.19041.0/win-x64/WithinPrayer.exe"), [], {
      windowsHide: true, stdio: "ignore", env: { ...process.env, PRAY_AUTOMATION: "true", PRAY_WEBVIEW2_DEBUG_PORT: "9942", PRAY_BRIDGE_TRACE: "false" } })
  : spawn(process.execPath, ["node_modules/vite/bin/vite.js", "preview", "--host", "127.0.0.1", "--port", "4382", "--strictPort"], { windowsHide: true, stdio: "ignore" });
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
let browser, page;
const errors = [], warnings = [];
try {
  if (native) {
    for (let i = 0; i < 150; i++) {
      try { browser = await chromium.connectOverCDP("http://127.0.0.1:9942"); break; } catch { await delay(300); }
    }
    if (!browser) throw new Error("Native debugging endpoint unavailable");
    for (let i = 0; i < 100; i++) {
      page = browser.contexts()[0].pages().find(page => page.url().includes("app.prayadfree.local"));
      if (page) break;
      await delay(200);
    }
    if (!page) throw new Error("Native app surface unavailable");
  } else {
    for (let i = 0; i < 100; i++) { try { if ((await fetch(baseUrl)).ok) break; } catch {} await delay(100); }
    browser = await chromium.launch({ executablePath: ["C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", "C:/Program Files/Google/Chrome/Application/chrome.exe"].find(existsSync), headless: true });
    const context = await browser.newContext({ serviceWorkers: "block", viewport: { width: 430, height: 932 } });
    await context.route("https://api-app.rynex.nl/**", route => route.fulfill({ status: 503, headers: { "Access-Control-Allow-Origin": "*", "Retry-After": "60" }, json: { error: "catalogue_unavailable" } }));
    page = await context.newPage();
    await page.goto(baseUrl, { waitUntil: "domcontentloaded" });
  }
  page.on("pageerror", error => errors.push(error.message));
  page.on("console", message => { if (message.type() === "error") warnings.push(message.text()); });
  await page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60_000 });
  if (native) {
    const bootstrap = await page.evaluate(() => window.prayerCompanion.call("app.bootstrap", {}));
    assert.equal(bootstrap.projections.capabilities.automation, true, "Native settings checks require automation storage");
  }
  await page.evaluate(async () => {
    const api = window.prayerCompanion;
    await api.call("app.setLanguage", { language: "ar" });
    await api.call("settings.update", { section: "locations", field: "value", value: { useGps: false, locationSource: "manual",
      country: "SY", countryName: "Syria", city: "Damascus", latitude: 33.5102, longitude: 36.29128, timeZoneId: "Asia/Damascus", placeId: 170654 } });
    await api.call("settings.update", { section: "adhan", field: "calculationMethod", value: "Auto" });
    await api.call("onboarding.complete", {});
  });
  await page.reload({ waitUntil: "domcontentloaded" });
  await page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60_000 });
  await page.evaluate(() => window.prayerCompanion.navigate("/"));
  const automatic = await page.evaluate(() => window.prayerCompanion.call("today.getSnapshot", {}));
  assert.ok(!automatic.error && automatic.todayTimings.length >= 6);
  assert.equal(automatic.calculation.selectedMethod, "Auto");
  assert.doesNotMatch(await page.locator("body").innerText(), /Arg_Param|countryCode|No automatic calculation|اختر طريقة حساب الصلاة/);
  await page.screenshot({ path: resolve(out, "syria-auto.png"), fullPage: true });
  console.log("PASS Syria Auto: prayers render after reload with geo API unavailable");
  // Exercise several formerly blocked countries through the actual shared application boundary.
  for (const [country, city, latitude, longitude, timeZoneId] of [
    ["AU", "Sydney", -33.86785, 151.20732, "Australia/Sydney"],
    ["BR", "Sao Paulo", -23.5475, -46.63611, "America/Sao_Paulo"],
    ["ZA", "Johannesburg", -26.20227, 28.04363, "Africa/Johannesburg"],
    ["SG", "Singapore", 1.28967, 103.85007, "Asia/Singapore"],
    ["IR", "Tehran", 35.69439, 51.42151, "Asia/Tehran"],
    ["CA", "Toronto", 43.6532, -79.3832, "America/Toronto"]
  ]) {
    const result = await page.evaluate(async location => {
      await window.prayerCompanion.call("settings.update", { section: "locations", field: "value", value: { ...location, useGps: false, locationSource: "manual", countryName: location.country } });
      return window.prayerCompanion.call("today.getSnapshot", {});
    }, { country, city, latitude, longitude, timeZoneId });
    assert.ok(!result.error && result.todayTimings.length >= 6, `${country}: Auto must calculate`);
    assert.equal(result.calculation.selectedMethod, "Auto");
  }
  console.log("PASS Auto through application boundary: AU, BR, ZA, SG, IR, CA");
  await page.evaluate(() => window.prayerCompanion.navigate("/?calculation=true"));
  const select = page.locator('[data-selector-name="adhan:method"]');
  await select.waitFor();
  await select.selectOption("MuslimWorldLeague");
  await page.waitForFunction(async () => (await window.prayerCompanion.call("settings.getSnapshot", { section: "adhan" })).calculationMethod === "MuslimWorldLeague");
  await page.reload({ waitUntil: "domcontentloaded" });
  await page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60_000 });
  const today = await page.evaluate(() => window.prayerCompanion.call("today.getSnapshot", {}));
  assert.ok(!today.error && today.todayTimings.length >= 6);
  assert.equal(today.calculation.selectedMethod, "MuslimWorldLeague");
  console.log("PASS explicit user-selected method persists; calculations are not blocked by the country registry");
  assert.deepEqual(errors, []);
  writeFileSync(resolve(out, "results.json"), JSON.stringify({ native, checks: ["Syria Auto renders after offline reload", "AU BR ZA SG IR CA Auto calculate", "manual override persists and calculates"], pageErrors: errors,
    consoleDiagnostics: warnings, scripts: await page.locator("script[src]").evaluateAll(nodes => nodes.map(node => node.src)),
    note: "Software country coverage and persistence checks; not official timetable certification." }, null, 2));
} catch (error) {
  await page?.screenshot({ path: resolve(out, "failure.png"), fullPage: true }).catch(() => {});
  throw error;
} finally {
  await browser?.close().catch(() => {});
  if (processHandle?.exitCode === null) processHandle.kill();
}
