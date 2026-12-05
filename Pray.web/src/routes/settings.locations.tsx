import { createFileRoute } from "@tanstack/react-router";
import { MANUAL_LOCATION_EDIT } from "@/lib/locationEdit";
import { useState } from "react";
import { PlacePicker, type PickerPlace } from "@/components/PlacePicker";
import { CoordinateInput } from "@/components/CoordinateInput";
import { SettingsHeader } from "@/components/SettingsHeader";
import { OptionButtons, SectionBlock, StatusLine, ToggleSetting } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { platformIntents, updateSettingsSection } from "@/client/applicationClient";
import { confirmAppLocation } from "@/state/appStore";

export const Route = createFileRoute("/settings/locations")({
  component: LocationsPage,
});

type Country = { code: string; name: string; cities: string[] };
type Place = PickerPlace;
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
  qiblaReadingModes: { id: string; label: string }[];
  qiblaFilterModes: { id: string; label: string }[];
  countries: Country[];
  places?: Place[];
};
type LocationConfirmation = { value: LocationSettings; calculated?: LocationSettings };

function LocationsPage() {
  const t = useAppLabels();
  const { data, setData, refresh } = useProjection<LocationSettings>("settings.getSnapshot", { section: "locations" }, "settings.locations");
  const [status, setStatus] = useState("ready");
  const [gpsMessage, setGpsMessage] = useState("");
  const [isRefreshingGps, setIsRefreshingGps] = useState(false);
  if (!data) return null;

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
    <div data-selector-name="locations:page" className="flex flex-col gap-3">
      <SettingsHeader title={t("locations")} />
      <StatusLine selectorName="locations:status" value={t(`status_${status}`)} />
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

      <SectionBlock title={t("locations")}>
        <PlacePicker countries={countries} places={places} countryCode={data.country} city={data.city}
          placeId={data.placeId} latitude={data.latitude} longitude={data.longitude} onChoose={choosePlace} />
        <div className="grid grid-cols-2 gap-3">
          <CoordinateInput label={t("latitude")} selectorName="locations:latitude" value={data.latitude} onCommit={(latitude) => void patch({ ...data, ...MANUAL_LOCATION_EDIT, latitude }, true)} />
          <CoordinateInput label={t("longitude")} selectorName="locations:longitude" value={data.longitude} onCommit={(longitude) => void patch({ ...data, ...MANUAL_LOCATION_EDIT, longitude }, true)} />
        </div>
      </SectionBlock>

      <SectionBlock title={t("qiblaPreferences")}>
        <OptionButtons
          label={t("compassReadingMode")}
          value={data.qiblaReadingMode}
          selectorName="locations:qibla-reading-mode"
          options={(data.qiblaReadingModes ?? []).map((item) => ({ id: item.id, label: item.label }))}
          onChange={(qiblaReadingMode) => void patch({ ...data, qiblaReadingMode })}
        />
        <OptionButtons
          label={t("compassFilter")}
          value={data.qiblaFilterMode}
          selectorName="locations:qibla-filter-mode"
          options={(data.qiblaFilterModes ?? []).map((item) => ({ id: item.id, label: item.label }))}
          onChange={(qiblaFilterMode) => void patch({ ...data, qiblaFilterMode })}
        />
      </SectionBlock>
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
