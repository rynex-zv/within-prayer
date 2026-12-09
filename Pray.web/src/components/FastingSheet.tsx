import { Sheet } from "@/components/Sheet";
import { MinuteStepper } from "@/components/MinuteStepper";
import { ReminderEditor, defaultReminderDirections, defaultReminderUnits } from "@/components/ReminderEditor";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAdhanSettings } from "@/domains/today/adhanSettings";

/** Imsak and Iftar: how far they sit from Fajr and Maghrib, and their reminders. Opened from their times on Today. */
export function FastingSheet({ imsakTime, iftarTime, onClose }: { imsakTime?: string; iftarTime?: string; onClose: () => void }) {
  const t = useAppLabels();
  const { data, error, save } = useAdhanSettings();
  const units = data?.reminderUnits ?? defaultReminderUnits(t);
  const directions = data?.reminderDirections ?? defaultReminderDirections(t);

  return (
    <Sheet title={t("fastingTitle")} onClose={onClose} selectorName="fasting">
      {!data ? null : (
        <div className="flex flex-col gap-5">
          {error ? <div role="alert" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">{error}</div> : null}

          <section className="flex flex-col gap-2" data-selector-name="fasting:imsak">
            <h3 className="flex items-baseline justify-between gap-2 text-sm font-semibold">
              {t("imsak")}
              {imsakTime ? <bdi dir="auto" className="tabular-nums text-muted-foreground">{imsakTime}</bdi> : null}
            </h3>
            <p className="text-xs text-muted-foreground">{t("imsakAdvanceHint")}</p>
            <MinuteStepper label={t("imsakAdvance")} selectorName="adhan:imsak-advance" signed={false} value={data.fasting.imsakAdvance} onChange={(imsakAdvance) => { void save({ ...data, fasting: { ...data.fasting, imsakAdvance } }); }} />
            <ReminderEditor title={t("imsakReminders")} selectorPrefix="adhan:imsak-reminder" reminders={data.imsakReminders ?? []} units={units} directions={directions} onChange={(imsakReminders) => { void save({ ...data, imsakReminders }); }} />
          </section>

          <section className="flex flex-col gap-2" data-selector-name="fasting:iftar">
            <h3 className="flex items-baseline justify-between gap-2 text-sm font-semibold">
              {t("iftar")}
              {iftarTime ? <bdi dir="auto" className="tabular-nums text-muted-foreground">{iftarTime}</bdi> : null}
            </h3>
            <p className="text-xs text-muted-foreground">{t("iftarDelayHint")}</p>
            <MinuteStepper label={t("iftarDelay")} selectorName="adhan:iftar-delay" signed={false} value={data.fasting.iftarDelay} onChange={(iftarDelay) => { void save({ ...data, fasting: { ...data.fasting, iftarDelay } }); }} />
            <ReminderEditor title={t("iftarReminders")} selectorPrefix="adhan:iftar-reminder" reminders={data.iftarReminders ?? []} units={units} directions={directions} onChange={(iftarReminders) => { void save({ ...data, iftarReminders }); }} />
          </section>

          {/* The minutes before Fajr above are the one Imsak setting. An extra Imsak shift from older versions is shown
              only while it is set, with a way to clear it. */}
          {(data.offsets.imsak ?? 0) !== 0 ? (
            <div className="flex items-center justify-between gap-3 rounded-md border border-border p-3" data-selector-name="fasting:imsak-extra">
              <p className="min-w-0 text-xs text-muted-foreground">{t("imsakExtraOffset").replace("{0}", String(data.offsets.imsak))}</p>
              <button type="button" onClick={() => { void save({ ...data, offsets: { ...data.offsets, imsak: 0 } }); }} data-selector-name="adhan:offset:imsak:reset" className="shrink-0 rounded-md border border-border px-3 py-1.5 text-xs">
                {t("reset")}
              </button>
            </div>
          ) : null}
        </div>
      )}
    </Sheet>
  );
}
