import { useEffect, useMemo, useRef, useState } from "react";
import { geoClient, type GeoPlace, type GeoSnapshot } from "@/client/geoClient";
import { useAppLabels } from "@/hooks/useAppLabels";

export type PickerPlace = { id?: number | null; city: string; countryCode: string; country: string; latitude: number; longitude: number; timeZoneId?: string; region?: string };
type PickerCountry = { code: string; name: string; cities?: string[] };
const keyOf = (p: PickerPlace) => p.id ? `id:${p.id}` : `legacy:${p.countryCode}:${p.city}:${p.latitude}:${p.longitude}`;
const fromGeo = (p: GeoPlace): PickerPlace => ({ id: p.id, city: p.name, country: p.countryName, countryCode: p.countryCode,
  region: p.region, latitude: p.latitude, longitude: p.longitude, timeZoneId: p.timeZoneId });
const normalize = (value: string) => value.normalize("NFD").replace(/\p{M}/gu, "").toLocaleLowerCase().trim();

/** Country/city selection remains local-first; external data can only add choices, never select a location. */
export function PlacePicker({ countries, places, countryCode, city, placeId, latitude, longitude, onChoose, selectorPrefix = "locations" }: {
  countries: PickerCountry[]; places: PickerPlace[]; countryCode: string; city: string; placeId?: number | null;
  latitude: number; longitude: number; onChoose(place: PickerPlace): void; selectorPrefix?: string;
}) {
  const t = useAppLabels();
  const [country, setCountry] = useState(countryCode);
  const [query, setQuery] = useState("");
  const [snapshot, setSnapshot] = useState<GeoSnapshot>();
  const [remote, setRemote] = useState<GeoSnapshot>();
  const [searching, setSearching] = useState(false);
  const revision = useRef(0);
  const countryRevision = useRef(0);
  useEffect(() => { setCountry(countryCode); }, [countryCode]);
  useEffect(() => {
    let active = true;
    const refresh = () => {
      void geoClient.read("geo.getSnapshot", country, query).then(data => { if (active && data) setSnapshot(data); });
    };
    refresh();
    const unsubscribe = geoClient.subscribe(refresh);
    return () => { active = false; unsubscribe(); };
  }, [country, query]);
  useEffect(() => {
    const current = ++revision.current;
    setRemote(undefined); setSearching(false);
    const controller = new AbortController();
    if ([...normalize(query)].length < 2) return () => controller.abort();
    const timer = setTimeout(() => {
      setSearching(true);
      void geoClient.read("geo.search", country, query, controller.signal).then(result => {
        if (revision.current === current && !controller.signal.aborted) { setRemote(result); setSearching(false); }
      }).catch(() => { if (revision.current === current) setSearching(false); });
    }, 300);
    return () => { clearTimeout(timer); controller.abort(); void geoClient.read("geo.cancelSearch"); };
  }, [country, query]);

  const countryOptions = useMemo(() => [...new Map([...(snapshot?.countries ?? []), ...countries].map(c => [c.code, c])).values()]
    .sort((a, b) => a.name.localeCompare(b.name)), [snapshot?.countries, countries]);
  // First wins: preserve canonical/local coordinates if an API entry has the same ID.
  const allPlaces = [...places, ...(snapshot?.places ?? []).map(fromGeo), ...(remote?.places ?? []).map(fromGeo)];
  const merged = [...new Map(allPlaces.slice().reverse().map(p => [keyOf(p), p])).values()];
  const inCountry = merged.filter(p => !country || p.countryCode === country);
  const remoteIds = new Set(remote?.places.map(place => place.id) ?? []);
  const filtered = inCountry.filter(p => !query.trim() || normalize(p.city).startsWith(normalize(query)) || (p.id && remoteIds.has(p.id)));
  const saved = places.find(p => placeId ? p.id === placeId : p.countryCode === countryCode && p.city === city && p.latitude === latitude && p.longitude === longitude)
    ?? { id: placeId, countryCode, country: countries.find(c => c.code === countryCode)?.name ?? countryCode, city, latitude, longitude };
  const selectedKey = city && country === countryCode ? keyOf(saved) : "";
  const visible = filtered.slice(0, 100);
  if (selectedKey && !visible.some(p => keyOf(p) === selectedKey) && country === countryCode) visible.unshift(saved);
  const status = remote?.status ?? snapshot?.status ?? "local";

  const changeCountry = (code: string) => {
    const request = ++countryRevision.current;
    setCountry(code); setQuery(""); setRemote(undefined); setSnapshot(undefined);
    const first = merged.find(place => place.countryCode === code);
    if (first) onChoose(first); // Preserve existing first-local-city selection behaviour.
    if (code) void geoClient.read("geo.loadCountry", code).then(data => { if (data && countryRevision.current === request) setSnapshot(data); });
  };
  return (
    <div className="space-y-3" data-selector-name={`${selectorPrefix}:place-picker`}>
      <label className="block text-sm font-medium">
        {t("country")}
        <select value={country} onChange={event => changeCountry(event.currentTarget.value)} data-selector-name={`${selectorPrefix}:country`}
          className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base">
          <option value="">—</option>
          {country && !countryOptions.some(c => c.code === country) ? <option value={country}>{country}</option> : null}
          {countryOptions.map(c => <option key={c.code} value={c.code}>{c.name}</option>)}
        </select>
      </label>
      <label className="block text-sm font-medium">
        {t("geoSearchPlaces")}
        <input type="search" value={query} onChange={event => setQuery(event.currentTarget.value)} maxLength={200}
          placeholder={t("geoSearchHint")} data-selector-name={`${selectorPrefix}:place-search`}
          className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base" />
      </label>
      <label className="block text-sm font-medium">
        {t("city")}
        <select value={selectedKey} onChange={event => { const place = visible.find(p => keyOf(p) === event.currentTarget.value); if (place) onChoose(place); }}
          data-selector-name={`${selectorPrefix}:city`} className="mt-1 min-h-11 w-full rounded-md border border-input bg-card px-3 py-2 text-base">
          <option value="">{t("geoChoosePlace")}</option>
          {visible.map(p => <option key={keyOf(p)} value={keyOf(p)}>{p.city}{p.region ? ` · ${p.region}` : ""}{!country ? ` · ${p.country}` : ""}</option>)}
        </select>
      </label>
      <div role="status" aria-live="polite" className="space-y-1 text-sm text-muted-foreground" data-selector-name={`${selectorPrefix}:catalogue-status`}>
        {snapshot?.loading ? <p>{t("geoLoadingCountry")} {snapshot.total ? `${snapshot.loaded.toLocaleString()} / ${snapshot.total.toLocaleString()}` : ""}</p> : null}
        {searching ? <p>{t("geoSearching")}</p> : null}
        <p>{t(snapshot?.complete ? "geoCountryOffline" : "geoStarterCoverage")}</p>
        {["unavailable", "rateLimited", "error", "offline"].includes(status) ? <p>{t("geoApiUnavailable")}</p> : null}
        {query.trim() && filtered.length === 0 && !searching ? <p>{t(remote?.status === "online" ? "geoNoOnlineMatch" : "geoNoOfflineMatch")}</p> : null}
        {filtered.length > 100 || remote?.hasMore || snapshot?.hasMore ? <p>{t("geoRefineSearch")}</p> : null}
        <button type="button" className="min-h-10 rounded-md border border-border px-3 py-2" data-selector-name={`${selectorPrefix}:catalogue-retry`}
          onClick={() => { void geoClient.read("geo.initialize", country); if (country) void geoClient.read("geo.loadCountry", country); }}>{t("geoRefreshPlaces")}</button>
      </div>
    </div>
  );
}
