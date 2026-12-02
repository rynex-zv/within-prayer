import { useEffect, useMemo, useRef, useState } from "react";
import { geoClient, type GeoPlace, type GeoSnapshot } from "@/client/geoClient";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { countryCode as isoCode, countryName, geoLanguage, majorPlaceRank, normalizePlaceText, placeMatchRank, placeName } from "@/lib/geoPlaceText";

export type PickerPlace = { id?: number | null; city: string; countryCode: string; country: string; latitude: number; longitude: number;
  timeZoneId?: string; region?: string; originalName?: string; displayLanguage?: string };
type PickerCountry = { code: string; name: string; cities?: string[] };
const keyOf = (p: PickerPlace) => p.id ? `id:${p.id}` : `legacy:${isoCode(p.countryCode)}:${p.city}:${p.latitude}:${p.longitude}`;
const fromGeo = (p: GeoPlace): PickerPlace => ({ id: p.id, city: p.name, country: p.countryName, countryCode: isoCode(p.countryCode),
  region: p.region, latitude: p.latitude, longitude: p.longitude, timeZoneId: p.timeZoneId, originalName: p.originalName, displayLanguage: p.displayLanguage });
const named = (p: PickerPlace) => ({ ...p, name: p.city });

/** Country browsing and worldwide text search use IDs, never display names, as identity. */
export function PlacePicker({ countries, places, countryCode, city, placeId, latitude, longitude, onChoose, selectorPrefix = "locations" }: {
  countries: PickerCountry[]; places: PickerPlace[]; countryCode: string; city: string; placeId?: number | null;
  latitude: number; longitude: number; onChoose(place: PickerPlace): void; selectorPrefix?: string;
}) {
  const t = useAppLabels();
  const locale = useAppStore(state => state.languageObject.code), language = geoLanguage(locale);
  const savedCountry = isoCode(countryCode);
  const [country, setCountry] = useState(savedCountry), [query, setQuery] = useState("");
  const [snapshot, setSnapshot] = useState<{ scope: string; data: GeoSnapshot }>();
  const [remote, setRemote] = useState<{ scope: string; data: GeoSnapshot }>();
  const [browsing, setBrowsing] = useState<{ scope: string; data: GeoSnapshot }>();
  const [searching, setSearching] = useState(false);
  const [activeResult, setActiveResult] = useState(0);
  const countryRevision = useRef(0);
  const hasQuery = !!normalizePlaceText(query), searchCountry = hasQuery ? "" : country;
  const scope = `${language}|${searchCountry}|${query}`;
  const localData = snapshot?.scope === scope ? snapshot.data : undefined;
  const remoteData = remote?.scope === scope ? remote.data : undefined;

  // Optional catalogue requests belong to this picker, never bootstrap/reload/update.
  useEffect(() => { void geoClient.read("geo.initialize", "", "", undefined, language).catch(() => undefined); }, [language]);
  useEffect(() => { setCountry(savedCountry); }, [savedCountry]);
  useEffect(() => {
    let active = true;
    const refresh = () => { void geoClient.read("geo.getSnapshot", country, "", undefined, language)
      .then(data => { if (active && data) setBrowsing({ scope: `${language}|${country}`, data }); }); };
    refresh(); const unsubscribe = geoClient.subscribe(refresh);
    return () => { active = false; unsubscribe(); };
  }, [country, language]);
  useEffect(() => {
    let active = true;
    const refresh = () => { void geoClient.read("geo.getSnapshot", searchCountry, query, undefined, language)
      .then(data => { if (active && data) setSnapshot({ scope, data }); }); };
    refresh();
    const unsubscribe = geoClient.subscribe(refresh);
    return () => { active = false; unsubscribe(); };
  }, [scope, language, searchCountry, query]);
  useEffect(() => {
    let active = true;
    setSearching(false); setActiveResult(0);
    const controller = new AbortController();
    if ([...normalizePlaceText(query)].length < 2) return () => controller.abort();
    const timer = setTimeout(() => {
      setSearching(true);
      void geoClient.read("geo.search", searchCountry, query, controller.signal, language).then(data => {
        if (active && !controller.signal.aborted) { if (data) setRemote({ scope, data }); setSearching(false); }
      }).catch(() => { if (active) setSearching(false); });
    }, 300);
    return () => {
      active = false; clearTimeout(timer); controller.abort();
      void geoClient.read("geo.cancelSearch", searchCountry, query, undefined, language);
    };
  }, [scope, language, searchCountry, query]);

  const countryOptions = useMemo(() => [...new Map([...countries, ...(localData?.countries ?? [])]
    .map(c => [isoCode(c.code), { ...c, code: isoCode(c.code), name: countryName(c.code, c.name, locale) }])).values()]
    .sort((a, b) => a.name.localeCompare(b.name, locale)), [countries, localData?.countries, locale]);
  const merged = new Map<string, PickerPlace>();
  const browseData = browsing?.scope === `${language}|${country}` ? browsing.data : undefined;
  for (const raw of [...places, ...(browseData?.places ?? []).map(fromGeo), ...(localData?.places ?? []).map(fromGeo), ...(remoteData?.places ?? []).map(fromGeo)]) {
    const place = { ...raw, countryCode: isoCode(raw.countryCode) }, key = keyOf(place), existing = merged.get(key);
    // Canonical coordinates stay unchanged; translated labels are independent metadata.
    merged.set(key, existing ? { ...existing, ...place, latitude: existing.latitude, longitude: existing.longitude,
      timeZoneId: existing.timeZoneId || place.timeZoneId } : place);
  }
  const remoteRanks = new Map(remoteData?.places.map((place, index) => [place.id, index]) ?? []);
  const filtered = [...merged.values()].filter(p => hasQuery
    ? Number.isFinite(placeMatchRank(named(p), query, language)) || (!!p.id && remoteRanks.has(p.id))
    : !country || p.countryCode === country);
  filtered.sort((a, b) => {
    if (!hasQuery) return majorPlaceRank(a.id) - majorPlaceRank(b.id);
    const exact = Number(placeMatchRank(named(b), query, language) === 0) - Number(placeMatchRank(named(a), query, language) === 0);
    // The server ranks exact alternate names too; the client cannot infer those from display labels.
    return (remoteRanks.get(a.id ?? 0) ?? Number.MAX_SAFE_INTEGER) - (remoteRanks.get(b.id ?? 0) ?? Number.MAX_SAFE_INTEGER) || exact
      || majorPlaceRank(a.id) - majorPlaceRank(b.id);
  });
  const saved = places.find(p => placeId ? p.id === placeId : isoCode(p.countryCode) === savedCountry && p.city === city && p.latitude === latitude && p.longitude === longitude)
    ?? { id: placeId, countryCode: savedCountry, country: countries.find(c => isoCode(c.code) === savedCountry)?.name ?? savedCountry, city, latitude, longitude };
  const visible = filtered.slice(0, 100);
  const cityOptions = [...merged.values()].filter(p => !country || p.countryCode === country)
    .sort((a, b) => majorPlaceRank(a.id) - majorPlaceRank(b.id)).slice(0, 100);
  if (city && country === savedCountry && !cityOptions.some(p => keyOf(p) === keyOf(saved))) cityOptions.unshift(saved);
  const selectedKey = country === savedCountry && cityOptions.some(p => keyOf(p) === keyOf(saved)) ? keyOf(saved) : "";
  const status = remoteData?.status ?? localData?.status ?? "local";
  const noMatch = hasQuery && filtered.length === 0 && !searching;
  const refineSearch = hasQuery && (filtered.length > 100 || remoteData?.hasMore || localData?.hasMore);
  const choose = (place: PickerPlace) => {
    setCountry(isoCode(place.countryCode)); setQuery(""); setRemote(undefined);
    onChoose({ ...place, city: placeName(named(place), language), country: countryName(place.countryCode, place.country, locale) });
  };
  const changeCountry = (code: string) => {
    const request = ++countryRevision.current;
    setCountry(code); setQuery(""); setRemote(undefined); setSnapshot(undefined);
    const first = [...merged.values()].filter(p => p.countryCode === code).sort((a, b) => majorPlaceRank(a.id) - majorPlaceRank(b.id))[0];
    if (first) choose(first);
    if (code) void geoClient.read("geo.loadCountry", code, "", undefined, language).then(data => {
      if (data && countryRevision.current === request) setSnapshot({ scope: `${language}|${code}|`, data });
    });
  };
  return (
    <div className="space-y-3" data-selector-name={`${selectorPrefix}:place-picker`}>
      <label className="block text-sm font-medium">{t("geoSearchPlaces")}
        <input type="search" role="combobox" aria-autocomplete="list" aria-expanded={hasQuery}
          aria-controls={`${selectorPrefix}-search-results`} aria-activedescendant={hasQuery && visible.length ? `${selectorPrefix}-result-${Math.min(activeResult, visible.length - 1)}` : undefined}
          dir="auto" value={query} onChange={event => setQuery(event.currentTarget.value)} maxLength={200}
          onKeyDown={event => {
            if (event.key === "ArrowDown" || event.key === "ArrowUp") {
              event.preventDefault(); setActiveResult(index => Math.max(0, Math.min(visible.length - 1, index + (event.key === "ArrowDown" ? 1 : -1))));
            } else if (event.key === "Enter" && hasQuery && visible[activeResult]) {
              event.preventDefault(); choose(visible[activeResult]);
            } else if (event.key === "Escape") setQuery("");
          }}
          placeholder={t("geoSearchHint")} data-selector-name={`${selectorPrefix}:place-search`}
          className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base" />
      </label>
      {hasQuery ? (
        <div id={`${selectorPrefix}-search-results`} role="listbox" aria-label={t("city")} className="max-h-64 overflow-auto rounded-md border border-input"
          data-selector-name={`${selectorPrefix}:search-results`}>
          {visible.map((p, index) => <button key={keyOf(p)} type="button" role="option" tabIndex={-1}
            id={`${selectorPrefix}-result-${index}`} aria-selected={index === activeResult}
            data-selector-name={`${selectorPrefix}:search-result:${p.id ?? index}`}
            onMouseDown={event => event.preventDefault()} onClick={() => choose(p)}
            className={`block min-h-11 w-full border-b border-border px-3 py-2 text-start last:border-b-0 hover:bg-secondary ${index === activeResult ? "bg-secondary" : "bg-card"}`}>
            <span className="block font-medium">{placeName(named(p), language)}</span>
            <span className="block text-xs text-muted-foreground">{[p.region, countryName(p.countryCode, p.country, locale)].filter(Boolean).join(" · ")}</span>
          </button>)}
        </div>
      ) : null}
      <label className="block text-sm font-medium">{t("country")}
        <select value={country} onChange={event => changeCountry(event.currentTarget.value)} data-selector-name={`${selectorPrefix}:country`}
          className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base">
          <option value="">—</option>
          {country && !countryOptions.some(c => c.code === country) ? <option value={country}>{countryName(country, country, locale)}</option> : null}
          {countryOptions.map(c => <option key={c.code} value={c.code}>{c.name}</option>)}
        </select>
      </label>
      <label className="block text-sm font-medium">{t("city")}
        <select value={selectedKey} onChange={event => { const place = cityOptions.find(p => keyOf(p) === event.currentTarget.value); if (place) choose(place); }}
          data-selector-name={`${selectorPrefix}:city`} className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base">
          <option value="">{t("geoChoosePlace")}</option>
          {cityOptions.map(p => <option key={keyOf(p)} value={keyOf(p)}>{placeName(named(p), language)}{p.region ? ` · ${p.region}` : ""}{!country ? ` · ${countryName(p.countryCode, p.country, locale)}` : ""}</option>)}
        </select>
      </label>
      {localData?.loading || searching || noMatch || refineSearch ? <div role="status" aria-live="polite" className="space-y-1 text-sm text-muted-foreground" data-selector-name={`${selectorPrefix}:catalogue-status`}>
        {localData?.loading ? <p>{t("geoLoadingCountry")}</p> : null}
        {searching ? <p>{t("geoSearching")}</p> : null}
        {noMatch ? <p>{t(["unavailable", "rateLimited", "error", "offline"].includes(status) ? "geoSearchUnavailable" : "geoNoOnlineMatch")}</p> : null}
        {refineSearch ? <p>{t("geoRefineSearch")}</p> : null}
      </div> : null}
    </div>
  );
}
