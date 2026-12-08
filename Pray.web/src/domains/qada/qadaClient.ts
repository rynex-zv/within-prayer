import { useCallback, useState } from "react";
import { useProjection } from "@/hooks/useProjection";
import { appClient } from "@/client/appClient";

export type QadaPrayerId = "fajr" | "dhuhr" | "asr" | "maghrib" | "isha" | "witr";
export type QadaCounts = Partial<Record<QadaPrayerId, number>>;
export type QadaPreset = "none" | "hanafi" | "shafii" | "maliki" | "hanbali" | "custom";
export type QadaOverlap = "keep" | "replace" | "trim";

/** Owed-side figures are null in quiet mode: Core withholds them from the projection. */
export type QadaPrayer = {
  id: QadaPrayerId;
  owed: number | null;
  remaining: number | null;
  prayed: number;
  extra: number | null;
  prayedToday: number;
};

export type QadaSegment = {
  id: string;
  method: "full" | "estimate";
  /** Empty for a duration: durations have no dates and never overlap. */
  from: string;
  to: string;
  dated: boolean;
  years: number;
  months: number;
  durationDays: number;
  calendar: "gregorian" | "hijri";
  days: number;
  effectiveDays: number;
  missedPercent: QadaCounts;
  excusedDaysPerMonth: number;
  otherExcusedDays: number;
  overlapDaysExcluded: number;
  note: string | null;
  counts: QadaCounts | null;
};

export type QadaHistoryRow = {
  id: string;
  kind: "owed" | "prayed";
  source: string;
  at: string;
  day: string;
  counts: QadaCounts;
  segmentId: string | null;
  revertsId: string | null;
  note: string | null;
  reverted: boolean;
  revertible: boolean;
};

export type QadaPlanMode = "none" | "eachFard" | "daily" | "finishBy";
export type QadaPlan = { mode: QadaPlanMode; dailyCount: number; finishBy: string; distribution: "balanced" | "largest"; restDays: number[] };

/** Today's suggestion, fixed for the whole day (worked out from what remained when the day began). */
export type QadaTodayPlan = {
  mode: QadaPlanMode;
  rest: boolean;
  expired: boolean;
  finished: boolean;
  daysLeft: number | null;
  total: number;
  counts: QadaCounts;
  done: number;
  complete: boolean;
};

export type QadaReminderAnchor = "time" | "fajr" | "dhuhr" | "asr" | "maghrib" | "isha";
/** A fixed time ("HH:mm") or some minutes after a prayer. */
export type QadaReminderItem = { anchor: QadaReminderAnchor; time: string; minutes: number };
export type QadaReminders = {
  enabled: boolean;
  items: QadaReminderItem[];
  /** After each prayer, a reminder for that prayer's qada (with a "Prayed it" button). */
  eachPrayer?: boolean;
  eachPrayerMinutes?: number;
};

/** What a backup holds (or what is here now), for the restore preview. */
export type QadaBackupSummary = { exportedAt: string | null; entries: number; segments: number; owed: number; prayed: number; remaining: number };

export type QadaLastAction = { entryId: string; counts: QadaCounts } | { entryIds: string[] };

export type QadaSnapshot = {
  hasData: boolean;
  today: string;
  preferences: { preset: QadaPreset; includeWitr: boolean; quietMode: boolean; showAsDays: boolean };
  presets: QadaPreset[];
  prayers: QadaPrayer[];
  totals: {
    owed: number | null;
    remaining: number | null;
    extra: number | null;
    prayed: number;
    remainingDays: number | null;
    prayedToday: number;
    prayedThisWeek: number;
  };
  segments: QadaSegment[];
  recent: QadaHistoryRow[];
  historyCount: number;
  plan: QadaPlan;
  reminders?: QadaReminders;
  todayPlan: QadaTodayPlan | null;
  /** Finish range at the recent pace; null until 14 days of history, in quiet mode, or with no recent pace. */
  forecast: { from: string; to: string; pacePerDay: number } | null;
  /** Prayers made up per day for the last 26 weeks, oldest first, starting at `from`. */
  activity?: { from: string; counts: number[] };
  /** The latest gentle marker (first full day, every 30 days, each year); `recent` within the last two weeks. */
  milestone?: { days: number; years: number; reachedOn: string; recent: boolean } | null;
  lastAction: QadaLastAction | null;
};

/** What a period or estimate form sends; Core validates and calculates everything. */
export type QadaSegmentInput = {
  id?: string;
  method: "full" | "estimate";
  calendar: "gregorian" | "hijri";
  from?: string;
  to?: string;
  years?: number;
  months?: number;
  days?: number;
  missedPercent?: QadaCounts;
  includeWitr?: boolean;
  excusedDaysPerMonth?: number;
  otherExcusedDays?: number;
  note?: string;
  overlap?: QadaOverlap;
};

export type QadaPreview = {
  from: string;
  to: string;
  dated: boolean;
  days: number;
  effectiveDays: number;
  counts: QadaCounts;
  trimmedEffectiveDays: number;
  trimmedCounts: QadaCounts;
  overlaps: { id: string; from: string; to: string; method: string; days: number }[];
};

const PROJECTION = "qada.snapshot";

export function useQada() {
  const { data, error: loadError, loading, refresh } = useProjection<QadaSnapshot>("qada.getSnapshot", undefined, PROJECTION);
  const [error, setError] = useState<string | null>(null);

  const run = useCallback(async (name: string, payload?: unknown) => {
    setError(null);
    const result = await appClient.command<QadaSnapshot>({ name, payload, domain: "qada", projectionKey: PROJECTION });
    if (!result.ok) {
      setError(result.error.message || name);
      return null;
    }
    return result.data;
  }, []);

  const preview = useCallback(async (input: QadaSegmentInput) => {
    const result = await appClient.query<QadaPreview>({ name: "qada.preview", payload: input, domain: "qada", projectionKey: "qada.preview" });
    if (!result.ok) {
      setError(result.error.message);
      return null;
    }
    setError(null);
    return result.data;
  }, []);

  const exportBackup = useCallback(async () => {
    const result = await appClient.query<{ json: string; fileName: string }>({ name: "qada.export", domain: "qada", projectionKey: "qada.export" });
    if (!result.ok) { setError(result.error.message); return null; }
    return result.data;
  }, []);

  const previewBackup = useCallback(async (json: string) => {
    const result = await appClient.query<{ backup: QadaBackupSummary; current: QadaBackupSummary }>({ name: "qada.previewBackup", payload: { json }, domain: "qada", projectionKey: "qada.previewBackup" });
    if (!result.ok) { setError(result.error.message); return null; }
    setError(null);
    return result.data;
  }, []);

  const history = useCallback(async (offset: number, limit = 50) => {
    const result = await appClient.query<{ total: number; offset: number; items: QadaHistoryRow[] }>({
      name: "qada.getHistory", payload: { offset, limit }, domain: "qada", projectionKey: "qada.history",
    });
    return result.ok ? result.data : null;
  }, []);

  return {
    data,
    error: error ?? loadError,
    loading,
    clearError: () => setError(null),
    refresh,
    preview,
    history,
    addSegment: (input: QadaSegmentInput) => run("qada.addSegment", input),
    updateSegment: (input: QadaSegmentInput) => run("qada.updateSegment", input),
    removeSegment: (id: string) => run("qada.removeSegment", { id }),
    addManual: (counts: QadaCounts, note?: string) => run("qada.addManual", { counts, note }),
    importBalance: (owed: QadaCounts, prayed: QadaCounts, note?: string) => run("qada.importBalance", { owed, prayed, note }),
    setMargin: (percent: number, counts?: QadaCounts) => run("qada.setMargin", { percent, counts }),
    setOwed: (prayer: QadaPrayerId, value: number) => run("qada.setOwed", { prayer, value }),
    pray: (counts: QadaCounts) => run("qada.pray", { counts }),
    prayFullDay: (times = 1) => run("qada.prayFullDay", { times }),
    undo: (action: QadaLastAction) => run("qada.undo", action),
    revert: (id: string) => run("qada.revert", { id }),
    setPreferences: (patch: Partial<QadaSnapshot["preferences"]>) => run("qada.setPreferences", patch),
    setPlan: (patch: Partial<QadaPlan>) => run("qada.setPlan", patch),
    setReminders: (patch: Partial<QadaReminders>) => run("qada.setReminders", patch),
    exportBackup,
    previewBackup,
    importBackup: (json: string) => run("qada.importBackup", { json }),
  };
}
