import { CalendarRange, Flag, Flame, Flower2, Moon, Sparkles, Star, Sunset, type LucideIcon } from "lucide-react";

/**
 * Islamic occasions as the calendar and its Home card show them. The occasions themselves (which days, Sunni or Shia,
 * nights on their eve) come from Core (IslamicOccasionCatalog); here is only how each kind looks. The kind is also
 * the hook for occasion themes later. Native widgets use the same colors (AndroidCardPainter.OccasionColor).
 */
export type OccasionKind = "eid" | "night" | "fast" | "holy" | "birth" | "remembrance" | "event" | "season";
/** label: the name in the interface language (with the day of a several-day occasion); older programs send only key. */
export type Occasion = { id: string; key: string; label?: string; kind: OccasionKind; importance: "major" | "minor"; eve: boolean; n?: number };

export function occasionLabel(occasion: Occasion, t: (key: string) => string) {
  return occasion.label || t(occasion.key);
}

type Tone = { icon: LucideIcon; dot: string; bar: string; soft: string; text: string };

const TONES: Record<OccasionKind, Tone> = {
  eid: { icon: Sparkles, dot: "bg-amber-400", bar: "bg-amber-400", soft: "border-amber-400/45 bg-amber-400/10", text: "text-amber-700 dark:text-amber-300" },
  night: { icon: Moon, dot: "bg-violet-400", bar: "bg-violet-400", soft: "border-violet-400/45 bg-violet-400/10", text: "text-violet-700 dark:text-violet-300" },
  birth: { icon: Flower2, dot: "bg-emerald-400", bar: "bg-emerald-400", soft: "border-emerald-400/45 bg-emerald-400/10", text: "text-emerald-700 dark:text-emerald-300" },
  remembrance: { icon: Flame, dot: "bg-muted-foreground", bar: "bg-muted-foreground/70", soft: "border-border bg-muted/50", text: "text-muted-foreground" },
  fast: { icon: Sunset, dot: "bg-sky-400", bar: "bg-sky-400", soft: "border-sky-400/45 bg-sky-400/10", text: "text-sky-700 dark:text-sky-300" },
  holy: { icon: Star, dot: "bg-sky-400", bar: "bg-sky-400", soft: "border-sky-400/45 bg-sky-400/10", text: "text-sky-700 dark:text-sky-300" },
  event: { icon: Flag, dot: "bg-sky-400", bar: "bg-sky-400", soft: "border-sky-400/45 bg-sky-400/10", text: "text-sky-700 dark:text-sky-300" },
  season: { icon: CalendarRange, dot: "bg-sky-400", bar: "bg-sky-400", soft: "border-sky-400/45 bg-sky-400/10", text: "text-sky-700 dark:text-sky-300" },
};

export function occasionTone(kind: string | null | undefined): Tone {
  return TONES[(kind ?? "") as OccasionKind] ?? TONES.holy;
}

type DayWithOccasions = { occasions?: Occasion[] | null; occasionKey?: string | null; occasionLabel?: string | null; occasionImportance?: string | null; occasionKind?: string | null };

/** A day's occasions; a program built before the list sends only the first one. */
export function dayOccasions(day: DayWithOccasions | null | undefined): Occasion[] {
  if (!day) return [];
  if (day.occasions) return day.occasions;
  return day.occasionKey
    ? [{ id: day.occasionKey, key: day.occasionKey, label: day.occasionLabel ?? undefined, kind: (day.occasionKind as OccasionKind) ?? "holy", importance: day.occasionImportance === "major" ? "major" : "minor", eve: false }]
    : [];
}

/** One occasion as a card: kind icon and color, name, its kind, and when a night begins. */
export function OccasionCard({ occasion, t, compact = false }: { occasion: Occasion; t: (key: string) => string; compact?: boolean }) {
  const tone = occasionTone(occasion.kind);
  const Icon = tone.icon;
  return (
    <div className={`flex items-start gap-3 rounded-xl border ${tone.soft} ${compact ? "px-3 py-2" : "px-3 py-2.5"}`} data-selector-name={`calendar:occasion:${occasion.id}`}>
      <Icon className={`mt-0.5 h-4 w-4 shrink-0 ${tone.text}`} aria-hidden />
      <div className="flex min-w-0 flex-col gap-0.5">
        <span className="text-sm font-semibold leading-snug">{occasionLabel(occasion, t)}</span>
        <span className="text-xs text-muted-foreground">
          {t(`occasionKind_${occasion.kind}`)}{occasion.eve ? ` · ${t("calOccasionEve")}` : ""}
        </span>
      </div>
    </div>
  );
}
