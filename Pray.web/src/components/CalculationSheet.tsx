import { useEffect, useState } from "react";
import { Sheet } from "@/components/Sheet";
import { OptionButtons } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAdhanSettings, type AdhanSettings } from "@/domains/today/adhanSettings";

const DEFAULT_ISHA_MINUTES = 90;
// Same limits as the program (SunAngleSettings), for an older program that does not send them.
const FALLBACK_LIMITS = { fajrMin: 12, fajrMax: 20, ishaMin: 12, ishaMax: 18, ishaMinutesMin: 45, ishaMinutesMax: 150 };

/** How the prayer times are calculated, opened from the method summary on Today. */
export function CalculationSheet({ onClose }: { onClose: () => void }) {
  const t = useAppLabels();
  const { data, error, save } = useAdhanSettings();
  const ready = Boolean(data?.calculationMethods?.length && data.madhhabs?.length && data.highLatitudeRules?.length);
  // An older program does not send ishaMinutes: then only the angle exists.
  const hasIshaMinutes = typeof data?.ishaMinutes === "number";
  const canGoCustom = Boolean(data?.calculationMethods?.some((option) => option.id === "Custom"));
  const ishaByMinutes = hasIshaMinutes && (data?.ishaMinutes ?? 0) > 0;
  const limits = { ...FALLBACK_LIMITS, ...data?.angleLimits };

  // Angles and the Isha rule only count for the Custom method. The program
  // sends the current method's own values, so switching keeps today's times
  // and the user does not have to know to pick "Custom" first.
  const saveCustom = (next: AdhanSettings) => {
    void save(canGoCustom ? { ...next, calculationMethod: "Custom" } : next);
  };

  return (
    <Sheet title={t("calculationMethodTitle")} subtitle={t("calculationMethodHint")} onClose={onClose} selectorName="calculation">
      {!data ? null : !ready ? (
        <div role="alert" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">{t("errorSomethingWentWrong")}</div>
      ) : (
        <div className="flex flex-col gap-4">
          {error ? <div role="alert" className="rounded-md border border-destructive/30 bg-destructive/10 p-3 text-sm text-destructive">{error}</div> : null}
          <OptionButtons label={t("method")} value={data.calculationMethod} selectorName="adhan:method" options={data.calculationMethods!} onChange={(calculationMethod) => { void save({ ...data, calculationMethod }); }} />
          <OptionButtons label={t("madhhab")} value={data.madhhab} selectorName="adhan:madhhab" options={data.madhhabs!} onChange={(madhhab) => { void save({ ...data, madhhab }); }} />
          <p className="-mt-2 text-xs text-muted-foreground">{t("madhhabHint")}</p>
          <OptionButtons label={t("highLatitudeRule")} value={data.highLatitudeRule} selectorName="adhan:high-latitude" options={data.highLatitudeRules!} onChange={(highLatitudeRule) => { void save({ ...data, highLatitudeRule }); }} />

          {hasIshaMinutes ? (
            <div className="flex flex-col gap-2" data-selector-name="calculation:isha">
              <OptionButtons
                label={t("ishaTimeRule")}
                value={ishaByMinutes ? "minutes" : "angle"}
                selectorName="adhan:isha-rule"
                options={[{ id: "angle", label: t("ishaByAngle") }, { id: "minutes", label: t("ishaByMinutes") }]}
                onChange={(rule) => { saveCustom({ ...data, ishaMinutes: rule === "minutes" ? DEFAULT_ISHA_MINUTES : 0 }); }}
              />
              {ishaByMinutes ? (
                <NumberField
                  label={t("ishaMinutesAfterMaghrib")}
                  selectorName="adhan:isha-minutes"
                  value={data.ishaMinutes!}
                  min={limits.ishaMinutesMin}
                  max={limits.ishaMinutesMax}
                  decimals={false}
                  onCommit={(ishaMinutes) => { saveCustom({ ...data, ishaMinutes }); }}
                />
              ) : null}
              <p className="text-xs text-muted-foreground">{t("ishaRuleHint")}</p>
            </div>
          ) : null}

          <details className="rounded-md border border-border" data-selector-name="calculation:advanced">
            <summary className="cursor-pointer px-3 py-2.5 text-sm font-medium">{t("advanced")}</summary>
            <div className="flex flex-col gap-3 border-t border-border p-3">
              <p className="text-xs text-muted-foreground">{t("calculationAnglesHint")}</p>
              <div className="grid grid-cols-2 gap-3">
                <NumberField label={t("fajrAngle")} selectorName="adhan:fajr-angle" value={data.fajrAngle} min={limits.fajrMin} max={limits.fajrMax} unit="°" decimals onCommit={(fajrAngle) => { saveCustom({ ...data, fajrAngle }); }} />
                {ishaByMinutes ? null : (
                  <NumberField label={t("ishaAngle")} selectorName="adhan:isha-angle" value={data.ishaAngle} min={limits.ishaMin} max={limits.ishaMax} unit="°" decimals onCommit={(ishaAngle) => { saveCustom({ ...data, ishaAngle }); }} />
                )}
              </div>
              {data.calculationEngines?.[0] ? (
                <p className="text-xs text-muted-foreground">
                  {t("calculationEngine")}: <span data-selector-name="adhan:calculation-engine">{data.calculationEngines[0].label}</span>
                </p>
              ) : null}
            </div>
          </details>
        </div>
      )}
    </Sheet>
  );
}

/**
 * A number field with fixed limits. What is typed stays on screen; only a value inside the limits is saved
 * (after a short pause, so typing 120 does not save 1 and 12 on the way). Leaving the field with a value
 * outside the limits saves the nearest limit, so nothing open-ended can be stored.
 */
function NumberField({ label, value, min, max, unit = "", decimals, selectorName, onCommit }: {
  label: string;
  value: number;
  min: number;
  max: number;
  unit?: string;
  decimals: boolean;
  selectorName: string;
  onCommit: (value: number) => void;
}) {
  const [text, setText] = useState(String(value));
  useEffect(() => { setText(String(value)); }, [value]);
  const parse = (raw: string) => (raw && raw !== "." ? Number(raw) : null);
  useEffect(() => {
    const number = parse(text);
    if (number === null || number < min || number > max || number === value) return;
    const timer = window.setTimeout(() => onCommit(number), 700);
    return () => window.clearTimeout(timer);
  }, [text]); // eslint-disable-line react-hooks/exhaustive-deps
  return (
    <label className="text-sm text-card-foreground">
      <span className="mb-1 block text-xs text-muted-foreground">{label}</span>
      <input
        value={text}
        dir="ltr"
        inputMode={decimals ? "decimal" : "numeric"}
        onChange={(event) => {
          const raw = event.currentTarget.value.replace(",", ".");
          setText(decimals ? raw.replace(/[^0-9.]/g, "").replace(/(\..*)\./g, "$1") : raw.replace(/[^0-9]/g, ""));
        }}
        onBlur={() => {
          const number = parse(text);
          if (number === null) { setText(String(value)); return; }
          const clamped = Math.min(max, Math.max(min, number));
          setText(String(clamped));
          if (clamped !== value) onCommit(clamped);
        }}
        data-selector-name={selectorName}
        className="min-h-9 w-full rounded-md border border-input bg-card px-3 py-2 text-sm text-card-foreground"
      />
      <span className="mt-1 block text-xs text-muted-foreground" dir="ltr" data-selector-name={`${selectorName}-range`}>{min}–{max}{unit}</span>
    </label>
  );
}
