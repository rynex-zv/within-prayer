import { useEffect, useState } from "react";
import { ChevronDown, X } from "lucide-react";
import { MANUAL_LOCATION_EDIT } from "@/lib/locationEdit";
import { PlacePicker, type PickerPlace } from "@/components/PlacePicker";
import { CoordinateInput } from "@/components/CoordinateInput";
import { SectionBlock, StatusLine, ToggleSetting } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { platformIntents, updateSettingsSection } from "@/client/applicationClient";
import { confirmAppLocation, useAppStore } from "@/state/appStore";

type Country = { code: string; name: string; cities: string[] };
type LocationSettings = {
  useGps: boolean;
  latitude: number;
  longitude: number;
  country: string;
  countryName?: string;
  city: string;
  placeId?: number | null;
  region?: string;
  timeZoneId?: string;
  vpnWarning: boolean;
  locationSource?: "gps" | "ip" | "manual" | "";
  qiblaReadingMode: string;
  qiblaFilterMode: string;
  countries: Country[];
  places?: PickerPlace[];
};
type LocationConfirmation = { value: LocationSettings; calculated?: LocationSettings };

/**
 * Where the prayer times are for: opened from the place name on Today (it used to be Settings → Locations).
 * A sheet from the bottom on phones and a panel on the side on wider screens. Control names stay `locations:*`.
 */
export function LocationSheet({ onClose }: { onClose: () => void }) {
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => { if (event.key === "Escape") onClose(); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  return (
    <div
      className="fixed inset-0 z-40 flex items-end justify-center bg-background/60 backdrop-blur-sm md:items-stretch md:justify-end"
      onClick={onClose}
      data-selector-name="locations:sheet"
      dir={direction}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby="location-sheet-title"
        className="safe-bottom flex max-h-[88vh] w-full max-w-lg flex-col overflow-hidden rounded-t-3xl border border-border bg-card shadow-2xl md:h-full md:max-h-none md:w-[28rem] md:max-w-none md:rounded-none md:border-y-0 md:border-e-0"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="flex items-center justify-between gap-2 border-b border-border px-4 py-3">
          <h2 id="location-sheet-title" className="text-lg font-bold">{t("yourLocation")}</h2>
          <button type="button" onClick={onClose} className="rounded-full p-2 hover:bg-muted" aria-label={t("close")} data-selector-name="locations:close">
            <X className="h-5 w-5" />
          </button>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto p-4" data-selector-name="locations:page">
          <LocationForm />
        </div>
      </div>
    </div>
  );
}

function LocationForm() {
  const t = useAppLabels();
  const { data, setData, refresh } = useProjection<LocationSettings>("settings.getSnapshot", { section: "locations" }, "settings.locations");
  const [status, setStatus] = useState("ready");
  const [gpsMessage, setGpsMessage] = useState("");
  const [isRefreshingGps, setIsRefreshingGps] = useState(false);
  if (!data) return <div className="h-40 animate-pulse rounded-xl bg-muted" />;

  const countries = Array.isArray(data.countries) ? data.countries : [];
  const places = Array.isArray(data.places) ? data.places : [];
  const patch = async (next: LocationSettings, resolveCoordinates = false) => {
    const previous = data;
    setData(next);
    setStatus("saving");
    const response = await updateSettingsSection<LocationConfirmation, LocationSettings>("locations", next);
    if (!response.ok) {
      setStatus("error");
      return false;
    }

    const confirmed = response.data.calculated ?? next;
    setData(confirmed);
    if (resolveCoordinates) {
      const resolved = await platformIntents.reverseGeocode<LocationSettings>(next.latitude, next.longitude);
      if (resolved.ok) {
        setData(resolved.data);
      }
    }
    if (locationTimingFieldsChanged(previous, confirmed)) await confirmAppLocation(confirmed);
    setStatus("saved");
    return true;
  };
  const choosePlace = (place: PickerPlace) => {
    void patch({ ...data, ...MANUAL_LOCATION_EDIT, country: place.countryCode, countryName: place.country,
      city: place.city, placeId: place.id ?? null, region: place.region ?? "", latitude: place.latitude,
      longitude: place.longitude, timeZoneId: place.timeZoneId });
  };
  const refreshGps = () => {
    if (isRefreshingGps) return;
    setIsRefreshingGps(true);
    setGpsMessage("");
    setStatus("refreshing");
    void platformIntents.refreshLocation<LocationSettings | { location?: LocationSettings }>({ source: "gps", allowPermissionPrompt: true }).then((res) => {
      setStatus(res.ok ? "saved" : "error");
      if (!res.ok) {
        setGpsMessage(res.error);
      } else {
        const refreshed = "useGps" in res.data ? res.data : res.data.location;
        if (refreshed) {
          setData(refreshed);
          return confirmAppLocation(refreshed).then(() => refresh(true));
        }
      }
      return refresh(true);
    }).catch((error) => {
      setStatus("error");
      setGpsMessage(error instanceof Error ? error.message : t("status_error"));
    }).finally(() => {
      setIsRefreshingGps(false);
    });
  };

  return (
    <div className="flex flex-col gap-3">
      {/* Only says something when there is news (saving, saved, an error): an idle "ready" box was noise. */}
      {status !== "ready" ? <StatusLine selectorName="locations:status" value={t(`status_${status}`)} /> : null}
      {data.vpnWarning ? (
        <div data-selector-name="locations:vpn-warning" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">
          {t("vpnWarning")}
        </div>
      ) : null}
      {data.locationSource ? (
        <div data-selector-name="locations:source" className="text-xs text-muted-foreground">
          {t("locationSource")}: {t(`locationSource_${data.locationSource}`)}
        </div>
      ) : null}

      <SectionBlock title={t("locationAndGps")}>
        <ToggleSetting label={t("useGps")} checked={data.useGps} onChange={(useGps) => void patch({ ...data, useGps })} selectorName="locations:gps-toggle" onLabel={t("enabled")} offLabel={t("disabled")} />
        <button type="button" onClick={refreshGps} disabled={isRefreshingGps} data-selector-name="locations:refresh-gps" className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium text-card-foreground disabled:opacity-60">
          {isRefreshingGps ? t("status_refreshing") : t("refreshGps")}
        </button>
        {gpsMessage ? <div className="text-xs text-muted-foreground" data-selector-name="locations:gps-message">{gpsMessage}</div> : null}
      </SectionBlock>

      <SectionBlock title={t("chooseCity")}>
        <PlacePicker countries={countries} places={places} countryCode={data.country} city={data.city}
          placeId={data.placeId} latitude={data.latitude} longitude={data.longitude} onChoose={choosePlace} />
      </SectionBlock>

      {/* Exact coordinates are for the few who need them; the city search covers everyone else. */}
      <details className="group rounded-xl border border-border" data-selector-name="locations:advanced">
        <summary className="flex min-h-11 cursor-pointer list-none items-center justify-between gap-2 px-3 py-2 text-sm font-semibold" data-selector-name="locations:advanced-toggle">
          {t("advanced")}
          <ChevronDown aria-hidden="true" className="h-4 w-4 text-muted-foreground transition-transform group-open:rotate-180" />
        </summary>
        <div className="grid grid-cols-2 gap-3 border-t border-border p-3">
          <CoordinateInput label={t("latitude")} selectorName="locations:latitude" value={data.latitude} onCommit={(latitude) => void patch({ ...data, ...MANUAL_LOCATION_EDIT, latitude }, true)} />
          <CoordinateInput label={t("longitude")} selectorName="locations:longitude" value={data.longitude} onCommit={(longitude) => void patch({ ...data, ...MANUAL_LOCATION_EDIT, longitude }, true)} />
        </div>
      </details>
    </div>
  );
}

function locationTimingFieldsChanged(previous: LocationSettings, next: LocationSettings): boolean {
  return previous.useGps !== next.useGps
    || previous.latitude !== next.latitude
    || previous.longitude !== next.longitude
    || previous.country !== next.country
    || previous.city !== next.city;
}
