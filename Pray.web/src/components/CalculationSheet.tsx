import { Sheet } from "@/components/Sheet";
import { EditableSetting, OptionButtons } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAdhanSettings } from "@/domains/today/adhanSettings";

/** How the prayer times are calculated, opened from the method summary on Today. */
export function CalculationSheet({ onClose }: { onClose: () => void }) {
  const t = useAppLabels();
  const { data, error, save } = useAdhanSettings();
  const ready = Boolean(data?.calculationMethods?.length && data.madhhabs?.length && data.highLatitudeRules?.length);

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

          <details className="rounded-md border border-border" data-selector-name="calculation:advanced">
            <summary className="cursor-pointer px-3 py-2.5 text-sm font-medium">{t("advanced")}</summary>
            <div className="flex flex-col gap-3 border-t border-border p-3">
              <p className="text-xs text-muted-foreground">{t("calculationAnglesHint")}</p>
              <div className="grid grid-cols-2 gap-3">
                <EditableSetting label={t("fajrAngle")} selectorName="adhan:fajr-angle" value={data.fajrAngle} onChange={(value) => { void save({ ...data, fajrAngle: Number(value) || 0 }); }} />
                <EditableSetting label={t("ishaAngle")} selectorName="adhan:isha-angle" value={data.ishaAngle} onChange={(value) => { void save({ ...data, ishaAngle: Number(value) || 0 }); }} />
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
