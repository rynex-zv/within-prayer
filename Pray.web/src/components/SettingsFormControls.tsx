import { cn } from "@/lib/utils";
import type { ReactNode } from "react";
import { Picker } from "./Picker";
import { BubbeldListComp } from "./bubbeld.list.comp";

export function StatusLine({ value, selectorName }: { value: string; selectorName: string }) {
  return (
    <div
      data-selector-name={selectorName}
      className="rounded-md border border-border bg-card p-3 text-sm text-card-foreground"
    >
      {value}
    </div>
  );
}

export function EditableSetting({
  label,
  value,
  selectorName,
  onChange,
  className,
}: {
  label: string;
  value: string | number;
  selectorName: string;
  onChange: (value: string) => void;
  className?: string;
}) {
  return (
    <label className={cn("text-sm text-card-foreground", className)}>
      <span className="mb-1 block text-xs text-muted-foreground">{label}</span>
      <input
        value={String(value)}
        dir="auto"
        onChange={(event) => onChange(event.currentTarget.value)}
        data-selector-name={selectorName}
        className="min-h-9 w-full rounded-md border border-input bg-card px-3 py-2 text-sm text-card-foreground"
      />
    </label>
  );
}

export function ToggleSetting({
  label,
  checked,
  onChange,
  selectorName,
  onLabel,
  offLabel,
}: {
  label: string;
  checked: boolean;
  onChange: (checked: boolean) => void;
  selectorName: string;
  onLabel: string;
  offLabel: string;
}) {
  return (
    // A real switch, not a word on a chip: "مفعل" / "معطل" on a pill did not read as something to tap.
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={`${label}: ${checked ? onLabel : offLabel}`}
      onClick={() => onChange(!checked)}
      data-selector-name={selectorName}
      className="flex items-center justify-between gap-3 rounded-md border border-border bg-card px-3 py-2 text-start text-sm text-card-foreground"
    >
      <span className="min-w-0">{label}</span>
      <span aria-hidden className={cn("relative inline-block h-6 w-11 shrink-0 rounded-full transition-colors", checked ? "bg-primary" : "bg-muted")}>
        <span className={cn("absolute top-0.5 h-5 w-5 rounded-full bg-card shadow transition-all", checked ? "left-[22px]" : "left-0.5")} />
      </span>
    </button>
  );
}

export function OptionButtons({
  label,
  value,
  options,
  selectorName,
  onChange,
}: {
  label: string;
  value: string;
  options: { id: string; label: string }[];
  selectorName: string;
  onChange: (value: string) => void;
}) {
  return (
    <label className="text-sm text-card-foreground">
      <span className="mb-1 block text-xs text-muted-foreground">{label}</span>
      <Picker value={value} onChange={onChange} selectorName={selectorName}>
        {options.map((option) => (
          <option key={option.id} value={option.id}>{option.label}</option>
        ))}
      </Picker>
    </label>
  );
}

export function BubbeldOptionButtons({
  label,
  value,
  options,
  selectorName,
  onChange,
}: {
  label: string;
  value: string;
  options: { id: string; label: string }[];
  selectorName: string;
  onChange: (value: string) => void;
}) {
  return (
    <BubbeldListComp
      label={label}
      value={value}
      options={options}
      selectorName={selectorName}
      onChange={onChange}
    />
  );
}

export function SectionBlock({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="rounded-md border border-border bg-card p-3">
      <h2 className="mb-3 text-sm font-semibold text-card-foreground">{title}</h2>
      <div className="flex flex-col gap-3">{children}</div>
    </section>
  );
}
