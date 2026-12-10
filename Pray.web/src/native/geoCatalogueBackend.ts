import { geoLanguage, countryCode, countryName, placeName, placeMatchRank, normalizePlaceText } from "@/lib/geoPlaceText";
import starterText from "../../../WithinPrayer.Core/Resources/Geo/starter.json?raw";

export type GeoCountry = { code: string; name: string; originalName?: string };
export type GeoPlace = { id: number; name: string; countryCode: string; countryName: string; region: string; latitude: number; longitude: number; timeZoneId: string; originalName?: string; displayLanguage?: string; nameIsLocalized?: boolean };
export type GeoStatus = "local" | "online" | "offline" | "unavailable" | "rateLimited" | "error";
export type GeoSnapshot = { countries: GeoCountry[]; places: GeoPlace[]; status: GeoStatus; complete: boolean; loading: boolean; loaded: number; total: number; hasMore: boolean };
type OfflineFile = { schemaVersion: number; datasetVersion: string; countries: string[][]; timezones: string[]; regions: string[]; rows: [number, string, number, number, number, number, number][] };
type FileInfo = { url: string; recordCount: number; compressedBytes: number; uncompressedBytes: number; sha256: string };
type Manifest = { schemaVersion: number; datasetVersion: string; files: FileInfo[]; coverage: Record<string, number> };
export type GeoWireResponse = { status: number; body: string; etag?: string; retryAfter?: string; binary?: boolean;
  archive?: { compressedBytes: number; uncompressedBytes: number; sha256: string } };
export type GeoPort = {
  request(path: string, etag?: string, signal?: AbortSignal, archive?: FileInfo): Promise<GeoWireResponse>;
  read(key: string): Promise<unknown>;
  write(key: string, value: unknown): Promise<void>;
};
const HOST = "https://api-app.rynex.nl";
const BASE = "/api/v1/geo/";
export const GEO_CHANGED = "pray:geo-catalogue-changed";
const FIVE_MINUTES = 300_000;
const STARTER_BUDGET = 300_000; // Both compressed and decoded representations must be below 300 KB.

export function decodeOffline(value: unknown): { countries: GeoCountry[]; places: GeoPlace[]; datasetVersion: string } {
  const data = value as OfflineFile;
  if (data?.schemaVersion !== 1 || typeof data.datasetVersion !== "string" || !Array.isArray(data.rows) || !Array.isArray(data.countries) || !Array.isArray(data.timezones) || !Array.isArray(data.regions)) throw new Error("Unsupported place catalogue.");
  const countries = data.countries.map(row => {
    if (!Array.isArray(row) || !/^[A-Z]{2}$/.test(row[0]) || typeof row[1] !== "string") throw new Error("Invalid country dictionary.");
    return { code: row[0], name: row[1] };
  });
  const places = data.rows.map(row => {
    if (!Array.isArray(row) || row.length !== 7 || ![row[2], row[3], row[6]].every(index => Number.isInteger(index) && index >= 0)) throw new Error("Invalid dictionary index.");
    const country = countries[row[2]];
    const place = { id: row[0], name: row[1], countryCode: country?.code, countryName: country?.name,
      region: data.regions[row[3]], latitude: row[4], longitude: row[5], timeZoneId: data.timezones[row[6]] };
    if (!validPlace(place)) throw new Error("Invalid place row.");
    return place;
  });
  return { countries, places, datasetVersion: data.datasetVersion };
}

export function validPlace(value: unknown): value is GeoPlace {
  const p = value as GeoPlace;
  return !!p && Number.isSafeInteger(p.id) && p.id > 0 && typeof p.name === "string" && !!p.name.trim()
    && typeof p.countryCode === "string" && /^[A-Z]{2}$/.test(p.countryCode) && typeof p.countryName === "string"
    && typeof p.region === "string" && typeof p.timeZoneId === "string" && !!p.timeZoneId
    && Number.isFinite(p.latitude) && Math.abs(p.latitude) <= 90 && Number.isFinite(p.longitude) && Math.abs(p.longitude) <= 180;
}
const normalize = normalizePlaceText;
export function mergePlaces(...groups: GeoPlace[][]): GeoPlace[] {
  return [...new Map(groups.flat().filter(validPlace).map(place => [place.id, place])).values()];
}

/** Shared optional catalogue backend. Settings remain in Core/native repositories. All data here is evictable cache. */
export class GeoCatalogueBackend {
  private readonly bundled = decodeOffline(JSON.parse(starterText));
  private countries = this.bundled.countries;
  private starter = this.bundled.places;
  private packs = new Map<string, { places: GeoPlace[]; version: string }>();
  private restoredCountries = new Set<string>();
  private loading = new Map<string, { loaded: number; total: number }>();
  private responses = new Map<string, { data: unknown; etag?: string; at: number }>();
  private inFlight = new Map<string, Promise<unknown>>();
  private hydrated?: Promise<void>;
  private initializing = new Map<string, Promise<void>>();
  private arabicLabels = new Map<number, GeoPlace>();
  private status: GeoStatus = "local";
  private retryAt = 0;
  private failures = 0;
  private searchController?: AbortController;
  private searchKey = "";

  constructor(private port: GeoPort, private changed = () => window.dispatchEvent(new Event(GEO_CHANGED))) {}

  async handle(method: string, payload: { country?: string; q?: string; language?: string; id?: number | null } = {}): Promise<unknown> {
    await (this.hydrated ??= this.hydrate());
    const candidate = countryCode(payload.country);
    const country = /^[A-Z]{2}$/.test(candidate) ? candidate : "";
    const language = geoLanguage(payload.language);
    const q = typeof payload.q === "string" ? payload.q.slice(0, 200) : "";
    if (country) await this.restoreCountry(country);
    switch (method) {
      case "geo.initialize":
        if (!this.initializing.has(language) && Date.now() >= this.retryAt) {
          this.initializing.set(language, this.initialize().finally(() => { this.initializing.delete(language); this.changed(); }));
        }
        return this.snapshot(country, q, language);
      case "geo.getSnapshot": return this.snapshot(country, q, language);
      case "geo.loadCountry":
        if (country && !this.loading.has(country)) {
          this.loading.set(country, { loaded: 0, total: 0 });
          void this.loadCountry(country).finally(() => { this.loading.delete(country); this.changed(); });
        }
        return this.snapshot(country, q, language);
      case "geo.search": return this.search(country, q, language);
      case "geo.cancelSearch":
        if (this.searchKey === `${language}|${country}|${normalize(q)}`) this.searchController?.abort();
        return this.snapshot(country, q, language);
      default: throw new Error("Unknown place operation.");
    }
  }

  private present(place: GeoPlace, language: string): GeoPlace {
    const translated = language === "ar" ? this.arabicLabels.get(place.id) : undefined;
    const label = translated ?? place;
    return { ...place, name: placeName(label, language), originalName: label.originalName ?? place.originalName ?? place.name,
      region: translated?.region ?? place.region, countryCode: countryCode(place.countryCode),
      countryName: countryName(place.countryCode, place.countryName, language), displayLanguage: language };
  }

  private snapshot(country: string, q = "", language = "en"): GeoSnapshot {
    const query = normalize(q);
    const packs = country ? [this.packs.get(country)?.places ?? []] : [...this.packs.values()].map(pack => pack.places);
    const originals = mergePlaces(this.starter, ...packs);
    const knownIds = new Set(originals.map(place => place.id));
    const remembered = [...this.arabicLabels.values()].filter(place => !knownIds.has(place.id))
      .map(place => ({ ...place, name: place.originalName ?? place.name, region: "", displayLanguage: "en" }));
    let places = [...originals, ...remembered]
      .filter(p => !country || countryCode(p.countryCode) === country).map(p => this.present(p, language));
    if (query) places = places.filter(p => Number.isFinite(placeMatchRank(p, q, language)))
      .sort((a, b) => placeMatchRank(a, q, language) - placeMatchRank(b, q, language));
    const progress = this.loading.get(country);
    return { countries: this.countries.map(c => ({ ...c, name: countryName(c.code, c.name, language) })), places: places.slice(0, 100), status: this.status,
      complete: this.packs.has(country), loading: !!progress, loaded: progress?.loaded ?? 0, total: progress?.total ?? 0, hasMore: places.length > 100 };
  }

  private async rememberArabic(places: GeoPlace[]) {
    for (const place of places) this.arabicLabels.set(place.id, { ...place, displayLanguage: "ar" });
    while (this.arabicLabels.size > 200) this.arabicLabels.delete(this.arabicLabels.keys().next().value!);
    await this.save("labels-ar", [...this.arabicLabels.values()]);
  }

  private async hydrate() {
    try {
      const cached = await this.port.read("starter") as OfflineFile | undefined;
      if (cached && new TextEncoder().encode(JSON.stringify(cached)).length < STARTER_BUDGET) {
        const decoded = decodeOffline(cached);
        this.starter = mergePlaces(this.starter, decoded.places);
        this.countries = this.mergeCountries(decoded.countries);
      }
      const countries = await this.port.read("countries") as GeoCountry[] | undefined;
      if (Array.isArray(countries) && countries.every(c => /^[A-Z]{2}$/.test(c.code) && typeof c.name === "string")) this.countries = this.mergeCountries(countries);
      const labels = await this.port.read("labels-ar");
      if (Array.isArray(labels)) for (const place of labels.filter(validPlace).slice(-200)) this.arabicLabels.set(place.id, { ...place, displayLanguage: "ar" });
      const retry = await this.port.read("retry") as { at?: number; status?: GeoStatus } | undefined;
      if (retry && typeof retry.at === "number" && retry.at > Date.now() && retry.at < Date.now() + 3_600_000) {
        this.retryAt = retry.at; this.status = retry.status ?? "unavailable";
      }
    } catch { /* Corrupt/unsupported caches never replace bundled data or the saved location. */ }
  }

  private mergeCountries(countries: GeoCountry[]) {
    return [...new Map([...this.countries, ...countries].map(country => [country.code, country])).values()].sort((a, b) => a.name.localeCompare(b.name));
  }

  private async initialize() {
    try {
      const data = await this.json<{ datasetVersion: string; countries: GeoCountry[] }>(BASE + "countries");
      if (!data.datasetVersion || !Array.isArray(data.countries) || !data.countries.every(c => /^[A-Z]{2}$/.test(c.code) && typeof c.name === "string")) throw new Error("Invalid countries.");
      this.countries = this.mergeCountries(data.countries.map(country => ({ code: country.code, name: country.originalName ?? country.name })));
      await this.save("countries", this.countries);
      this.changed();
      const manifest = await this.manifest();
      const file = manifest.files.find(file => file.url.endsWith("/starter.json.gz"));
      // The server starter may be up to 2 MB. Never fetch it if it cannot fit our much smaller budget.
      if (file && file.compressedBytes < STARTER_BUDGET && file.uncompressedBytes < STARTER_BUDGET) {
        const raw = await this.offlineFile(file, manifest.datasetVersion);
        const decoded = decodeOffline(raw);
        this.starter = mergePlaces(this.bundled.places, decoded.places);
        await this.save("starter", raw);
      }
    } catch { if (this.status === "online") this.status = "error"; }
  }

  private async loadCountry(country: string) {
    try {
      const manifest = await this.manifest();
      if (this.packs.get(country)?.version === manifest.datasetVersion) return;
      const files = manifest.files.filter(file => new RegExp(`/${country}-[0-9]+\\.json\\.gz$`).test(file.url));
      const expected = manifest.coverage[country];
      if (!Number.isSafeInteger(expected) || expected < 0 || (!files.length && expected > 0)) throw new Error("Incomplete country manifest.");
      const progress = this.loading.get(country)!;
      progress.total = expected; this.changed();
      let places: GeoPlace[] = [];
      const chunkKeys: string[] = [];
      let persistable = true;
      for (const file of files) {
        const key = `chunk-${file.sha256}`;
        let raw: OfflineFile | undefined;
        try {
          const cached = await this.port.read(key) as OfflineFile | undefined;
          if (cached?.datasetVersion === manifest.datasetVersion && cached.rows?.length === file.recordCount) { decodeOffline(cached); raw = cached; }
        } catch { /* Re-fetch a corrupt staged chunk. */ }
        if (!raw) {
          raw = await this.offlineFile(file, manifest.datasetVersion);
          if (!await this.save(key, raw)) persistable = false; // Retain verified chunks for resumable downloads.
        }
        const decoded = decodeOffline(raw);
        if (decoded.places.some(p => p.countryCode !== country)) throw new Error("Incorrect country pack.");
        places = mergePlaces(places, decoded.places);
        chunkKeys.push(key);
        progress.loaded = places.length; this.changed();
      }
      if (places.length !== expected) throw new Error("Country pack coverage mismatch.");
      const pack = { places, version: manifest.datasetVersion };
      // Replace only after every chunk and the total coverage have been verified.
      this.packs.set(country, pack);
      if (persistable) await this.save(`country-${country}`, { version: manifest.datasetVersion, chunkKeys, count: places.length });
    } catch { if (this.status === "online") this.status = "error"; /* Preserve last complete pack. */ }
  }

  private async restoreCountry(country: string) {
    if (this.restoredCountries.has(country)) return;
    this.restoredCountries.add(country);
    try {
      const cached = await this.port.read(`country-${country}`) as { places?: GeoPlace[]; version: string; chunkKeys?: string[]; count?: number } | undefined;
      if (!cached || typeof cached.version !== "string") return;
      if (Array.isArray(cached.places) && cached.places.every(p => validPlace(p) && p.countryCode === country)) {
        this.packs.set(country, { places: cached.places, version: cached.version });
      } else if (Array.isArray(cached.chunkKeys) && cached.chunkKeys.every(key => /^chunk-[a-f0-9]{64}$/.test(key))) {
        let places: GeoPlace[] = [];
        for (const key of cached.chunkKeys) {
          const decoded = decodeOffline(await this.port.read(key));
          if (decoded.datasetVersion !== cached.version || decoded.places.some(p => p.countryCode !== country)) return;
          places = mergePlaces(places, decoded.places);
        }
        if (places.length === cached.count) this.packs.set(country, { places, version: cached.version });
      }
    } catch { /* Corrupt/evicted country cache falls back to the bundled list. */ }
  }

  private async search(country: string, q: string, language = "en"): Promise<GeoSnapshot> {
    const local = this.snapshot(country, q, language);
    const key = `${language}|${country}|${normalize(q)}`;
    if (key !== this.searchKey) { this.searchController?.abort(); this.searchKey = key; }
    if ([...normalize(q)].length < 2) return local;
    const controller = new AbortController();
    this.searchController = controller;
    try {
      const path = BASE + "places?" + new URLSearchParams({ q, ...(country ? { country } : {}), limit: "20", lang: language });
      const data = await this.json<{ datasetVersion: string; places: GeoPlace[]; hasMore: boolean }>(path, controller.signal);
      if (!data.datasetVersion || !Array.isArray(data.places) || !data.places.every(validPlace) || typeof data.hasMore !== "boolean") throw new Error("Invalid search response.");
      if (controller.signal.aborted || this.searchKey !== key) return local;
      if (language === "ar") await this.rememberArabic(data.places);
      // Preserve the server's alias/exact/population ranking. Add only additional local IDs afterwards.
      const remote = data.places.map(place => this.present({ ...place, displayLanguage: language }, language));
      const ids = new Set(remote.map(place => place.id));
      return { ...this.snapshot(country, q, language), places: [...remote, ...local.places.filter(place => !ids.has(place.id))],
        hasMore: data.hasMore || local.hasMore, status: "online" };
    } catch { return { ...local, status: this.status }; }
  }

  private async manifest(): Promise<Manifest> {
    const data = await this.json<Manifest>(BASE + "manifest");
    if (data.schemaVersion !== 1 || !/^[a-f0-9]{64}$/.test(data.datasetVersion) || !Array.isArray(data.files) || !data.coverage) throw new Error("Unsupported manifest.");
    return data;
  }

  private async offlineFile(file: FileInfo, version: string): Promise<OfflineFile> {
    const url = new URL(file.url, HOST);
    if (url.origin !== HOST || !url.pathname.startsWith(`${BASE}files/${version}/`) || !/^[a-f0-9]{64}$/.test(file.sha256)
      || !Number.isSafeInteger(file.compressedBytes) || file.compressedBytes <= 0 || !Number.isSafeInteger(file.uncompressedBytes) || file.uncompressedBytes <= 0
      || file.uncompressedBytes > 20_000_000) throw new Error("Invalid offline file metadata.");
    const response = await this.request(url.pathname, undefined, undefined, file);
    // Native hosts verify/decompress using .NET so older phone WebViews need neither WebCrypto nor gzip streams.
    if (response.status === 200 && response.archive) {
      if (response.archive.compressedBytes !== file.compressedBytes || response.archive.uncompressedBytes !== file.uncompressedBytes || response.archive.sha256 !== file.sha256) throw new Error("Native archive verification failed.");
      const data = JSON.parse(response.body) as OfflineFile;
      if (data.datasetVersion !== version || data.rows?.length !== file.recordCount) throw new Error("Archive version/count mismatch.");
      decodeOffline(data);
      return data;
    }
    if (response.status !== 200 || !response.binary) throw new Error("Invalid archive response.");
    const bytes = Uint8Array.from(atob(response.body), c => c.charCodeAt(0));
    if (bytes.length !== file.compressedBytes) throw new Error("Archive size mismatch.");
    const hash = [...new Uint8Array(await crypto.subtle.digest("SHA-256", bytes))].map(b => b.toString(16).padStart(2, "0")).join("");
    if (hash !== file.sha256) throw new Error("Archive checksum mismatch.");
    const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip"));
    const reader = stream.getReader();
    const chunks: Uint8Array[] = []; let size = 0;
    while (true) {
      const { done, value } = await reader.read(); if (done) break;
      size += value.length;
      if (size > file.uncompressedBytes) { await reader.cancel(); throw new Error("Decoded file exceeds manifest size."); }
      chunks.push(value);
    }
    if (size !== file.uncompressedBytes) throw new Error("Decoded file size mismatch.");
    const text = await new Blob(chunks as BlobPart[]).text();
    const data = JSON.parse(text) as OfflineFile;
    if (data.datasetVersion !== version || data.rows?.length !== file.recordCount) throw new Error("Archive version/count mismatch.");
    decodeOffline(data);
    return data;
  }

  private async json<T>(path: string, signal?: AbortSignal): Promise<T> {
    const cached = this.responses.get(path);
    if (cached && Date.now() - cached.at < FIVE_MINUTES) return cached.data as T;
    if (this.inFlight.has(path)) return this.inFlight.get(path) as Promise<T>;
    const task = (async () => {
      const response = await this.request(path, cached?.etag, signal);
      if (response.status === 304 && cached) { cached.at = Date.now(); return cached.data as T; }
      if (response.status !== 200) throw new Error(`Place API: ${response.status}`);
      const data = JSON.parse(response.body) as T;
      this.responses.set(path, { data, etag: response.etag, at: Date.now() });
      // Search responses are deliberately small and bounded in memory.
      if (this.responses.size > 80) this.responses.delete(this.responses.keys().next().value!);
      return data;
    })();
    this.inFlight.set(path, task);
    try { return await task; } finally { this.inFlight.delete(path); }
  }

  private async request(path: string, etag?: string, signal?: AbortSignal, archive?: FileInfo): Promise<GeoWireResponse> {
    if (Date.now() < this.retryAt) throw new Error("Place API retry delayed.");
    try {
      const response = await this.port.request(path, etag, signal, archive);
      if (response.status === 429 || response.status >= 500) {
        this.status = response.status === 429 ? "rateLimited" : "unavailable";
        const seconds = Number(response.retryAfter);
        const retryDate = Date.parse(response.retryAfter ?? "");
        const delay = Number.isFinite(seconds) && seconds > 0 ? seconds * 1000 : Number.isFinite(retryDate) ? retryDate - Date.now() : 60_000;
        this.retryAt = Date.now() + Math.max(1000, delay, Math.min(300_000, 10_000 * 2 ** this.failures++));
        await this.save("retry", { at: this.retryAt, status: this.status });
      } else if (response.status === 200 || response.status === 304) {
        this.status = "online"; this.failures = 0;
      }
      return response;
    } catch (error) {
      if (signal?.aborted) throw error;
      if (Date.now() >= this.retryAt) {
        this.status = typeof navigator !== "undefined" && !navigator.onLine ? "offline" : "error";
        this.retryAt = Date.now() + Math.min(300_000, 15_000 * 2 ** this.failures++);
        await this.save("retry", { at: this.retryAt, status: this.status });
      }
      throw error;
    }
  }

  private async save(key: string, value: unknown) {
    try { await this.port.write(key, value); return true; } catch { return false; /* Cache storage is optional. */ }
  }
}

export function createBrowserGeoPort(): GeoPort {
  const cache = async (key: string, value?: unknown) => {
    const db = await new Promise<IDBDatabase>((resolve, reject) => {
      const request = indexedDB.open("prayer-companion-geo-cache", 1);
      request.onupgradeneeded = () => request.result.createObjectStore("entries");
      request.onsuccess = () => resolve(request.result); request.onerror = () => reject(request.error);
    });
    try {
      return await new Promise<unknown>((resolve, reject) => {
        const tx = db.transaction("entries", value === undefined ? "readonly" : "readwrite");
        const store = tx.objectStore("entries");
        const request = value === undefined ? store.get(key) : store.put(value, key);
        tx.oncomplete = () => resolve(request.result); tx.onerror = () => reject(tx.error); tx.onabort = () => reject(tx.error);
      });
    } finally { db.close(); }
  };
  return {
    read: key => cache(key), write: async (key, value) => { await cache(key, value); },
    request: async (path, etag, signal) => {
      const controller = new AbortController();
      const abort = () => controller.abort(); signal?.addEventListener("abort", abort, { once: true });
      if (signal?.aborted) controller.abort();
      const timer = setTimeout(abort, 15_000);
      try {
        const response = await fetch(new URL(path, HOST), { credentials: "omit", signal: controller.signal,
          headers: etag ? { "If-None-Match": etag } : {} });
        const binary = path.endsWith(".json.gz") && response.ok;
        const bytes = binary ? new Uint8Array(await response.arrayBuffer()) : undefined;
        let body = "";
        if (bytes) for (let i = 0; i < bytes.length; i += 0x8000) body += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
        return { status: response.status, body: bytes ? btoa(body) : await response.text(), binary,
          etag: response.headers.get("ETag") ?? undefined, retryAfter: response.headers.get("Retry-After") ?? undefined };
      } finally { clearTimeout(timer); signal?.removeEventListener("abort", abort); }
    },
  };
}
