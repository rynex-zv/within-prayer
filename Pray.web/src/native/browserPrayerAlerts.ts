import { appClient } from "@/client/appClient";
import { nativeBackendReady } from "@/client/applicationClient";
import { automationRuntimeActive } from "@/automation/config";
import { playBrowserAdhanSound } from "./browserAdhanSounds";

/**
 * Prayer alerts in the browser: at each prayer time a Notification (when allowed) and the selected adhan.
 * The schedule is Core's (`alerts.getUpcoming`: same prayers, sound overrides and location clock as the native
 * apps); this module only fires it. Browsers cannot wake a closed page, so alerts fire while the app is open
 * (a tab or an installed PWA, also in the background). Native hosts schedule with the operating system instead.
 */
type UpcomingAlert = { prayer: string; atUnixMilliseconds: number; title: string; body: string; soundId: string };
type UpcomingAlerts = { enabled: boolean; items: UpcomingAlert[] };
type AdhanSnapshot = { volume?: number };

const RELOAD_MS = 30 * 60 * 1000; // re-read the plan: midnight rollover, DST, missed changes
const LATE_TOLERANCE_MS = 2 * 60 * 1000; // a throttled background timer may wake late; older alerts are skipped
const MAX_TIMER_MS = 10 * 60 * 1000; // browsers clamp long timers in background tabs; re-arm in short hops

let started = false;
let timer = 0;
let reloadTimer = 0;
let plan: UpcomingAlert[] = [];
const fired = new Set<string>();

export function startBrowserPrayerAlerts(): () => void {
  if (started || nativeBackendReady() || automationRuntimeActive() || typeof window === "undefined") return () => undefined;
  started = true;
  void reload();
  reloadTimer = window.setInterval(() => void reload(), RELOAD_MS);
  // Any saved change (location, method, adhan settings, language, qada reminders) can move or silence alerts.
  const unsubscribe = appClient.subscribe((event) => {
    if (event.domain === "settings" || event.domain === "app" || event.domain === "today" || event.domain === "qada") void reload();
  });
  const onVisible = () => { if (document.visibilityState === "visible") void reload(); };
  document.addEventListener("visibilitychange", onVisible);
  return () => {
    started = false;
    window.clearTimeout(timer);
    window.clearInterval(reloadTimer);
    unsubscribe();
    document.removeEventListener("visibilitychange", onVisible);
  };
}

async function reload(): Promise<void> {
  const result = await appClient.query<UpcomingAlerts>({ name: "alerts.getUpcoming", domain: "alerts", projectionKey: "alerts.upcoming" });
  if (!result.ok || result.notModified) return;
  plan = result.data.enabled ? result.data.items.filter((item) => !fired.has(key(item))) : [];
  arm();
}

function arm(): void {
  window.clearTimeout(timer);
  const next = plan.find((item) => item.atUnixMilliseconds > Date.now() - LATE_TOLERANCE_MS);
  if (!next) return;
  const wait = Math.max(0, next.atUnixMilliseconds - Date.now());
  timer = window.setTimeout(() => {
    if (Date.now() + 250 < next.atUnixMilliseconds) { arm(); return; } // intermediate hop
    void fire(next);
  }, Math.min(wait, MAX_TIMER_MS));
}

async function fire(alert: UpcomingAlert): Promise<void> {
  const id = key(alert);
  if (fired.has(id)) return;
  fired.add(id);
  plan = plan.filter((item) => key(item) !== id);
  arm();
  if (Date.now() - alert.atUnixMilliseconds > LATE_TOLERANCE_MS) return;

  if ("Notification" in window && Notification.permission === "granted") {
    try {
      const registration = await navigator.serviceWorker?.getRegistration?.();
      // A service-worker notification also shows when the tab is in the background and on Android Chrome,
      // where `new Notification()` is not allowed.
      if (registration) await registration.showNotification(alert.title, { body: alert.body, tag: id, requireInteraction: true });
      else new Notification(alert.title, { body: alert.body, tag: id, requireInteraction: true });
    } catch (error) {
      console.warn("[pray.alerts] notification failed", error);
    }
  }
  if (alert.soundId !== "adhan_silent") {
    try {
      const adhan = await appClient.query<AdhanSnapshot>({ name: "settings.getSnapshot", payload: { section: "adhan" }, domain: "settings", projectionKey: "settings.adhan" });
      await playBrowserAdhanSound(alert.soundId, adhan.ok && !adhan.notModified ? adhan.data.volume ?? 100 : 100);
    } catch (error) {
      // Autoplay policy: the page needs one user interaction (any tap) before it may start audio.
      console.warn("[pray.alerts] adhan playback blocked", error);
    }
  }
}

function key(alert: UpcomingAlert): string {
  return `${alert.prayer}:${alert.atUnixMilliseconds}`;
}
