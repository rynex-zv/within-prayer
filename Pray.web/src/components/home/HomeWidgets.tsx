import { useEffect, useMemo, useState, type ComponentType, type ReactNode } from "react";
import { useToday, type TodaySnapshot } from "@/domains/today/todayClient";
import { calculatePrayerProgress, formatCountdown, formatTimingRemaining, readNextPrayerTimestampFromSnapshot } from "@/domains/today/todayTime";
import { useTasbih } from "@/domains/tasbih/tasbihClient";
import { AppLink } from "@/components/AppLink";
import { useProjection } from "@/hooks/useProjection";
import { useAppLabels } from "@/hooks/useAppLabels";
import { cn } from "@/lib/utils";
import { MoonMark, SunMark } from "@/components/SkyGuideIcons";
import { useSkyGuides } from "@/domains/qibla/useSkyGuides";
import { moonPhase, moonPhaseName, upcomingMoonPhases } from "@/domains/qibla/sky";
import { useLookStyle, useShow } from "./widgetLook";
import type { WidgetTemplate } from "@/domains/widgets/types";
import { occasionTone } from "@/domains/calendar/occasions";
import { QadaActivityWidget, QadaByPrayerWidget, QadaPlanWidget, QadaRemainingWidget, QadaTapWidget, useQadaWidgetData } from "./QadaWidgets";
import "./homeWidgets.css";

export type WidgetProps = { width: number; height: number };

/** One ticking clock for every widget on the screen. */
export function useNow(intervalMs = 1000) {
  const [now, setNow] = useState(() => new Date());
  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date()), intervalMs);
    return () => window.clearInterval(timer);
  }, [intervalMs]);
  return now;
}

export function usePrayerLabel() {
  const L = useAppLabels();
  return (id: string) => L(`prayer_${id[0].toUpperCase()}${id.slice(1).toLowerCase()}`);
}

export function WidgetFrame({ children, className, label }: { children: ReactNode; className?: string; label: string }) {
  const look = useLookStyle();
  return (
    <section
      aria-label={label}
      style={look}
      className={cn("@container relative isolate flex h-full w-full flex-col overflow-hidden rounded-3xl border border-border/70 bg-card p-4 text-card-foreground", className)}
    >
      {children}
    </section>
  );
}

function WidgetSkeleton({ label }: { label: string }) {
  return <WidgetFrame label={label}><div className="h-full w-full animate-pulse rounded-2xl bg-muted" /></WidgetFrame>;
}

/**
 * Makes a whole widget open the sheet (prayer, Imsak/Iftar, location) or page (Qibla, Calendar) its content belongs to:
 * the settings that moved next to what they change are reachable from a customized Home too. While Home is being
 * edited, each widget is covered by its own handle; the frame is `isolate`, so this link stays under that handle.
 */
function SheetLink({ to = "/", search, label, selectorName }: { to?: "/" | "/qibla" | "/calendar"; search?: { prayer?: string; fasting?: boolean; location?: boolean }; label: string; selectorName: string }) {
  return <AppLink to={to} search={to === "/" ? search ?? {} : undefined} resetScroll={to !== "/" ? undefined : false} aria-label={label} data-selector-name={selectorName} className="absolute inset-0 z-10 rounded-3xl transition hover:bg-foreground/[0.03] active:bg-foreground/[0.06]" />;
}

function Clock({ children, className }: { children: ReactNode; className?: string }) {
  return <span dir="auto" className={cn("tabular-nums", className)}>{children}</span>;
}

// ---------- Next prayer ----------

export function NextPrayerWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const prayer = usePrayerLabel();
  const { data } = useToday();
  const now = useNow();
  if (!data || data.error) return <WidgetSkeleton label={L("homeWidget_nextPrayer")} />;
  const countdown = formatCountdown(now, readNextPrayerTimestampFromSnapshot(data), data.countdown);
  const { percent } = calculatePrayerProgress(now, data);
  return (
    <WidgetFrame label={L("homeWidget_nextPrayer")} className="justify-center gap-2 p-3 @[260px]:gap-3 @[260px]:p-4">
      <SheetLink search={{ prayer: data.nextPrayerId }} label={prayer(data.nextPrayerId)} selectorName="home:next-prayer-open" />
      {show("label") || show("countdown") ? (
        <div className="flex flex-wrap items-baseline justify-between gap-x-2 gap-y-0.5 text-xs leading-tight text-muted-foreground">
          {show("label") ? <span>{L("nextPrayer")}</span> : null}
          {show("countdown") ? <Clock className="font-semibold text-primary">{countdown}</Clock> : null}
        </div>
      ) : null}
      <div className="flex flex-wrap items-baseline justify-between gap-x-3 gap-y-0.5 leading-none">
        <span className="min-w-0 break-words text-xl font-bold @[260px]:text-3xl @[420px]:text-4xl">{prayer(data.nextPrayerId)}</span>
        {show("time") ? <Clock className="whitespace-nowrap text-lg font-semibold text-primary @[260px]:text-2xl">{data.nextPrayerClock}</Clock> : null}
      </div>
      {show("progress") ? (
        <div className="h-1 shrink-0 overflow-hidden rounded-full bg-muted" role="progressbar" aria-valuenow={Math.round(percent)} aria-valuemin={0} aria-valuemax={100}>
          <div className="h-full rounded-full bg-primary" style={{ width: `${percent}%` }} />
        </div>
      ) : null}
    </WidgetFrame>
  );
}

// ---------- Hijri date ----------

/** Today's weekday at the location, in the interface language. */
function weekdayName(timeZoneId?: string | null) {
  const lang = document.documentElement.lang || undefined;
  try {
    return new Intl.DateTimeFormat(lang, { weekday: "long", timeZone: timeZoneId || undefined }).format(new Date());
  } catch {
    return new Intl.DateTimeFormat(lang, { weekday: "long" }).format(new Date());
  }
}

export function HijriDateWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useToday();
  useNow(60_000);
  if (!data) return <WidgetSkeleton label={L("homeWidget_hijriDate")} />;
  // The Gregorian line already starts with the weekday; without it, the card names the day in that line's place.
  const weekday = show("gregorian") ? null : weekdayName(data.timeZoneId);
  return (
    <WidgetFrame label={L("homeWidget_hijriDate")} className="justify-center gap-1.5 p-3 @[260px]:gap-2 @[260px]:p-4">
      <SheetLink search={{ location: true }} label={L("changeLocation")} selectorName="home:hijri-open" />
      {show("gregorian") ? <span className="text-xs text-muted-foreground">{data.gregorianDate}</span> : weekday ? <span className="text-sm font-semibold text-primary" data-selector-name="home:hijri-weekday">{weekday}</span> : <span />}
      <span className="break-words text-sm font-bold leading-tight rtl:font-arabic rtl:text-lg @[180px]:text-base @[260px]:text-2xl">{data.hijriDate}</span>
      {show("location") ? <span className="break-words text-xs leading-tight text-muted-foreground">{data.locationTitle}</span> : null}
    </WidgetFrame>
  );
}

// ---------- Imsak & Iftar ----------

export function FastingWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useToday();
  if (!data) return <WidgetSkeleton label={L("homeWidget_fasting")} />;
  return (
    <WidgetFrame label={L("homeWidget_fasting")} className="justify-center p-3 @[260px]:p-4">
      <SheetLink search={{ fasting: true }} label={L("fastingTitle")} selectorName="home:fasting-open" />
      <div className="flex flex-col gap-3 @[300px]:grid @[300px]:grid-cols-2">
        {show("imsak") ? (
          <div className={cn("flex items-baseline justify-between gap-2 @[300px]:flex-col", data.isImsakNext && "text-primary")}>
            <span className="text-xs text-muted-foreground">{L("imsak")}</span>
            <Clock className="whitespace-nowrap text-lg font-semibold @[300px]:text-3xl">{data.imsakTime}</Clock>
          </div>
        ) : null}
        {show("iftar") ? <div className={cn("flex items-baseline justify-between gap-2 @[300px]:flex-col", show("imsak") && "border-t border-border pt-3 @[300px]:border-s @[300px]:border-t-0 @[300px]:ps-4 @[300px]:pt-0", data.isIftarNext && "text-primary")}>
          <span className="text-xs text-muted-foreground">{L("iftar")}</span>
          <Clock className="whitespace-nowrap text-lg font-semibold @[300px]:text-3xl">{data.iftarTime}</Clock>
        </div> : null}
      </div>
    </WidgetFrame>
  );
}

// ---------- Today's times ----------

export function PrayerListWidget({ width, height }: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const prayer = usePrayerLabel();
  const { data } = useToday();
  const now = useNow(30_000);
  if (!data) return <WidgetSkeleton label={L("homeWidget_prayerList")} />;
  const horizontal = width > height;
  const timings = data.todayTimings.filter((timing) => show("sunrise") || timing.id.toLowerCase() !== "sunrise");
  return (
    <WidgetFrame label={L("homeWidget_prayerList")} className="p-2">
      <ul className="grid h-full gap-1" style={horizontal ? { gridTemplateColumns: `repeat(${timings.length}, minmax(0, 1fr))` } : { gridTemplateRows: `repeat(${timings.length}, minmax(0, 1fr))` }}>
        {timings.map((timing) => (
          <li key={timing.id} className="min-h-0 min-w-0">
            {/* Each prayer opens its sheet (alert, sound, offset), as on Today. */}
            <AppLink
              to="/"
              search={{ prayer: timing.id }}
              resetScroll={false}
              data-selector-name={`home:prayer:${timing.id}`}
              className={cn(
                "flex h-full w-full gap-2 rounded-2xl px-3 transition hover:bg-muted/60 active:scale-[0.99]",
                horizontal ? "flex-col justify-center gap-0.5" : "items-center justify-between",
                timing.isNext && show("highlight") ? "bg-primary/15 font-semibold text-primary hover:bg-primary/20" : "text-card-foreground",
              )}
            >
              {/* The name never gives way: in a narrow widget the time left is what is dropped, not the prayer's name. */}
              <span className="shrink-0 whitespace-nowrap text-sm">{prayer(timing.id)}</span>
              <span className={cn("flex min-w-0 items-baseline gap-2", horizontal && "flex-col items-start gap-0")}>
                {height >= 2 || horizontal ? <span className={cn("whitespace-nowrap text-[0.6875rem] font-normal text-muted-foreground", !horizontal && "hidden @[15rem]:inline")}>{formatTimingRemaining(now, timing.timestamp, L)}</span> : null}
                <Clock className="shrink-0 text-base">{timing.time}</Clock>
              </span>
            </AppLink>
          </li>
        ))}
      </ul>
    </WidgetFrame>
  );
}

// ---------- Ruler (day timeline) ----------

type Mark = { id: string; time: string; at: number; isNext: boolean };

function timelineMarks(data: TodaySnapshot): Mark[] {
  return data.todayTimings
    .filter((timing) => typeof timing.timestamp === "number" && Number.isFinite(timing.timestamp))
    .map((timing) => ({ id: timing.id, time: timing.time, at: timing.timestamp as number, isNext: timing.isNext }));
}

/** The day as a ruler: prayers placed by their real time, daylight band, hour ticks and a live "now" line. */
export function DayTimeline({ data, now, vertical = false, large = false }: { data: TodaySnapshot; now: Date; vertical?: boolean; large?: boolean }) {
  const prayer = usePrayerLabel();
  const marks = timelineMarks(data);
  if (marks.length < 2) return null;
  // The ruler always contains "now": before Fajr or after Isha it stretches to include the current time.
  const start = Math.min(marks[0].at - 45 * 60_000, now.getTime() - 30 * 60_000);
  const end = Math.max(marks[marks.length - 1].at + 45 * 60_000, now.getTime() + 30 * 60_000);
  const position = (at: number) => Math.max(0, Math.min(100, ((at - start) / (end - start)) * 100));
  const nowPos = position(now.getTime());
  const sunrise = marks.find((mark) => mark.id.toLowerCase() === "sunrise");
  const maghrib = marks.find((mark) => mark.id.toLowerCase() === "maghrib");
  const timeOptions: Intl.DateTimeFormatOptions = { hour: "2-digit", minute: "2-digit", hourCycle: "h23", ...(data.timeZoneId ? { timeZone: data.timeZoneId } : {}) };
  const nowLabel = now.toLocaleTimeString(undefined, timeOptions);
  const hours: { at: number; label: string }[] = [];
  if (large) {
    for (let at = Math.ceil(start / 3_600_000) * 3_600_000; at <= end; at += 3_600_000) {
      hours.push({ at, label: new Date(at).toLocaleTimeString(undefined, { hour: "2-digit", hourCycle: "h23", ...(data.timeZoneId ? { timeZone: data.timeZoneId } : {}) }) });
    }
  }
  const dot = (mark: Mark) => mark.isNext ? "bg-primary" : mark.at < now.getTime() ? "bg-muted-foreground/50" : "bg-card-foreground";

  if (vertical) {
    return (
      <div className="relative flex-1 border-s border-border ms-1" data-selector-name="day-timeline">
        {sunrise && maghrib ? (
          <div className="absolute -start-[2px] w-[3px] rounded bg-primary/30" style={{ top: `${position(sunrise.at)}%`, height: `${position(maghrib.at) - position(sunrise.at)}%` }} />
        ) : null}
        {marks.map((mark) => (
          <div key={mark.id} className="absolute inset-x-0 flex -translate-y-1/2 items-center gap-2" style={{ top: `${position(mark.at)}%` }}>
            <span className={cn("-ms-[6px] h-2.5 w-2.5 rounded-full border-2 border-card", dot(mark))} />
            <span className={cn("flex flex-1 justify-between rounded-lg px-2 py-0.5 text-sm", mark.isNext && "bg-primary/15 font-semibold text-primary", !mark.isNext && mark.at < now.getTime() && "text-muted-foreground")}>
              <span>{prayer(mark.id)}</span><Clock>{mark.time}</Clock>
            </span>
          </div>
        ))}
        <div className="absolute -start-2 end-0 border-t border-dashed border-primary" style={{ top: `${nowPos}%` }} aria-label={nowLabel} />
      </div>
    );
  }

  return (
    <div className={cn("relative flex-1", large ? "min-h-[12rem]" : "min-h-[6rem]")} data-selector-name="day-timeline">
      <div className="absolute inset-x-0 top-1/2 h-px bg-border" />
      {sunrise && maghrib ? (
        <div className="absolute top-1/2 h-[3px] -translate-y-1/2 rounded bg-primary/30" style={{ insetInlineStart: `${position(sunrise.at)}%`, width: `${position(maghrib.at) - position(sunrise.at)}%` }} />
      ) : null}
      {hours.map((hour) => (
        <div key={hour.at} className="absolute top-1/2" style={{ insetInlineStart: `${position(hour.at)}%` }}>
          <span className="absolute h-3 w-px -translate-y-1/2 bg-border" />
          <span dir="ltr" className="absolute top-3 font-mono text-[0.6875rem] text-muted-foreground/70 rtl:translate-x-1/2 ltr:-translate-x-1/2">{hour.label}</span>
        </div>
      ))}
      {marks.map((mark, index) => (
        <div key={mark.id} className="absolute top-1/2" style={{ insetInlineStart: `${position(mark.at)}%` }}>
          <span className={cn("absolute -translate-y-1/2 rounded-full border-2 border-card rtl:translate-x-1/2 ltr:-translate-x-1/2", large ? "h-4 w-4" : "h-3 w-3", dot(mark))} />
          <span className={cn(
            "absolute flex flex-col items-center whitespace-nowrap rtl:translate-x-1/2 ltr:-translate-x-1/2",
            large ? "text-sm" : "text-xs",
            large ? (index % 2 ? "bottom-5" : "bottom-14") : (index % 2 ? "bottom-3" : "top-3"),
            mark.isNext ? "font-semibold text-primary" : mark.at < now.getTime() ? "text-muted-foreground" : "",
          )}>
            <span className={large ? "text-base" : undefined}>{prayer(mark.id)}</span><Clock className="font-mono">{mark.time}</Clock>
          </span>
        </div>
      ))}
      <div className="absolute top-[18%] h-[64%] border-s border-dashed border-primary" style={{ insetInlineStart: `${nowPos}%` }} aria-hidden="true" />
      <div className="absolute bottom-0" style={{ insetInlineStart: `${nowPos}%` }}>
        <span dir="ltr" className="absolute bottom-0 block whitespace-nowrap rounded-md bg-primary px-1.5 py-0.5 font-mono text-[0.6875rem] text-primary-foreground" style={{ transform: `translateX(${data.isRtl ? 50 : -50}%)` }}>{nowLabel}</span>
      </div>
    </div>
  );
}

/**
 * The day's six prayers as evenly spaced stations on a rail; the rail fills up to "now". Used by the ruler widget in
 * narrow and vertical sizes, where a time-proportional ruler crowds its labels together.
 */
function RulerSteps({ data, now, vertical }: { data: TodaySnapshot; now: Date; vertical: boolean }) {
  const prayer = usePrayerLabel();
  const marks = timelineMarks(data);
  const current = now.getTime();
  const nextIndex = marks.findIndex((mark) => mark.at > current);
  const segments = marks.length - 1;
  let filled = 1;
  if (nextIndex === 0) filled = 0;
  else if (nextIndex > 0) {
    const previous = marks[nextIndex - 1].at;
    const part = Math.max(0, Math.min(1, (current - previous) / (marks[nextIndex].at - previous)));
    filled = (nextIndex - 1 + part) / segments;
  }
  const state = (index: number) => (index === nextIndex ? "next" : nextIndex === -1 || index < nextIndex ? "past" : "future");
  const dot = (index: number) => cn(
    "relative z-10 shrink-0 rounded-full border-2 border-card",
    state(index) === "next" ? "h-3.5 w-3.5 bg-primary ring-4 ring-primary/20" : state(index) === "past" ? "h-3 w-3 bg-primary/60" : "h-3 w-3 bg-muted-foreground/40",
  );
  const label = (index: number) => cn(state(index) === "next" ? "font-semibold text-primary" : state(index) === "past" ? "text-muted-foreground" : "text-card-foreground");

  if (vertical) {
    return (
      <ol className="relative flex min-h-0 flex-1 flex-col justify-between py-1" data-selector-name="ruler-steps">
        <span aria-hidden="true" className="absolute start-[0.375rem] top-[0.875rem] bottom-[0.875rem] w-0.5 -translate-x-1/2 rounded bg-muted rtl:translate-x-1/2" />
        <span aria-hidden="true" className="absolute start-[0.375rem] top-[0.875rem] w-0.5 -translate-x-1/2 rounded bg-primary rtl:translate-x-1/2" style={{ height: `calc((100% - 1.75rem) * ${filled})` }} />
        {marks.map((mark, index) => (
          <li key={mark.id} className={cn("flex items-center gap-3 text-sm @[200px]:text-base", label(index))}>
            <span className={dot(index)} />
            <span className="min-w-0 flex-1 truncate">{prayer(mark.id)}</span>
            <Clock>{mark.time}</Clock>
          </li>
        ))}
      </ol>
    );
  }

  return (
    <ol className="relative grid min-h-0 flex-1 grid-cols-6 content-center" data-selector-name="ruler-steps">
      <span aria-hidden="true" className="absolute inset-x-[8.33%] top-[calc(50%-1.25rem)] h-0.5 -translate-y-1/2 rounded bg-muted" />
      <span aria-hidden="true" className="absolute start-[8.33%] top-[calc(50%-1.25rem)] h-0.5 -translate-y-1/2 rounded bg-primary" style={{ width: `calc(83.33% * ${filled})` }} />
      {marks.map((mark, index) => (
        <li key={mark.id} className={cn("flex min-w-0 flex-col items-center gap-1 text-center", label(index))}>
          <span className={dot(index)} />
          <span className="max-w-full truncate text-xs @[420px]:text-sm">{prayer(mark.id)}</span>
          <Clock className="text-xs @[420px]:text-sm">{mark.time}</Clock>
        </li>
      ))}
    </ol>
  );
}

export function RulerWidget({ width, height }: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const prayer = usePrayerLabel();
  const { data } = useToday();
  const now = useNow();
  if (!data || timelineMarks(data).length < 2) return <WidgetSkeleton label={L("homeWidget_ruler")} />;
  const countdown = formatCountdown(now, readNextPrayerTimestampFromSnapshot(data), data.countdown);
  const vertical = height > width;
  // Wide horizontal sizes keep the time-proportional ruler; everything narrower uses evenly spaced stations.
  const proportional = !vertical && width >= 3;
  return (
    <WidgetFrame label={L("homeWidget_ruler")} className="gap-3">
      <SheetLink search={{ prayer: data.nextPrayerId }} label={prayer(data.nextPrayerId)} selectorName="home:ruler-open" />
      {show("prayer") || show("countdown") ? (
        <div className="flex min-w-0 flex-col gap-1">
          {show("prayer") ? (
            <span className="truncate text-xs text-muted-foreground @[300px]:text-sm">
              {prayer(data.nextPrayerId)} · <Clock>{data.nextPrayerClock}</Clock>
            </span>
          ) : null}
          {show("countdown") ? <Clock className="whitespace-nowrap font-mono text-[clamp(1.5rem,15cqw,4.5rem)] font-medium leading-none tracking-tight">{countdown}</Clock> : null}
        </div>
      ) : null}
      {proportional ? <DayTimeline data={data} now={now} /> : <RulerSteps data={data} now={now} vertical={vertical} />}
    </WidgetFrame>
  );
}

// ---------- Sun path ----------

export function SunPathWidget({ width, height }: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const prayer = usePrayerLabel();
  const { data } = useToday();
  const now = useNow(30_000);
  const marks = useMemo(() => (data ? timelineMarks(data) : []), [data]);
  const byId = (id: string) => marks.find((mark) => mark.id.toLowerCase() === id);
  const sunrise = byId("sunrise");
  const maghrib = byId("maghrib");
  if (!data || !sunrise || !maghrib) return <WidgetSkeleton label={L("homeWidget_sunPath")} />;

  // The drawing follows the widget's shape: a tall arc fills square sizes instead of a thin strip at the bottom.
  const tall = height >= width;
  const view = tall
    ? { w: 800, h: 600, horizon: 480, night: 540, rx: 320, ry: 390, fs: 34, sun: 26 }
    : { w: 800, h: 320, horizon: 228, night: 278, rx: 330, ry: 180, fs: 24, sun: 16 };
  const rtl = data.isRtl;
  const cx = view.w / 2;
  const point = (at: number) => {
    const t = Math.max(0, Math.min(1, (at - sunrise.at) / (maghrib.at - sunrise.at)));
    const angle = Math.PI * t;
    const x = rtl ? cx + view.rx * Math.cos(angle) : cx - view.rx * Math.cos(angle);
    return { x, y: view.horizon - view.ry * Math.sin(angle) };
  };
  const startX = rtl ? cx + view.rx : cx - view.rx;
  const endX = rtl ? cx - view.rx : cx + view.rx;
  const sweep = rtl ? 0 : 1;
  const current = now.getTime();
  const isDay = current >= sunrise.at && current <= maghrib.at;
  const sun = point(current);
  const countdown = formatCountdown(now, readNextPrayerTimestampFromSnapshot(data), data.countdown);
  const dayMarks = marks.filter((mark) => mark.at > sunrise.at && mark.at < maghrib.at);
  const edgeMarks = [sunrise, maghrib];
  const nightMarks = marks.filter((mark) => mark.at < sunrise.at || mark.at > maghrib.at);

  return (
    <WidgetFrame label={L("homeWidget_sunPath")} className="gap-2">
      <SheetLink search={{ prayer: data.nextPrayerId }} label={prayer(data.nextPrayerId)} selectorName="home:sun-path-open" />
      {show("next") || show("countdown") ? (
        <div className="flex items-start justify-between gap-2">
          {show("next") ? (
            <div className="min-w-0">
              <div className="text-xs text-muted-foreground @[300px]:text-sm">{L("homeWidget_sunPath")}</div>
              <div className="truncate text-lg font-semibold @[420px]:text-2xl">
                {prayer(data.nextPrayerId)} <Clock className="text-amber-400">{data.nextPrayerClock}</Clock>
              </div>
            </div>
          ) : <span />}
          {show("countdown") ? <Clock className="shrink-0 rounded-full bg-amber-500/15 px-3 py-1 text-xs font-semibold text-amber-300 @[300px]:text-sm">{countdown}</Clock> : null}
        </div>
      ) : null}
      <svg viewBox={`0 0 ${view.w} ${view.h}`} preserveAspectRatio="xMidYMax meet" className="min-h-0 w-full flex-1" role="img" aria-label={L("homeWidgetDescription_sunPath")}>
        <line x1="20" y1={view.horizon} x2={view.w - 20} y2={view.horizon} className="stroke-border" strokeWidth="2" />
        <line x1="20" y1={view.night} x2={view.w - 20} y2={view.night} className="stroke-border" strokeDasharray="4 7" />
        <path d={`M${startX} ${view.horizon} A${view.rx} ${view.ry} 0 0 ${sweep} ${endX} ${view.horizon}`} fill="none" className="stroke-muted-foreground/40" strokeWidth="3" strokeDasharray="6 9" />
        {isDay ? (
          <path d={`M${startX} ${view.horizon} A${view.rx} ${view.ry} 0 0 ${sweep} ${sun.x.toFixed(1)} ${sun.y.toFixed(1)}`} fill="none" stroke="#F0A44C" strokeWidth="5" strokeLinecap="round" />
        ) : null}
        {dayMarks.map((mark) => {
          const p = point(mark.at);
          return (
            <g key={mark.id}>
              <circle cx={p.x} cy={p.y} r={mark.isNext ? 11 : 8} className={mark.isNext ? "fill-card" : "fill-card-foreground"} stroke={mark.isNext ? "#F0A44C" : "none"} strokeWidth="4" />
              <text x={p.x} y={p.y - view.fs * 0.9} textAnchor="middle" fontSize={view.fs} className={mark.isNext ? "fill-amber-300 font-semibold" : "fill-muted-foreground"}>{prayer(mark.id)}</text>
            </g>
          );
        })}
        {edgeMarks.map((mark) => {
          const p = point(mark.at);
          const inward = (p.x < cx ? 1 : -1) * view.fs * 1.6;
          return (
            <g key={mark.id}>
              <circle cx={p.x} cy={p.y} r={mark.isNext ? 11 : 8} className={mark.isNext ? "fill-card" : "fill-card-foreground"} stroke={mark.isNext ? "#F0A44C" : "none"} strokeWidth="4" />
              <text x={p.x + inward} y={p.y - view.fs * 0.5} textAnchor="middle" fontSize={view.fs} className={mark.isNext ? "fill-amber-300 font-semibold" : "fill-muted-foreground"}>{prayer(mark.id)}</text>
            </g>
          );
        })}
        {nightMarks.map((mark) => {
          const before = mark.at < sunrise.at;
          const x = (before ? startX : endX) + (before === rtl ? 30 : -30);
          return (
            <g key={mark.id}>
              <circle cx={x} cy={view.night} r="7" className={mark.isNext ? "fill-amber-300" : "fill-card-foreground"} />
              <text x={x + (x < cx ? 1 : -1) * view.fs * 1.7} y={view.night + view.fs * 0.35} textAnchor="middle" fontSize={view.fs * 0.9} className={mark.isNext ? "fill-amber-300 font-semibold" : "fill-muted-foreground"}>{prayer(mark.id)}</text>
            </g>
          );
        })}
        {isDay ? (
          <g>
            <circle cx={sun.x} cy={sun.y} r={view.sun * 1.6} fill="none" stroke="#F0A44C" strokeOpacity=".3" strokeWidth="3" />
            <circle cx={sun.x} cy={sun.y} r={view.sun} fill="#F0A44C" />
          </g>
        ) : null}
      </svg>
    </WidgetFrame>
  );
}

// ---------- Tasbih counter ----------

export function TasbihCounterWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data, increment } = useTasbih();
  if (!data) return <WidgetSkeleton label={L("homeWidget_tasbihCounter")} />;
  return (
    <WidgetFrame label={L("homeWidget_tasbihCounter")} className="p-0">
      <button
        type="button"
        onClick={() => { void increment(); }}
        className="flex h-full w-full flex-col items-center justify-center gap-1 rounded-3xl p-3 text-center transition active:scale-[0.98]"
        data-selector-name="home:tasbih-increment"
      >
        {show("phrase") ? <span className="w-full break-words text-sm leading-tight text-primary rtl:font-arabic rtl:text-lg">{data.currentPhrase}</span> : null}
        <span className="text-4xl font-bold tabular-nums @[260px]:text-5xl">{data.count}</span>
        {show("progress") ? <span dir="ltr" className="text-xs text-muted-foreground">{data.progressText}</span> : null}
      </button>
    </WidgetFrame>
  );
}

// ---------- Qada ----------

/**
 * Today's qada at a glance: the plan's "done of planned" (✓ once done) or, without a plan, how many were made up
 * today. Never shows what is owed, so it is safe on Home in quiet mode too. Tapping opens the tracker; nothing is
 * recorded from Home, so a stray tap can't change the count.
 */
export function QadaWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useQadaWidgetData();
  if (!data) return <WidgetSkeleton label={L("homeWidget_qada")} />;
  const plan = data.todayPlan && !data.todayPlan.rest && data.todayPlan.total > 0 ? data.todayPlan : null;
  const value = plan ? (plan.complete ? `${plan.total} ✓` : `${plan.done} / ${plan.total}`) : String(data.totals.prayedToday);
  return (
    <WidgetFrame label={L("homeWidget_qada")} className="p-0">
      <div className="flex h-full w-full items-stretch">
        <AppLink to="/qada" data-selector-name="home:qada-open" className="flex min-w-0 flex-1 flex-col justify-center gap-2 rounded-3xl p-3 transition active:scale-[0.98] @[260px]:p-4">
          {show("label") ? <span className="break-words text-xs leading-tight text-muted-foreground">{L("qadaTitle")}</span> : null}
          {data.hasData ? (
            <>
              <span dir="ltr" className={cn("self-start text-3xl font-bold tabular-nums rtl:self-end", plan?.complete && "text-primary")}>{value}</span>
              {show("caption") ? <span className="break-words text-xs leading-tight text-muted-foreground">{L(plan ? "qadaWidgetPlan" : "qadaWidgetToday")}</span> : null}
            </>
          ) : (
            <span className="text-sm text-muted-foreground">{L("qadaWidgetEmpty")}</span>
          )}
        </AppLink>
        {data.hasData && !plan?.complete && show("button") ? (
          <AppLink
            to="/qada/session"
            data-selector-name="home:qada-session"
            className="m-3 hidden items-center self-center rounded-full bg-primary px-3 py-1.5 text-xs font-semibold text-primary-foreground @[260px]:flex"
          >
            {L("qadaSessionStart")}
          </AppLink>
        ) : null}
      </div>
    </WidgetFrame>
  );
}

// ---------- Qibla ----------

const SKY_PIECES = ["sun", "moon", "shadow"] as const;

export function QiblaWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useProjection<{ bearing: number; directionLabel: string; locationTitle: string; hasLocation?: boolean; latitude?: number; longitude?: number }>("qibla.getSnapshot");
  // The Qibla page's sun, moon and shadow, on the dial at their directions from north (it is drawn north-up).
  const skyPieces = useMemo(() => SKY_PIECES.filter((piece) => show(piece)), [show]);
  const sky = useSkyGuides(Boolean(data?.hasLocation) && show("dial") && skyPieces.length > 0, data?.latitude ?? 0, data?.longitude ?? 0, data?.bearing ?? 0, skyPieces);
  if (!data || !Number.isFinite(data.bearing)) return <WidgetSkeleton label={L("homeWidget_qibla")} />;
  const angle = (data.bearing * Math.PI) / 180;
  const tip = { x: 60 + 44 * Math.sin(angle), y: 60 - 44 * Math.cos(angle) };
  const at = (azimuth: number, radius: number) => {
    const a = (azimuth * Math.PI) / 180;
    return { x: 60 + radius * Math.sin(a), y: 60 - radius * Math.cos(a) };
  };
  return (
    <WidgetFrame label={L("homeWidget_qibla")} className="items-center justify-center gap-1 p-3 @[260px]:flex-row @[260px]:gap-5 @[260px]:p-4">
      <SheetLink to="/qibla" label={L("homeWidget_qibla")} selectorName="home:qibla-open" />
      {show("dial") ? <svg viewBox="0 0 120 120" className="h-full max-h-40 w-auto min-h-0 flex-1" role="img" aria-label={`${Math.round(data.bearing)}°`}>
        <circle cx="60" cy="60" r="54" fill="none" className="stroke-border" strokeWidth="2" />
        <text x="60" y="17" textAnchor="middle" fontSize="11" className="fill-muted-foreground">{L("cardinalNorth")}</text>
        {sky.guides.map((guide) => {
          if (guide.id !== "shadow" || guide.state.kind !== "visible") return null;
          const end = at(guide.state.azimuth, Math.max(0.25, Math.min(1, (guide.length ?? 1) / 3)) * 46);
          return <line key="shadow" x1="60" y1="60" x2={end.x} y2={end.y} className="stroke-muted-foreground" strokeWidth="4" strokeLinecap="round" strokeDasharray="7 5" opacity="0.75" data-sky-guide="shadow" />;
        })}
        <line x1="60" y1="60" x2={tip.x} y2={tip.y} className="stroke-primary" strokeWidth="3" strokeLinecap="round" />
        <rect x={tip.x - 6} y={tip.y - 6} width="12" height="12" rx="2" className="fill-primary" transform={`rotate(${data.bearing} ${tip.x} ${tip.y})`} />
        <circle cx="60" cy="60" r="4" className="fill-card-foreground" />
        {sky.guides.map((guide) => {
          if (guide.id === "shadow" || guide.state.kind !== "visible") return null;
          const p = at(guide.state.azimuth, 54);
          return (
            <g key={guide.id} transform={`translate(${p.x - 9} ${p.y - 9})`} data-sky-guide={guide.id}>
              {guide.id === "sun" ? <SunMark size={18} /> : <MoonMark size={18} illumination={guide.illumination ?? 1} waxing={guide.waxing ?? true} southern={sky.southern} />}
            </g>
          );
        })}
      </svg> : null}
      {show("degrees") || show("direction") ? (
        <div className="min-w-0 text-center @[260px]:text-start">
          {show("degrees") ? <div dir="ltr" className={cn("font-bold tabular-nums", show("dial") ? "text-3xl" : "text-5xl")}>{Math.round(data.bearing)}°</div> : null}
          {show("direction") ? <div className="break-words text-sm font-semibold leading-tight text-primary">{data.directionLabel}</div> : null}
        </div>
      ) : null}
    </WidgetFrame>
  );
}

// ---------- Calendar month ----------

type CalendarDay = { sourceDate: string; weekday: number; dayNumber: number; hijriDay: number; isToday?: boolean; occasionKey?: string | null; occasionKind?: string | null };
type HomeGrid = { title: string; otherTitle: string; weekdays: string[]; weekdaysLong: string[]; leading: number; days: { day: number; isToday: boolean; isOccasion: boolean; kind: string }[] };
type UpcomingOccasion = { label: string; kind: string; eve: boolean; date: string; otherDate: string; weekday: string; daysAway: number; when: string };
type CalendarSnapshot = {
  selectedMonth: string; hijriMonthLabel: string; days: CalendarDay[];
  homeMonth?: { gregorian: HomeGrid; hijri: HomeGrid; mainIsHijri?: boolean; upcoming?: UpcomingOccasion[] } | null;
};

/**
 * This month in the main calendar of the calendar settings ("hijri" piece, shown as "main calendar", off: the other
 * calendar), with the other calendar's months beside it.
 * Core sends it as homeMonth so the card stays on today's month while the Calendar page browses others; a program
 * built before that sends only the browsed month, which is then shown as before.
 */
export function CalendarMonthWidget(_: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useProjection<CalendarSnapshot>("calendar.getSnapshot");
  const grid: HomeGrid | null = data?.homeMonth
    ? (show("hijri") === (data.homeMonth.mainIsHijri ?? true) ? data.homeMonth.hijri : data.homeMonth.gregorian)
    : data?.days?.length ? {
      title: data.selectedMonth,
      otherTitle: data.hijriMonthLabel,
      weekdays: [], weekdaysLong: [],
      leading: data.days[0].weekday,
      days: data.days.map((day) => ({ day: day.dayNumber, isToday: !!day.isToday, isOccasion: !!day.occasionKey, kind: day.occasionKind ?? "holy" })),
    } : null;
  if (!grid?.days.length) return <WidgetSkeleton label={L("homeWidget_calendarMonth")} />;
  const cells: (HomeGrid["days"][number] | null)[] = [...Array(grid.leading).fill(null), ...grid.days];
  while (cells.length % 7) cells.push(null);
  const keys = ["wdSun", "wdMon", "wdTue", "wdWed", "wdThu", "wdFri", "wdSat"];
  const short = (index: number) => grid.weekdays[index] ?? L(keys[index]).slice(0, 2);
  const long = (index: number) => grid.weekdaysLong[index] ?? L(keys[index]);
  return (
    <WidgetFrame label={L("homeWidget_calendarMonth")} className="gap-1 p-2.5 @[260px]:gap-2 @[260px]:p-4">
      <SheetLink to="/calendar" label={L("homeWidget_calendarMonth")} selectorName="home:calendar-open" />
      <div className="flex min-w-0 flex-col gap-0.5 @[260px]:flex-row @[260px]:items-baseline @[260px]:justify-between @[260px]:gap-2">
        <span className="break-words text-xs font-semibold leading-tight @[260px]:text-base">{grid.title}</span>
        {show("other") && (data?.homeMonth || show("hijri")) ? <span className="break-words text-[11px] leading-tight text-muted-foreground @[260px]:text-xs">{grid.otherTitle}</span> : null}
      </div>
      <div className="grid min-h-0 flex-1 auto-rows-fr grid-cols-7 text-center text-[11px] leading-none @[260px]:text-xs" data-selector-name="home:calendar-grid">
        {show("weekdays") && keys.map((key, index) => (
          // Full day names once every column has room for them.
          <span key={key} className={cn("flex items-center justify-center font-semibold", index === 5 ? "text-primary" : "text-muted-foreground")} title={long(index)}>
            <span className="@[180px]:hidden" aria-hidden>{Array.from(short(index))[0]}</span>
            <span className="hidden @[180px]:inline @[520px]:hidden" aria-hidden>{short(index)}</span>
            <span className="hidden @[520px]:inline">{long(index)}</span>
          </span>
        ))}
        {cells.map((day, index) => (
          <span key={index} className="flex min-h-0 min-w-0 items-center justify-center">
            <span className={cn("relative grid h-full max-h-7 w-full max-w-7 place-items-center rounded-full tabular-nums",
            day?.isToday && "bg-primary/20 font-bold text-primary",
            day?.isOccasion && !day.isToday && cn("font-semibold", occasionTone(day.kind).text))}>
              {day?.day ?? ""}
              {day?.isOccasion && !day.isToday ? <span className={cn("absolute bottom-0 h-0.5 w-2 rounded-full @[260px]:w-3", occasionTone(day.kind).bar)} /> : null}
            </span>
          </span>
        ))}
      </div>
    </WidgetFrame>
  );
}

// ---------- Occasions ----------

/** The next occasions (of the chosen traditions), dated in the main calendar first; as many as the card has room for. */
export function OccasionsWidget({ width, height }: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const { data } = useProjection<CalendarSnapshot>("calendar.getSnapshot");
  const items = data?.homeMonth?.upcoming;
  if (!items) return <WidgetSkeleton label={L("homeWidget_occasions")} />;
  const room = height >= 2 ? (width >= 2 ? 4 : 3) : width >= 2 ? 2 : 1;
  const single = room === 1;
  return (
    <WidgetFrame label={L("homeWidget_occasions")} className="home-occasions gap-2 p-3 @[260px]:p-4">
      <SheetLink to="/calendar" label={L("homeWidget_occasions")} selectorName="home:occasions-open" />
      <span className="text-xs font-semibold text-muted-foreground">{L("homeWidget_occasions")}</span>
      {items.length === 0 ? <span className="text-sm text-muted-foreground">—</span> : null}
      <div className={cn("flex min-h-0 flex-1 flex-col gap-2", single ? "justify-center" : "justify-start")}>
        {items.slice(0, room).map((item, index) => {
          const tone = occasionTone(item.kind);
          return (
            <div key={`${item.label}:${item.date}:${index}`} className="home-occasion flex min-w-0 items-stretch gap-2" data-selector-name="home:occasion">
              <span className={cn("w-1 shrink-0 rounded-full", tone.bar)} />
              <div className="flex min-w-0 flex-1 flex-col">
                <span className={cn("break-words font-semibold leading-tight", single ? "text-sm @[260px]:text-base" : "text-xs @[260px]:text-sm")}>{item.label}</span>
                <div className="flex min-w-0 flex-wrap items-baseline gap-x-2 gap-y-0.5 text-[11px] leading-tight @[260px]:text-xs">
                  <span className="text-muted-foreground" dir="auto">{item.date}</span>
                  {show("other") ? <span className="hidden text-muted-foreground @[260px]:inline" dir="auto">{item.otherDate}</span> : null}
                  {show("when") ? <span className={cn("font-semibold", item.daysAway <= 1 ? "text-primary" : "text-muted-foreground")}>{item.when}</span> : null}
                </div>
              </div>
            </div>
          );
        })}
      </div>
    </WidgetFrame>
  );
}

// ---------- Moon phases ----------

/** Dates only: the low-precision moon model is good to a few hours, so a minute-exact time would claim too much. */
function moonLocale() {
  const lang = document.documentElement.lang || undefined;
  return lang ? `${lang}-u-nu-latn` : undefined;
}

function moonDate(date: Date) {
  return new Intl.DateTimeFormat(moonLocale(), { day: "numeric", month: "short" }).format(date);
}

/** Each language's own percent form (38%, %38, 38 %), always with Latin digits like the rest of the app. */
function moonPercent(illumination: number) {
  return new Intl.NumberFormat(moonLocale(), { style: "percent", maximumFractionDigits: 0 }).format(illumination);
}

export function MoonPhaseWidget({ width, height }: WidgetProps) {
  const L = useAppLabels();
  const show = useShow();
  const now = useNow(60_000);
  // Only which side is lit depends on the place (it flips south of the equator).
  const { data } = useProjection<{ latitude: number }>("qibla.getSnapshot");
  const southern = (data?.latitude ?? 0) < 0;
  const dayKey = now.toDateString();
  const { phase, illumination } = useMemo(() => moonPhase(now), [now]);
  const upcoming = useMemo(() => upcomingMoonPhases(new Date()), [dayKey]);
  const name = moonPhaseName(phase);
  const big = width >= 2 && height >= 2;
  const wide = width >= 2;
  const upcomingMajor = upcoming.filter((event) => event.name === "full" || event.name === "new");
  return (
    <WidgetFrame label={L("homeWidget_moonPhase")} className={cn("justify-center gap-2 p-3 @[260px]:p-4", wide && !big && "@[260px]:flex-row @[260px]:items-center")}>
      <SheetLink to="/calendar" label={L("homeWidget_moonPhase")} selectorName="home:moon-open" />
      <div className={cn("flex min-w-0 items-center justify-center gap-2", !wide && "flex-col text-center", big && "flex-1 @[260px]:gap-3")} data-selector-name="home:moon-phase">
        <div className={cn("aspect-square w-10 shrink-0 @[180px]:w-14", big && "@[260px]:w-20")}>
          <MoonMark fill label={L(`moonPhase_${name}`)} illumination={illumination} waxing={phase < 0.5} southern={southern} />
        </div>
        <div className="min-w-0">
          <div className={cn("break-words text-sm font-semibold leading-tight", big && "@[260px]:text-xl")}>{L(`moonPhase_${name}`)}</div>
          {show("illumination") && <div className="text-xs text-muted-foreground">
            {L("moonIlluminated").split("{pct}").map((part, index) => (
              <span key={index}>{index > 0 && <bdi dir="ltr">{moonPercent(illumination)}</bdi>}{part}</span>
            ))}
          </div>}
        </div>
      </div>
      {wide && !big && show("upcoming") && (
        <div className="grid min-w-0 grid-cols-2 gap-1 text-[11px] @[260px]:ms-auto @[260px]:flex @[260px]:flex-col @[260px]:text-xs">
          {upcomingMajor.map((event) => (
            <div key={event.name} className="flex min-w-0 flex-wrap items-center gap-x-2 leading-tight">
              <span className="text-muted-foreground">{L(`moonPhase_${event.name}`)}</span>
              <span className="font-semibold tabular-nums">{moonDate(event.at)}</span>
            </div>
          ))}
        </div>
      )}
      {big && show("upcoming") && (
        <div className="grid grid-cols-2 gap-1 border-t border-border/60 pt-2 text-center text-[11px] leading-tight @[260px]:grid-cols-4 @[260px]:gap-2">
          {upcoming.map((event) => (
            <div key={event.name} className={cn("min-w-0 flex-col items-center gap-0.5", upcomingMajor.includes(event) ? "flex" : "hidden @[260px]:flex")}>
              <span className="h-5 w-5 shrink-0 @[260px]:h-7 @[260px]:w-7">
                <MoonMark fill illumination={event.name === "new" ? 0 : event.name === "full" ? 1 : 0.5} waxing={event.name === "firstQuarter" || event.name === "new"} southern={southern} />
              </span>
              <span className="w-full break-words text-muted-foreground">{L(`moonPhase_${event.name}`)}</span>
              <span className="w-full font-semibold tabular-nums">{moonDate(event.at)}</span>
            </div>
          ))}
        </div>
      )}
    </WidgetFrame>
  );
}

/** The Home card each widget template is about (custom widgets are a Home card with pieces switched off). */
export const HOME_WIDGET_FOR_TEMPLATE: Record<WidgetTemplate, string> = {
  NextPrayer: "nextPrayer",
  DailyPrayer: "prayerList",
  DateAndPrayer: "hijriDate",
  Fasting: "fasting",
  Tasbih: "tasbihCounter",
  Qada: "qada",
  QiblaBearing: "qibla",
  QadaTap: "qadaTap",
  QadaRemaining: "qadaRemaining",
  QadaByPrayer: "qadaByPrayer",
  QadaPlan: "qadaPlan",
  QadaActivity: "qadaActivity",
  Ruler: "ruler",
  SunPath: "sunPath",
  CalendarMonth: "calendarMonth",
  MoonPhase: "moonPhase",
  Occasions: "occasions",
};

export const HOME_WIDGETS: Record<string, ComponentType<WidgetProps>> = {
  ruler: RulerWidget,
  sunPath: SunPathWidget,
  nextPrayer: NextPrayerWidget,
  prayerList: PrayerListWidget,
  hijriDate: HijriDateWidget,
  fasting: FastingWidget,
  tasbihCounter: TasbihCounterWidget,
  qada: QadaWidget,
  qadaTap: QadaTapWidget,
  qadaRemaining: QadaRemainingWidget,
  qadaByPrayer: QadaByPrayerWidget,
  qadaPlan: QadaPlanWidget,
  qadaActivity: QadaActivityWidget,
  qibla: QiblaWidget,
  calendarMonth: CalendarMonthWidget,
  moonPhase: MoonPhaseWidget,
  occasions: OccasionsWidget,
};
