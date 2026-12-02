import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { resolve } from "node:path";
import { chromium } from "playwright-core";
const live = process.argv.includes("--live");
const out = resolve("../artifacts/place-search-localization", live ? "live" : "browser"); mkdirSync(out, { recursive: true });
const child = live ? null : spawn(process.execPath, ["node_modules/vite/bin/vite.js", "preview", "--host", "127.0.0.1", "--port", "4384", "--strictPort"], { windowsHide: true, stdio: "ignore" });
const browser = await chromium.launch({ executablePath: "C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", headless: true });
const context = await browser.newContext({ serviceWorkers: "block", viewport: { width: 430, height: 932 }, permissions: [], geolocation: { latitude: 52.3897613, longitude: 4.9121561 } });
const calls = [], errors = [], checks = [];
let offline = false;
const city = (id, name, originalName, countryCode = "SY", region = "محافظة حلب") => ({ id, name, originalName, countryCode, countryName: countryCode === "SY" ? "سوريا" : "هولندا", region,
  latitude: countryCode === "SY" ? 36.20124 : 52.37403, longitude: countryCode === "SY" ? 37.16117 : 4.88969, timeZoneId: countryCode === "SY" ? "Asia/Damascus" : "Europe/Amsterdam", nameIsLocalized: true });
const aleppo = city(170063, "حلب", "Aleppo"), damascus = city(170654, "دمشق", "Damascus"), amsterdam = city(2759794, "أمستردام", "Amsterdam", "NL", "شمال هولندا");
await context.route("https://api-app.rynex.nl/api/v1/geo/**", async route => {
  const url = new URL(route.request().url()); calls.push(url.pathname + url.search);
  if (offline) return route.fulfill({ status: 503, headers: { "Access-Control-Allow-Origin": "*", "Retry-After": "60" }, json: { error: "catalogue_unavailable" } });
  if (live) return route.continue();
  const ar = url.searchParams.get("lang") === "ar", q = url.searchParams.get("q") ?? "";
  let body;
  if (url.pathname.endsWith("/countries")) body = { datasetVersion: "a".repeat(64), countries: [{ code: "SY", name: ar ? "سوريا" : "Syria" }, { code: "NL", name: ar ? "هولندا" : "Netherlands" }] };
  else if (url.pathname.endsWith("/manifest")) body = { schemaVersion: 1, datasetVersion: "a".repeat(64), files: [], coverage: { SY: 0, NL: 0 } };
  else if (/\/places\/\d+$/.test(url.pathname)) { const p = [aleppo, damascus, amsterdam].find(p => url.pathname.endsWith(String(p.id))); body = { datasetVersion: "a".repeat(64), place: p }; }
  else {
    let places = /حلب|Aleppo|Halab/i.test(q) ? [aleppo, city(170045, "حلبون", "Halbun")] : /دمشق|Damascus/i.test(q) ? [damascus, city(767000, "دمشق القديمة", "Dimashq al Qadimah")] : /amsterdam|أمستردام/i.test(q) ? [amsterdam] : [];
    if (!ar) places = places.map(p => ({ ...p, name: p.originalName, countryName: p.countryCode === "SY" ? "Syria" : "Netherlands" }));
    body = { datasetVersion: "a".repeat(64), places, hasMore: false };
  }
  return route.fulfill({ status: 200, headers: { "Access-Control-Allow-Origin": "*" }, json: body });
});
await context.route("https://nominatim.openstreetmap.org/**", route => route.fulfill({ json: { lat: "52.3897613", lon: "4.9121561", address: { city: "Amsterdam", country: "nl", country_code: "nl" } } }));
await context.route("https://ipapi.co/**", route => route.fulfill({ json: { city: "Amsterdam", country_name: "Netherlands", country_code: "NL", latitude: 52.3897613, longitude: 4.9121561, timezone: "Europe/Amsterdam" } }));
const page = await context.newPage(); page.on("pageerror", e => errors.push(e.message));
const ready = () => page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60000 });
const snapshot = () => page.evaluate(() => window.prayerCompanion.call("settings.getSnapshot", { section: "locations" }));
const search = page.locator('[data-selector-name="locations:place-search"]');
async function expectFirst(query, id, label) {
  const response = !offline ? page.waitForResponse(response => {
    const url = new URL(response.url()); return url.hostname === "api-app.rynex.nl" && url.pathname.endsWith("/places") && url.searchParams.get("q") === query;
  }, { timeout: 15000 }) : undefined;
  await search.fill(query);
  if (response) await response;
  const result = page.locator('[data-selector-name="locations:search-results"] [role="option"]').first();
  await result.waitFor();
  await page.waitForFunction(({ id, label }) => {
    const first = document.querySelector('[data-selector-name="locations:search-results"] [role="option"]');
    return first?.getAttribute("data-selector-name") === `locations:search-result:${id}` && first.textContent.includes(label);
  }, { id, label });
}
try {
  const base = live ? "https://pray.rynex.nl/" : "http://127.0.0.1:4384/";
  for (let i = 0; !live && i < 80; i++) { try { if ((await fetch(base)).ok) break; } catch {} await new Promise(r => setTimeout(r, 100)); }
  await page.goto(base, { waitUntil: "domcontentloaded" }); await ready();
  if (page.url().includes("onboarding")) {
    await page.locator('[data-selector-name="onboarding:next"]').click();
    await page.locator('[data-selector-name="onboarding:next"]').click();
    const prefix = 'onboarding:location';
    const input = page.locator(`[data-selector-name="${prefix}:place-search"]`);
    const country = page.locator(`[data-selector-name="${prefix}:country"]`);
    const citySelect = page.locator(`[data-selector-name="${prefix}:city"]`);
    await input.waitFor();
    assert.ok((await input.boundingBox()).y < (await country.boundingBox()).y);
    const selectedCity = await citySelect.inputValue();
    await input.fill('Amsterdam');
    await page.locator(`[data-selector-name="${prefix}:search-result:2759794"]`).waitFor();
    assert.equal(await citySelect.inputValue(), selectedCity, 'Onboarding matches do not replace the city selector');
    assert.ok((await page.locator(`[data-selector-name="${prefix}:search-results"]`).boundingBox()).y < (await country.boundingBox()).y);
    await page.screenshot({ path: resolve(out, 'onboarding-search.png'), fullPage: true });
    checks.push('Onboarding: search and its separate matches precede both country and city selectors');
  }
  await page.evaluate(async () => {
    await window.prayerCompanion.call("app.setLanguage", { language: "ar" });
    await window.prayerCompanion.call("settings.update", { section: "locations", field: "value", value: { useGps: false, locationSource: "manual", country: "SY", countryName: "Syria", city: "Damascus", latitude: 33.5102, longitude: 36.29128, timeZoneId: "Asia/Damascus", placeId: 170654 } });
    await window.prayerCompanion.call("onboarding.complete", {});
  });
  await page.reload({ waitUntil: "domcontentloaded" }); await ready();
  await page.evaluate(() => window.prayerCompanion.navigate("/settings/locations"));
  await search.waitFor();
  assert.ok((await search.boundingBox()).y < (await page.locator('[data-selector-name="locations:country"]').boundingBox()).y);
  assert.equal(await page.locator('[data-selector-name="locations:country"] option:checked').innerText(), "سوريا");
  await expectFirst("حلب", 170063, "حلب");
  await expectFirst("Halab", 170063, "حلب");
  assert.equal((await snapshot()).placeId, 170654, "Typing cannot change selected coordinates or identity");
  await expectFirst("دمشق", 170654, "دمشق");
  await expectFirst("Amsterdam", 2759794, "أمستردام");
  assert.match(await page.locator('[data-selector-name="locations:city"] option:checked').innerText(), /دمشق/);
  assert.equal((await snapshot()).country, "SY", "Worldwide search must not auto-change the country");
  assert.equal(await page.locator('[data-selector-name="locations:search-result:170654"]').count(), 0, "Unmatched saved Damascus must not be pinned into Amsterdam results");
  await page.screenshot({ path: resolve(out, "worldwide-arabic-search.png"), fullPage: true });
  await page.locator('[data-selector-name="locations:search-result:2759794"]').click();
  await page.waitForFunction(async () => (await window.prayerCompanion.call("settings.getSnapshot", { section: "locations" })).country === "NL");
  assert.equal(await page.locator('[data-selector-name="locations:country"] option:checked').innerText(), "هولندا");
  checks.push("Arabic exact-city ranking; worldwide Amsterdam while SY selected; no forced saved result; explicit selection changes country");
  await search.fill("zznotaplace987"); await page.waitForTimeout(600);
  assert.equal(await page.locator('[data-selector-name="locations:search-results"] [role="option"]').count(), 0);
  checks.push("No-match search does not show the saved city");
  await search.fill("");
  await context.grantPermissions(["geolocation"]);
  await page.evaluate(async () => {
    await window.prayerCompanion.call("settings.update", { section: "locations", field: "value", value: { useGps: true, locationSource: "gps", country: "nl", countryName: "nl", city: "Amsterdam", latitude: 52.3897613, longitude: 4.9121561, timeZoneId: "Europe/Amsterdam", placeId: null } });
  });
  await page.reload({ waitUntil: "domcontentloaded" }); await ready(); await search.waitFor();
  let gps = await snapshot(); assert.equal(gps.country, "NL"); assert.equal(gps.latitude, 52.3897613); assert.equal(gps.longitude, 4.9121561);
  assert.equal(await page.locator('[data-selector-name="locations:country"] option:checked').innerText(), "هولندا");
  assert.match(await page.locator('[data-selector-name="locations:city"] option:checked').innerText(), /أمستردام/);
  checks.push("Lowercase nl GPS restores as NL/هولندا and أمستردام without moving precise GPS coordinates");
  await page.screenshot({ path: resolve(out, "gps-country-arabic.png"), fullPage: true });
  await page.evaluate(() => window.prayerCompanion.call("app.setLanguage", { language: "en" }));
  await page.reload({ waitUntil: "domcontentloaded" }); await ready(); await search.waitFor();
  await page.waitForFunction(() => document.querySelector('[data-selector-name="locations:country"] option:checked')?.textContent === "Netherlands");
  await expectFirst("Aleppo", 170063, "Aleppo");
  await page.evaluate(() => window.prayerCompanion.call("app.setLanguage", { language: "ar" }));
  offline = true; await page.reload({ waitUntil: "domcontentloaded" }); await ready(); await search.waitFor();
  await expectFirst("حلب", 170063, "حلب"); await expectFirst("دمشق", 170654, "دمشق"); await expectFirst("Amsterdam", 2759794, "أمستردام");
  gps = await snapshot(); assert.equal(gps.latitude, 52.3897613); assert.equal(gps.longitude, 4.9121561);
  checks.push("Language switching has no English/Arabic cache leak; bundled Arabic/English search works after API outage/reload");
  assert.deepEqual(errors, []);
  writeFileSync(resolve(out, "results.json"), JSON.stringify({ live, checks, pageErrors: errors, apiRequests: calls }, null, 2));
  for (const check of checks) console.log("PASS " + check);
} catch (error) { writeFileSync(resolve(out, "failure.json"), JSON.stringify({ url: page.url(), location: await snapshot().catch(() => null), calls, errors }, null, 2)); await page.screenshot({ path: resolve(out, "failure.png"), fullPage: true }).catch(() => {}); throw error; }
finally { await browser.close(); if (child?.exitCode === null) child.kill(); }
