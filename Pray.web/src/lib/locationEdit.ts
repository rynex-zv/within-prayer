/**
 * Spread into a location payload when the USER picked a place or typed coordinates. Location screens send the
 * whole current section back, so without this the previous `locationSource` (e.g. "ip") and the previous
 * `timeZoneId` would be echoed and treated as facts about the new place on every platform.
 * Core then uses the catalog coordinates/zone of a picked city and marks the location as manual.
 */
export const MANUAL_LOCATION_EDIT = { useGps: false, locationSource: "manual", timeZoneId: undefined, placeId: null, region: "" } as const;
