import assert from 'node:assert/strict';
import { mkdirSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { chromium } from 'playwright-core';
const out = resolve('../artifacts/gps-address'); mkdirSync(out, { recursive: true });
const browser = await chromium.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
const context = await browser.newContext({ serviceWorkers: 'block', viewport: { width: 430, height: 932 } });
let failAddress = false; const errors = [], checks = [];
await context.route('https://nominatim.openstreetmap.org/**', route => failAddress
  ? route.fulfill({ status: 503, body: '{}' })
  : route.fulfill({ json: { address: { town: 'Wassenaar', country: 'Nederland', country_code: 'nl' } } }));
await context.route('https://ipapi.co/**', route => route.fulfill({ json: { city: 'Wassenaar', country_name: 'Netherlands', country_code: 'NL', latitude: 52.1439, longitude: 4.3946, timezone: 'Europe/Amsterdam' } }));
const page = await context.newPage(); page.on('pageerror', e => errors.push(e.message));
const ready = () => page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60000 });
const snapshot = () => page.evaluate(() => window.prayerCompanion.call('settings.getSnapshot', { section: 'locations' }));
const lat = 52.14396286010742, lon = 4.394692420959473;
try {
  await page.goto(process.env.PRAY_GPS_TEST_URL ?? 'https://pray.rynex.nl/', { waitUntil: 'domcontentloaded' }); await ready();
  await page.evaluate(async () => {
    await window.prayerCompanion.call('app.setLanguage', { language: 'en' });
    await window.prayerCompanion.call('settings.update', { section: 'locations', field: 'value', value: {
      useGps: false, locationSource: 'manual', country: 'NL', countryName: 'Nederland', city: 'Wassenaar',
      latitude: 52.1439, longitude: 4.3946, timeZoneId: 'Europe/Amsterdam', placeId: null
    } });
    await window.prayerCompanion.call('onboarding.complete', {});
  });
  await page.reload(); await ready();
  await page.evaluate(() => window.prayerCompanion.navigate('/settings/locations'));
  await page.locator('[data-selector-name="locations:refresh-gps"]').waitFor();
  await context.setGeolocation({ latitude: lat, longitude: lon, accuracy: 10 });
  await context.grantPermissions(['geolocation']);
  await page.locator('[data-selector-name="locations:refresh-gps"]').click();
  await page.waitForFunction(async ({ lat, lon }) => {
    const s = await window.prayerCompanion.call('settings.getSnapshot', { section: 'locations' });
    return s.locationSource === 'gps' && s.latitude === lat && s.longitude === lon;
  }, { lat, lon });
  let saved = await snapshot();
  assert.equal(saved.country, 'NL'); assert.equal(saved.city, 'Wassenaar'); assert.equal(saved.placeId, null);
  assert.equal(await page.locator('[data-selector-name="locations:country"]').inputValue(), 'NL');
  assert.equal(await page.locator('[data-selector-name="locations:country"] option:checked').innerText(), 'Netherlands');
  assert.match(await page.locator('[data-selector-name="locations:city"] option:checked').innerText(), /Wassenaar/);
  checks.push('Actual Refresh GPS retains Wassenaar/NL after a small move within the same town');
  // Repeat with a second precise fix, rather than only testing an initial lookup.
  const secondLat = lat + 0.00002;
  await context.setGeolocation({ latitude: secondLat, longitude: lon, accuracy: 10 });
  await page.locator('[data-selector-name="locations:refresh-gps"]').click();
  await page.waitForFunction(async lat => (await window.prayerCompanion.call('settings.getSnapshot', { section: 'locations' })).latitude === lat, secondLat);
  saved = await snapshot(); assert.equal(saved.city, 'Wassenaar'); assert.equal(saved.country, 'NL'); assert.equal(saved.longitude, lon);
  await page.reload(); await ready();
  await page.locator('[data-selector-name="locations:city"]').waitFor();
  assert.match(await page.locator('[data-selector-name="locations:city"] option:checked').innerText(), /Wassenaar/);
  checks.push('Second GPS fix and IndexedDB reload preserve names and exact coordinates');
  await page.screenshot({ path: resolve(out, 'gps-refreshed.png'), fullPage: true });
  failAddress = true;
  await page.locator('[data-selector-name="locations:refresh-gps"]').click();
  await page.waitForFunction(() => !document.querySelector('[data-selector-name="locations:refresh-gps"]')?.disabled);
  saved = await snapshot(); assert.equal(saved.city, 'Wassenaar'); assert.equal(saved.country, 'NL');
  checks.push('Failed subsequent reverse lookup does not erase the confirmed GPS location');
  assert.deepEqual(errors, []);
  writeFileSync(resolve(out, 'results.json'), JSON.stringify({ checks, errors, location: { country: saved.country, city: saved.city, latitude: saved.latitude, longitude: saved.longitude } }, null, 2));
  checks.forEach(check => console.log('PASS ' + check));
} catch (error) { await page.screenshot({ path: resolve(out, 'failure.png'), fullPage: true }).catch(() => {}); throw error; }
finally { await browser.close(); }
