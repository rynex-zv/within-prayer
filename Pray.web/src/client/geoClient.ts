import { appClient } from "./appClient";
import { GEO_CHANGED, type GeoSnapshot } from "@/native/geoCatalogueBackend";
export type { GeoCountry, GeoPlace, GeoSnapshot } from "@/native/geoCatalogueBackend";

export const geoClient = {
  async read(name: "geo.initialize" | "geo.getSnapshot" | "geo.loadCountry" | "geo.search" | "geo.cancelSearch", country = "", q = "", signal?: AbortSignal) {
    const response = await appClient.query<GeoSnapshot>({ name, domain: "geo", projectionKey: `geo.catalogue.${country}`, payload: { country, q }, ifRevision: 0, signal });
    return response.ok ? response.data : undefined;
  },
  subscribe(listener: () => void) {
    window.addEventListener(GEO_CHANGED, listener);
    return () => window.removeEventListener(GEO_CHANGED, listener);
  },
};
