import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { gzipSync } from "node:zlib";
import { createHash } from "node:crypto";
import ts from "typescript";

const starterText = readFileSync(new URL("../../WithinPrayer.Core/Resources/Geo/starter.json", import.meta.url), "utf8");
const labelsText = readFileSync(new URL("../../WithinPrayer.Core/Resources/Geo/display-names.ar.json", import.meta.url), "utf8");
const textSource = readFileSync(new URL("../src/lib/geoPlaceText.ts", import.meta.url), "utf8")
  .replace(/^import labelsText.*$/m, `const labelsText = ${JSON.stringify(labelsText)};`);
const textJs = ts.transpileModule(textSource, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ES2022 } }).outputText;
const textUrl = `data:text/javascript;base64,${Buffer.from(textJs).toString("base64")}`;
const source = readFileSync(new URL("../src/native/geoCatalogueBackend.ts", import.meta.url), "utf8")
  .replace(/^import starterText.*$/m, `const starterText = ${JSON.stringify(starterText)};`)
  .replace(/^import .* from "@\/lib\/geoPlaceText";$/m, `const { geoLanguage, countryCode, countryName, placeName, placeMatchRank, normalizePlaceText } = await import(${JSON.stringify(textUrl)});`);
const js = ts.transpileModule(source, { compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ES2022 } }).outputText;
const { GeoCatalogueBackend, decodeOffline, mergePlaces } = await import(`data:text/javascript;base64,${Buffer.from(js).toString("base64")}`);
const version = "a".repeat(64);
const base = "/api/v1/geo/";
const settle = async backend => {
  for (let i = 0; i < 100; i++) {
    await new Promise(resolve => setTimeout(resolve, 5));
    const snapshot = await backend.handle("geo.getSnapshot", { country: "NL" });
    if (!snapshot.loading) return snapshot;
  }
  throw new Error("Country load did not finish");
};
const offline = (id, name = "Same name") => ({ schemaVersion: 1, datasetVersion: version, countries: [["NL", "Netherlands"]],
  timezones: ["Europe/Amsterdam"], regions: ["Test region"], rows: [[id, name, 0, 0, 52.1, 5.2, 0]] });
function archive(raw, filename) {
  const text = JSON.stringify(raw); const bytes = gzipSync(text);
  return { info: { url: `${base}files/${version}/${filename}.json.gz`, recordCount: raw.rows.length,
    compressedBytes: bytes.length, uncompressedBytes: Buffer.byteLength(text), sha256: createHash("sha256").update(bytes).digest("hex") },
    response: { status: 200, binary: true, body: bytes.toString("base64") } };
}
function fixture(routes = {}, saved = new Map()) {
  const calls = [];
  return { saved, calls, port: { read: async key => saved.get(key), write: async (key, value) => saved.set(key, structuredClone(value)),
    request: async (path, etag, signal) => {
      calls.push({ path, etag });
      const route = routes[path];
      if (typeof route === "function") return route({ etag, signal });
      return route ?? { status: 503, body: '{"error":"catalogue_unavailable"}', retryAfter: "60" };
    } } };
}
const bundled = decodeOffline(JSON.parse(starterText));
assert.ok(Buffer.byteLength(starterText) < 300_000);
assert.ok(gzipSync(starterText).length < 300_000);
assert.ok(bundled.countries.length > 200 && bundled.places.length > 500);
assert.equal(mergePlaces(decodeOffline(offline(1)).places, decodeOffline(offline(2)).places).length, 2, "Names are not identity keys");
assert.throws(() => decodeOffline({ ...offline(1), rows: [[1, "bad", 99, 0, 52, 5, 0]] }));
assert.throws(() => decodeOffline({ ...offline(1), rows: [[1, "bad", 0, 0, 200, 5, 0]] }));

// First-run API outage: bundled countries/places remain available; retry delay survives reload.
{
  const f = fixture(); const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.initialize");
  await new Promise(resolve => setTimeout(resolve, 10));
  const snapshot = await backend.handle("geo.getSnapshot", { country: "NL" });
  assert.ok(snapshot.places.length > 0);
  assert.equal(snapshot.status, "unavailable");
  await backend.handle("geo.search", { country: "NL", q: "Ut" });
  assert.equal(f.calls.length, 1, "503 must not be retried on each keystroke");
  const reloaded = new GeoCatalogueBackend(f.port, () => {});
  await reloaded.handle("geo.initialize"); await new Promise(resolve => setTimeout(resolve, 10));
  assert.equal(f.calls.length, 1, "Persist Retry-After across reload");
}

// Country selection loads every chunk, verifies it, persists atomically, and supports offline reload.
{
  const a = archive(offline(900001), "NL-0"), b = archive(offline(900002), "NL-1");
  const manifest = { schemaVersion: 1, datasetVersion: version, files: [b.info, a.info], coverage: { NL: 2 } };
  const f = fixture({ [base + "manifest"]: { status: 200, body: JSON.stringify(manifest) },
    [a.info.url]: a.response, [b.info.url]: b.response });
  const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.loadCountry", { country: "NL" });
  const snapshot = await settle(backend);
  assert.equal(snapshot.complete, true);
  assert.equal(snapshot.places.filter(p => p.name === "Same name").length, 2);
  assert.ok(f.saved.has("country-NL"));
  const down = fixture({}, f.saved), reloaded = new GeoCatalogueBackend(down.port, () => {});
  assert.equal((await reloaded.handle("geo.getSnapshot", { country: "NL" })).complete, true, "Restore a downloaded country without requiring selection or a network call");
  assert.equal(down.calls.length, 0);
  await reloaded.handle("geo.loadCountry", { country: "NL" });
  assert.equal((await settle(reloaded)).complete, true);
  assert.equal((await reloaded.handle("geo.getSnapshot", { country: "NL", q: "Same" })).places.length, 2);
}

// A damaged later chunk cannot replace a complete cached country.
{
  const a = archive(offline(900003), "NL-0"), b = archive(offline(900004), "NL-1");
  b.info.sha256 = "f".repeat(64);
  const old = { version: "old", places: decodeOffline(offline(900099, "Previously saved village")).places };
  const f = fixture({ [base + "manifest"]: { status: 200, body: JSON.stringify({ schemaVersion: 1, datasetVersion: version, files: [a.info, b.info], coverage: { NL: 2 } }) },
    [a.info.url]: a.response, [b.info.url]: b.response }, new Map([["country-NL", old]]));
  const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.loadCountry", { country: "NL" });
  const snapshot = await settle(backend);
  assert.equal(snapshot.complete, true);
  assert.ok(snapshot.places.some(p => p.id === 900099));
  assert.equal(f.saved.get("country-NL").version, "old");
}

// Storage quota failures must not replace the previous complete country marker with missing chunks.
{
  const a = archive(offline(900080), "NL-0");
  const old = { version: "old", places: decodeOffline(offline(900079)).places };
  const f = fixture({ [base + "manifest"]: { status: 200, body: JSON.stringify({ schemaVersion: 1, datasetVersion: version, files: [a.info], coverage: { NL: 1 } }) },
    [a.info.url]: a.response }, new Map([["country-NL", old]]));
  const original = f.port.write;
  f.port.write = async (key, value) => { if (key.startsWith("chunk-")) throw new Error("Quota exceeded"); return original(key, value); };
  const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.loadCountry", { country: "NL" }); await settle(backend);
  assert.equal(f.saved.get("country-NL").version, "old");
}

// Interrupted/rate-limited country loads reuse previously verified chunks.
{
  const a = archive(offline(900051), "NL-0"), b = archive(offline(900052), "NL-1");
  let limited = true;
  const f = fixture({ [base + "manifest"]: { status: 200, body: JSON.stringify({ schemaVersion: 1, datasetVersion: version, files: [a.info, b.info], coverage: { NL: 2 } }) },
    [a.info.url]: a.response, [b.info.url]: () => limited ? { status: 429, body: "{}", retryAfter: "60" } : b.response });
  const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.loadCountry", { country: "NL" });
  assert.equal((await settle(backend)).complete, false);
  assert.ok(f.saved.has(`chunk-${a.info.sha256}`));
  limited = false;
  const realNow = Date.now; Date.now = () => realNow() + 61_000;
  try { await backend.handle("geo.loadCountry", { country: "NL" }); assert.equal((await settle(backend)).complete, true); }
  finally { Date.now = realNow; }
  assert.equal(f.calls.filter(call => call.path === a.info.url).length, 1, "Resume must reuse already verified chunks");
}

// Never download a server starter larger than the app's 300 KB budget. No country packs at startup.
{
  const f = fixture({ [base + "countries"]: { status: 200, body: JSON.stringify({ datasetVersion: version, countries: [{ code: "NL", name: "Netherlands" }] }) },
    [base + "manifest"]: { status: 200, body: JSON.stringify({ schemaVersion: 1, datasetVersion: version, coverage: { NL: 1 },
      files: [{ url: `${base}files/${version}/starter.json.gz`, compressedBytes: 400_000, uncompressedBytes: 1_000_000 }] }) } });
  const backend = new GeoCatalogueBackend(f.port, () => {});
  await backend.handle("geo.initialize"); await new Promise(resolve => setTimeout(resolve, 20));
  assert.equal(f.calls.length, 2);
  assert.ok(f.calls.every(c => !c.path.includes("/files/")));
}

// 200 empty and 429 are distinct; 5-minute ETag revalidation reuses a 304 body.
{
  const searchPath = base + "places?q=zznonexistent&country=NL&limit=20&lang=en";
  let count = 0;
  const f = fixture({ [searchPath]: ({ etag }) => {
    count++; return etag ? { status: 304, body: "" } : { status: 200, etag: '"v1"', body: JSON.stringify({ datasetVersion: version, places: [], hasMore: false }) };
  } });
  const backend = new GeoCatalogueBackend(f.port, () => {});
  assert.equal((await backend.handle("geo.search", { country: "NL", q: "zznonexistent" })).status, "online");
  assert.equal((await backend.handle("geo.search", { country: "NL", q: "zznonexistent" })).places.length, 0);
  assert.equal(count, 1);
  const realNow = Date.now; Date.now = () => realNow() + 301_000;
  try { await backend.handle("geo.search", { country: "NL", q: "zznonexistent" }); } finally { Date.now = realNow; }
  assert.equal(count, 2); assert.equal(f.calls[1].etag, '"v1"');
  const limited = fixture({ [searchPath]: { status: 429, body: "{}", retryAfter: "60" } });
  const limitedBackend = new GeoCatalogueBackend(limited.port, () => {});
  assert.equal((await limitedBackend.handle("geo.search", { country: "NL", q: "zznonexistent" })).status, "rateLimited");
  await limitedBackend.handle("geo.search", { country: "NL", q: "zzanother" });
  assert.equal(limited.calls.length, 1);
}
// Arabic queries and labels are available locally; wire caches remain language-specific.
{
  const f = fixture(), backend = new GeoCatalogueBackend(f.port, () => {});
  const arabic = await backend.handle("geo.getSnapshot", { country: "sy", q: "حَلَب", language: "ar" });
  assert.equal(arabic.places[0].id, 170063);
  assert.equal(arabic.places[0].name, "حلب");
  assert.equal(arabic.countries.find(c => c.code === "NL").name, "هولندا");
  const english = await backend.handle("geo.getSnapshot", { country: "SY", q: "Aleppo", language: "en" });
  assert.equal(english.places[0].name, "Aleppo");
  const global = await backend.handle("geo.getSnapshot", { q: "Amsterdam", language: "ar" });
  assert.ok(global.places.some(p => p.id === 2759794 && p.name === "أمستردام"));
  assert.equal(f.calls.length, 0, "Local text and labels never require API access");
}
{
  const arabicPath = base + "places?" + new URLSearchParams({ q: "حلب", limit: "20", lang: "ar" });
  const englishPath = base + "places?" + new URLSearchParams({ q: "حلب", limit: "20", lang: "en" });
  const sy = { countryCode: "SY", countryName: "سوريا", region: "محافظة حلب", timeZoneId: "Asia/Damascus", latitude: 36.2, longitude: 37.16 };
  const translated = [{ ...sy, id: 170063, name: "حلب", originalName: "Aleppo", nameIsLocalized: true },
    { ...sy, id: 999777, name: "قرية موثقة", originalName: "Verified village", nameIsLocalized: true }];
  const f = fixture({ [arabicPath]: { status: 200, body: JSON.stringify({ datasetVersion: version, places: translated, hasMore: false }) },
    [englishPath]: { status: 200, body: JSON.stringify({ datasetVersion: version, places: [{ ...sy, id: 170063, name: "Aleppo" }], hasMore: false }) } });
  const backend = new GeoCatalogueBackend(f.port, () => {});
  const ar = await backend.handle("geo.search", { q: "حلب", language: "ar" });
  assert.deepEqual(ar.places.slice(0, 2).map(p => p.id), [170063, 999777], "Server alias/population ranking is retained");
  const en = await backend.handle("geo.search", { q: "حلب", language: "en" });
  assert.equal(en.places[0].name, "Aleppo");
  assert.equal(f.calls.length, 2, "English must not reuse an Arabic response");
  const reloaded = new GeoCatalogueBackend(fixture({}, f.saved).port, () => {});
  const cached = await reloaded.handle("geo.getSnapshot", { country: "SY", q: "قرية", language: "ar" });
  assert.equal(cached.places[0].id, 999777);
  assert.equal(cached.places[0].name, "قرية موثقة");
  const untranslated = await reloaded.handle("geo.getSnapshot", { country: "SY", q: "Verified", language: "en" });
  assert.equal(untranslated.places[0].name, "Verified village");
  assert.equal(untranslated.places[0].region, "", "An Arabic region is not leaked into an English cache");
}
console.log(`Geo catalogue checks passed: ${bundled.countries.length} countries, ${bundled.places.length} places, ${Buffer.byteLength(starterText)} raw / ${gzipSync(starterText).length} gzip bytes.`);
