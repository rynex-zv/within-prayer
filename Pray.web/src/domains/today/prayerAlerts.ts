import { useEffect, useState } from "react";
import { useProjection } from "@/hooks/useProjection";
import { patchSettingsSection } from "@/client/applicationClient";
import { watchPermissionChanges } from "@/native/webPlatformAdapter";

/** What a prayer does when its time comes: the bell next to it on Today cycles adhan → vibrate → off. */
export type PrayerAlertMode = "adhan" | "vibrate" | "off";
export const PRAYER_ALERT_MODES: PrayerAlertMode[] = ["adhan", "vibrate", "off"];

export type PrayerOverride = { prayer: string; label?: string; soundId: string; vibration: string; mode?: PrayerAlertMode };
type Option = { id: string; label: string };
export type AdhanSound = { id: string; label: string; selected: boolean; isCustom: boolean; canPreview?: boolean; needsDownload?: boolean };
export type AdhanAlertSettings = {
  sounds: AdhanSound[];
  offsets: Record<string, number>;
  perPrayerOverrides: PrayerOverride[];
  vibrationOverrideOptions?: Option[];
} & Record<string, unknown>;
type NotificationAlertSettings = { enableAdhan: boolean } & Record<string, unknown>;
type PermissionItem = { id: string; isGranted?: boolean; permissionState?: string };

/** Not allowed by the system: present in the list, not granted, and not merely unavailable on this device. */
const refused = (items: PermissionItem[], id: string) => {
  const item = items.find((entry) => same(entry.id, id));
  return Boolean(item && !item.isGranted && item.permissionState !== "unsupported");
};

const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase();

/**
 * The per-prayer alert settings as Today shows them. Stored in the program's "adhan" section (perPrayerOverrides,
 * offsets) and "notifications" section (the app-wide adhan switch), the same data the settings pages used.
 */
export function usePrayerAlerts() {
  const adhan = useProjection<AdhanAlertSettings>("settings.getSnapshot", { section: "adhan" }, "settings.adhan", false);
  const notifications = useProjection<NotificationAlertSettings>("settings.getSnapshot", { section: "notifications" }, "settings.notifications", false);
  const permissions = useProjection<{ items?: PermissionItem[] }>("settings.getSnapshot", { section: "permissions" }, "settings.permissions", false);
  const refreshPermissions = permissions.refresh;
  useEffect(() => watchPermissionChanges(() => { void refreshPermissions(true); }), [refreshPermissions]);
  const [error, setError] = useState("");
  /**
   * Neither notifications nor alarms are allowed, so nothing can sound: every prayer is silent and the bells cannot be
   * changed. The chosen modes stay stored and come back once the person allows either one. A backend that sends no
   * such permissions (a browser) is never blocked.
   */
  const permissionItems = Array.isArray(permissions.data?.items) ? permissions.data.items : [];
  const blocked = refused(permissionItems, "notifications") && refused(permissionItems, "exactalarms");

  const ready = Boolean(adhan.data?.perPrayerOverrides && notifications.data);
  const overrideOf = (prayer: string) => adhan.data?.perPrayerOverrides.find((item) => same(item.prayer, prayer));
  /** Sunrise and Imsak have no adhan: no bell for them. */
  const hasBell = (prayer: string) => Boolean(overrideOf(prayer));
  const modeOf = (prayer: string): PrayerAlertMode => {
    if (blocked) return "off";
    if (notifications.data && !notifications.data.enableAdhan) return "off";
    return overrideOf(prayer)?.mode ?? "adhan";
  };

  const saveAdhan = async (next: AdhanAlertSettings) => {
    adhan.setData(next);
    const response = await patchSettingsSection("adhan", next);
    if (!response.ok) { setError(response.error ?? ""); void adhan.refresh(true); return false; }
    adhan.setData(response.data.projection as AdhanAlertSettings);
    setError("");
    return true;
  };

  const updateOverride = (prayer: string, change: Partial<PrayerOverride>, others?: Partial<PrayerOverride>) => {
    if (!adhan.data) return Promise.resolve(false);
    return saveAdhan({
      ...adhan.data,
      perPrayerOverrides: adhan.data.perPrayerOverrides.map((item) =>
        same(item.prayer, prayer) ? { ...item, ...change } : others ? { ...item, ...others } : item),
    });
  };

  const setMode = async (prayer: string, mode: PrayerAlertMode) => {
    if (blocked || !notifications.data) return false;
    if (!notifications.data.enableAdhan) {
      if (mode === "off") return true;
      // The app-wide switch was off, so every bell showed "off". Turning one prayer on keeps the others as they looked.
      const next = { ...notifications.data, enableAdhan: true };
      notifications.setData(next);
      const response = await patchSettingsSection("notifications", next);
      if (!response.ok) { setError(response.error ?? ""); void notifications.refresh(true); return false; }
      notifications.setData(response.data.projection as NotificationAlertSettings);
      return updateOverride(prayer, { mode }, { mode: "off" });
    }
    return updateOverride(prayer, { mode });
  };

  const cycleMode = (prayer: string) => {
    const current = PRAYER_ALERT_MODES.indexOf(modeOf(prayer));
    return setMode(prayer, PRAYER_ALERT_MODES[(current + 1) % PRAYER_ALERT_MODES.length]);
  };

  const setOffset = (prayer: string, minutes: number) => {
    if (!adhan.data) return Promise.resolve(false);
    return saveAdhan({ ...adhan.data, offsets: { ...adhan.data.offsets, [prayer.toLowerCase()]: minutes } });
  };

  return {
    ready, error, blocked, data: adhan.data, hasBell, modeOf, overrideOf, setMode, cycleMode, updateOverride, setOffset,
    offsetOf: (prayer: string) => adhan.data?.offsets?.[prayer.toLowerCase()] ?? 0,
  };
}

export type PrayerAlerts = ReturnType<typeof usePrayerAlerts>;
