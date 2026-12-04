import { appClient } from "@/client/appClient";
import { nativeBackendReady } from "@/client/applicationClient";
import { automationRuntimeActive } from "@/automation/config";
import { getLabel } from "@/state/appStore";
import { playBrowserAdhanSound, stopActiveBrowserAdhanSound } from "./browserAdhanSounds";

/**
 * Prayer alerts in the browser: at each prayer time a Notification (when allowed) and the selected adhan.
 * The schedule is Core's (`alerts.getUpcoming`: same prayers, sound overrides and location clock as the native
 * apps); this module only fires it. Browsers cannot wake a closed page, so alerts fire while the app is open
 * (a tab or an installed PWA, also in the background). Native hosts schedule with the operating system instead.
 */
type UpcomingAlert = { prayer: string; atUnixMilliseconds: number; title: string; body: string; soundId: string; qadaPrayer?: string | null };
type UpcomingAlerts = { enabled: boolean; items: UpcomingAlert[] };
type AdhanSnapshot = { volume?: number; sounds?: { id: string; selected: boolean }[] };
/** What a ringing notification carries, so its Stop / Snooze buttons can act on it (also after a snooze). */
export type BrowserAlertRing = {
  tag: string; title: string; body: string; soundId: string; snoozable: boolean;
  /** An "after each prayer" qada reminder: the prayer its "Prayed it" button records. */
  qadaPrayer?: string | null;
};

const ALERT_ACTION_MESSAGE = "pray-alert-action"; // posted by the service worker (scripts/generate-manifest.mjs)
const SNOOZE_MINUTES = 10; // the native apps' "Remind me after 10 minutes"

const RELOAD_MS = 30 * 60 * 1000; // re-read the plan: midnight rollover, DST, missed changes
const LATE_TOLERANCE_MS = 2 * 60 * 1000; // a throttled background timer may wake late; older alerts are skipped
const MAX_TIMER_MS = 10 * 60 * 1000; // browsers clamp long timers in background tabs; re-arm in short hops

let started = false;
let timer = 0;
let reloadTimer = 0;
let plan: UpcomingAlert[] = [];
const fired = new Set<string>();
const snoozes = new Map<string, number>();
let ringing: string | undefined;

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
  navigator.serviceWorker?.addEventListener("message", onWorkerMessage);
  return () => {
    started = false;
    window.clearTimeout(timer);
    window.clearInterval(reloadTimer);
    unsubscribe();
    document.removeEventListener("visibilitychange", onVisible);
    navigator.serviceWorker?.removeEventListener("message", onWorkerMessage);
    snoozes.forEach((handle) => window.clearTimeout(handle));
    snoozes.clear();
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
  // Adhan alerts get Stop / Snooze like the native ones; the qada knock is a few seconds and needs neither.
  await ringBrowserAlert({ tag: id, title: alert.title, body: alert.body, soundId: alert.soundId, snoozable: !alert.prayer.startsWith("qada"), qadaPrayer: alert.qadaPrayer });
}

/**
 * Shows the notification without the system sound (`silent`) and plays the app's own sound instead:
 * the selected adhan (Default = the bundled one) or the qada knock. Snoozable alerts carry Stop and Snooze buttons.
 */
export async function ringBrowserAlert(ring: BrowserAlertRing, volume?: number): Promise<void> {
  if ("Notification" in window && Notification.permission === "granted") {
    try {
      const registration = await navigator.serviceWorker?.getRegistration?.();
      const options: NotificationOptions & { actions?: { action: string; title: string }[] } = {
        body: ring.body,
        tag: ring.tag,
        requireInteraction: ring.snoozable || Boolean(ring.qadaPrayer),
        silent: true,
        data: ring,
      };
      // A service-worker notification also shows when the tab is in the background and on Android Chrome,
      // where `new Notification()` is not allowed. Only those can carry buttons.
      if (registration) {
        if (ring.snoozable) options.actions = [
          { action: "stop", title: getLabel("Stop") },
          { action: "snooze", title: getLabel("SnoozeDelayLabel").replace("{0}", String(SNOOZE_MINUTES)) },
        ];
        if (ring.qadaPrayer) options.actions = [{ action: "prayed", title: getLabel("qadaReminderPrayedAction") }];
        await registration.showNotification(ring.title, options);
      } else new Notification(ring.title, options).onclose = () => stopRinging(ring.tag);
    } catch (error) {
      console.warn("[pray.alerts] notification failed", error);
    }
  }
  if (ring.soundId === "adhan_silent") return;
  try {
    // Callers inside a platform operation pass the volume: a settings query from there would wait for that
    // same operation to finish (the browser backend runs operations one at a time) and deadlock until timeout.
    const level = volume ?? (await readAdhanSettings())?.volume ?? 100;
    ringing = ring.tag;
    await playBrowserAdhanSound(ring.soundId, level);
  } catch (error) {
    // Autoplay policy: the page needs one user interaction (any tap) before it may start audio.
    console.warn("[pray.alerts] sound playback blocked", error);
  }
}

/** The adhan section as saved now (the "alerts" domain is never answered from the revision cache). */
async function readAdhanSettings(): Promise<AdhanSnapshot | undefined> {
  const adhan = await appClient.query<AdhanSnapshot>({ name: "settings.getSnapshot", payload: { section: "adhan" }, domain: "alerts", projectionKey: "alerts.adhanSettings" });
  return adhan.ok && !adhan.notModified ? adhan.data : undefined;
}

function stopRinging(tag?: string): void {
  if (tag && ringing !== tag) return;
  ringing = undefined;
  stopActiveBrowserAdhanSound();
}

function onWorkerMessage(event: MessageEvent): void {
  const message = event.data as { type?: string; action?: string; ring?: BrowserAlertRing } | undefined;
  if (message?.type !== ALERT_ACTION_MESSAGE || !message.ring) return;
  const ring = message.ring;
  if (message.action === "stop" || message.action === "close") stopRinging(ring.tag);
  if (message.action === "prayed" && ring.qadaPrayer) {
    // The same command as a tap on the tracker, so it shows in history and can be reverted there.
    void appClient.command({ name: "qada.pray", payload: { counts: { [ring.qadaPrayer]: 1 } }, domain: "qada", projectionKey: "qada.snapshot" })
      .then((result) => { if (!result.ok) console.warn("[pray.alerts] qada record failed", result.error); });
  }
  if (message.action === "snooze") {
    stopRinging(ring.tag);
    window.clearTimeout(snoozes.get(ring.tag));
    snoozes.set(ring.tag, window.setTimeout(() => {
      snoozes.delete(ring.tag);
      void ringBrowserAlert(ring);
    }, SNOOZE_MINUTES * 60 * 1000));
  }
}

function key(alert: UpcomingAlert): string {
  return `${alert.prayer}:${alert.atUnixMilliseconds}`;
}
