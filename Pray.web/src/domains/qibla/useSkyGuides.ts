import { useEffect, useMemo, useState } from "react";
import { storePreviewFixedScene } from "@/storePreviewPath";
import {
  kaabaTransitOn,
  moonGuide,
  moonPosition,
  qiblaOffset,
  shadowGuide,
  shadowLength,
  sunGuide,
  sunPosition,
  type SkyGuideState,
} from "./sky";

export type SkyGuideId = "sun" | "moon" | "shadow";

export type SkyGuide = {
  id: SkyGuideId;
  state: SkyGuideState;
  /** Signed angle from this guide to the Qibla (positive = Qibla to the right); null when not visible. */
  offset: number | null;
  /** Moon only. */
  illumination?: number;
  waxing?: boolean;
  /** Shadow only: length of a unit pole's shadow. */
  length?: number;
};

/** Sun and moon move about a quarter of a degree a minute; refreshing twice a minute is plenty. */
const REFRESH_MS = 30_000;
// In Amsterdam these three markers are simultaneously visible and spaced around the dial.
const STORE_PREVIEW_SKY_TIME = storePreviewFixedScene
  ? new Date("2026-09-04T13:00:00Z")
  : null;

export function useSkyGuides(enabled: boolean, latitude: number, longitude: number, bearing: number, selected: readonly string[]) {
  const [now, setNow] = useState(() => STORE_PREVIEW_SKY_TIME ?? new Date());
  useEffect(() => {
    if (!enabled || STORE_PREVIEW_SKY_TIME) return;
    setNow(new Date());
    const timer = window.setInterval(() => setNow(new Date()), REFRESH_MS);
    return () => window.clearInterval(timer);
  }, [enabled]);

  const dayKey = `${now.getFullYear()}-${now.getMonth()}-${now.getDate()}`;
  // Recomputed only when the local day changes.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  const kaabaTransit = useMemo(() => {
    if (!enabled) return null;
    const transit = kaabaTransitOn(now);
    // Useful only where the sun is up (and casts a shadow) at that moment.
    return transit && sunPosition(transit, latitude, longitude).altitude > 5 ? transit : null;
  }, [enabled, dayKey, latitude, longitude]);

  const guides = useMemo<SkyGuide[]>(() => {
    if (!enabled) return [];
    const sun = sunPosition(now, latitude, longitude);
    const result: SkyGuide[] = [];
    const withOffset = (state: SkyGuideState) => (state.kind === "visible" ? qiblaOffset(state.azimuth, bearing) : null);
    if (selected.includes("sun")) {
      const state = sunGuide(sun);
      result.push({ id: "sun", state, offset: withOffset(state) });
    }
    if (selected.includes("moon")) {
      const moon = moonPosition(now, latitude, longitude);
      const state = moonGuide(moon);
      result.push({ id: "moon", state, offset: withOffset(state), illumination: moon.illumination, waxing: moon.waxing });
    }
    if (selected.includes("shadow")) {
      const state = shadowGuide(sun);
      result.push({ id: "shadow", state, offset: withOffset(state), length: shadowLength(sun.altitude) });
    }
    return result;
  }, [enabled, now, latitude, longitude, bearing, selected]);

  // Only worth showing while the transit is still ahead today.
  const upcomingTransit = kaabaTransit && kaabaTransit.valueOf() > now.valueOf() - 30 * 60_000 ? kaabaTransit : null;
  return { guides, kaabaTransit: upcomingTransit, southern: latitude < 0 };
}
