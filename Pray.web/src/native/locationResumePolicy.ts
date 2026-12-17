export type LocationPermissionState = PermissionState | "unsupported";

export type ConfirmedGpsLocation = {
  useGps: boolean;
  locationSource?: "gps" | "ip" | "manual" | "";
  latitude: number;
  longitude: number;
  country?: string;
  countryName?: string;
  city?: string;
};

export function resolveAutomaticLocationSource(
  permission: LocationPermissionState,
  current?: Partial<Pick<ConfirmedGpsLocation, "useGps" | "locationSource" | "latitude" | "longitude">>,
): "gps" | "ip" {
  if (permission === "granted") return "gps";
  if (permission === "denied") return "ip";
  // Only a GPS position the app actually had counts as a GPS preference. A fresh install reports useGps too (the
  // default location mode is GPS) without any position: asking the GPS there, before the user allowed it, got no
  // location and skipped the IP fallback, so Skip on onboarding ended on "Location is missing or invalid".
  const gpsPreferred = current?.useGps || current?.locationSource === "gps";
  return gpsPreferred && hasUsableCoordinates(current?.latitude, current?.longitude) ? "gps" : "ip";
}

export function canReuseConfirmedGpsLocation(current: ConfirmedGpsLocation): boolean {
  return current.useGps && current.locationSource === "gps" &&
    hasUsableCoordinates(current.latitude, current.longitude) &&
    Boolean(current.country && (current.city || current.countryName));
}

function hasUsableCoordinates(latitude?: number, longitude?: number): boolean {
  return Number.isFinite(latitude) && Number.isFinite(longitude) &&
    Math.abs(latitude ?? 0) <= 90 && Math.abs(longitude ?? 0) <= 180 &&
    (Math.abs(latitude ?? 0) > 0.000001 || Math.abs(longitude ?? 0) > 0.000001);
}
