import { useEffect, useState } from "react";
import { useNavigate } from "@tanstack/react-router";
import { AppLink } from "@/components/AppLink";
import { Bell, BellOff, ChevronRight, Play, Square, Vibrate } from "lucide-react";
import { Sheet, type SheetSteps } from "@/components/Sheet";
import { Picker } from "@/components/Picker";
import { MinuteStepper } from "@/components/MinuteStepper";
import { useAppLabels } from "@/hooks/useAppLabels";
import { platformIntents } from "@/client/applicationClient";
import { cn } from "@/lib/utils";
import { PRAYER_ALERT_MODES, type PrayerAlertMode, type PrayerAlerts } from "@/domains/today/prayerAlerts";

const MODE_ICON = { adhan: Bell, vibrate: Vibrate, off: BellOff } as const;

/** The bell next to a prayer: one tap moves adhan → vibrate → off. */
export function PrayerBell({ prayer, name, alerts, className }: { prayer: string; name: string; alerts: PrayerAlerts; className?: string }) {
  const t = useAppLabels();
  const [busy, setBusy] = useState(false);
  const navigate = useNavigate();
  if (!alerts.ready || !alerts.hasBell(prayer)) return null;
  const mode = alerts.modeOf(prayer);
  const Icon = MODE_ICON[mode];
  const label = alerts.blocked ? t("prayerAlert_blocked") : t(`prayerAlert_${mode}`);
  return (
    <button
      type="button"
      disabled={busy}
      onClick={(event) => {
        event.stopPropagation();
        // Silent because nothing is allowed: the bell opens the permissions page instead of cycling modes.
        if (alerts.blocked) { void navigate({ to: "/settings/permissions" }); return; }
        setBusy(true);
        void alerts.cycleMode(prayer).finally(() => setBusy(false));
      }}
      aria-label={`${name}: ${label}. ${t("prayerAlertTapToChange")}`}
      title={label}
      data-selector-name={`today:bell:${prayer}`}
      data-mode={alerts.blocked ? "blocked" : mode}
      className={cn(
        "inline-flex h-10 w-10 shrink-0 items-center justify-center rounded-full transition-colors disabled:opacity-60",
        mode === "off" ? "text-muted-foreground hover:bg-muted" : "bg-primary/10 text-primary hover:bg-primary/20",
        className,
      )}
    >
      <Icon className="h-5 w-5" aria-hidden="true" />
    </button>
  );
}

/** Everything about one prayer's alert, opened by tapping the prayer on Today. */
export function PrayerSheet({ prayer, name, time, alerts, onClose, steps }: {
  prayer: string; name: string; time?: string; alerts: PrayerAlerts; onClose: () => void; steps?: SheetSteps;
}) {
  const t = useAppLabels();
  const [playing, setPlaying] = useState(false);
  const [testStatus, setTestStatus] = useState("");
  // Stop a preview when the sheet closes.
  useEffect(() => () => { void platformIntents.stopAdhanSoundPreview(); }, []);

  const item = alerts.overrideOf(prayer);
  const mode = alerts.modeOf(prayer);
  const offset = alerts.offsetOf(prayer);
  const sounds = (alerts.data?.sounds ?? [])
    // Silent is the vibrate mode now; still listed for a prayer that already uses it.
    .filter((sound) => !sound.needsDownload && (sound.id !== "adhan_silent" || sound.id === item?.soundId));
  const appSound = alerts.data?.sounds.find((sound) => sound.selected);
  const effectiveSoundId = item?.soundId && item.soundId !== "default" ? item.soundId : appSound?.id;

  const togglePreview = async () => {
    if (playing) { await platformIntents.stopAdhanSoundPreview(); setPlaying(false); return; }
    if (!effectiveSoundId) return;
    const response = await platformIntents.previewAdhanSound(effectiveSoundId);
    setPlaying(response.ok);
  };

  const runTest = async () => {
    setTestStatus("");
    const response = await platformIntents.testNotification();
    setTestStatus(response.ok ? t("status_testNotification") : t("status_error"));
  };

  // Sunrise has no adhan, but its time can still be moved.
  const timeAdjust = (
    <section className="flex flex-col gap-2">
      <h3 className="text-sm font-semibold">{t("prayerTimeAdjust")}</h3>
      <p className="text-xs text-muted-foreground">{t("prayerTimeAdjustHint")}</p>
      <MinuteStepper label={t("prayerTimeAdjust")} selectorName="prayer:offset" value={offset} onChange={(minutes) => { void alerts.setOffset(prayer, minutes); }} />
    </section>
  );

  return (
    <Sheet
      title={name}
      subtitle={time ? <bdi dir="auto" className="tabular-nums">{time}</bdi> : undefined}
      onClose={onClose}
      steps={steps}
      selectorName="prayer"
    >
      {!alerts.ready ? (
        // Still loading: never say "no adhan" for a prayer that has one.
        <div className="flex flex-col gap-3" aria-busy="true" data-selector-name="prayer:loading">
          <div className="h-10 animate-pulse rounded-xl bg-muted" />
          <div className="h-24 animate-pulse rounded-xl bg-muted" />
        </div>
      ) : !item ? (
        <div className="flex flex-col gap-4">
          <p className="text-sm text-muted-foreground">{t("prayerAlertNoAdhan")}</p>
          {alerts.data ? timeAdjust : null}
        </div>
      ) : (
        <div className="flex flex-col gap-4">
          {alerts.error ? <div role="alert" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">{alerts.error}</div> : null}

          <section className="flex flex-col gap-2" aria-label={t("prayerAlertWhenItsTime")}>
            <h3 className="text-sm font-semibold">{t("prayerAlertWhenItsTime")}</h3>
            {alerts.blocked ? (
              <AppLink to="/settings/permissions" className="flex items-start gap-3 rounded-xl border border-border p-3 hover:border-primary/50" data-selector-name="prayer:mode-blocked">
                <BellOff className="mt-0.5 h-5 w-5 shrink-0 text-muted-foreground" aria-hidden="true" />
                <div className="min-w-0 flex-1">
                  <div className="text-sm font-semibold">{t("prayerAlert_blocked")}</div>
                  <p className="mt-1 text-xs text-muted-foreground">{t("prayerAlertHint_blocked")}</p>
                </div>
                <ChevronRight className="mt-0.5 h-4 w-4 shrink-0 text-muted-foreground rtl:rotate-180" aria-hidden="true" />
              </AppLink>
            ) : (
              <>
                <div className="grid grid-cols-3 gap-2" role="radiogroup" aria-label={t("prayerAlertWhenItsTime")}>
                  {PRAYER_ALERT_MODES.map((option: PrayerAlertMode) => {
                    const Icon = MODE_ICON[option];
                    const active = mode === option;
                    return (
                      <button
                        key={option}
                        type="button"
                        role="radio"
                        aria-checked={active}
                        onClick={() => { void alerts.setMode(prayer, option); }}
                        data-selector-name={`prayer:mode:${option}`}
                        className={cn("flex min-h-16 flex-col items-center justify-center gap-1 rounded-xl border px-2 py-2 text-sm",
                          active ? "border-primary bg-primary/10 font-semibold text-primary" : "border-border hover:border-primary/50")}
                      >
                        <Icon className="h-5 w-5" aria-hidden="true" />
                        {t(`prayerAlert_${option}`)}
                      </button>
                    );
                  })}
                </div>
                <p className="text-xs text-muted-foreground" data-selector-name="prayer:mode-hint">{t(`prayerAlertHint_${mode}`)}</p>
              </>
            )}
          </section>

          {mode === "adhan" ? (
            <section className="flex flex-col gap-2">
              <h3 className="text-sm font-semibold">{t("adhanSound")}</h3>
              <div className="grid grid-cols-[minmax(0,1fr)_auto] gap-2">
                <Picker
                  value={item.soundId || "default"}
                  onChange={(soundId) => { void alerts.updateOverride(prayer, { soundId }); setPlaying(false); void platformIntents.stopAdhanSoundPreview(); }}
                  selectorName="prayer:sound"
                  ariaLabel={t("adhanSound")}
                >
                  <option value="default">{`${t("prayerSoundAppDefault")}${appSound ? `: ${appSound.label}` : ""}`}</option>
                  {sounds.map((sound) => <option key={sound.id} value={sound.id}>{sound.label}</option>)}
                </Picker>
                <button
                  type="button"
                  onClick={() => { void togglePreview(); }}
                  aria-label={playing ? t("Stop") : t("play")}
                  data-selector-name="prayer:sound-play"
                  className="flex min-h-9 items-center justify-center rounded-md border border-border px-3"
                >
                  {playing ? <Square className="h-4 w-4" /> : <Play className="h-4 w-4" />}
                </button>
              </div>
              <AppLink to="/settings/adhan" data-selector-name="prayer:manage-sounds" className="inline-flex items-center gap-1 self-start text-xs text-primary underline-offset-2 hover:underline">
                {t("manageAdhanSounds")}
                <ChevronRight aria-hidden="true" className="h-3.5 w-3.5 rtl:rotate-180" />
              </AppLink>
              <AppLink to="/settings/adhkar" data-selector-name="prayer:adhkar" className="inline-flex items-center gap-1 self-start text-xs text-primary underline-offset-2 hover:underline">
                {t("alarmAdhkarEdit")}
                <ChevronRight aria-hidden="true" className="h-3.5 w-3.5 rtl:rotate-180" />
              </AppLink>
              <label className="text-sm">
                <span className="mb-1 block text-xs text-muted-foreground">{t("vibration")}</span>
                <Picker value={item.vibration || "default"} onChange={(vibration) => { void alerts.updateOverride(prayer, { vibration }); }} selectorName="prayer:vibration" ariaLabel={t("vibration")}>
                  {(alerts.data?.vibrationOverrideOptions ?? []).map((option) => <option key={option.id} value={option.id}>{option.label}</option>)}
                </Picker>
              </label>
            </section>
          ) : null}

          {timeAdjust}

          <section className="flex flex-col gap-1">
            <button type="button" onClick={() => { void runTest(); }} data-selector-name="prayer:test" className="rounded-md border border-border bg-card px-3 py-2 text-sm font-medium">
              {t("testNotification")}
            </button>
            {testStatus ? <p role="status" className="text-xs text-muted-foreground">{testStatus}</p> : null}
          </section>
        </div>
      )}
    </Sheet>
  );
}
