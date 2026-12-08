import { Minus, Plus } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";

/** − value + in whole minutes, within ±max (or 0…max when not signed). */
export function MinuteStepper({ value, onChange, selectorName, label, max = 60, signed = true }: {
  value: number; onChange: (next: number) => void; selectorName: string; label: string; max?: number; signed?: boolean;
}) {
  const t = useAppLabels();
  const min = signed ? -max : 0;
  const shown = signed && value > 0 ? `+${value}` : String(value);
  return (
    <div className="flex items-center gap-3" role="group" aria-label={label}>
      <button type="button" disabled={value <= min} onClick={() => onChange(Math.max(min, value - 1))} aria-label={`${label} −1`} data-selector-name={`${selectorName}-decrease`} className="rounded-full bg-muted p-2.5 disabled:opacity-40"><Minus className="h-4 w-4" /></button>
      <div className="min-w-24 flex-1 text-center text-lg font-semibold tabular-nums" data-selector-name={selectorName}>
        <bdi dir="ltr">{shown}</bdi> {t("minutes")}
      </div>
      <button type="button" disabled={value >= max} onClick={() => onChange(Math.min(max, value + 1))} aria-label={`${label} +1`} data-selector-name={`${selectorName}-increase`} className="rounded-full bg-muted p-2.5 disabled:opacity-40"><Plus className="h-4 w-4" /></button>
    </div>
  );
}
