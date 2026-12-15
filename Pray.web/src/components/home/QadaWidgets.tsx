import { useEffect, useRef, useState } from "react";
import { AppLink } from "@/components/AppLink";
import { Check, Plus, Undo2 } from "lucide-react";
import { useQada, type QadaCounts, type QadaLastAction, type QadaPrayerId, type QadaSnapshot } from "@/domains/qada/qadaClient";
import { Num, fill } from "@/domains/qada/qadaText";
import { useAppLabels } from "@/hooks/useAppLabels";
import { cn } from "@/lib/utils";
import { WidgetFrame, type WidgetProps } from "./HomeWidgets";
import { useWidgetExample } from "./widgetExample";
import { useShow } from "./widgetLook";

/**
 * The qada tracker's cards as Home widgets. They read the same Core snapshot as /qada, so quiet mode hides owed
 * numbers here too, and taps go through the same `qada.pray` (with Undo) as the tracker.
 */

type L = ReturnType<typeof useAppLabels>;
const UNDO_MS = 5000;

const prayerName = (t: L, id: string) => t(id);

/** Sample numbers for library examples when the tracker is still empty (never saved, never sent anywhere). */
const SAMPLE_PRAYERS: QadaSnapshot["prayers"] = (["fajr", "dhuhr", "asr", "maghrib", "isha"] as QadaPrayerId[]).map((id, index) => ({
  id, owed: 1460, remaining: 1460 - (412 + index * 9), prayed: 412 + index * 9, extra: 0, prayedToday: index < 2 ? 1 : 0,
}));
const SAMPLE: QadaSnapshot = {
  hasData: true,
  prayers: SAMPLE_PRAYERS,
  preferences: { preset: "none", includeWitr: false, quietMode: false, showAsDays: false },
  totals: { owed: 7300, remaining: 7300 - 2150, extra: 0, prayed: 2150, remainingDays: 1048, prayedToday: 2, prayedThisWeek: 23 },
  todayPlan: { mode: "eachFard", rest: false, expired: false, finished: false, daysLeft: null, total: 5, counts: { fajr: 1, dhuhr: 1, asr: 1, maghrib: 1, isha: 1 }, done: 2, complete: false },
  activity: { from: "2026-06-08", counts: Array.from({ length: 182 }, (_, day) => ((day * 7919) % 11) % 6) },
} as unknown as QadaSnapshot;

/** The tracker's data, or the sample in a library example while the tracker is empty. */
export function useQadaWidgetData() {
  const qada = useQada();
  const example = useWidgetExample();
  return example && qada.data && !qada.data.hasData ? { ...qada, data: SAMPLE } : qada;
}

function QadaSkeleton({ label }: { label: string }) {
  return <WidgetFrame label={label}><div className="h-full w-full animate-pulse rounded-2xl bg-muted" /></WidgetFrame>;
}

/** Shown instead of a widget's content before anything is recorded: one tap to the tracker. */
function QadaEmpty({ t, label }: { t: L; label: string }) {
  return (
    <WidgetFrame label={label} className="p-0">
      <AppLink to="/qada" className="flex h-full w-full flex-col justify-between gap-1 rounded-3xl p-4">
        <span className="truncate text-xs text-muted-foreground">{label}</span>
        <span className="text-sm text-muted-foreground">{t("qadaWidgetEmpty")}</span>
      </AppLink>
    </WidgetFrame>
  );
}

function Header({ label, children }: { label: string; children?: React.ReactNode }) {
  return (
    <div className="flex items-center justify-between gap-2 text-xs text-muted-foreground">
      <AppLink to="/qada" className="min-w-0 truncate hover:text-foreground">{label}</AppLink>
      {children ? <span className="shrink-0 whitespace-nowrap">{children}</span> : null}
    </div>
  );
}

// ---------- Record taps ----------

/** +1 per prayer and a full day, with Undo for the burst just tapped (same rules as the tracker's toast). */
export function QadaTapWidget({ width, height }: WidgetProps) {
  const t = useAppLabels();
  const qada = useQadaWidgetData();
  const { data } = qada;
  const [undo, setUndo] = useState<QadaLastAction | null>(null);
  const chain = useRef(Promise.resolve());
  useEffect(() => {
    if (!undo) return;
    const timer = window.setTimeout(() => setUndo(null), UNDO_MS);
    return () => window.clearTimeout(timer);
  }, [undo]);
  const show = useShow();
  const label = t("homeWidget_qadaTap");
  if (!data) return <QadaSkeleton label={label} />;
  if (!data.hasData) return <QadaEmpty t={t} label={label} />;

  const offer = (snapshot: QadaSnapshot | null) => {
    const action = snapshot?.lastAction;
    if (!action) return;
    setUndo((current) => {
      if (current && "entryId" in current && "entryId" in action && current.entryId === action.entryId) {
        const counts: QadaCounts = { ...current.counts };
        for (const [id, value] of Object.entries(action.counts) as [QadaPrayerId, number][]) counts[id] = (counts[id] ?? 0) + value;
        return { entryId: action.entryId, counts };
      }
      return action;
    });
  };
  // One call at a time, in tap order, so fast taps are never lost or reordered.
  const queue = (work: () => Promise<QadaSnapshot | null>) => {
    chain.current = chain.current.then(async () => offer(await work())).catch(() => undefined);
  };
  const plan = data.todayPlan && !data.todayPlan.rest ? data.todayPlan : null;
  const roomy = height > 1 || width > 2;
  const counts = roomy && show("counts");
  const fullDay = roomy && show("fullDay");
  return (
    <WidgetFrame label={label} className="gap-2 p-3">
      {show("header") || undo ? <Header label={show("header") ? label : ""}>
        {undo ? (
          <button
            type="button"
            data-selector-name="home:qada-undo"
            onClick={() => { const action = undo; setUndo(null); queue(() => qada.undo(action)); }}
            className="inline-flex items-center gap-1 rounded-full px-2 py-0.5 font-semibold text-primary hover:bg-primary/10"
          >
            <Undo2 className="h-3.5 w-3.5" />{t("qadaUndo")}
          </button>
        ) : (
          <span>{fill(t("qadaPrayedTodayCount"), { n: data.totals.prayedToday })}</span>
        )}
      </Header> : null}
      <div className={cn("grid min-h-0 flex-1 gap-1.5", width >= 3 ? "grid-flow-col auto-cols-fr" : "grid-cols-3")}>
        {data.prayers.map((prayer) => {
          const planned = plan?.counts[prayer.id];
          const done = planned !== undefined && planned > 0 && prayer.prayedToday >= planned;
          return (
            <button
              key={prayer.id}
              type="button"
              data-selector-name={`home:qada-pray:${prayer.id}`}
              onClick={() => queue(() => qada.pray({ [prayer.id]: 1 }))}
              className={cn(
                "flex min-w-0 flex-col items-center justify-center gap-0.5 rounded-xl border border-border px-1 py-1 text-xs font-semibold hover:bg-muted/60 active:scale-95",
                done && "border-primary/50 text-primary",
              )}
            >
              <span className="flex max-w-full items-center gap-0.5 truncate"><Plus className="h-3 w-3 shrink-0" />{prayerName(t, prayer.id)}</span>
              {counts ? <Num value={planned ? `${prayer.prayedToday}/${planned}` : prayer.prayedToday} className="font-normal text-muted-foreground" /> : null}
            </button>
          );
        })}
        {fullDay ? (
          <button
            type="button"
            data-selector-name="home:qada-full-day"
            onClick={() => queue(() => qada.prayFullDay(1))}
            className="flex min-w-0 flex-col items-center justify-center gap-0.5 rounded-xl bg-primary px-1 py-1 text-xs font-semibold text-primary-foreground active:scale-95"
          >
            <Check className="h-3.5 w-3.5" />
            <span className="max-w-full truncate">{t("qadaFullDay")}</span>
          </button>
        ) : null}
      </div>
    </WidgetFrame>
  );
}

// ---------- Remaining ----------

/** The tracker's summary: remaining (or, in quiet mode or with nothing owed, what was made up). */
export function QadaRemainingWidget({ width }: WidgetProps) {
  const t = useAppLabels();
  const show = useShow();
  const { data } = useQadaWidgetData();
  const label = t("homeWidget_qadaRemaining");
  if (!data) return <QadaSkeleton label={label} />;
  if (!data.hasData) return <QadaEmpty t={t} label={label} />;
  const { totals, preferences } = data;
  const quiet = preferences.quietMode;
  const finished = !quiet && (totals.owed ?? 0) > 0 && totals.remaining === 0;
  const showPrayed = quiet || (totals.owed ?? 0) === 0;
  return (
    <WidgetFrame label={label} className="p-0">
      <AppLink to="/qada" data-selector-name="home:qada-remaining" className="flex h-full w-full flex-col justify-between gap-1 rounded-3xl p-4">
        {show("label") ? <span className="truncate text-xs text-muted-foreground">{label}</span> : <span />}
        {finished ? (
          <span className="text-base font-semibold text-primary">{t("qadaWidgetFinished")}</span>
        ) : (
          <span className="line-clamp-2 text-lg font-bold leading-tight @[200px]:text-2xl @[300px]:text-3xl">
            {showPrayed
              ? fill(t("qadaPrayedTotal"), { n: totals.prayed })
              : preferences.showAsDays
                ? fill(t("qadaRemainingDays"), { n: totals.remainingDays ?? 0 })
                : fill(t("qadaRemainingPrayers"), { n: totals.remaining ?? 0 })}
          </span>
        )}
        {show("summary") ? <span className="truncate text-xs text-muted-foreground">
          {width > 1 && !showPrayed ? <>{fill(t("qadaPrayedTotal"), { n: totals.prayed })} · </> : null}
          {fill(t("qadaPrayedThisWeek"), { n: totals.prayedThisWeek })}
        </span> : <span />}
      </AppLink>
    </WidgetFrame>
  );
}

// ---------- By prayer ----------

/** Made up / estimated per prayer with a bar (only what was made up in quiet mode). */
export function QadaByPrayerWidget(_: WidgetProps) {
  const t = useAppLabels();
  const show = useShow();
  const { data } = useQadaWidgetData();
  const label = t("homeWidget_qadaByPrayer");
  if (!data) return <QadaSkeleton label={label} />;
  if (!data.hasData) return <QadaEmpty t={t} label={label} />;
  const quiet = data.preferences.quietMode;
  return (
    <WidgetFrame label={label} className="gap-2 p-3">
      {show("label") ? <Header label={label} /> : null}
      <ul className="flex min-h-0 flex-1 flex-col justify-around gap-1">
        {data.prayers.map((prayer) => {
          const owed = prayer.owed ?? 0;
          const share = owed > 0 ? Math.min(prayer.prayed, owed) / owed : prayer.prayed > 0 ? 1 : 0;
          return (
            <li key={prayer.id} className="flex flex-col gap-0.5">
              <div className="flex items-center justify-between gap-2 text-xs">
                <span className="truncate font-medium">{prayerName(t, prayer.id)}</span>
                <Num value={quiet ? prayer.prayed : `${prayer.prayed} / ${owed}`} className="text-muted-foreground" />
              </div>
              {!quiet && show("bars") ? (
                <span className="h-1 overflow-hidden rounded-full bg-muted">
                  <span className="block h-full rounded-full bg-primary" style={{ width: `${share * 100}%` }} />
                </span>
              ) : null}
            </li>
          );
        })}
      </ul>
    </WidgetFrame>
  );
}

// ---------- Today's plan ----------

/** Today's suggestion per prayer: done / planned, ✓ when done. Never a shortfall. */
export function QadaPlanWidget(_: WidgetProps) {
  const t = useAppLabels();
  const show = useShow();
  const { data } = useQadaWidgetData();
  const label = t("homeWidget_qadaPlan");
  if (!data) return <QadaSkeleton label={label} />;
  if (!data.hasData) return <QadaEmpty t={t} label={label} />;
  const plan = data.todayPlan;
  const entries = plan ? (Object.entries(plan.counts) as [QadaPrayerId, number][]).filter(([, count]) => count > 0) : [];
  const prayed = new Map(data.prayers.map((prayer) => [prayer.id, prayer.prayedToday]));
  return (
    <WidgetFrame label={label} className="gap-2 p-3">
      <Header label={show("label") ? label : ""}>
        {plan && plan.total > 0 && !plan.rest && show("total") ? <Num value={plan.complete ? `${plan.total} ✓` : `${plan.done} / ${plan.total}`} className={cn("font-semibold", plan.complete && "text-primary")} /> : null}
      </Header>
      {!plan || plan.mode === "none" ? (
        <AppLink to="/qada" className="text-sm text-muted-foreground hover:text-foreground">{t("qadaWidgetNoPlan")}</AppLink>
      ) : plan.finished ? (
        <span className="text-sm font-semibold text-primary">{t("qadaWidgetFinished")}</span>
      ) : plan.rest || plan.expired ? (
        <span className="text-sm text-muted-foreground">{t(plan.rest ? "qadaRestDay" : "qadaPlanExpired")}</span>
      ) : (
        <ul className="flex min-h-0 flex-1 flex-col justify-around gap-1 text-sm">
          {entries.map(([id, count]) => {
            const done = (prayed.get(id) ?? 0) >= count;
            return (
              <li key={id} className="flex items-center justify-between gap-2">
                <span className="truncate">{prayerName(t, id)}</span>
                <Num value={done ? `${count} ✓` : `${Math.min(prayed.get(id) ?? 0, count)} / ${count}`} className={cn("text-xs", done ? "font-semibold text-primary" : "text-muted-foreground")} />
              </li>
            );
          })}
        </ul>
      )}
    </WidgetFrame>
  );
}

// ---------- Activity ----------

/** The tracker's heatmap: the most recent weeks that fit (13 at two columns wide, 26 from three). */
export function QadaActivityWidget({ width }: WidgetProps) {
  const t = useAppLabels();
  const show = useShow();
  const { data } = useQadaWidgetData();
  const label = t("homeWidget_qadaActivity");
  if (!data) return <QadaSkeleton label={label} />;
  const activity = data.activity;
  if (!data.hasData || !activity) return <QadaEmpty t={t} label={label} />;
  const weeksShown = width >= 3 ? 26 : 13;
  const start = new Date(`${activity.from}T00:00:00Z`);
  const lead = (start.getUTCDay() + 6) % 7;
  const cells: (number | null)[] = [...Array.from({ length: lead }, () => null), ...activity.counts];
  const tail = cells.slice(Math.max(0, Math.ceil(cells.length / 7) - weeksShown) * 7); // whole weeks, Monday first
  const weeks = Math.ceil(tail.length / 7);
  const max = Math.max(...activity.counts, 0);
  const level = (count: number) => (count <= 0 || max <= 0 ? 0 : Math.min(4, Math.ceil((count / max) * 4)));
  const shade = ["bg-muted", "bg-primary/25", "bg-primary/45", "bg-primary/70", "bg-primary"];
  return (
    <WidgetFrame label={label} className="gap-2 p-3">
      {show("label") || show("week") ? <Header label={show("label") ? label : ""}>
        {show("week") ? <span>{fill(t("qadaPrayedThisWeek"), { n: data.totals.prayedThisWeek })}</span> : null}
      </Header> : null}
      <div
        className="grid min-h-0 flex-1 grid-flow-col gap-[2px]"
        style={{ gridTemplateColumns: `repeat(${weeks}, minmax(0, 1fr))`, gridTemplateRows: "repeat(7, minmax(0, 1fr))" }}
        role="img"
        aria-label={label}
      >
        {tail.map((count, index) => (
          <div key={index} className={cn("rounded-[2px]", count === null ? "bg-transparent" : shade[level(count)])} />
        ))}
      </div>
    </WidgetFrame>
  );
}
