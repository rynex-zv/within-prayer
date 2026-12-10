import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdirSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { chromium } from 'playwright-core';
const out = resolve('../artifacts/place-search-localization/windows'); mkdirSync(out, { recursive: true });
const app = spawn(resolve('../WithinPrayer/bin/Debug/net10.0-windows10.0.19041.0/win-x64/WithinPrayer.exe'), [], {
  windowsHide: true, stdio: 'ignore', env: { ...process.env, PRAY_AUTOMATION: 'true', PRAY_WEBVIEW2_DEBUG_PORT: '9945', PRAY_BRIDGE_TRACE: 'false' }
});
let browser, page;
try {
  for (let i = 0; i < 150; i++) { try { browser = await chromium.connectOverCDP('http://127.0.0.1:9945'); break; } catch { await new Promise(r => setTimeout(r, 400)); } }
  assert.ok(browser, 'Native debugging endpoint must open');
  const context = browser.contexts()[0];
  for (let i = 0; i < 100; i++) { page = context.pages().find(p => p.url().includes('app.prayadfree.local')); if (page) break; await new Promise(r => setTimeout(r, 200)); }
  assert.ok(page);
  console.log('Native URL', page.url());
  const ready = () => page.waitForFunction(() => window.prayerCompanion?.isReady(), null, { timeout: 60000 });
  await ready();
  console.log('Native assets', JSON.stringify(await page.locator('script[src]').evaluateAll(nodes => nodes.map(n => n.src))));
  const boot = await page.evaluate(() => window.prayerCompanion.call('app.bootstrap', {}));
  assert.equal(boot.projections.capabilities.automation, true, 'Never change real user settings');
  // Update regression tests may leave a higher-version fixture active in this isolated app ID.
  await page.evaluate(() => window.prayerCompanion.call('mauiWebber.useEmbedded', {}));
  await page.waitForTimeout(1000); await ready();
  await page.evaluate(async () => {
    await window.prayerCompanion.call('app.setLanguage', { language: 'ar' });
    await window.prayerCompanion.call('settings.update', { section: 'locations', field: 'value', value: {
      useGps: false, locationSource: 'manual', country: 'nl', countryName: 'nl', city: 'Amsterdam', placeId: null,
      latitude: 52.3897613, longitude: 4.9121561, timeZoneId: 'Europe/Amsterdam'
    } });
    await window.prayerCompanion.call('onboarding.complete', {});
  });
  await page.reload(); await ready();
  await page.evaluate(() => window.prayerCompanion.navigate('/settings/locations'));
  const country = page.locator('[data-selector-name="locations:country"]'); await country.waitFor();
  await page.waitForFunction(() => document.querySelector('[data-selector-name="locations:country"] option:checked')?.textContent === 'هولندا');
  assert.equal(await country.inputValue(), 'NL');
  assert.equal(await country.locator('option:checked').innerText(), 'هولندا');
  assert.match(await page.locator('[data-selector-name="locations:city"] option:checked').innerText(), /أمستردام/);
  const saved = await page.evaluate(() => window.prayerCompanion.call('settings.getSnapshot', { section: 'locations' }));
  assert.equal(saved.latitude, 52.3897613); assert.equal(saved.longitude, 4.9121561);
  await page.screenshot({ path: resolve(out, 'country-name.png'), fullPage: true });
  const response = await page.evaluate(() => window.prayerCompanion.call('geo.search', { country: '', q: 'Halab', language: 'ar' }));
  assert.equal(response.places[0].id, 170063); assert.equal(response.places[0].name, 'حلب');
  await page.locator('[data-selector-name="locations:place-search"]').fill('حلب');
  await page.locator('[data-selector-name="locations:search-result:170063"]').waitFor();
  await page.screenshot({ path: resolve(out, 'arabic-search.png'), fullPage: true });
  writeFileSync(resolve(out, 'results.json'), JSON.stringify({ country: saved.country, countryLabel: 'هولندا', latitude: saved.latitude, longitude: saved.longitude, searchStatus: response.status, first: response.places[0] }, null, 2));
  console.log('PASS native uppercase ISO, Arabic country/city, precise coordinates, live Arabic alias search');
} catch (error) {
  if (page) { await page.screenshot({ path: resolve(out, 'failure.png'), fullPage: true }).catch(() => {});
    writeFileSync(resolve(out, 'failure.json'), JSON.stringify({ body: await page.locator('body').innerText(), bootstrap: await page.evaluate(() => window.prayerCompanion.call('app.bootstrap', {})) }, null, 2)); }
  throw error;
} finally { await browser?.close(); app.kill(); }
