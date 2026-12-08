/** Clock math for the Today projection, shared by the Today page and Home widgets. Times come from Core. */

export function formatCountdown(now: Date, nextPrayerAt?: number, coreCountdown = ""): string {
  if (!Number.isFinite(nextPrayerAt)) return coreCountdown;
  const remaining = Math.max(0, Math.floor(((nextPrayerAt ?? 0) - now.getTime()) / 1000));
  const hours = Math.floor(remaining / 3600);
  const minutes = Math.floor((remaining % 3600) / 60);
  const seconds = remaining % 60;
  return `${hours.toString().padStart(2, "0")}:${minutes.toString().padStart(2, "0")}:${seconds.toString().padStart(2, "0")}`;
}

export function readNextPrayerTimestampFromSnapshot(data?: { nextPrayerAt?: number; nextPrayerDayId?: string; todayTimings?: { timestamp?: number; isNext?: boolean }[] } | null): number | undefined {
  const direct = explicitTimestamp(data?.nextPrayerAt);
  if (direct) return direct;
  if (data?.nextPrayerDayId === "tomorrow") return undefined;
  return explicitTimestamp(data?.todayTimings?.find((timing) => timing.isNext)?.timestamp);
}

export function calculatePrayerProgress(now: Date, data?: { nextPrayerAt?: number; nextPrayerDayId?: string; todayTimings: { id?: string; timestamp?: number; isNext?: boolean }[] } | null): { percent: number } {
  const nextPrayerAt = readNextPrayerTimestampFromSnapshot(data);
  if (!data || !nextPrayerAt) return { percent: 0 };
  const current = now.getTime();
  const nextIndex = data.nextPrayerDayId !== "tomorrow"
    ? data.todayTimings.findIndex((timing) => timing.isNext)
    : -1;
  const previous = explicitTimestamp(
    nextIndex > 0
      ? data.todayTimings[nextIndex - 1]?.timestamp
      : data.nextPrayerDayId === "tomorrow"
        ? data.todayTimings[data.todayTimings.length - 1]?.timestamp
        : nextIndex === 0 && typeof data.todayTimings[data.todayTimings.length - 1]?.timestamp === "number"
          // After midnight, before Fajr: the period started at last night's Isha.
          ? data.todayTimings[data.todayTimings.length - 1].timestamp! - 86_400_000
          : data.todayTimings
          .map((timing) => timing.timestamp)
          .filter((value): value is number => typeof value === "number" && Number.isFinite(value) && value <= current)
          .sort((a, b) => b - a)[0],
  );
  if (!previous || nextPrayerAt <= previous) return { percent: 0 };
  const percent = ((current - previous) / (nextPrayerAt - previous)) * 100;
  return { percent: Math.max(0, Math.min(100, percent)) };
}

export function explicitTimestamp(value?: number): number | undefined {
  return typeof value === "number" && Number.isFinite(value) ? value : undefined;
}

export function formatTimingRemaining(now: Date, timestamp: number | undefined, label: (key: string) => string): string {
  if (typeof timestamp !== "number" || !Number.isFinite(timestamp)) return "";
  const diffSeconds = Math.floor((timestamp - now.getTime()) / 1000);
  if (diffSeconds <= 0) return label("prayerPassed");
  const value = formatShortDuration(diffSeconds, label);
  return label("remainingIn").replace("{0}", value);
}

/** "1h 44m" in the interface language (Arabic: "1 س 44 د"); the units come from the language files. */
export function formatShortDuration(totalSeconds: number, label: (key: string) => string): string {
  const hours = Math.floor(totalSeconds / 3600);
  const minutes = Math.floor((totalSeconds % 3600) / 60);
  if (hours <= 0) return label("durationMinutes").replace("{0}", String(minutes));
  return label("durationHoursMinutes").replace("{0}", String(hours)).replace("{1}", minutes.toString().padStart(2, "0"));
}
