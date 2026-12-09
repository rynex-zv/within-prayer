import { useState } from "react";
import { Sheet } from "@/components/Sheet";
import { Toggle } from "@/components/Toggle";
import { SegmentedControl } from "@/components/SegmentedControl";
import { useProjection } from "@/hooks/useProjection";
import { useAppLabels } from "@/hooks/useAppLabels";
import { patchSettingsSection } from "@/client/applicationClient";

type Tradition = "sunni" | "shia";
/** Core: PrayerAlertSettingsService "calendar" section (AppSettings.Calendar). */
export type CalendarSettings = {
  /** Set by the user; false = follow the calculation method (methodTradition). */
  chosen: boolean;
  /** When chosen: the traditions on (none = the occasions every Muslim marks only). */
  traditions: Tradition[];
  methodTradition: Tradition;
  effectiveTraditions: Tradition[];
  main: "hijri" | "gregorian";
  alerts: "off" | "silent" | "vibrate" | "sound";
};

const TRADITIONS: Tradition[] = ["sunni", "shia"];

/** The pencil on the Calendar page: whose occasions, which calendar leads, and how occasions are announced. */
export function CalendarSettingsSheet({ onClose, onSaved }: { onClose: () => void; onSaved: () => void }) {
  const t = useAppLabels();
  const { data, setData } = useProjection<CalendarSettings>("settings.getSnapshot", { section: "calendar" }, "settings.calendar");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  /** Sends only what changed: traditions null = follow the calculation method again. */
  async function save(patch: { traditions?: Tradition[] | null; main?: CalendarSettings["main"]; alerts?: CalendarSettings["alerts"] }) {
    if (!data || busy) return;
    setBusy(true);
    setError(null);
    try {
      const result = await patchSettingsSection<typeof patch>("calendar", patch);
      if (result.ok) {
        setData(result.data.projection as CalendarSettings);
        onSaved();
      } else {
        setError(result.error);
      }
    } finally {
      setBusy(false);
    }
  }

  const auto = !!data && !data.chosen;
  const chosen = data?.effectiveTraditions ?? [];
  // Both may be off: then only the occasions every Muslim marks are shown.
  const toggleTradition = (tradition: Tradition, on: boolean) => {
    const next = on ? [...new Set([...chosen, tradition])] : chosen.filter((item) => item !== tradition);
    void save({ traditions: TRADITIONS.filter((item) => next.includes(item)) });
  };

  return (
    <Sheet title={t("calSettings")} onClose={onClose} selectorName="calendar:settings">
      {!data ? <div className="h-40 animate-pulse rounded-xl bg-muted" /> : (
        <div className="flex flex-col gap-6" aria-busy={busy}>
          <section className="flex flex-col gap-3" data-selector-name="calendar:settings:traditions">
            <div>
              <h3 className="text-sm font-semibold">{t("calSettingsTraditions")}</h3>
              <p className="text-xs text-muted-foreground">{t("calSettingsTraditionsHint")}</p>
            </div>
            {TRADITIONS.map((tradition) => (
              <Toggle key={tradition} checked={chosen.includes(tradition)} onChange={(on) => toggleTradition(tradition, on)}
                label={t(`calTraditionName_${tradition}`)} className="w-full flex-row-reverse justify-between"
                selectorName={`calendar:settings:tradition:${tradition}`} />
            ))}
            {!auto && chosen.length === 0 ? (
              <p className="text-xs text-muted-foreground" data-selector-name="calendar:settings:traditions-common">{t("calSettingsTraditionsCommon")}</p>
            ) : null}
            {auto ? (
              <p className="text-xs text-muted-foreground">{t("calSettingsTraditionsAuto")}</p>
            ) : (
              <button type="button" onClick={() => void save({ traditions: null })} disabled={busy}
                className="self-start text-xs font-medium text-primary hover:underline" data-selector-name="calendar:settings:traditions-auto">
                {t("calSettingsTraditionsFollowMethod")}
              </button>
            )}
          </section>

          <section className="flex flex-col gap-2" data-selector-name="calendar:settings:main">
            <h3 className="text-sm font-semibold">{t("calSettingsMain")}</h3>
            <SegmentedControl value={data.main} onChange={(id) => void save({ main: id as CalendarSettings["main"] })}
              options={[{ id: "hijri", label: t("calMode_hijri") }, { id: "gregorian", label: t("calMode_gregorian") }]}
              className="self-start" selectorPrefix="calendar:settings:main" />
          </section>

          <section className="flex flex-col gap-2" data-selector-name="calendar:settings:alerts">
            <h3 className="text-sm font-semibold">{t("calSettingsAlerts")}</h3>
            <SegmentedControl value={data.alerts} onChange={(id) => void save({ alerts: id as CalendarSettings["alerts"] })}
              options={(["off", "silent", "vibrate", "sound"] as const).map((id) => ({ id, label: t(`calAlerts_${id}`) }))}
              className="self-start flex-wrap" selectorPrefix="calendar:settings:alerts" />
            <p className="text-xs text-muted-foreground">{t("calSettingsAlertsHint")}</p>
          </section>

          {error ? <p className="text-sm text-destructive" role="alert">{error}</p> : null}
        </div>
      )}
    </Sheet>
  );
}
