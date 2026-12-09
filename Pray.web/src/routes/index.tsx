import { createFileRoute } from "@tanstack/react-router";
import { traceClient } from "@/client/telemetry";
import { useToday } from "@/domains/today/todayClient";
import { Card, CardTitle } from "@/components/Card";
import { RefreshCw, MapPin, Share2, ChevronDown, Pencil, LayoutGrid } from "lucide-react";
import { HomeEditor } from "@/components/home/HomeEditor";
import { LocationSheet } from "@/components/LocationSheet";
import { CalculationSheet } from "@/components/CalculationSheet";
import { FastingSheet } from "@/components/FastingSheet";
import { PrayerBell, PrayerSheet } from "@/components/PrayerAlertControls";
import { usePrayerAlerts } from "@/domains/today/prayerAlerts";
import { cn } from "@/lib/utils";
import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { Link, useNavigate } from "@tanstack/react-router";
import { refreshAppLocation, useAppStore } from "@/state/appStore";
import { formatWebVersionLabel, useWebVersion } from "@/hooks/useWebVersion";
import { useDeviceClass, useHome } from "@/domains/home/homeClient";
import { HomeGrid } from "@/components/home/HomeGrid";
import { DayTimeline } from "@/components/home/HomeWidgets";
import { PermissionWarning } from "@/components/PermissionWarning";
import { calculatePrayerProgress, formatCountdown, formatTimingRemaining, readNextPrayerTimestampFromSnapshot } from "@/domains/today/todayTime";

// setTimeout overflows above 2^31-1 ms (~24.8 days).
const MAX_TIMER_MS = 2_147_000_000;

/**
 * Sheets opened from Today: `?location=true` (the old Settings → Locations address leads here too), `?prayer=Fajr`,
 * `?calculation=true` (method, madhhab, high latitudes) and `?fasting=true` (Imsak and Iftar). `?edit=true` edits Home in
 * place (the old Settings → Home screen address leads here).
 */
type HomeSearch = { location?: boolean; prayer?: string; calculation?: boolean; fasting?: boolean; edit?: boolean };

const flag = (value: unknown) => value === true || value === "true" || value === 1 || value === "1" ? true : undefined;

export const Route = createFileRoute("/")({
  head: () => ({
    meta: [],
  }),
  validateSearch: (search: Record<string, unknown>): HomeSearch => ({
    location: flag(search.location),
    calculation: flag(search.calculation),
    fasting: flag(search.fasting),
    edit: flag(search.edit),
    prayer: typeof search.prayer === "string" && /^[A-Za-z]{3,8}$/.test(search.prayer) ? search.prayer : undefined,
  }),
  component: HomePage,
});

function Time({ children }: { children: string }) {
  return <span dir="auto" className="font-medium tabular-nums">{children}</span>;
}

/** Home: the Today page by default, or this device class's own widget grid when the user customized it. */
function HomePage() {
  const device = useDeviceClass();
  const { data: home } = useHome();
  const { location, prayer, calculation, fasting, edit } = Route.useSearch();
  const navigate = useNavigate();
  const closeSheet = useCallback(() => { void navigate({ to: "/", search: {}, replace: true, resetScroll: false }); }, [navigate]);
  const layout = home?.devices[device];
  if (edit) return <HomeEditor onDone={closeSheet} />;
  return (
    <>
      {layout?.mode === "custom" ? <CustomHome device={device} /> : <TodayPage />}
      {location ? <LocationSheet onClose={closeSheet} /> : null}
      {prayer ? <PrayerSheetHost prayer={prayer} onClose={closeSheet} /> : null}
      {calculation ? <CalculationSheet onClose={closeSheet} /> : null}
      {fasting ? <FastingSheetHost onClose={closeSheet} /> : null}
    </>
  );
}

function PrayerSheetHost({ prayer, onClose }: { prayer: string; onClose: () => void }) {
  const L = useAppLabels();
  const alerts = usePrayerAlerts();
  const { data } = useToday();
  const navigate = useNavigate();
  const timings = data?.todayTimings ?? [];
  const index = timings.findIndex((item) => item.id.toLowerCase() === prayer.toLowerCase());
  const timing = index >= 0 ? timings[index] : undefined;
  // The arrows step through the day's times in order, staying in the sheet (the page behind does not move).
  const go = (id?: string) => (id ? () => { void navigate({ to: "/", search: { prayer: id }, replace: true, resetScroll: false }); } : undefined);
  const steps = index >= 0
    ? { previous: go(timings[index - 1]?.id), next: go(timings[index + 1]?.id), previousLabel: L("previousPrayer"), nextLabel: L("nextPrayer") }
    : undefined;
  return <PrayerSheet key={prayer} prayer={prayer} name={prayerLabel(L, prayer)} time={timing?.time} alerts={alerts} onClose={onClose} steps={steps} />;
}

function FastingSheetHost({ onClose }: { onClose: () => void }) {
  const { data } = useToday();
  return <FastingSheet imsakTime={data?.imsakTime} iftarTime={data?.iftarTime} onClose={onClose} />;
}

function prayerLabel(L: (key: string) => string, id: string) {
  return L(`prayer_${id[0].toUpperCase()}${id.slice(1).toLowerCase()}`);
}

/** Opens the prayer's sheet. */
function usePrayerOpener() {
  const navigate = useNavigate();
  return useCallback((id: string) => { void navigate({ to: "/", search: { prayer: id }, resetScroll: false }); }, [navigate]);
}

/** The place name: one tap opens the location sheet, so where the times are for is changed where it is shown. */
function LocationButton({ title, className, iconClassName, textClassName }: {
  title: string; className?: string; iconClassName?: string; textClassName?: string;
}) {
  const L = useAppLabels();
  return (
    <Link
      to="/"
      search={{ location: true }} resetScroll={false}
      aria-label={`${L("changeLocation")}: ${title}`}
      data-selector-name="today:location"
      className={cn("group -mx-1.5 flex min-w-0 max-w-full items-start gap-2 rounded-xl px-1.5 py-0.5 text-start hover:bg-muted/60", className)}
    >
      <MapPin aria-hidden="true" className={cn("mt-[0.2em] h-4 w-4 shrink-0 text-primary", iconClassName)} />
      {/* The pencil has its own column next to the name, so it never drops under it, even when the name wraps. */}
      <span className={cn("min-w-0 break-words", textClassName)}><bdi>{title}</bdi></span>
      <Pencil aria-hidden="true" className="mt-[0.3em] h-4 w-4 shrink-0 text-muted-foreground group-hover:text-foreground" />
    </Link>
  );
}

/** Opens the Home editor in place. */
function EditHomeButton({ className }: { className?: string }) {
  const L = useAppLabels();
  return (
    <Link to="/" search={{ edit: true }} resetScroll={false} aria-label={L("homeEditTitle")} title={L("homeEditTitle")} data-selector-name="home:edit" className={cn("rounded-full p-2 text-muted-foreground hover:bg-muted", className)}>
      <LayoutGrid className="h-4 w-4" aria-hidden="true" />
    </Link>
  );
}

function CustomHome({ device }: { device: ReturnType<typeof useDeviceClass> }) {
  usePageLog("home");
  const L = useAppLabels();
  const { data: today } = useToday();
  const { data: home } = useHome();
  const layout = home?.devices[device];
  if (!layout) return <SkeletonToday />;
  return (
    <div className="flex flex-col gap-4" data-selector-name="home:custom">
      <p className="text-center text-sm font-medium text-primary md:text-base" dir={today?.isRtl ? "rtl" : "ltr"}>{L("basmala")}</p>
      <header className="flex flex-col gap-0.5">
        <div className="flex items-start justify-between gap-2">
          <h1 className="text-xl font-bold md:text-2xl">{today?.gregorianDate ?? ""}</h1>
          <EditHomeButton className="-mt-1 border border-border" />
        </div>
        <p className="text-sm text-muted-foreground md:text-base">{today?.hijriDate}</p>
        {today?.locationTitle ? (
          <LocationButton title={today.locationTitle} className="self-start" textClassName="text-sm text-muted-foreground" />
        ) : null}
        {/* How the times are calculated, opened the same way as on Today: a customized Home keeps every setting in reach. */}
        {today?.calculation ? (
          <Link to="/" search={{ calculation: true }} resetScroll={false} aria-label={L("calculationMethodTitle")} data-selector-name="home:calculation" className="group -mx-1.5 flex min-w-0 max-w-full items-center gap-1 self-start rounded-xl px-1.5 py-0.5 text-start text-sm text-muted-foreground hover:bg-muted/60 hover:text-foreground">
            <span className="min-w-0 truncate">{L("method")}: <bdi>{today.calculation.effectiveMethodLabel}</bdi> · <bdi>{today.calculation.madhhabLabel}</bdi></span>
            <ChevronDown aria-hidden="true" className="h-4 w-4 shrink-0" />
          </Link>
        ) : null}
      </header>
      <PermissionWarning />
      {layout.items.length ? (
        <HomeGrid device={layout} />
      ) : (
        <Link to="/" search={{ edit: true }} resetScroll={false} data-selector-name="home:empty-edit" className="rounded-3xl border border-dashed border-border p-10 text-center text-muted-foreground">{L("homeEmptyGrid")}</Link>
      )}
    </div>
  );
}

function TodayPage() {
  usePageLog("today");
  const { data, refresh, loading } = useToday();
  const L = useAppLabels();
  const [now, setNow] = useState(() => new Date());
  const [shareStatus, setShareStatus] = useState("");
  const webVersion = useWebVersion();
  const locationRuntime = useAppStore((state) => state.locationRuntime);
  const renderTraceSent = useRef(false);
  const currentTime = useMemo(() => formatCurrentTime(now, data?.currentTime, data?.timeZoneId, [L("clockAm"), L("clockPm")]), [now, data?.currentTime, data?.timeZoneId, L]);
  const nextPrayerAt = useMemo(() => readNextPrayerTimestampFromSnapshot(data), [data]);
  const countdown = useMemo(() => formatCountdown(now, nextPrayerAt, data?.countdown), [now, nextPrayerAt, data?.countdown]);
  const progress = useMemo(() => calculatePrayerProgress(now, data), [now, data]);
  // Desktop and wide screens show the day as a large ruler instead of the phone card stack.
  const device = useDeviceClass();
  const rulerLayout = device === "desktop" || device === "wide";
  const alerts = usePrayerAlerts();
  const openPrayer = usePrayerOpener();

  useEffect(() => {
    const timer = window.setInterval(() => {
      setNow(new Date());
    }, 1000);

    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    if (!data || renderTraceSent.current) {
      return;
    }

    renderTraceSent.current = true;
    requestAnimationFrame(() => {
      traceClient("renderComplete", { route: "today", timingCount: data.todayTimings.length });
    });
  }, [data]);

  // One timer per boundary (next prayer, local midnight) instead of a per-second check. Previously a
  // snapshot whose next prayer was already past re-triggered today.refresh every second, and on native
  // every refresh recalculated the month and rescheduled all notifications.
  const boundaryRefreshing = useRef(false);
  const runBoundaryRefresh = useCallback(async () => {
    if (boundaryRefreshing.current) return;
    boundaryRefreshing.current = true;
    try {
      await refresh();
    } finally {
      boundaryRefreshing.current = false;
    }
  }, [refresh]);

  useEffect(() => {
    if (!nextPrayerAt) return;
    const delay = nextPrayerAt - Date.now();
    if (delay > 0) {
      const timer = window.setTimeout(() => { void runBoundaryRefresh(); }, Math.min(delay + 500, MAX_TIMER_MS));
      return () => window.clearTimeout(timer);
    }
    // Already past the boundary: refresh once now, then at most once a minute while the backend keeps
    // returning the same past boundary (e.g. offline or location unresolved).
    void runBoundaryRefresh();
    const retry = window.setInterval(() => { void runBoundaryRefresh(); }, 60_000);
    return () => window.clearInterval(retry);
  }, [nextPrayerAt, runBoundaryRefresh]);

  useEffect(() => {
    // The date changes at midnight at the LOCATION, not at the device's midnight.
    const timer = window.setTimeout(() => { void runBoundaryRefresh(); }, Math.min(msUntilMidnight(data?.timeZoneId) + 1000, MAX_TIMER_MS));
    return () => window.clearTimeout(timer);
  }, [data?.gregorianDate, data?.timeZoneId, runBoundaryRefresh]);

  if (!data) return <SkeletonToday />;
  const text = L;
  const prayer = (id: string) => text(`prayer_${id[0].toUpperCase()}${id.slice(1).toLowerCase()}`);
  const sharePrayerTimes = async () => {
    const shareText = buildPrayerTimesShareText(data, prayer);
    try {
      if (navigator.share) {
        await navigator.share({ title: data.locationTitle, text: shareText });
      } else if (navigator.clipboard) {
        await navigator.clipboard.writeText(shareText);
      }
      setShareStatus(L("prayerTimesCopied"));
      window.setTimeout(() => setShareStatus(""), 2500);
    } catch {
      setShareStatus("");
    }
  };

  if (data.error) {
    if (locationRuntime.status === "choice-required") {
      return <LocationRecovery error={locationRuntime.error} />;
    }
    return (
      <div role="alert" data-selector-name="today:error" className="mx-auto mt-10 max-w-md rounded-xl border border-destructive/30 bg-destructive/10 p-5 text-center">
        <h1 className="text-lg font-semibold text-destructive">{data.error}</h1>
        <p className="mt-2 text-sm text-muted-foreground">{L("method")}: {data.calculation.selectedMethodLabel}</p>
        {data.statusMessage ? (
          <p data-selector-name="today:error-detail" className="mt-2 break-words text-xs text-muted-foreground" dir="ltr">
            {data.statusMessage}
          </p>
        ) : null}
        <Link to="/" search={{ calculation: true }} resetScroll={false} data-selector-name="today:error-calculation" className="mt-4 inline-block rounded-md bg-primary px-4 py-2 text-sm font-medium text-primary-foreground">
          {L("calculationMethodTitle")}
        </Link>
      </div>
    );
  }

  if (rulerLayout) {
    const calc = data.calculation;
    return (
      <div className="flex flex-col gap-5" data-selector-name="today:desktop">
        {locationRuntime.status === "choice-required" ? <LocationRecovery error={locationRuntime.error} compact /> : null}
        <div className="flex items-center justify-center gap-2">
          <p className="text-center text-base font-medium text-primary" dir={data.isRtl ? "rtl" : "ltr"}>{L("basmala")}</p>
          <PageLog page="today" />
        </div>

        <PermissionWarning />
        <header className="flex flex-wrap items-center justify-between gap-4 rounded-3xl border border-border bg-card px-6 py-4">
          <div className="min-w-0">
            <h1><LocationButton title={data.locationTitle} iconClassName="h-5 w-5" textClassName="text-2xl font-bold" /></h1>
            <div className="ps-7">
              <p className="text-base text-muted-foreground">{data.gregorianDate} · {data.hijriDate}</p>
              {locationRuntime.source ? (
                <p data-selector-name="today:location-source" className="text-sm text-muted-foreground">{L("locationSource")}: {L(`locationSource_${locationRuntime.source}`)}</p>
              ) : null}
            </div>
          </div>
          <div className="flex items-center gap-2">
            {currentTime ? (
              <span data-selector-name="today:current-time" className="rounded-full bg-secondary px-4 py-1.5 text-base font-semibold tabular-nums text-secondary-foreground" dir="auto">{currentTime}</span>
            ) : null}
            <button onClick={() => { void refresh(); }} className="rounded-full border border-border p-2.5 text-muted-foreground hover:bg-muted" aria-label={L("refresh")} data-selector-name="today:refresh">
              <RefreshCw className={cn("h-5 w-5", loading && "animate-spin")} />
            </button>
            <button onClick={() => { void sharePrayerTimes(); }} className="rounded-full border border-border p-2.5 text-muted-foreground hover:bg-muted" aria-label={L("sharePrayerTimes")} data-selector-name="today:share-prayer-times">
              <Share2 className="h-5 w-5" />
            </button>
            <EditHomeButton className="border border-border p-2.5 [&>svg]:h-5 [&>svg]:w-5" />
          </div>
        </header>
        {shareStatus ? <p className="text-sm text-primary" data-selector-name="today:share-status">{shareStatus}</p> : null}

        <section className="flex flex-col gap-8 rounded-[1.75rem] border border-border bg-card p-8 2xl:p-10" aria-label={L("nextPrayer")}>
          <div className="grid items-end gap-8 lg:grid-cols-[minmax(0,1fr)_minmax(18rem,26rem)]">
            <div className="flex min-w-0 flex-col gap-3">
              <span className="text-lg text-muted-foreground">
                {text("nextPrayer")} · {text(data.nextPrayerDayId)} · <b className="font-semibold text-primary">{prayer(data.nextPrayerId)}</b> · <Time>{data.nextPrayerClock}</Time>
                {data.showNextPrayerBaseClock ? <span className="ms-2 text-sm line-through opacity-70"><Time>{data.nextPrayerBaseClock}</Time></span> : null}
              </span>
              <div><span dir="ltr" className="inline-block font-mono text-[clamp(4rem,7vw,9rem)] font-medium leading-none tracking-tight tabular-nums" data-selector-name="today:countdown">{countdown}</span></div>
              <div className="mt-1 max-w-xl" data-selector-name="today:prayer-progress">
                <div className="mb-1 flex items-center justify-between text-sm text-muted-foreground">
                  <span>{L("prayerProgress")}</span><span dir="ltr">{Math.round(progress.percent)}%</span>
                </div>
                <div className="h-2 overflow-hidden rounded-full bg-muted" aria-label={L("prayerProgress")}>
                  <div className="h-full rounded-full bg-primary transition-[width] duration-500" style={{ width: `${progress.percent}%` }} />
                </div>
              </div>
            </div>
            <div className="grid gap-1 rounded-2xl bg-muted/40 p-2 text-base">
              <Link to="/" search={{ calculation: true }} resetScroll={false} aria-label={L("calculationMethodTitle")} data-selector-name="today:calculation-summary" className="group grid gap-2 rounded-xl p-2 hover:bg-muted">
                <span className="flex justify-between gap-6"><span className="text-muted-foreground">{L("method")}</span><span className="flex items-center gap-1 text-end">{calc.selectedMethod === "Auto" ? `${calc.selectedMethodLabel} → ${calc.effectiveMethodLabel}` : calc.effectiveMethodLabel}<ChevronDown aria-hidden="true" className="h-4 w-4 shrink-0 text-muted-foreground group-hover:text-foreground" /></span></span>
                <span className="flex justify-between gap-6"><span className="text-muted-foreground">{L("madhhab")}</span><span>{calc.madhhabLabel}</span></span>
                <span className="flex justify-between gap-6"><span className="text-muted-foreground">{L("highLatitudeRule")}</span><span>{calc.highLatitudeRuleLabel}</span></span>
              </Link>
              <Link to="/" search={{ fasting: true }} resetScroll={false} aria-label={L("fastingTitle")} data-selector-name="today:fasting" className="group grid gap-2 rounded-xl p-2 hover:bg-muted">
                <span className={cn("flex justify-between gap-6", data.isImsakNext && "font-semibold text-primary")}><span className="text-muted-foreground">{L("imsak")}</span><span className="flex items-center gap-1"><Time>{data.imsakTime}</Time><ChevronDown aria-hidden="true" className="h-4 w-4 shrink-0 text-muted-foreground group-hover:text-foreground" /></span></span>
                <span className={cn("flex justify-between gap-6", data.isIftarNext && "font-semibold text-primary")}><span className="text-muted-foreground">{L("iftar")}</span><span className="pe-5"><Time>{data.iftarTime}</Time></span></span>
              </Link>
            </div>
          </div>

          <DayTimeline data={data} now={now} large />

          <ul className="grid grid-cols-6 overflow-hidden rounded-2xl border border-border">
            {data.todayTimings.map((t) => (
              <li key={t.id} className={cn("relative border-s border-border first:border-s-0", t.isNext && "bg-primary/10 text-primary")}>
                <button type="button" onClick={() => openPrayer(t.id)} data-selector-name={`today:prayer:${t.id}`} className="flex h-full w-full flex-col gap-1 px-5 py-4 pe-12 text-start hover:bg-muted/50">
                  <span className="text-base">{prayer(t.id)}</span>
                  <span><span dir="auto" className="inline-block font-mono text-3xl">{t.time}</span></span>
                  <span className="text-sm text-muted-foreground" data-selector-name={`today:timing-remaining:${t.id}`}>{formatTimingRemaining(now, t.timestamp, L)}</span>
                </button>
                <PrayerBell prayer={t.id} name={prayer(t.id)} alerts={alerts} className="absolute end-2 top-2" />
              </li>
            ))}
          </ul>
        </section>

        {data.statusMessage ? <p className="text-center text-sm text-muted-foreground">{data.statusMessage}</p> : null}
        {webVersion ? (
          <div data-selector-name="today:version" className="text-center text-xs text-muted-foreground" dir="ltr">{formatWebVersionLabel(L, webVersion)}</div>
        ) : null}
      </div>
    );
  }

  return (
    <div className="mx-auto flex w-full max-w-3xl flex-col gap-3">
      {locationRuntime.status === "choice-required" ? (
        <LocationRecovery error={locationRuntime.error} compact />
      ) : null}
      <div className="flex items-center justify-center gap-2">
        <p className="text-center text-sm font-medium text-primary" dir={data.isRtl ? "rtl" : "ltr"}>{L("basmala")}</p>
        <PageLog page="today" />
      </div>

      {webVersion ? (
        <div data-selector-name="today:version" className="text-center text-[0.6875rem] text-muted-foreground" dir="ltr">
          {formatWebVersionLabel(L, webVersion)}
        </div>
      ) : null}

      <PermissionWarning />
      {/* The name has the whole first row. Under it: the dates, and beside them the clock above its buttons, so the
          dates keep enough width on a phone. */}
      <Card className="flex flex-col gap-2">
        <LocationButton title={data.locationTitle} textClassName="font-semibold" />
        <div className="flex items-start justify-between gap-3">
          <div className="min-w-0 flex-1 ps-6 text-xs text-muted-foreground">
            <div>{data.gregorianDate}</div>
            <div>{data.hijriDate}</div>
            {locationRuntime.source ? (
              <div data-selector-name="today:location-source">
                {L("locationSource")}: {L(`locationSource_${locationRuntime.source}`)}
              </div>
            ) : null}
          </div>
          <div className="flex shrink-0 flex-col items-center gap-1">
            {currentTime ? (
              <div data-selector-name="today:current-time" className="rounded-md bg-secondary px-2 py-1 text-sm font-semibold text-secondary-foreground tabular-nums" dir="auto">
                {currentTime}
              </div>
            ) : null}
            <div className="flex items-center">
              <button
                onClick={() => { void refresh(); }}
                className="rounded-full p-2 text-muted-foreground hover:bg-muted"
                aria-label={L("refresh")}
                data-selector-name="today:refresh"
              >
                <RefreshCw className={cn("h-4 w-4", loading && "animate-spin")} />
              </button>
              <button
                onClick={() => { void sharePrayerTimes(); }}
                className="rounded-full p-2 text-muted-foreground hover:bg-muted"
                aria-label={L("sharePrayerTimes")}
                data-selector-name="today:share-prayer-times"
              >
                <Share2 className="h-4 w-4" />
              </button>
              <EditHomeButton />
            </div>
          </div>
        </div>
      </Card>
      {shareStatus ? (
        <p className="text-center text-xs text-primary" data-selector-name="today:share-status">{shareStatus}</p>
      ) : null}

      <Link to="/" search={{ calculation: true }} resetScroll={false} aria-label={L("calculationMethodTitle")} data-selector-name="today:calculation-summary" className="group block rounded-2xl hover:opacity-90">
      <Card className="grid gap-1 text-xs text-muted-foreground group-hover:bg-muted/40">
        <div className="flex justify-between gap-3">
          <span>{L("method")}</span>
          <span className="text-right text-card-foreground">
            {data.calculation.selectedMethod === "Auto"
              ? `${data.calculation.selectedMethodLabel} → ${data.calculation.effectiveMethodLabel}`
              : data.calculation.effectiveMethodLabel}
          </span>
        </div>
        <div className="flex justify-between gap-3">
          <span>{L("madhhab")}</span>
          <span className="text-right text-card-foreground">{data.calculation.madhhabLabel}</span>
        </div>
        <div className="flex justify-between gap-3">
          <span>{L("highLatitudeRule")}</span>
          <span className="text-right text-card-foreground">{data.calculation.highLatitudeRuleLabel}</span>
        </div>
        <span className="mt-1 flex items-center gap-1 text-primary">{L("changeCalculation")}<ChevronDown aria-hidden="true" className="h-3.5 w-3.5 -rotate-90 rtl:rotate-90" /></span>
      </Card>
      </Link>

      {/* Next prayer hero */}
      <Card className="overflow-hidden border-0 p-0 shadow-[var(--shadow-hero)]">
        <div className="p-5 text-primary-foreground" style={{ background: "var(--gradient-primary)" }}>
          <div className="text-xs uppercase tracking-widest opacity-80">{text("nextPrayer")} · {text(data.nextPrayerDayId)}</div>
          <div className="mt-1 flex items-end justify-between gap-3">
            <div className="text-3xl font-bold">{prayer(data.nextPrayerId)}</div>
            <div className="text-right">
              <div className="text-2xl font-semibold"><Time>{data.nextPrayerClock}</Time></div>
              {data.showNextPrayerBaseClock && (
                <div className="text-xs opacity-80 line-through"><Time>{data.nextPrayerBaseClock}</Time></div>
              )}
            </div>
          </div>
          <div className="mt-3 rounded-lg bg-black/15 px-3 py-2 text-center text-lg font-bold tabular-nums">
            <Time>{countdown}</Time>
          </div>
          <div className="mt-3" data-selector-name="today:prayer-progress">
            <div className="mb-1 flex items-center justify-between text-xs opacity-80">
              <span>{L("prayerProgress")}</span>
              <span dir="ltr">{Math.round(progress.percent)}%</span>
            </div>
            <div className="h-2 overflow-hidden rounded-full bg-black/15" aria-label={L("prayerProgress")}>
              <div className="h-full rounded-full bg-white/80 transition-[width] duration-500" style={{ width: `${progress.percent}%` }} />
            </div>
          </div>
        </div>
      </Card>

      {/* Timings */}
      <Card className="border-primary/20 bg-card/95">
        <CardTitle className="mb-2">{L("today")}</CardTitle>
        <ul className="divide-y divide-border">
          {data.todayTimings.map((t) => (
            <li key={t.id} className={cn("flex items-center gap-2 py-1.5", t.isNext && "font-semibold text-primary")}>
              <button type="button" onClick={() => openPrayer(t.id)} data-selector-name={`today:prayer:${t.id}`} className="-ms-2 flex min-w-0 flex-1 items-center justify-between gap-4 rounded-xl px-2 py-1 text-start hover:bg-muted/50">
                <span className="flex items-center gap-2">
                  <span className={cn("h-2 w-2 rounded-full", t.isNext ? "bg-primary" : "bg-accent")} />
                  {prayer(t.id)}
                </span>
                <span className="text-end">
                  <Time>{t.time}</Time>
                  <span className="mt-0.5 block text-xs font-normal text-muted-foreground" data-selector-name={`today:timing-remaining:${t.id}`}>
                    {formatTimingRemaining(now, t.timestamp, L)}
                  </span>
                </span>
              </button>
              {alerts.hasBell(t.id) ? <PrayerBell prayer={t.id} name={prayer(t.id)} alerts={alerts} /> : <span className="w-10 shrink-0" aria-hidden="true" />}
            </li>
          ))}
        </ul>
      </Card>

      {/* Imsak / Iftar */}
      <Link to="/" search={{ fasting: true }} resetScroll={false} aria-label={L("fastingTitle")} data-selector-name="today:fasting" className="grid grid-cols-2 gap-3 rounded-2xl">
        <Card className={cn("bg-secondary/70 hover:brightness-95", data.isImsakNext && "ring-2 ring-primary")}>
          <CardTitle>{L("imsak")}</CardTitle>
          <div className="mt-1 text-xl font-semibold"><Time>{data.imsakTime}</Time></div>
        </Card>
        <Card className={cn("bg-accent/70 text-accent-foreground hover:brightness-95", data.isIftarNext && "ring-2 ring-primary")}>
          <CardTitle>{L("iftar")}</CardTitle>
          <div className="mt-1 text-xl font-semibold"><Time>{data.iftarTime}</Time></div>
        </Card>
      </Link>

      {data.statusMessage ? (
        <p className="text-center text-xs text-muted-foreground">{data.statusMessage}</p>
      ) : null}
    </div>
  );
}

function formatCurrentTime(now: Date, sample: string | undefined, timeZone: string | null | undefined, [am, pm]: [string, string]) {
  if (!sample) {
    return "";
  }

  // Core writes the 12-hour clock with a marker after the digits ("4:27 PM", "4:27 م"); the 24-hour one ends in a digit.
  const useTwelveHourClock = !/d$/.test(sample.trim());
  // The clock ticks in the LOCATION's zone (from Core), never the device's.
  const options: Intl.DateTimeFormatOptions = { hour: "numeric", minute: "numeric", second: "numeric", hourCycle: "h23" };
  let parts: Intl.DateTimeFormatPart[];
  try {
    parts = new Intl.DateTimeFormat("en-US", timeZone ? { ...options, timeZone } : options).formatToParts(now);
  } catch {
    parts = new Intl.DateTimeFormat("en-US", options).formatToParts(now); // zone id unknown to this browser
  }
  const value = (type: string) => Number(parts.find((part) => part.type === type)?.value ?? 0);
  const hour = value("hour") % 24;
  const two = (number: number) => String(number).padStart(2, "0");
  const tail = `${two(value("minute"))}:${two(value("second"))}`;
  // Same markers as every other time in the app (clockAm/clockPm), not the device language's.
  return useTwelveHourClock ? `${hour % 12 || 12}:${tail} ${hour < 12 ? am : pm}` : `${two(hour)}:${tail}`;
}

function msUntilMidnight(timeZone?: string | null): number {
  const now = new Date();
  try {
    const parts = new Intl.DateTimeFormat("en-US", { timeZone: timeZone ?? undefined, hour: "numeric", minute: "numeric", second: "numeric", hourCycle: "h23" }).formatToParts(now);
    const value = (type: string) => Number(parts.find((part) => part.type === type)?.value ?? 0);
    const elapsed = (value("hour") * 3600 + value("minute") * 60 + value("second")) * 1000 + now.getMilliseconds();
    return Math.max(1000, 86_400_000 - elapsed);
  } catch {
    const midnight = new Date(now);
    midnight.setHours(24, 0, 0, 0);
    return midnight.getTime() - now.getTime();
  }
}

function LocationRecovery({ error, compact = false }: { error?: string; compact?: boolean }) {
  const L = useAppLabels();
  const runtime = useAppStore((state) => state.locationRuntime);
  const busy = runtime.status === "refreshing";
  return (
    <div role="alert" data-selector-name="today:location-choice" className={cn("mx-auto w-full max-w-md rounded-xl border border-primary/30 bg-card p-4 text-center", !compact && "mt-10")}>
      <h1 className="font-semibold text-card-foreground">{L("chooseLocationSource")}</h1>
      <p className="mt-1 text-sm text-muted-foreground">{error || L("locationPermissionNeeded")}</p>
      <div className="mt-3 grid grid-cols-2 gap-2">
        <button type="button" disabled={busy} onClick={() => { void refreshAppLocation("gps"); }} data-selector-name="today:use-gps" className="rounded-md bg-primary px-3 py-2 text-sm font-medium text-primary-foreground disabled:opacity-60">
          {L("useGpsNow")}
        </button>
        <button type="button" disabled={busy} onClick={() => { void refreshAppLocation("ip"); }} data-selector-name="today:use-ip" className="rounded-md border border-border bg-background px-3 py-2 text-sm font-medium disabled:opacity-60">
          {L("useIpLocation")}
        </button>
      </div>
      <Link to="/" search={{ location: true }} resetScroll={false} className="mt-3 inline-block text-sm text-primary underline" data-selector-name="today:manual-location">
        {L("enterLocationManually")}
      </Link>
    </div>
  );
}

function buildPrayerTimesShareText(
  data: {
    locationTitle: string;
    gregorianDate: string;
    hijriDate: string;
    todayTimings: { id: string; time: string }[];
  },
  prayer: (id: string) => string,
): string {
  const lines = [
    data.locationTitle,
    data.gregorianDate,
    data.hijriDate,
    "",
    ...data.todayTimings.map((timing) => `${prayer(timing.id)}: ${timing.time}`),
  ];
  return lines.filter((line, index) => line || index === 3).join("\n");
}

function SkeletonToday() {
  return (
    <div className="space-y-3">
      {Array.from({ length: 4 }).map((_, i) => (
        <div key={i} className="h-24 animate-pulse rounded-xl bg-muted" />
      ))}
    </div>
  );
}
