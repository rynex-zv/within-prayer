import { isStorePreviewLoad } from "@/storePreviewPath";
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
 *
 * With several tabs open, exactly one rings: the tabs elect a leader (Web Locks) that alone schedules alerts and
 * snoozes; when it closes, the next tab takes over. A browser lets only a page the user has tapped start audio,
 * so the leader hands the sound to a tab that was tapped when it was not; if no tab may play yet, the adhan
 * starts on the first tap or key press in any tab while the alert is still up.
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

type TabMessage =
  | { t: "hello"; from: string; active: boolean }
  | { t: "state"; from: string; active: boolean }
  | { t: "active"; from: string }
  | { t: "bye"; from: string }
  | { t: "play"; from: string; to: string; id: string; sentAt: number; ring: BrowserAlertRing }
  | { t: "played"; to: string; id: string; ok: boolean }
  | { t: "pending"; ring: BrowserAlertRing; until: number }
  | { t: "heard"; tag: string }
  | { t: "stop"; tag: string }
  | { t: "fired"; id: string; at: number }
  | { t: "snoozes"; list: Snooze[] }
  | { t: "sync"; to: string; fired: [string, number][]; snoozes: Snooze[] };

type Snooze = { ring: BrowserAlertRing; at: number };

const ALERT_ACTION_MESSAGE = "pray-alert-action"; // posted by the service worker (scripts/generate-manifest.mjs)
const SNOOZE_MINUTES = 10; // the native apps' "Remind me after 10 minutes"

const RELOAD_MS = 30 * 60 * 1000; // re-read the plan: midnight rollover, DST, missed changes
const LATE_TOLERANCE_MS = 2 * 60 * 1000; // a throttled background timer may wake late; older alerts are skipped
const MAX_TIMER_MS = 10 * 60 * 1000; // browsers clamp long timers in background tabs; re-arm in short hops
const PLAY_ANSWER_MS = 2000; // how long the leader waits for another tab to take the sound
const PLAY_ACCEPT_MS = 1500; // a request older than this is refused: the leader may already have given up and played
// Mouse presses activate on pointerdown, touch and pen only on release; keys on keydown.
const INTERACTION_EVENTS = ["pointerdown", "pointerup", "keydown"] as const;
const PENDING_MS = 15 * 60 * 1000; // a blocked adhan still starts on a tap within this time (or until Stop)

const CHANNEL_NAME = "pray-alerts:v1";
const LEADER_LOCK = "pray-alerts-leader"; // never rename: tabs of different versions must share it to ring once
const FIRED_KEEP_MS = 24 * 60 * 60 * 1000;

const TAB_ID = globalThis.crypto?.randomUUID?.() ?? `${Date.now()}_${Math.random().toString(16).slice(2)}`;

let started = false;
let leader = false;
let releaseLeader: (() => void) | undefined;
let channel: BroadcastChannel | undefined;
let timer = 0;
let reloadTimer = 0;
let plan: UpcomingAlert[] = [];
const snoozeTimers = new Map<string, number>();
// Kept in every tab and mirrored over the channel, so a tab that takes over as leader never rings an alert
// again and still rings the snoozes (the app's state stays in Core; these are only this browser session's).
const fired = new Map<string, number>();
let snoozes: Snooze[] = [];
/** Other tabs that were tapped (may start audio), most recent last. */
const activeTabs = new Set<string>();
const playAnswers = new Map<string, (ok: boolean) => void>();
let ringing: string | undefined;
let pending: { ring: BrowserAlertRing; until: number } | undefined;
let announcedActive = false;
/** Whether this page may start audio without a tap (probed once; a tap makes it so anyway). */
let autoplayAllowed: boolean | undefined;
let soundBlocked = false;
const gateListeners = new Set<(blocked: boolean) => void>();

/**
 * True while no open tab could ring the adhan: this one was never tapped, the browser blocks its audio and no
 * other tab was tapped either. The app then shows a bar asking for one tap (and how to allow it for good).
 */
export function adhanSoundBlocked(): boolean {
  return soundBlocked;
}

export function subscribeAdhanSoundGate(listener: (blocked: boolean) => void): () => void {
  gateListeners.add(listener);
  return () => gateListeners.delete(listener);
}

let pendingTimer = 0;

/** Holds (or drops) the adhan that came due while no tab could play it; the sound bar follows it. */
function setPending(value: typeof pending): void {
  pending = value;
  window.clearTimeout(pendingTimer);
  if (value) pendingTimer = window.setTimeout(updateGate, Math.max(0, value.until - Date.now()) + 50);
  updateGate();
}

function updateGate(): void {
  // Only a real failure shows the bar: an adhan came due and no open tab could play it. Never a guess beforehand,
  // never in the showcase.
  const next = started && !isStorePreviewLoad && pending !== undefined && Date.now() <= pending.until;
  if (next === soundBlocked) return;
  soundBlocked = next;
  gateListeners.forEach((listener) => listener(next));
}

export function startBrowserPrayerAlerts(): () => void {
  // The showcase (/secret/preview) is a demo embedded on other sites: it never sounds an adhan.
  if (started || isStorePreviewLoad || nativeBackendReady() || automationRuntimeActive() || typeof window === "undefined") return () => undefined;
  started = true;
  channel = typeof BroadcastChannel !== "undefined" ? new BroadcastChannel(CHANNEL_NAME) : undefined;
  if (channel) channel.onmessage = (event) => onTabMessage(event.data as TabMessage);
  // Any saved change (location, method, adhan settings, language, qada reminders), also in another tab, can move
  // or silence alerts.
  const unsubscribe = appClient.subscribe((event) => {
    if (event.domain === "settings" || event.domain === "app" || event.domain === "today" || event.domain === "qada") void reload();
  });
  const onVisible = () => { if (document.visibilityState === "visible") void reload(); };
  const onLeave = () => post({ t: "bye", from: TAB_ID });
  document.addEventListener("visibilitychange", onVisible);
  window.addEventListener("pagehide", onLeave);
  for (const name of INTERACTION_EVENTS) window.addEventListener(name, onInteraction, true);
  navigator.serviceWorker?.addEventListener("message", onWorkerMessage);
  announcedActive = canPlay();
  // Says whether this tab can play; the other tabs answer the same about themselves.
  post({ t: "hello", from: TAB_ID, active: announcedActive });
  void probeAutoplay().then((allowed) => { autoplayAllowed = allowed; announceActive(); updateGate(); });
  void reload();
  becomeLeaderWhenFree();
  return () => {
    started = false;
    leader = false;
    releaseLeader?.();
    releaseLeader = undefined;
    window.clearTimeout(timer);
    window.clearInterval(reloadTimer);
    unsubscribe();
    document.removeEventListener("visibilitychange", onVisible);
    window.removeEventListener("pagehide", onLeave);
    for (const name of INTERACTION_EVENTS) window.removeEventListener(name, onInteraction, true);
    navigator.serviceWorker?.removeEventListener("message", onWorkerMessage);
    onLeave();
    channel?.close();
    channel = undefined;
    snoozeTimers.forEach((handle) => window.clearTimeout(handle));
    snoozeTimers.clear();
    activeTabs.clear();
    updateGate();
  };
}

/** Waits for the leader lock (held until this page closes); without Web Locks every tab schedules, deduplicated by the shared fired list. */
function becomeLeaderWhenFree(): void {
  const lead = () => {
    if (!started) return;
    leader = true;
    void reload();
    reloadTimer = window.setInterval(() => void reload(), RELOAD_MS);
    armSnoozes();
  };
  try {
    if (!navigator.locks) { lead(); return; }
    void navigator.locks.request(LEADER_LOCK, () => new Promise<void>((resolve) => {
      if (!started) { resolve(); return; }
      releaseLeader = resolve;
      lead();
    }));
  } catch {
    lead();
  }
}

/** Every tab reads the plan (to know whether a sound is due at all); only the leader arms it. */
async function reload(): Promise<void> {
  if (!started) return;
  const result = await appClient.query<UpcomingAlerts>({ name: "alerts.getUpcoming", domain: "alerts", projectionKey: "alerts.upcoming" });
  if (!result.ok || result.notModified || !started) return;
  plan = result.data.enabled ? result.data.items.filter((item) => !fired.has(key(item))) : [];
  if (leader) arm();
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
  plan = plan.filter((item) => key(item) !== id);
  arm();
  if (!leader || !claim(id)) return;
  if (Date.now() - alert.atUnixMilliseconds > LATE_TOLERANCE_MS) return;
  // Adhan alerts get Stop / Snooze like the native ones; the qada knock is a few seconds and needs neither.
  await deliver({ tag: id, title: alert.title, body: alert.body, soundId: alert.soundId, snoozable: !alert.prayer.startsWith("qada"), qadaPrayer: alert.qadaPrayer });
}

/** The leader rings an alert: its notification here, its sound in whichever tab may play it. */
async function deliver(ring: BrowserAlertRing): Promise<void> {
  await showAlertNotification(ring);
  if (ring.soundId === "adhan_silent") return;
  if (!canPlay()) {
    // This tab was never tapped, so the browser would block its audio: ask the tabs that were, latest first.
    for (const tab of [...activeTabs].reverse()) {
      if (await askTabToPlay(tab, ring)) return;
    }
  }
  // Tapped here, or no tapped tab answered (some browsers still allow a site the user often plays sound on).
  if (!(await playHere(ring))) holdUntilTap(ring);
}

/**
 * Shows the notification and plays its sound in this tab (the test buttons: the tap that started the test
 * allows audio here). If the browser still blocks the sound, it starts on the next tap in any tab.
 */
export async function ringBrowserAlert(ring: BrowserAlertRing, volume?: number): Promise<void> {
  await showAlertNotification(ring);
  if (ring.soundId === "adhan_silent") return;
  if (!(await playHere(ring, volume))) holdUntilTap(ring);
}

/** The notification has no system sound (`silent`): the app plays the selected adhan or the qada knock itself. */
async function showAlertNotification(ring: BrowserAlertRing): Promise<void> {
  if (!("Notification" in window) || Notification.permission !== "granted") return;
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
    } else new Notification(ring.title, options).onclose = () => { stopRinging(ring.tag); post({ t: "stop", tag: ring.tag }); };
  } catch (error) {
    console.warn("[pray.alerts] notification failed", error);
  }
}

/** Starts the sound in this tab; false when the browser's autoplay rule blocked it. */
async function playHere(ring: BrowserAlertRing, volume?: number): Promise<boolean> {
  try {
    // Callers inside a platform operation pass the volume: a settings query from there would wait for that
    // same operation to finish (the browser backend runs operations one at a time) and deadlock until timeout.
    const level = volume ?? (await readAdhanSettings())?.volume ?? 100;
    ringing = ring.tag;
    await playBrowserAdhanSound(ring.soundId, level);
    return true;
  } catch (error) {
    if (ringing === ring.tag) ringing = undefined;
    console.warn("[pray.alerts] sound playback blocked", error);
    return false;
  }
}

function askTabToPlay(tab: string, ring: BrowserAlertRing): Promise<boolean> {
  if (!channel) return Promise.resolve(false);
  const id = `${ring.tag}:${Date.now()}:${Math.random().toString(16).slice(2)}`;
  return new Promise((resolve) => {
    const done = (ok: boolean) => {
      window.clearTimeout(timeout);
      playAnswers.delete(id);
      if (!ok) { activeTabs.delete(tab); updateGate(); } // gone, or blocked after all
      resolve(ok);
    };
    const timeout = window.setTimeout(() => done(false), PLAY_ANSWER_MS);
    playAnswers.set(id, done);
    post({ t: "play", from: TAB_ID, to: tab, id, sentAt: Date.now(), ring });
  });
}

/** No tab may play yet: the adhan starts on the first tap or key press in any tab while the alert is still up. */
function holdUntilTap(ring: BrowserAlertRing): void {
  const until = Date.now() + PENDING_MS;
  setPending({ ring, until });
  post({ t: "pending", ring, until });
}

function onInteraction(): void {
  announceActive();
  updateGate();
  const held = pending;
  if (!held) return;
  setPending(undefined);
  if (Date.now() > held.until) return;
  post({ t: "heard", tag: held.ring.tag });
  // This runs inside the tap, so the browser now lets this page play.
  void playHere(held.ring).then((ok) => { if (!ok) setPending(held); });
}

function announceActive(): void {
  if (announcedActive || !canPlay()) return;
  announcedActive = true;
  post({ t: "active", from: TAB_ID });
}

function onTabMessage(message: TabMessage): void {
  if (!message || !started) return;
  switch (message.t) {
    case "hello":
      if (message.active) { activeTabs.delete(message.from); activeTabs.add(message.from); updateGate(); }
      post({ t: "state", from: TAB_ID, active: canPlay() });
      if (leader) post({ t: "sync", to: message.from, fired: [...fired], snoozes });
      break;
    case "sync":
      if (message.to !== TAB_ID) break;
      message.fired.forEach(([id, at]) => fired.set(id, at));
      if (!snoozes.length) snoozes = message.snoozes;
      plan = plan.filter((item) => !fired.has(key(item)));
      break;
    case "fired":
      fired.set(message.id, message.at);
      plan = plan.filter((item) => key(item) !== message.id);
      break;
    case "snoozes":
      snoozes = message.list;
      if (leader) armSnoozes();
      break;
    case "state":
      if (message.active) { activeTabs.delete(message.from); activeTabs.add(message.from); updateGate(); }
      break;
    case "active":
      activeTabs.delete(message.from);
      activeTabs.add(message.from);
      updateGate();
      break;
    case "bye":
      activeTabs.delete(message.from);
      updateGate();
      break;
    case "play":
      if (message.to !== TAB_ID) break;
      // Answer before loading the sound (a background tab can take seconds to read the file), so the leader never
      // gives up and plays too; a late request is refused for the same reason. This tab owns the sound from here.
      if (!canPlay() || Date.now() - message.sentAt > PLAY_ACCEPT_MS) {
        post({ t: "played", to: message.from, id: message.id, ok: false });
        break;
      }
      post({ t: "played", to: message.from, id: message.id, ok: true });
      void playHere(message.ring).then((ok) => { if (!ok) holdUntilTap(message.ring); });
      break;
    case "played":
      if (message.to === TAB_ID) playAnswers.get(message.id)?.(message.ok);
      break;
    case "pending":
      setPending({ ring: message.ring, until: message.until });
      break;
    case "heard":
      if (pending?.ring.tag === message.tag) setPending(undefined);
      break;
    case "stop":
      stopRinging(message.tag);
      break;
  }
}

/** The adhan section as saved now (the "alerts" domain is never answered from the revision cache). */
async function readAdhanSettings(): Promise<AdhanSnapshot | undefined> {
  const adhan = await appClient.query<AdhanSnapshot>({ name: "settings.getSnapshot", payload: { section: "adhan" }, domain: "alerts", projectionKey: "alerts.adhanSettings" });
  return adhan.ok && !adhan.notModified ? adhan.data : undefined;
}

function stopRinging(tag?: string): void {
  if (tag && pending?.ring.tag === tag) setPending(undefined);
  if (tag && ringing !== tag) return;
  ringing = undefined;
  stopActiveBrowserAdhanSound();
}

/** Every open tab gets the service worker's message; each stops its own sound, only the leader records and snoozes. */
function onWorkerMessage(event: MessageEvent): void {
  const message = event.data as { type?: string; action?: string; ring?: BrowserAlertRing } | undefined;
  if (message?.type !== ALERT_ACTION_MESSAGE || !message.ring) return;
  const ring = message.ring;
  if (message.action === "stop" || message.action === "close" || message.action === "snooze") stopRinging(ring.tag);
  if (message.action === "prayed" && ring.qadaPrayer) {
    // The same command as a tap on the tracker, so it shows in history and can be reverted there.
    // (The service worker sends "prayed" to one window only.)
    void appClient.command({ name: "qada.pray", payload: { counts: { [ring.qadaPrayer]: 1 } }, domain: "qada", projectionKey: "qada.snapshot" })
      .then((result) => { if (!result.ok) console.warn("[pray.alerts] qada record failed", result.error); });
  }
  if (message.action === "snooze") {
    // Keyed by tag, so the copies every tab writes are one snooze; the leader (now or later) rings it.
    const at = Date.now() + SNOOZE_MINUTES * 60 * 1000;
    writeSnoozes([...readSnoozes().filter((item) => item.ring.tag !== ring.tag), { ring, at }]);
  }
}

function armSnoozes(): void {
  snoozeTimers.forEach((handle) => window.clearTimeout(handle));
  snoozeTimers.clear();
  for (const snooze of readSnoozes()) {
    snoozeTimers.set(snooze.ring.tag, window.setTimeout(() => {
      snoozeTimers.delete(snooze.ring.tag);
      const left = readSnoozes();
      const current = left.find((item) => item.ring.tag === snooze.ring.tag);
      if (!current) return; // stopped or re-snoozed elsewhere
      if (current.at > Date.now() + 250) { armSnoozes(); return; }
      writeSnoozes(left.filter((item) => item !== current));
      if (!leader || !claim(`${current.ring.tag}:snooze:${current.at}`)) return;
      void deliver(current.ring);
    }, Math.min(Math.max(0, snooze.at - Date.now()), MAX_TIMER_MS)));
  }
}

function readSnoozes(): Snooze[] {
  // A snooze whose time passed while no tab was open is dropped, like a missed alert.
  return snoozes.filter((item) => Date.now() - item.at < LATE_TOLERANCE_MS);
}

/** Every tab gets the Snooze message and writes the same list (keyed by tag); the leader arms it. */
function writeSnoozes(list: Snooze[]): void {
  snoozes = list;
  post({ t: "snoozes", list });
  if (leader) armSnoozes();
}

/** Marks an alert as rung for all tabs; false when it already was (by this tab or another). */
function claim(id: string): boolean {
  if (fired.has(id)) return false;
  const now = Date.now();
  for (const [name, at] of fired) if (now - at > FIRED_KEEP_MS) fired.delete(name);
  fired.set(id, now);
  post({ t: "fired", id, at: now });
  return true;
}

function post(message: TabMessage): void {
  try { channel?.postMessage(message); } catch { /* closed */ }
}

/**
 * Whether the browser lets this page start sound without a tap: Firefox says so directly; elsewhere a silent
 * clip is started unmuted (allowed after a tap, or when the user set the site's autoplay to Allow).
 */
async function probeAutoplay(): Promise<boolean> {
  const policy = (navigator as Navigator & { getAutoplayPolicy?: (type: string) => string }).getAutoplayPolicy?.("mediaelement");
  if (policy) return policy === "allowed";
  try {
    const audio = new Audio(SILENT_WAV);
    audio.volume = 0.01;
    await audio.play();
    audio.pause();
    return true;
  } catch (error) {
    return (error as DOMException)?.name !== "NotAllowedError";
  }
}

/** 50 ms of 8 kHz 8-bit silence. */
const SILENT_WAV = (() => {
  const samples = 400;
  const bytes = new Uint8Array(44 + samples);
  const view = new DataView(bytes.buffer);
  const text = (offset: number, value: string) => { for (let i = 0; i < value.length; i++) bytes[offset + i] = value.charCodeAt(i); };
  text(0, "RIFF"); view.setUint32(4, 36 + samples, true); text(8, "WAVE");
  text(12, "fmt "); view.setUint32(16, 16, true); view.setUint16(20, 1, true); view.setUint16(22, 1, true);
  view.setUint32(24, 8000, true); view.setUint32(28, 8000, true); view.setUint16(32, 1, true); view.setUint16(34, 8, true);
  text(36, "data"); view.setUint32(40, samples, true);
  bytes.fill(128, 44);
  let binary = "";
  bytes.forEach((byte) => { binary += String.fromCharCode(byte); });
  return `data:audio/wav;base64,${btoa(binary)}`;
})();

/** This tab may start sound now: it was tapped, or the browser allows the site to play without a tap. */
function canPlay(): boolean {
  return hasBeenActive() || autoplayAllowed === true;
}

function hasBeenActive(): boolean {
  // Without the User Activation API there is no way to know: try to play and fall back to the first tap.
  return (navigator as Navigator & { userActivation?: { hasBeenActive: boolean } }).userActivation?.hasBeenActive ?? true;
}

function key(alert: UpcomingAlert): string {
  return `${alert.prayer}:${alert.atUnixMilliseconds}`;
}
