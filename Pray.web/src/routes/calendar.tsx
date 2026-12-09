import { createFileRoute } from "@tanstack/react-router";
import { useState } from "react";
import { useProjection } from "@/hooks/useProjection";
import { executeProjectionCommand } from "@/client/applicationClient";
import { Card } from "@/components/Card";
import { ChevronLeft, ChevronRight, CalendarDays, X, Moon, Pencil } from "lucide-react";
import { cn } from "@/lib/utils";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useDeviceClass } from "@/domains/home/homeClient";
import { useToday } from "@/domains/today/todayClient";
import { dayOccasions, occasionLabel, occasionTone, OccasionCard, type Occasion } from "@/domains/calendar/occasions";
import { CalendarSettingsSheet } from "@/domains/calendar/CalendarSettingsSheet";

export const Route = createFileRoute("/calendar")({
  head: () => ({ meta: [] }),
  component: CalendarPage,
});

type Day = {
  sourceDate: string;
  weekday: number; // 0 Sunday..6 Saturday
  dayNumber: number;
  date: string;
  hijri: string;
  hijriDay: number;
  hijriMonth: number;
  hijriMonthName: string;
  hijriYear: number;
  fajr: string; sunrise: string; dhuhr: string; asr: string; maghrib: string; isha: string;
  isToday?: boolean;
  occasionKey?: string | null;
  occasionImportance?: string | null;
  occasionKind?: string | null;
  occasions?: Occasion[];
};

type CalendarMonth = { number: number; year: number; startDate: string; startWeekday: number; dayCount: number };
type CalendarPeriod = {
  year: number; month: number; startDate: string; endDate: string;
  previousMonth: string; nextMonth: string; previousYear: string; nextYear: string;
  yearStartDate: string; yearEndDate: string; alternateYearLabel: string; months: CalendarMonth[];
};

const weekdayKeys = ["wdSun", "wdMon", "wdTue", "wdWed", "wdThu", "wdFri", "wdSat"];

type Snapshot = {
  selectedMonth: string;
  selectedMonthValue: string;
  monthName: string;
  hijriMonthLabel: string;
  yearNumber: number;
  monthNumber: number;
  statusMessage: string;
  days: Day[];
  hijriDays: Day[];
  contextDays: Day[];
  anchorDate: string;
  todayDate: string;
  gregorian: CalendarPeriod;
  hijriPeriod: CalendarPeriod;
  /** The main calendar of the calendar settings: the page opens on it. */
  mainCalendar?: CalendarMode;
};

type ViewMode = "year" | "month" | "week" | "day";
type CalendarMode = "gregorian" | "hijri";

/**
 * The calendar opens on the main calendar of its settings (the pencil); switching on the page holds while the app
 * stays open (UI state is memory-only) and is dropped when the settings change.
 */
let lastMode: CalendarMode | null = null;

function CalendarPage() {
  usePageLog("calendar");
  const t = useAppLabels();
  const language = useAppStore((state) => state.language);
  const direction = useAppStore((state) => state.direction);
  const { data, setData, refresh } = useProjection<Snapshot>("calendar.getSnapshot");
  const [settingsOpen, setSettingsOpen] = useState(false);

  const [view, setView] = useState<ViewMode>("month");
  const [modeOverride, setModeOverride] = useState<CalendarMode | null>(() => lastMode);
  const mode: CalendarMode = modeOverride ?? data?.mainCalendar ?? "hijri";
  const setMode = (next: CalendarMode) => {
    lastMode = next;
    setModeOverride(next);
  };
  const [selectedIso, setSelectedIso] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  // Desktop and wide screens show the selected day beside the month instead of a bottom sheet.
  const device = useDeviceClass();
  const sidePanel = device === "desktop" || device === "wide";

  if (!data) return <div className="h-40 animate-pulse rounded-xl bg-muted" />;
  if (!data.gregorian || !data.hijriPeriod || !data.contextDays) {
    return <InstalledCalendarMonth data={data} setData={setData} />;
  }
  const snapshot = data;

  const period = mode === "hijri" ? data.hijriPeriod : data.gregorian;
  const visibleData = { ...data, days: mode === "hijri" ? data.hijriDays : data.days };
  const anchorIso = selectedIso ?? data.anchorDate;
  const selectedDay = data.contextDays.find((d) => d.sourceDate === anchorIso) ?? visibleData.days[0];
  const primaryHeader = view === "year"
    ? `${period.year} · ${t("calMode_" + mode)}`
    : view === "day" || view === "week"
      ? (mode === "hijri" ? selectedDay?.hijri : selectedDay?.date)
      : mode === "hijri" ? `${t("hijriMonth_" + period.month)} ${period.year}` : data.selectedMonth;
  const secondaryHeader = view === "year"
    ? period.alternateYearLabel || `${formatIsoDate(period.yearStartDate, language)} – ${formatIsoDate(period.yearEndDate, language)}`
    : mode === "hijri" ? (view === "month" ? `${formatIsoDate(period.startDate, language)} – ${formatIsoDate(period.endDate, language)}` : selectedDay?.date)
      : view === "month" ? localizedHijriHeader(data, t) : selectedDay?.hijri;

  async function selectDate(date: string, pickMonth = false) {
    if (busy) return;
    setBusy(true);
    try {
      const result = await executeProjectionCommand<Snapshot>("calendar.setMonth", "calendar.snapshot", { month: date });
      if (result.ok) {
        setData(result.data);
        setSelectedIso(null);
        if (pickMonth) setView("month");
      }
    } finally { setBusy(false); }
  }

  async function navigate(direction: -1 | 1) {
    if (view === "year" || view === "month") {
      await selectDate(view === "year"
        ? direction < 0 ? period.previousYear : period.nextYear
        : direction < 0 ? period.previousMonth : period.nextMonth);
      return;
    }
    await selectDate(shiftDate(anchorIso, direction * (view === "week" ? 7 : 1)));
  }

  return (
    <div className="calendar-page @container flex flex-col gap-4 pb-4" data-selector-name="calendar:page">
      <div className="flex items-center justify-between gap-2">
        <h1 className="text-xl font-bold">{t("calendar")}</h1>
        <div className="flex items-center gap-1">
          <button type="button" onClick={() => setSettingsOpen(true)} aria-label={t("calSettings")} title={t("calSettings")}
            data-selector-name="calendar:settings-open" className="rounded-full p-2 text-muted-foreground transition hover:bg-muted hover:text-foreground">
            <Pencil className="h-4 w-4" />
          </button>
          <PageLog page="calendar" />
        </div>
      </div>
      {settingsOpen ? (
        <CalendarSettingsSheet onClose={() => setSettingsOpen(false)} onSaved={() => {
          // New traditions or main calendar: the page follows the settings again and reloads its occasions.
          lastMode = null;
          setModeOverride(null);
          void refresh(true);
        }} />
      ) : null}

      <Card className="flex flex-col gap-3 xl:flex-row xl:items-center xl:gap-5">
        <div className="flex items-center justify-between gap-2 xl:flex-1">
          <button
            onClick={() => navigate(-1)}
            data-selector-name="calendar:previous"
            disabled={busy}
            className="rounded-full p-2 hover:bg-muted"
            aria-label={view === "month" ? t("previousMonth") : `${t("back")}: ${t("calView_" + view)}`}
          >
            {direction === "rtl" ? <ChevronRight className="h-5 w-5" /> : <ChevronLeft className="h-5 w-5" />}
          </button>
          <div className="flex min-w-0 flex-col items-center text-center leading-tight">
            <div className="flex items-center gap-2 font-semibold">
              <CalendarDays className="h-4 w-4 text-primary" />
              <span dir="auto">{primaryHeader}</span>
            </div>
            <div className="text-xs text-muted-foreground" dir="auto">
              {secondaryHeader}
            </div>
          </div>
          <button
            onClick={() => navigate(1)}
            data-selector-name="calendar:next"
            disabled={busy}
            className="rounded-full p-2 hover:bg-muted"
            aria-label={view === "month" ? t("nextMonth") : `${t("next")}: ${t("calView_" + view)}`}
          >
            {direction === "rtl" ? <ChevronLeft className="h-5 w-5" /> : <ChevronRight className="h-5 w-5" />}
          </button>
        </div>

        <div className="grid grid-cols-4 gap-1 rounded-full bg-muted/60 p-1 text-xs font-medium xl:w-[340px] xl:text-sm">
          {(["year", "month", "week", "day"] as ViewMode[]).map((v) => (
            <button
              key={v}
              onClick={() => setView(v)}
              data-selector-name={`calendar:view:${v}`}
              className={cn(
                "rounded-full px-2 py-1.5 transition",
                view === v ? "bg-primary/15 font-semibold text-primary ring-1 ring-primary/40" : "text-muted-foreground hover:text-foreground"
              )}
            >
              {t("calView_" + v)}
            </button>
          ))}
        </div>

        <div className="flex items-center justify-between gap-2 xl:gap-3">
          <button
            disabled={busy}
            data-selector-name="calendar:today"
            onClick={async () => {
              if (busy) return;
              setBusy(true);
              try {
                const result = await executeProjectionCommand<Snapshot>("calendar.today", "calendar.snapshot");
                if (result.ok) setData(result.data);
                setSelectedIso(null);
              } finally {
                setBusy(false);
              }
            }}
            className="rounded-full bg-primary px-4 py-1.5 text-xs font-medium text-primary-foreground"
          >
            {t("today")}
          </button>
          <div className="flex items-center gap-1 rounded-full bg-muted/60 p-1 text-xs">
            {(["hijri", "gregorian"] as CalendarMode[]).map((value) => (
              <button
                key={value}
                onClick={() => setMode(value)}
                data-selector-name={`calendar:mode:${value}`}
                aria-pressed={mode === value}
                className={cn("rounded-full px-3 py-1", mode === value ? "bg-primary/15 font-semibold text-primary ring-1 ring-primary/40" : "text-muted-foreground hover:text-foreground")}
              >
                {t("calMode_" + value)}
              </button>
            ))}
          </div>
        </div>
      </Card>

      {view === "year" && (
        <YearView data={data} mode={mode} language={language} disabled={busy} onPickMonth={(date) => void selectDate(date, true)} />
      )}
      {view === "day" && (
        <DayView day={selectedDay} mode={mode} t={t} />
      )}
      {(view === "month" || view === "week") && (
        <div className={cn(sidePanel && "grid items-start gap-5 grid-cols-[minmax(0,1fr)_360px]", device === "wide" && "grid-cols-[minmax(0,1fr)_400px_340px]")}>
          <div className="min-w-0">
            {view === "month" ? (
              <div className="flex flex-col gap-4">
                <MonthView data={visibleData} mode={mode} onSelect={(iso) => setSelectedIso(iso)} selectedIso={sidePanel ? anchorIso : null} />
                {device !== "wide" ? <MonthOccasions days={visibleData.days} mode={mode} onSelect={setSelectedIso} t={t} /> : null}
                {device === "tablet" ? <TabletTodayPrayers t={t} /> : null}
              </div>
            ) : (
              <WeekView data={{ ...data, days: data.contextDays }} mode={mode} anchorIso={anchorIso} onSelect={setSelectedIso} t={t} />
            )}
          </div>
          {sidePanel && selectedDay ? (
            <aside className="sticky top-0" data-selector-name="calendar:day-panel">
              <DayView day={selectedDay} mode={mode} t={t} />
            </aside>
          ) : null}
          {device === "wide" ? <MonthOccasions days={view === "month" ? visibleData.days : data.contextDays} mode={mode} onSelect={setSelectedIso} t={t} /> : null}
        </div>
      )}

      {!sidePanel && selectedIso && selectedDay && view === "month" && (
        <DayBottomSheet day={selectedDay} mode={mode} onClose={() => setSelectedIso(null)} t={t} />
      )}
    </div>
  );
}

// Installed hosts can return the original monthly projection. Display those
// authoritative prayer rows directly; newer period projections are optional.
function InstalledCalendarMonth({ data, setData }: { data: Snapshot; setData: (data: Snapshot) => void }) {
  const t = useAppLabels();
  const [selectedIso, setSelectedIso] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const selected = data.days.find(day => day.sourceDate === selectedIso);
  const update = async (method: string) => {
    if (busy) return;
    setBusy(true);
    try {
      const result = await executeProjectionCommand<Snapshot>(method, "calendar.snapshot");
      if (result.ok) { setData(result.data); setSelectedIso(null); }
    } finally { setBusy(false); }
  };
  return (
    <div className="calendar-page flex flex-col gap-4" data-selector-name="calendar:page">
      <h1 className="text-xl font-bold">{t("calendar")}</h1>
      <Card className="flex items-center justify-between gap-3">
        <button type="button" disabled={busy} onClick={() => void update("calendar.previousMonth")} aria-label={t("previousMonth")} data-selector-name="calendar:previous" className="rounded-full p-3 hover:bg-muted"><ChevronLeft className="h-5 w-5" /></button>
        <div className="text-center"><div className="font-semibold">{data.selectedMonth}</div><div className="text-xs text-muted-foreground">{data.hijriMonthLabel}</div></div>
        <button type="button" disabled={busy} onClick={() => void update("calendar.nextMonth")} aria-label={t("nextMonth")} data-selector-name="calendar:next" className="rounded-full p-3 hover:bg-muted"><ChevronRight className="h-5 w-5" /></button>
      </Card>
      <button type="button" disabled={busy} onClick={() => void update("calendar.today")} className="self-center rounded-full bg-primary/10 px-4 py-2 text-sm text-primary">{t("today")}</button>
      {data.statusMessage ? <p className="text-sm text-muted-foreground">{data.statusMessage}</p> : null}
      <MonthView data={data} mode="gregorian" onSelect={setSelectedIso} selectedIso={selectedIso} />
      {selected ? <DayBottomSheet day={selected} mode="gregorian" onClose={() => setSelectedIso(null)} t={t} /> : null}
    </div>
  );
}

/** The month's occasions in date order; a row opens its day. */
function MonthOccasions({ days, mode, onSelect, t }: { days: Day[]; mode: CalendarMode; onSelect: (iso: string) => void; t: (k: string) => string }) {
  const rows = days.flatMap((day) => dayOccasions(day).map((occasion) => ({ day, occasion })));
  return (
    <Card className="flex flex-col gap-2" data-selector-name="calendar:occasions">
      <h2 className="text-base font-semibold">{t("calMonthOccasions")}</h2>
      {rows.length === 0 ? <p className="text-sm text-muted-foreground">—</p> : rows.map(({ day, occasion }) => {
        const tone = occasionTone(occasion.kind);
        const Icon = tone.icon;
        return (
          <button key={`${day.sourceDate}:${occasion.id}:${occasion.key}`} type="button" onClick={() => onSelect(day.sourceDate)}
            data-selector-name={`calendar:occasion-row:${occasion.id}`}
            className={cn("flex items-center gap-3 rounded-xl border px-3 py-2 text-start transition hover:brightness-110", tone.soft, day.isToday && "ring-1 ring-primary/50")}>
            <span className="flex w-10 shrink-0 flex-col items-center leading-none">
              <span className="text-lg font-bold tabular-nums">{mode === "hijri" ? day.hijriDay : day.dayNumber}</span>
              <span className="mt-1 text-[0.625rem] text-muted-foreground">{t(weekdayKeys[day.weekday])}</span>
            </span>
            <span className="flex min-w-0 flex-1 flex-col gap-0.5">
              <span className="text-sm font-semibold leading-snug">{occasionLabel(occasion, t)}</span>
              <span className="truncate text-xs text-muted-foreground" dir="auto">
                {mode === "hijri" ? day.date : `${day.hijriDay} ${localizedHijriMonth(day, t)}`}{occasion.eve ? ` · ${t("calOccasionEve")}` : ""}
              </span>
            </span>
            <Icon className={cn("h-4 w-4 shrink-0", tone.text)} aria-hidden />
          </button>
        );
      })}
    </Card>
  );
}

/* ---------- Views ---------- */

function MonthView({ data, mode, onSelect, selectedIso = null }: { data: Snapshot; mode: CalendarMode; onSelect: (iso: string) => void; selectedIso?: string | null }) {
  // Pad start of grid with blanks so weekday alignment is right
  const firstDay = data.days[0];
  const startPad = firstDay ? firstDay.weekday : 0;
  const cells: (Day | null)[] = [
    ...Array(startPad).fill(null),
    ...data.days,
  ];
  while (cells.length % 7 !== 0) cells.push(null);

  const t = useAppLabels();

  return (
    <Card className="p-2">
      <div className="grid grid-cols-7 gap-1 pb-1">
        {weekdayKeys.map((k, index) => (
          <div key={k} className={cn("text-center text-[0.625rem] font-semibold uppercase tracking-wider", index === 5 ? "text-primary/80" : "text-muted-foreground")}>
            {t(k)}
          </div>
        ))}
      </div>
      <div className="grid grid-cols-7 gap-1">
        {cells.map((day, i) => {
          if (!day) return <div key={i} className="h-12 @md:h-14 @2xl:h-16 @5xl:h-24" />;
          const primary = mode === "gregorian" ? day.dayNumber : day.hijriDay;
          const secondary = mode === "gregorian" ? day.hijriDay : day.dayNumber;
          const occasions = dayOccasions(day);
          const main = occasions[0];
          const tone = main ? occasionTone(main.kind) : null;
          const major = main?.importance === "major";
          return (
            <button
              key={day.sourceDate}
              onClick={() => onSelect(day.sourceDate)}
              className={cn(
                "relative h-12 overflow-hidden rounded-lg border text-sm transition @md:h-14 @2xl:h-16 @5xl:h-24",
                selectedIso === day.sourceDate && !day.isToday && "ring-2 ring-card-foreground/60",
                "flex flex-col items-center justify-center gap-0.5 px-0.5",
                day.isToday
                  ? "border-primary bg-primary/10 ring-1 ring-primary/40"
                  : tone && major
                    ? tone.soft
                    : "border-border/40 bg-card hover:bg-muted/60"
              )}
              aria-label={[day.date, day.hijri, ...occasions.map((item) => occasionLabel(item, t))].join(" · ")}
              data-selector-name={`calendar:day:${day.sourceDate}`}
            >
              <span className="absolute top-1 end-1 text-[0.5625rem] leading-none text-muted-foreground tabular-nums">
                {secondary}
              </span>
              {main?.eve ? <Moon className={cn("absolute top-1 start-1 h-2.5 w-2.5", tone?.text)} aria-hidden /> : null}
              <span className={cn("text-base font-semibold leading-none tabular-nums @5xl:text-xl", day.isToday && "text-primary")}>
                {primary}
              </span>
              {main && tone ? (
                <>
                  {/* Wide cells name the occasion; narrow ones show its color as a bar (more than one: a bar each). */}
                  <span className={cn("hidden w-full truncate text-center text-[0.625rem] font-medium leading-tight @2xl:block", tone.text)}>{occasionLabel(main, t)}</span>
                  <span className="absolute inset-x-2 bottom-1 flex gap-0.5 @2xl:hidden">
                    {occasions.slice(0, 3).map((item) => <span key={`${item.id}:${item.key}`} className={cn("h-1 flex-1 rounded-full", occasionTone(item.kind).bar)} />)}
                  </span>
                </>
              ) : null}
            </button>
          );
        })}
      </div>
    </Card>
  );
}

function WeekView({ data, mode, anchorIso, onSelect, t }: { data: Snapshot; mode: CalendarMode; anchorIso?: string; onSelect: (iso: string) => void; t: (k: string) => string }) {
  const anchor = anchorIso ? data.days.find((d) => d.sourceDate === anchorIso) ?? data.days[0] : data.days[0];
  if (!anchor) return null;
  const start = data.days.findIndex((d) => d.sourceDate === anchor.sourceDate) - anchor.weekday;
  const week = Array.from({ length: 7 }, (_, i) => data.days[start + i]).filter(Boolean) as Day[];

  return (
    <div className="flex flex-col gap-2">
      {week.map((d) => (
        <Card key={d.sourceDate} className={cn("p-3", d.isToday && "ring-2 ring-primary")}>
          <button onClick={() => onSelect(d.sourceDate)} className="w-full text-start">
            <div className="mb-2 flex items-center justify-between">
              <div>
                <div className="text-sm font-semibold">
                  {mode === "gregorian" ? d.date : `${d.hijriDay} ${localizedHijriMonth(d, t)} ${d.hijriYear}`}
                </div>
                <div className="text-xs text-muted-foreground">
                  {mode === "gregorian" ? d.hijri : d.date}
                </div>
              </div>
              <div className="flex items-center gap-2">
                {dayOccasions(d).slice(0, 1).map((occasion) => {
                  const tone = occasionTone(occasion.kind);
                  const Icon = tone.icon;
                  return (
                    <span key={`${occasion.id}:${occasion.key}`} className={cn("inline-flex max-w-44 items-center gap-1 truncate rounded-full border px-2 py-0.5 text-[0.625rem] font-medium", tone.soft, tone.text)}>
                      <Icon className="h-3 w-3 shrink-0" aria-hidden /><span className="truncate">{occasionLabel(occasion, t)}</span>
                    </span>
                  );
                })}
                {d.isToday && (
                  <span className="rounded-full bg-primary px-2 py-0.5 text-[0.625rem] font-bold text-primary-foreground">
                    {t("todayBadge")}
                  </span>
                )}
              </div>
            </div>
            <PrayerGrid day={d} t={t} />
          </button>
        </Card>
      ))}
    </div>
  );
}

function DayView({ day, mode, t }: { day: Day; mode: CalendarMode; t: (k: string) => string }) {
  if (!day) return null;
  return (
    <Card className="flex flex-col gap-4 p-4">
      <div className="flex items-baseline justify-between">
        <div>
          <div className="text-2xl font-bold">
            {mode === "gregorian" ? day.date : `${day.hijriDay} ${localizedHijriMonth(day, t)} ${day.hijriYear}`}
          </div>
          <div className="text-sm text-muted-foreground">
            {mode === "gregorian" ? day.hijri : day.date}
          </div>
        </div>
        {day.isToday && (
          <span className="rounded-full bg-primary px-3 py-1 text-xs font-bold text-primary-foreground">{t("todayBadge")}</span>
        )}
      </div>
      {dayOccasions(day).length > 0 && (
        <div className="flex flex-col gap-2">
          {dayOccasions(day).map((occasion) => <OccasionCard key={`${occasion.id}:${occasion.key}`} occasion={occasion} t={t} />)}
        </div>
      )}
      <PrayerGrid day={day} t={t} />
    </Card>
  );
}

function YearView({ data, mode, language, disabled, onPickMonth }: { data: Snapshot; mode: CalendarMode; language: string; disabled: boolean; onPickMonth: (date: string) => void }) {
  const t = useAppLabels();
  const period = mode === "hijri" ? data.hijriPeriod : data.gregorian;
  const weekdays = narrowWeekdays(language, t);
  return (
    <div className="calendar-year-grid grid grid-cols-2 gap-2 @md:gap-3 @2xl:grid-cols-3 @5xl:grid-cols-4" data-selector-name="calendar:year-grid">
      {period.months.map((month) => {
        const name = t(`${mode === "hijri" ? "hijriMonth" : "month"}_${month.number}`);
        const isCurrent = month.number === period.month;
        // Six fixed rows keep every month's heading and weekdays aligned, including February.
        const cells = Array.from({ length: 42 }, (_, index) => {
          const day = index - month.startWeekday + 1;
          return day >= 1 && day <= month.dayCount ? day : null;
        });
        return (
          <button key={month.number} disabled={disabled} onClick={() => onPickMonth(month.startDate)}
            data-selector-name={`calendar:year-month:${month.number}`}
            aria-label={`${name} ${period.year}`}
            className={cn("calendar-mini-month flex flex-col gap-2 rounded-xl border bg-card p-2 text-start @md:p-3 transition hover:border-primary/60 focus-visible:outline-2 focus-visible:outline-primary",
              isCurrent ? "border-primary/70 ring-1 ring-primary/30" : "border-border/60")}>
            <div className="flex items-baseline justify-between gap-2">
              <span className={cn("calendar-month-heading truncate text-sm font-bold", isCurrent && "text-primary")}>{name}</span>
              <span className="text-[0.6875rem] tabular-nums text-muted-foreground">{month.dayCount}</span>
            </div>
            <div className="grid grid-cols-7 gap-y-0.5 text-center">
              {weekdays.map((label, index) => (
                <span key={index} className={cn("calendar-weekday text-[0.6875rem] font-semibold leading-6",
                  index === 5 ? "text-primary/80" : "text-muted-foreground")}>{label}</span>
              ))}
              {cells.map((day, index) => {
                const iso = day ? shiftDate(month.startDate, day - 1) : "";
                const isToday = iso === data.todayDate;
                return <span key={index} data-date={iso || undefined}
                  className={cn("calendar-mini-day mx-auto flex size-6 max-w-full items-center justify-center rounded-full text-xs tabular-nums",
                    isToday ? "bg-primary font-bold text-primary-foreground" : "text-foreground/85")}>{day}</span>;
              })}
            </div>
          </button>
        );
      })}
    </div>
  );
}

/* ---------- Helpers ---------- */

function narrowWeekdays(language: string, t: (k: string) => string) {
  try {
    const format = new Intl.DateTimeFormat(language, { weekday: "narrow", timeZone: "UTC" });
    // 2026-01-04 is a Sunday; the grid starts on Sunday (weekday 0).
    return Array.from({ length: 7 }, (_, i) => format.format(new Date(Date.UTC(2026, 0, 4 + i, 12))));
  } catch {
    return weekdayKeys.map((key) => t(key));
  }
}

function formatIsoDate(iso: string, language: string) {
  try {
    return new Intl.DateTimeFormat(`${language}-u-nu-latn`, { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" })
      .format(new Date(`${iso}T12:00:00Z`));
  } catch {
    return iso;
  }
}

function shiftDate(iso: string, offset: number) {
  const date = new Date(`${iso}T12:00:00Z`);
  date.setUTCDate(date.getUTCDate() + offset);
  return date.toISOString().slice(0, 10);
}

function localizedHijriHeader(data: Snapshot, t: (k: string) => string) {
  const first = data.days[0];
  const last = data.days[data.days.length - 1];
  if (!first || !last) return data.hijriMonthLabel;
  const firstName = localizedHijriMonth(first, t);
  const lastName = localizedHijriMonth(last, t);
  return first.hijriMonth === last.hijriMonth
    ? `${firstName} ${first.hijriYear}`
    : `${firstName} – ${lastName} ${last.hijriYear}`;
}

function localizedHijriMonth(day: Day, t: (k: string) => string) {
  return day.hijriMonth >= 1 && day.hijriMonth <= 12
    ? t(`hijriMonth_${day.hijriMonth}`)
    : day.hijriMonthName;
}

type PrayerTimes = Pick<Day, "fajr" | "sunrise" | "dhuhr" | "asr" | "maghrib" | "isha">;

function TabletTodayPrayers({ t }: { t: (key: string) => string }) {
  const { data } = useToday();
  if (!data?.todayTimings.length || data.error) return null;
  const times = Object.fromEntries(data.todayTimings.map(({ id, time }) => [id, time]));
  return (
    <Card className="flex flex-col gap-3" data-selector-name="calendar:today-prayers">
      <header className="flex flex-wrap items-baseline justify-between gap-2">
        <h2 className="text-base font-semibold">{t("today")}</h2>
        <span className="text-xs text-muted-foreground">{data.gregorianDate}</span>
      </header>
      <PrayerGrid day={times} t={t} spacious />
    </Card>
  );
}

function PrayerGrid({ day, t, spacious = false }: { day: Partial<PrayerTimes>; t: (k: string) => string; spacious?: boolean }) {
  const timeFor = (key: keyof PrayerTimes) => day[key] ?? "—";
  const rows: [string, string][] = [
    [t("prayer_Fajr"), timeFor("fajr")],
    [t("prayer_Sunrise"), timeFor("sunrise")],
    [t("prayer_Dhuhr"), timeFor("dhuhr")],
    [t("prayer_Asr"), timeFor("asr")],
    [t("prayer_Maghrib"), timeFor("maghrib")],
    [t("prayer_Isha"), timeFor("isha")],
  ];
  return (
    <div className={cn("grid grid-cols-3 gap-1.5 text-xs", spacious && "gap-2 @2xl:grid-cols-6")}>
      {rows.map(([label, time]) => (
        <div key={label} className={cn("min-w-0 rounded-md bg-muted/60 px-2 py-1.5", spacious && "space-y-1 px-3 py-3")}>
          <div className="text-[0.625rem] uppercase text-muted-foreground">{label}</div>
          <div className={cn("font-medium tabular-nums", spacious && "text-base")} dir="auto">{time}</div>
        </div>
      ))}
    </div>
  );
}

function DayBottomSheet({ day, mode, onClose, t }: { day: Day; mode: CalendarMode; onClose: () => void; t: (k: string) => string }) {
  return (
    <div className="fixed inset-0 z-40 flex items-end justify-center bg-background/60 backdrop-blur-sm md:items-center" onClick={onClose}>
      <div
        className="w-full max-w-md rounded-t-2xl border border-border bg-card p-4 shadow-2xl md:rounded-2xl"
        onClick={(e) => e.stopPropagation()}
      >
        <div className="mb-3 flex items-start justify-between">
          <div>
            <div className="text-lg font-bold">
              {mode === "gregorian" ? day.date : `${day.hijriDay} ${localizedHijriMonth(day, t)} ${day.hijriYear}`}
            </div>
            <div className="text-sm text-muted-foreground">
              {mode === "gregorian" ? day.hijri : day.date}
            </div>
          </div>
          <button onClick={onClose} className="rounded-full p-1 hover:bg-muted" aria-label={t("close")}>
            <X className="h-5 w-5" />
          </button>
        </div>
        {dayOccasions(day).length > 0 && (
          <div className="mb-3 flex flex-col gap-2">
            {dayOccasions(day).map((occasion) => <OccasionCard key={`${occasion.id}:${occasion.key}`} occasion={occasion} t={t} compact />)}
          </div>
        )}
        <PrayerGrid day={day} t={t} />
      </div>
    </div>
  );
}
