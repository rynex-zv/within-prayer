import { EditableSetting, OptionButtons } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import type { Option, Reminder } from "@/domains/today/adhanSettings";

export function defaultReminderUnits(t: (key: string) => string): Option[] {
  return [{ id: "minute", label: t("minutes") }, { id: "hour", label: t("hours") }];
}

export function defaultReminderDirections(t: (key: string) => string): Option[] {
  return [{ id: "before", label: t("before") }, { id: "after", label: t("after") }];
}

/** A list of "n minutes/hours before/after" reminders with add and remove. */
export function ReminderEditor({ title, selectorPrefix, reminders, units, directions, onChange }: {
  title: string; selectorPrefix: string; reminders: Reminder[]; units: Option[]; directions: Option[];
  onChange: (reminders: Reminder[]) => void;
}) {
  const t = useAppLabels();
  const addReminder = () => onChange([...reminders, { value: 10, unit: "minute", direction: "before" }]);
  return (
    <div className="rounded-md border border-border bg-background p-3">
      <div className="mb-2 flex items-center justify-between gap-2">
        <span className="text-sm font-medium">{title}</span>
        <button type="button" onClick={addReminder} data-selector-name={`${selectorPrefix}:add`} className="rounded-md border border-border bg-card px-3 py-1.5 text-xs font-medium">
          {t("add")}
        </button>
      </div>
      <div className="space-y-2">
        {reminders.map((reminder, index) => (
          <div key={`${selectorPrefix}-${index}`} className="grid gap-2 rounded-md border border-border p-2">
            <div className="grid grid-cols-[5rem_minmax(0,1fr)] gap-2">
              <EditableSetting label={t("newReminderText")} selectorName={`${selectorPrefix}:value:${index}`} value={reminder.value} onChange={(value) => onChange(reminders.map((item, i) => i === index ? { ...item, value: Number(value) || 0 } : item))} />
              <OptionButtons label={t("unit")} value={reminder.unit} selectorName={`${selectorPrefix}:unit:${index}`} options={units} onChange={(unit) => onChange(reminders.map((item, i) => i === index ? { ...item, unit } : item))} />
            </div>
            <div className="grid grid-cols-[minmax(0,1fr)_auto] items-end gap-2">
              <OptionButtons label={t("direction")} value={reminder.direction} selectorName={`${selectorPrefix}:direction:${index}`} options={directions} onChange={(direction) => onChange(reminders.map((item, i) => i === index ? { ...item, direction } : item))} />
              <button type="button" onClick={() => onChange(reminders.filter((_, i) => i !== index))} data-selector-name={`${selectorPrefix}:remove:${index}`} className="rounded-md border border-border px-2 py-1.5 text-xs">
                {t("remove")}
              </button>
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}
