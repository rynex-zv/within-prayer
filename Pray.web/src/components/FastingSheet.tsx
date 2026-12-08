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
              {imsakTime ? <bdi dir="ltr" className="tabular-nums text-muted-foreground">{imsakTime}</bdi> : null}
            </h3>
            <p className="text-xs text-muted-foreground">{t("imsakAdvanceHint")}</p>
            <MinuteStepper label={t("imsakAdvance")} selectorName="adhan:imsak-advance" signed={false} value={data.fasting.imsakAdvance} onChange={(imsakAdvance) => { void save({ ...data, fasting: { ...data.fasting, imsakAdvance } }); }} />
            <ReminderEditor title={t("imsakReminders")} selectorPrefix="adhan:imsak-reminder" reminders={data.imsakReminders ?? []} units={units} directions={directions} onChange={(imsakReminders) => { void save({ ...data, imsakReminders }); }} />
          </section>

          <section className="flex flex-col gap-2" data-selector-name="fasting:iftar">
            <h3 className="flex items-baseline justify-between gap-2 text-sm font-semibold">
              {t("iftar")}
              {iftarTime ? <bdi dir="ltr" className="tabular-nums text-muted-foreground">{iftarTime}</bdi> : null}
            </h3>
            <p className="text-xs text-muted-foreground">{t("iftarDelayHint")}</p>
            <MinuteStepper label={t("iftarDelay")} selectorName="adhan:iftar-delay" signed={false} value={data.fasting.iftarDelay} onChange={(iftarDelay) => { void save({ ...data, fasting: { ...data.fasting, iftarDelay } }); }} />
            <ReminderEditor title={t("iftarReminders")} selectorPrefix="adhan:iftar-reminder" reminders={data.iftarReminders ?? []} units={units} directions={directions} onChange={(iftarReminders) => { void save({ ...data, iftarReminders }); }} />
          </section>

          <details className="rounded-md border border-border" data-selector-name="fasting:advanced">
            <summary className="cursor-pointer px-3 py-2.5 text-sm font-medium">{t("advanced")}</summary>
            <div className="flex flex-col gap-2 border-t border-border p-3">
              <p className="text-xs text-muted-foreground">{t("imsakOffsetHint")}</p>
              <MinuteStepper label={t("prayer_Imsak")} selectorName="adhan:offset:imsak" value={data.offsets.imsak ?? 0} onChange={(minutes) => { void save({ ...data, offsets: { ...data.offsets, imsak: minutes } }); }} />
            </div>
          </details>
        </div>
      )}
    </Sheet>
  );
}
