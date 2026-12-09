import { useCallback, useEffect, useRef } from "react";
import { useConfirmedProjection } from "@/hooks/useProjection";
import { appClient } from "@/client/appClient";
import { useClientStore } from "@/client/clientStore";
import { bootstrapAppState } from "@/state/appStore";
import { useAppStore } from "@/state/appStore";

export type TodaySnapshot = {
  locationTitle: string; hijriDate: string; gregorianDate: string; currentTime?: string; timeZoneId?: string | null;
  nextPrayerId: string; nextPrayerClock: string; nextPrayerBaseClock: string;
  showNextPrayerBaseClock: boolean; nextPrayerDayId: string; countdown: string; nextPrayerAt?: number; statusMessage: string;
  imsakTime: string; iftarTime: string; isImsakNext: boolean; isIftarNext: boolean;
  nextFastingCountdown: string; isRtl: boolean;
  error?: string;
  calculation: {
    selectedMethod: string; selectedMethodLabel: string;
    effectiveMethod: string; effectiveMethodLabel: string;
    madhhab: string; madhhabLabel: string;
    highLatitudeRule: string; highLatitudeRuleLabel: string;
  };
  todayTimings: { id: string; time: string; timestamp?: number; baseTime?: string; baseTimestamp?: number; isNext: boolean }[];
};

const PROJECTION = "today.snapshot";

// Every widget on Home uses Today: they share one refresh instead of each sending its own when the data is cleared.
let todayRefreshInFlight: Promise<void> | null = null;
function refreshTodayOnce(): Promise<void> {
  todayRefreshInFlight ??= appClient.command<TodaySnapshot>({ name: "today.refresh", domain: "today", projectionKey: PROJECTION })
    .then(() => undefined)
    .finally(() => { todayRefreshInFlight = null; });
  return todayRefreshInFlight;
}

export function useToday() {
  const language = useAppStore((state) => state.language);
  const bootstrapStatus = useAppStore((state) => state.bootstrapStatus);
  const bootstrappedLanguage = useRef<string | null>(null);
  const data = useConfirmedProjection<TodaySnapshot>(PROJECTION);
  // A settings change drops the stored snapshot while the screen keeps showing the last one; that drop is the cue to
  // fetch again, so a sheet open over Today (method, madhhab, a prayer's offset) updates the times behind it.
  const dropped = useClientStore((state) => state.confirmed[PROJECTION] === undefined);
  const loading = useClientStore((state) => state.requests["command:today.refresh"]?.status === "pending" || (!data && state.requests["query:app.bootstrap||"]?.status === "pending"));
  const refresh = useCallback(() => refreshTodayOnce(), []);
  useEffect(() => { void bootstrapAppState(); }, []);
  useEffect(() => {
    // Bootstrap contains a Today projection in the persisted language. Whenever
    // the language changes afterwards, replace that projection immediately so
    // page content and the localized shell can never drift apart.
    if (bootstrapStatus !== "ready") return;
    if (bootstrappedLanguage.current === null) {
      bootstrappedLanguage.current = language;
      return;
    }
    if (bootstrappedLanguage.current !== language) {
      bootstrappedLanguage.current = language;
      void refresh();
    }
  }, [bootstrapStatus, language, refresh]);
  useEffect(() => {
    if (bootstrapStatus === "ready" && (!data || dropped)) void refresh();
  }, [bootstrapStatus, data, dropped, refresh]);
  return { data, loading, refresh };
}
