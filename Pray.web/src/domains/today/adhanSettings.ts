import { useState } from "react";
import { useProjection } from "@/hooks/useProjection";
import { patchSettingsSection } from "@/client/applicationClient";

export type Option = { id: string; label: string };
export type Reminder = { id?: string; value: number; unit: string; direction: string; label?: string };
export type AdhanSound = {
  id: string; label: string; selected: boolean; isCustom: boolean; canPreview?: boolean;
  needsDownload?: boolean; downloadBytes?: number; isDownloaded?: boolean;
};

/** The program's "adhan" settings section: sounds, calculation, offsets, fasting and per-prayer alerts. */
export type AdhanSettings = {
  sounds: AdhanSound[];
  volume: number;
  calculationEngine?: string;
  calculationEngines?: Option[];
  calculationMethod: string;
  calculationMethods?: Option[];
  madhhab: string;
  madhhabs?: Option[];
  highLatitudeRule: string;
  highLatitudeRules?: Option[];
  fajrAngle: number;
  ishaAngle: number;
  /** Isha as minutes after Maghrib; 0 = by the Isha angle. Missing from older programs. */
  ishaMinutes?: number;
  /** Allowed ranges for the angles and the Isha minutes. Missing from older programs. */
  angleLimits?: { fajrMin: number; fajrMax: number; ishaMin: number; ishaMax: number; ishaMinutesMin: number; ishaMinutesMax: number };
  isCustomMethod: boolean;
  offsets: Record<string, number>;
  fasting: { iftarDelay: number; imsakAdvance: number };
  imsakReminders: Reminder[];
  iftarReminders: Reminder[];
  reminderUnits?: Option[];
  reminderDirections?: Option[];
  vibrationOverrideOptions?: Option[];
  perPrayerOverrides: { prayer: string; label?: string; soundId: string; vibration: string; mode?: string }[];
};

/** Reads and saves the adhan section, for the sheets on Today that change part of it. */
export function useAdhanSettings() {
  const { data, setData, refresh } = useProjection<AdhanSettings>("settings.getSnapshot", { section: "adhan" }, "settings.adhan", false);
  const [error, setError] = useState("");
  const save = async (next: AdhanSettings) => {
    setData(next);
    const response = await patchSettingsSection("adhan", next);
    if (!response.ok) { setError(response.error ?? ""); void refresh(true); return false; }
    setData(response.data.projection as AdhanSettings);
    setError("");
    return true;
  };
  return { data, error, save };
}
