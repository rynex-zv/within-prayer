import { createFileRoute, Link } from "@tanstack/react-router";
import { Fragment, useEffect, useRef, useState, type ReactNode } from "react";
import { Check, History, Pencil, Plus, RotateCcw, Trash2, Undo2 } from "lucide-react";
import { Card, CardTitle } from "@/components/Card";
import { Field } from "@/components/Field";
import { Picker } from "@/components/Picker";
import { SegmentedControl } from "@/components/SegmentedControl";
import { Toggle } from "@/components/Toggle";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { cn } from "@/lib/utils";
import {
  useQada,
  type QadaBackupSummary,
  type QadaCounts,
  type QadaHistoryRow,
  type QadaLastAction,
  type QadaOverlap,
  type QadaPlan,
  type QadaPlanMode,
  type QadaPrayer,
  type QadaPrayerId,
  type QadaReminderAnchor,
  type QadaReminderItem,
  type QadaPreview,
  type QadaSegment,
  type QadaSegmentInput,
  type QadaSnapshot,
} from "@/domains/qada/qadaClient";
import { Num, fill } from "@/domains/qada/qadaText";
import { nativeBackendReady, platformIntents } from "@/client/applicationClient";

export const Route = createFileRoute("/qada")({
  head: () => ({ meta: [] }),
  component: QadaPage,
});

type T = (key: string) => string;
type Qada = ReturnType<typeof useQada>;

const ALL_PRAYERS: QadaPrayerId[] = ["fajr", "dhuhr", "asr", "maghrib", "isha", "witr"];
const FREQUENCIES = [
  { id: "always", percent: 100 },
  { id: "usually", percent: 75 },
  { id: "sometimes", percent: 50 },
  { id: "rarely", percent: 25 },
  { id: "never", percent: 0 },
] as const;
const UNDO_MS = 6000;


/**
 * One-shot actions (add, save, remove, revert) run once at a time: clicks while one is saving are ignored, so a
 * double or repeated click can never add the same thing twice.
 */
function useSingleFlight() {
  const busy = useRef(false);
  const [pending, setPending] = useState(false);
  const run = async <R,>(work: () => Promise<R>): Promise<R | undefined> => {
    if (busy.current) return undefined;
    busy.current = true;
    setPending(true);
    try {
      return await work();
    } finally {
      busy.current = false;
      setPending(false);
    }
  };
  return { pending, run };
}

function prayerLabel(t: T, id: string) {
  return t(id);
}

function countsLine(t: T, counts: QadaCounts | null | undefined, signed = false) {
  const entries = ALL_PRAYERS.filter((id) => counts?.[id]);
  if (!entries.length) return null;
  return entries.map((id, index) => {
    const value = counts![id]!;
    return (
      <span key={id} className="inline-flex items-center gap-1">
        {index > 0 ? <span className="text-muted-foreground/60">·</span> : null}
        <span>{prayerLabel(t, id)}</span>
        <Num value={signed && value > 0 ? `+${value}` : value} className="font-semibold" />
      </span>
    );
  });
}

function QadaPage() {
  usePageLog("qada");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const qada = useQada();
  const { data } = qada;
  const [undo, setUndo] = useState<{ action: QadaLastAction; message: string } | null>(null);
  // Fast repeated clicks reach the handler before React hides the toast: each action is undone at most once.
  const usedUndo = useRef(new WeakSet<QadaLastAction>());
  const [addMode, setAddMode] = useState<AddMode | null>(null);
  const [editing, setEditing] = useState<QadaSegment | null>(null);
  const addRef = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (!undo) return;
    const timer = window.setTimeout(() => setUndo(null), UNDO_MS);
    return () => window.clearTimeout(timer);
  }, [undo]);

  const offerUndo = (snapshot: QadaSnapshot | null, message: string) => {
    const action = snapshot?.lastAction;
    if (!action) return;
    setUndo((current) => {
      // Taps are sent in batches; while the toast is up, a new batch on the same day's entry joins it, so Undo
      // takes back the whole burst the person just tapped, not only the last batch.
      if (current && "entryId" in action && "entryId" in current.action
        && current.action.entryId === action.entryId && !usedUndo.current.has(current.action)) {
        const counts: QadaCounts = { ...current.action.counts };
        for (const [id, value] of Object.entries(action.counts) as [QadaPrayerId, number][]) counts[id] = (counts[id] ?? 0) + value;
        const text = ALL_PRAYERS.filter((id) => counts[id]).map((id) => `${prayerLabel(t, id)} +${counts[id]}`).join(" · ");
        return { action: { entryId: action.entryId, counts }, message: text };
      }
      return { action, message };
    });
  };

  const openAdd = (mode: AddMode, segment: QadaSegment | null = null) => {
    setEditing(segment);
    setAddMode(mode);
    window.setTimeout(() => addRef.current?.scrollIntoView({ behavior: "smooth", block: "start" }), 50);
  };

  if (!data) return <div className="h-80 animate-pulse rounded-xl bg-muted" />;

  return (
    <div className="flex flex-col gap-3" data-selector-name="qada:page" dir={direction}>
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h1 className="text-xl font-bold" data-selector-name="qada:title">{t("qadaTitle")}</h1>
          <p className="mt-1 text-sm text-muted-foreground">{t("qadaEstimateNote")}</p>
        </div>
        <PageLog page="qada" />
      </div>

      {qada.error ? (
        <div className="rounded-lg border border-border bg-card p-3 text-sm text-muted-foreground" data-selector-name="qada:error" role="status">
          {qada.error}
        </div>
      ) : null}

      <div className="grid gap-3 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] lg:items-start lg:gap-4">
        <div className="flex min-w-0 flex-col gap-3">
          {data.hasData ? (
            <>
              <SummaryCard t={t} data={data} />
              <TodayCard t={t} data={data} qada={qada} onUndoable={offerUndo} />
              <BucketsCard t={t} data={data} qada={qada} onUndoable={offerUndo} />
              <ActivityCard t={t} data={data} />
            </>
          ) : (
            <EmptyCard t={t} onPick={(mode) => openAdd(mode)} />
          )}
        </div>
        <div className="flex min-w-0 flex-col gap-3">
          <div ref={addRef} className="scroll-mt-4">
            <AddCard
              t={t}
              data={data}
              qada={qada}
              mode={addMode}
              editing={editing}
              onMode={(mode) => { setEditing(null); setAddMode(mode); }}
              onDone={(snapshot, message) => { setEditing(null); offerUndo(snapshot, message); }}
            />
          </div>
          {data.segments.length ? <PeriodsCard t={t} data={data} qada={qada} onEdit={(segment) => openAdd(segment.method === "full" ? "period" : "estimate", segment)} /> : null}
          {data.hasData && data.plan ? <PlanCard t={t} data={data} qada={qada} /> : null}
          {data.hasData ? <RemindersCard t={t} data={data} qada={qada} /> : null}
          <PreferencesCard t={t} data={data} qada={qada} />
          <BackupCard t={t} data={data} qada={qada} />
          {data.hasData ? <HistoryCard t={t} data={data} qada={qada} onUndoable={offerUndo} /> : null}
        </div>
      </div>

      {undo ? (
        <div
          className="safe-bottom fixed inset-x-0 bottom-20 z-40 flex justify-center px-4 md:bottom-6"
          data-selector-name="qada:undo-toast"
          role="status"
        >
          <div className="flex w-full max-w-md items-center justify-between gap-3 rounded-xl border border-border bg-card px-4 py-3 text-sm shadow-lg">
            <span className="min-w-0 truncate">{undo.message}</span>
            <button
              type="button"
              className="inline-flex shrink-0 items-center gap-1.5 rounded-full px-3 py-1 font-semibold text-primary hover:bg-primary/10"
              data-selector-name="qada:undo"
              onClick={async () => {
                const action = undo.action;
                if (usedUndo.current.has(action)) return;
                usedUndo.current.add(action);
                setUndo(null);
                await qada.undo(action);
              }}
            >
              <Undo2 className="h-4 w-4" />
              {t("qadaUndo")}
            </button>
          </div>
        </div>
      ) : null}
    </div>
  );
}

function EmptyCard({ t, onPick }: { t: T; onPick: (mode: AddMode) => void }) {
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:empty">
      <div>
        <div className="text-base font-semibold">{t("qadaEmptyTitle")}</div>
        <p className="mt-1 text-sm text-muted-foreground">{t("qadaEmptyBody")}</p>
      </div>
      <div className="grid gap-2 sm:grid-cols-2">
        {ADD_MODES.filter((mode) => mode !== "margin").map((mode) => (
          <button
            key={mode}
            type="button"
            onClick={() => onPick(mode)}
            data-selector-name={`qada:empty-${mode}`}
            className="flex flex-col items-start gap-0.5 rounded-xl border border-border bg-card px-4 py-3 text-start hover:bg-muted/60"
          >
            <span className="text-sm font-semibold">{t(`qadaMode_${mode}`)}</span>
            <span className="text-xs text-muted-foreground">{t(`qadaModeSub_${mode}`)}</span>
          </button>
        ))}
      </div>
    </Card>
  );
}

/** "At your recent pace, you could finish around March – May 2027." Month and year only: it is an estimate. */
function ForecastLine({ t, forecast }: { t: T; forecast: NonNullable<QadaSnapshot["forecast"]> }) {
  const language = useAppStore((state) => state.language);
  const month = (day: string) => new Intl.DateTimeFormat(`${language}-u-nu-latn`, { month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(`${day}T00:00:00Z`));
  const from = month(forecast.from);
  const to = month(forecast.to);
  // Month names follow the page language, so the range keeps its own direction (not the LTR number isolate).
  const [before, after = ""] = t("qadaForecast").split("{range}");
  return (
    <div className="text-sm text-muted-foreground" data-selector-name="qada:forecast">
      {before}<bdi className="font-medium text-foreground">{from === to ? from : `${from} – ${to}`}</bdi>{after}
    </div>
  );
}

/**
 * Six months of made-up prayers, one cell per day (weeks as columns, Monday on top). A single soft hue that
 * deepens with the count; empty days stay neutral, never red.
 */
function ActivityCard({ t, data }: { t: T; data: QadaSnapshot }) {
  const language = useAppStore((state) => state.language);
  const activity = data.activity;
  if (!activity) return null;
  const start = new Date(`${activity.from}T00:00:00Z`);
  // Pad to Monday so each column is one week.
  const lead = (start.getUTCDay() + 6) % 7;
  const cells: ({ day: string; count: number } | null)[] = [
    ...Array.from({ length: lead }, () => null),
    ...activity.counts.map((count, index) => {
      const date = new Date(start);
      date.setUTCDate(start.getUTCDate() + index);
      return { day: date.toISOString().slice(0, 10), count };
    }),
  ];
  const weeks = Math.ceil(cells.length / 7);
  const max = Math.max(...activity.counts, 0);
  const level = (count: number) => (count <= 0 || max <= 0 ? 0 : Math.min(4, Math.ceil((count / max) * 4)));
  const shade = ["bg-muted", "bg-primary/25", "bg-primary/45", "bg-primary/70", "bg-primary"];
  const format = new Intl.DateTimeFormat(`${language}-u-nu-latn`, { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });
  const label = (cell: { day: string; count: number }) => t("qadaActivityDay")
    .replace("{date}", format.format(new Date(`${cell.day}T00:00:00Z`))).replace("{n}", String(cell.count));
  const total = activity.counts.reduce((sum, count) => sum + count, 0);
  const days = activity.counts.filter((count) => count > 0).length;
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:activity">
      <CardTitle>{t("qadaActivity")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("qadaActivityNote")}</p>
      <div
        className="grid grid-flow-col gap-[2px]"
        style={{ gridTemplateColumns: `repeat(${weeks}, minmax(0, 1fr))`, gridTemplateRows: "repeat(7, auto)" }}
        role="img"
        aria-label={t("qadaActivitySummary").replace("{n}", String(total)).replace("{days}", String(days))}
        data-selector-name="qada:activity-grid"
      >
        {cells.map((cell, index) => (
          <div
            key={cell?.day ?? `pad-${index}`}
            title={cell ? label(cell) : undefined}
            className={cn("aspect-square rounded-[2px]", cell ? shade[level(cell.count)] : "bg-transparent")}
          />
        ))}
      </div>
      <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-muted-foreground">
        <span>{fill(t("qadaActivitySummary"), { n: total, days })}</span>
        <span className="flex items-center gap-1">
          {t("qadaActivityLess")}
          {shade.map((tone) => <span key={tone} className={cn("inline-block h-2.5 w-2.5 rounded-[2px]", tone)} />)}
          {t("qadaActivityMore")}
        </span>
      </div>
    </Card>
  );
}

/** A gentle marker for two weeks after it is reached. No badge, no streak, nothing about what is owed. */
function MilestoneLine({ t, milestone }: { t: T; milestone: NonNullable<QadaSnapshot["milestone"]> }) {
  const text = milestone.years === 1 ? t("qadaMilestoneYear")
    : milestone.years > 1 ? fill(t("qadaMilestoneYears"), { n: milestone.years })
    : milestone.days === 1 ? t("qadaMilestoneFirstDay")
    : fill(t("qadaMilestoneDays"), { n: milestone.days });
  return <div className="rounded-lg bg-primary/10 px-3 py-2 text-sm text-primary" data-selector-name="qada:milestone">{text}</div>;
}

function SummaryCard({ t, data }: { t: T; data: QadaSnapshot }) {
  const { totals, preferences } = data;
  const quiet = preferences.quietMode;
  const finished = !quiet && (totals.owed ?? 0) > 0 && totals.remaining === 0;
  // Nothing owed (e.g. every estimate was removed or undone): "0 days left" would be misleading, so show what was done.
  const nothingOwed = !quiet && (totals.owed ?? 0) === 0;
  return (
    <Card className="flex flex-col gap-2" data-selector-name="qada:summary">
      {quiet || nothingOwed ? (
        <>
          <div className="text-3xl font-bold">{fill(t("qadaPrayedTotal"), { n: totals.prayed })}</div>
          <div className="text-sm text-muted-foreground">{fill(t("qadaPrayedThisWeek"), { n: totals.prayedThisWeek })}</div>
        </>
      ) : finished ? (
        <div className="text-base font-semibold text-primary" data-selector-name="qada:finished">{t("qadaFinished")}</div>
      ) : (
        <>
          <div className="text-3xl font-bold" data-selector-name="qada:remaining">
            {preferences.showAsDays
              ? fill(t("qadaRemainingDays"), { n: totals.remainingDays ?? 0 })
              : fill(t("qadaRemainingPrayers"), { n: totals.remaining ?? 0 })}
          </div>
          <div className="flex flex-wrap gap-x-4 gap-y-1 text-sm text-muted-foreground">
            <span>{fill(t("qadaPrayedTotal"), { n: totals.prayed })}</span>
            <span>{fill(t("qadaPrayedThisWeek"), { n: totals.prayedThisWeek })}</span>
          </div>
        </>
      )}
      {!quiet && !finished && data.forecast ? <ForecastLine t={t} forecast={data.forecast} /> : null}
      {data.milestone?.recent ? <MilestoneLine t={t} milestone={data.milestone} /> : null}
      {!quiet && !nothingOwed && (totals.extra ?? 0) > 0 ? (
        <div className="text-sm text-muted-foreground" data-selector-name="qada:extra">{fill(t("qadaExtra"), { n: totals.extra })}</div>
      ) : null}
    </Card>
  );
}

/**
 * Every tap counts. Taps made while a save is running are collected and sent together as soon as it finishes,
 * so fast or repeated taps are never dropped (they used to be ignored while one was saving).
 */
function useTapQueue(qada: Qada, t: T, onUndoable: (s: QadaSnapshot | null, m: string) => void) {
  const pending = useRef<{ counts: QadaCounts; fullDays: number }>({ counts: {}, fullDays: 0 });
  const running = useRef(false);
  const flush = async () => {
    if (running.current) return;
    running.current = true;
    try {
      for (;;) {
        const { counts, fullDays } = pending.current;
        pending.current = { counts: {}, fullDays: 0 };
        const ids = Object.keys(counts) as QadaPrayerId[];
        if (fullDays > 0) {
          onUndoable(await qada.prayFullDay(fullDays), fullDays > 1 ? `${t("qadaRecordedFullDay")} ×${fullDays}` : t("qadaRecordedFullDay"));
        } else if (ids.length) {
          onUndoable(await qada.pray(counts), ids.map((id) => `${prayerLabel(t, id)} +${counts[id]}`).join(" · "));
        } else break;
        // A batch with both kinds sends the prayers next round.
        if (fullDays > 0 && ids.length) {
          for (const id of ids) pending.current.counts[id] = (pending.current.counts[id] ?? 0) + counts[id]!;
        }
      }
    } finally {
      running.current = false;
    }
  };
  // Leaving the app (switch away, close, lock the phone) must not strand taps waiting behind a call in flight:
  // send what is waiting at once. Taps only add up, so this batch may safely run beside the one in flight.
  const latest = useRef(qada);
  latest.current = qada;
  useEffect(() => {
    const sendNow = () => {
      const { counts, fullDays } = pending.current;
      const ids = Object.keys(counts) as QadaPrayerId[];
      if (!fullDays && !ids.length) return;
      pending.current = { counts: {}, fullDays: 0 };
      if (fullDays > 0) void latest.current.prayFullDay(fullDays);
      if (ids.length) void latest.current.pray(counts);
    };
    const onVisibility = () => { if (document.visibilityState === "hidden") sendNow(); };
    document.addEventListener("visibilitychange", onVisibility);
    window.addEventListener("pagehide", sendNow);
    return () => {
      document.removeEventListener("visibilitychange", onVisibility);
      window.removeEventListener("pagehide", sendNow);
    };
  }, []);
  return {
    pray: (id: QadaPrayerId) => { pending.current.counts[id] = (pending.current.counts[id] ?? 0) + 1; void flush(); },
    fullDay: () => { pending.current.fullDays += 1; void flush(); },
  };
}

/** Column span in the 6-column narrow grid: rows of three, with a shorter last row stretched to the full width. */
function tapSpan(index: number, count: number) {
  const left = count % 3;
  if (left === 2 && index >= count - 2) return "col-span-3";
  if (left === 1 && index === count - 1) return "col-span-6";
  return "col-span-2";
}

function TodayCard({ t, data, qada, onUndoable }: { t: T; data: QadaSnapshot; qada: Qada; onUndoable: (s: QadaSnapshot | null, m: string) => void }) {
  const taps = useTapQueue(qada, t, onUndoable);
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:today">
      <div className="flex items-center justify-between gap-2">
        <CardTitle>{t("qadaToday")}</CardTitle>
        <span className="text-sm text-muted-foreground">{fill(t("qadaPrayedTodayCount"), { n: data.totals.prayedToday })}</span>
      </div>
      <TodayPlanLine t={t} plan={data.todayPlan ?? null} />
      <Link
        to="/qada/session"
        data-selector-name="qada:session"
        className="inline-flex items-center justify-center gap-2 rounded-xl border border-primary/40 px-4 py-2.5 text-sm font-semibold text-primary hover:bg-primary/10"
      >
        {t("qadaSessionStart")}
      </Link>
      <button
        type="button"
        data-selector-name="qada:full-day"
        onClick={taps.fullDay}
        className="inline-flex items-center justify-center gap-2 rounded-xl bg-primary px-4 py-3 text-sm font-semibold text-primary-foreground hover:opacity-90 active:scale-[0.99]"
      >
        <Check className="h-4 w-4" />
        {t("qadaFullDay")}
      </button>
      {/* Narrow: three per row, and a shorter last row splits the width evenly (5 prayers = 3 + 2), so no empty
          slot. Wide enough for all: one even row. */}
      <div className="@container">
      <div className="grid grid-cols-6 gap-2 @[34rem]:auto-cols-fr @[34rem]:grid-flow-col @[34rem]:grid-cols-none">
        {data.prayers.map((prayer, index, all) => (
          <button
            key={prayer.id}
            type="button"
            data-selector-name={`qada:pray:${prayer.id}`}
            onClick={() => taps.pray(prayer.id)}
            className={`${tapSpan(index, all.length)} flex min-w-0 flex-col items-center gap-0.5 rounded-xl border border-border bg-card px-2 py-2.5 hover:bg-muted/60 active:scale-95 @[34rem]:col-span-1`}
          >
            <span className="flex items-center gap-1 text-sm font-semibold"><Plus className="h-3.5 w-3.5" />{prayerLabel(t, prayer.id)}</span>
            <Num value={planMark(prayer.prayedToday, data.todayPlan?.counts[prayer.id])} className="text-xs text-muted-foreground" />
          </button>
        ))}
      </div>
      </div>
    </Card>
  );
}

function BucketsCard({ t, data, qada, onUndoable }: { t: T; data: QadaSnapshot; qada: Qada; onUndoable: (s: QadaSnapshot | null, m: string) => void }) {
  const quiet = data.preferences.quietMode;
  const [editingId, setEditingId] = useState<QadaPrayerId | null>(null);
  const [value, setValue] = useState("");
  const once = useSingleFlight();
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:buckets">
      <CardTitle>{t("qadaByPrayer")}</CardTitle>
      <ul className="flex flex-col gap-3">
        {data.prayers.map((prayer) => (
          <li key={prayer.id} className="flex flex-col gap-1.5">
            <BucketRow t={t} prayer={prayer} quiet={quiet} onEdit={() => { setEditingId(prayer.id); setValue(String(prayer.owed ?? 0)); }} />
            {editingId === prayer.id ? (
              <div className="flex flex-wrap items-end gap-2">
                <Field label={`${t("qadaEditTotal")} · ${prayerLabel(t, prayer.id)}`} className="min-w-0 flex-1">
                  <NumberInput value={value} onChange={setValue} min={0} selectorName={`qada:owed-input:${prayer.id}`} />
                </Field>
                <button
                  type="button"
                  data-selector-name={`qada:owed-save:${prayer.id}`}
                  disabled={once.pending}
                  className="rounded-lg bg-primary px-3 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
                  onClick={() => once.run(async () => {
                    const next = Number.parseInt(value, 10);
                    if (!Number.isFinite(next) || next < 0) return;
                    const snapshot = await qada.setOwed(prayer.id, next);
                    if (snapshot) { setEditingId(null); onUndoable(snapshot, t("qadaRecordedEdit")); }
                  })}
                >
                  {t("save")}
                </button>
                <button type="button" className="rounded-lg px-3 py-2 text-sm text-muted-foreground hover:bg-muted/60" onClick={() => setEditingId(null)}>
                  {t("qadaCancel")}
                </button>
              </div>
            ) : null}
          </li>
        ))}
      </ul>
    </Card>
  );
}

function BucketRow({ t, prayer, quiet, onEdit }: { t: T; prayer: QadaPrayer; quiet: boolean; onEdit: () => void }) {
  const owed = prayer.owed ?? 0;
  const done = owed > 0 ? Math.min(prayer.prayed, owed) / owed : prayer.prayed > 0 ? 1 : 0;
  return (
    <>
      <div className="flex items-center justify-between gap-2 text-sm">
        <span className="font-medium">{prayerLabel(t, prayer.id)}</span>
        <span className="flex items-center gap-2">
          {quiet ? (
            <Num value={prayer.prayed} className="font-semibold" />
          ) : (
            <span className="text-muted-foreground">
              <Num value={`${prayer.prayed} / ${owed}`} className="font-semibold text-foreground" />
              {(prayer.extra ?? 0) > 0 ? <span className="ms-2 text-xs">{fill(t("qadaExtraShort"), { n: prayer.extra })}</span> : null}
            </span>
          )}
          {!quiet ? (
            <button type="button" aria-label={t("qadaEditTotal")} data-selector-name={`qada:edit-owed:${prayer.id}`} onClick={onEdit} className="rounded-full p-1 text-muted-foreground hover:bg-muted/60 hover:text-foreground">
              <Pencil className="h-3.5 w-3.5" />
            </button>
          ) : null}
        </span>
      </div>
      {!quiet ? (
        <span className="h-1.5 overflow-hidden rounded-full bg-muted">
          <span className="block h-full rounded-full bg-primary transition-all" style={{ width: `${done * 100}%` }} />
        </span>
      ) : null}
    </>
  );
}

// ---------- Adding ----------

const ADD_MODES = ["period", "estimate", "manual", "import", "margin"] as const;
type AddMode = (typeof ADD_MODES)[number];

function AddCard({ t, data, qada, mode, editing, onMode, onDone }: {
  t: T; data: QadaSnapshot; qada: Qada; mode: AddMode | null; editing: QadaSegment | null;
  onMode: (mode: AddMode) => void; onDone: (snapshot: QadaSnapshot | null, message: string) => void;
}) {
  const modes: readonly AddMode[] = data.hasData ? ADD_MODES : ADD_MODES.filter((item) => item !== "margin");
  // A fresh form after every successful add, so the next entry never inherits the previous numbers.
  const [round, setRound] = useState(0);
  const done = (snapshot: QadaSnapshot | null, message: string) => { setRound((value) => value + 1); onDone(snapshot, message); };
  const active = mode && modes.includes(mode) ? mode : null;
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:add">
      <CardTitle>{editing ? t("qadaEditPeriod") : t("qadaAdd")}</CardTitle>
      {!editing ? (
        <div className="flex flex-wrap gap-2" role="tablist">
          {modes.map((id) => (
            <button
              key={id}
              type="button"
              role="tab"
              aria-selected={active === id}
              data-selector-name={`qada:mode:${id}`}
              onClick={() => onMode(id)}
              className={cn(
                "rounded-full border px-3 py-1.5 text-sm font-medium transition-colors",
                active === id ? "border-primary bg-primary/15 text-primary" : "border-border text-muted-foreground hover:text-foreground",
              )}
            >
              {t(`qadaMode_${id}`)}
            </button>
          ))}
        </div>
      ) : null}
      {active ? <p className="text-xs text-muted-foreground">{t(`qadaModeSub_${active}`)}</p> : null}
      {active === "period" || active === "estimate" ? (
        <SegmentForm key={`${active}-${editing?.id ?? "new"}-${round}`} t={t} data={data} qada={qada} method={active === "period" ? "full" : "estimate"} editing={editing} onDone={done} />
      ) : null}
      {active === "manual" ? <ManualForm key={round} t={t} data={data} qada={qada} onDone={done} /> : null}
      {active === "import" ? <ImportForm key={round} t={t} data={data} qada={qada} onDone={done} /> : null}
      {active === "margin" ? <MarginForm key={round} t={t} qada={qada} onDone={done} /> : null}
    </Card>
  );
}

function NumberInput({ value, onChange, min, max, selectorName, step }: { value: string; onChange: (v: string) => void; min?: number; max?: number; selectorName?: string; step?: number }) {
  return (
    <input
      type="number"
      inputMode="numeric"
      dir="ltr"
      min={min}
      max={max}
      step={step}
      value={value}
      onChange={(event) => onChange(event.currentTarget.value)}
      data-selector-name={selectorName}
      className="min-h-9 w-full min-w-0 rounded-md border border-input bg-card px-3 py-2 text-sm tabular-nums text-card-foreground"
    />
  );
}

function TextInput({ value, onChange, selectorName, type = "text", max, min }: { value: string; onChange: (v: string) => void; selectorName?: string; type?: string; max?: string; min?: string }) {
  return (
    <input
      type={type}
      max={max}
      min={min}
      dir={type === "date" ? "ltr" : "auto"}
      value={value}
      onChange={(event) => onChange(event.currentTarget.value)}
      data-selector-name={selectorName}
      className="min-h-9 w-full min-w-0 rounded-md border border-input bg-card px-3 py-2 text-sm text-card-foreground"
    />
  );
}

const toInt = (value: string) => {
  const parsed = Number.parseInt(value, 10);
  return Number.isFinite(parsed) ? parsed : 0;
};

function frequencyFor(percent: number | undefined) {
  return FREQUENCIES.find((item) => item.percent === (percent ?? 0))?.id ?? "custom";
}

function SegmentForm({ t, data, qada, method, editing, onDone }: {
  t: T; data: QadaSnapshot; qada: Qada; method: "full" | "estimate"; editing: QadaSegment | null;
  onDone: (snapshot: QadaSnapshot | null, message: string) => void;
}) {
  const [range, setRange] = useState<"dates" | "duration">(editing?.dated ? "dates" : "duration");
  const [calendar, setCalendar] = useState<"gregorian" | "hijri">(editing?.calendar ?? "gregorian");
  const [from, setFrom] = useState(editing?.from ?? "");
  const [to, setTo] = useState(editing?.to ?? "");
  const [years, setYears] = useState(editing?.years ? String(editing.years) : "");
  const [months, setMonths] = useState(editing?.months ? String(editing.months) : "");
  const [days, setDays] = useState(editing?.durationDays ? String(editing.durationDays) : "");
  const [includeWitr, setIncludeWitr] = useState(editing ? (editing.missedPercent.witr ?? 0) > 0 : data.preferences.includeWitr);
  const [percent, setPercent] = useState<Record<QadaPrayerId, string>>(() =>
    Object.fromEntries(ALL_PRAYERS.map((id) => [id, String(editing?.missedPercent[id] ?? (method === "estimate" ? 50 : 100))])) as Record<QadaPrayerId, string>);
  const [showExcused, setShowExcused] = useState(Boolean(editing && (editing.excusedDaysPerMonth || editing.otherExcusedDays)));
  const [excused, setExcused] = useState(editing?.excusedDaysPerMonth ? String(editing.excusedDaysPerMonth) : "");
  const [otherExcused, setOtherExcused] = useState(editing?.otherExcusedDays ? String(editing.otherExcusedDays) : "");
  const [note, setNote] = useState(editing?.note ?? "");
  const [preview, setPreview] = useState<QadaPreview | null>(null);
  const prayers = ALL_PRAYERS.filter((id) => id !== "witr" || includeWitr);
  // Core stops any period at yesterday; the date pickers suggest the same limit.
  const yesterday = (() => {
    const [y, m, d] = data.today.split("-").map(Number);
    const date = new Date(Date.UTC(y, m - 1, d - 1));
    return date.toISOString().slice(0, 10);
  })();

  const input = (overlap?: QadaOverlap): QadaSegmentInput => ({
    id: editing?.id,
    method,
    calendar,
    ...(range === "dates" ? { from, to } : { years: toInt(years), months: toInt(months), days: toInt(days) }),
    includeWitr,
    missedPercent: method === "estimate" ? Object.fromEntries(prayers.map((id) => [id, toInt(percent[id])])) as QadaCounts : undefined,
    excusedDaysPerMonth: showExcused ? Number.parseFloat(excused) || 0 : 0,
    otherExcusedDays: showExcused ? toInt(otherExcused) : 0,
    note: note.trim() || undefined,
    overlap,
  });

  // Any change invalidates the shown preview, so what is added is always what was last previewed.
  useEffect(() => { setPreview(null); }, [range, calendar, from, to, years, months, days, includeWitr, percent, showExcused, excused, otherExcused]);

  const once = useSingleFlight();
  const submit = (overlap?: QadaOverlap) => once.run(async () => {
    const snapshot = editing ? await qada.updateSegment(input(overlap)) : await qada.addSegment(input(overlap));
    if (snapshot) {
      setPreview(null);
      onDone(null, "");
    }
  });

  const overlaps = preview?.overlaps ?? [];
  return (
    <div className="flex flex-col gap-3">
      <SegmentedControl
        value={range}
        onChange={(id) => setRange(id as "dates" | "duration")}
        options={[{ id: "duration", label: t("qadaUseDuration") }, { id: "dates", label: t("qadaUseDates") }]}
        selectorPrefix="qada:range"
        className="self-start"
      />
      {range === "dates" ? (
        <div className="grid gap-2 sm:grid-cols-2">
          <Field label={t("qadaFrom")}><TextInput type="date" value={from} onChange={setFrom} max={yesterday} selectorName="qada:from" /></Field>
          <Field label={t("qadaTo")}><TextInput type="date" value={to} onChange={setTo} max={yesterday} selectorName="qada:to" /></Field>
        </div>
      ) : (
        <>
          <div className="grid grid-cols-3 gap-2">
            <Field label={t("qadaYears")}><NumberInput value={years} onChange={setYears} min={0} selectorName="qada:years" /></Field>
            <Field label={t("qadaMonths")}><NumberInput value={months} onChange={setMonths} min={0} selectorName="qada:months" /></Field>
            <Field label={t("qadaDays")}><NumberInput value={days} onChange={setDays} min={0} selectorName="qada:days" /></Field>
          </div>
          <Field label={t("qadaCalendar")} hint={t("qadaDurationHint")}>
            <Picker value={calendar} onChange={(value) => setCalendar(value as "gregorian" | "hijri")} selectorName="qada:calendar" ariaLabel={t("qadaCalendar")}>
              <option value="gregorian">{t("qadaCalendar_gregorian")}</option>
              <option value="hijri">{t("qadaCalendar_hijri")}</option>
            </Picker>
          </Field>
        </>
      )}

      {method === "estimate" ? (
        <div className="flex flex-col gap-2">
          <span className="text-xs font-medium text-muted-foreground">{t("qadaHowOften")}</span>
          {prayers.map((id) => {
            const frequency = frequencyFor(toInt(percent[id]));
            return (
              <div key={id} className="grid grid-cols-[minmax(0,6rem)_minmax(0,1fr)] items-center gap-2 sm:grid-cols-[minmax(0,7rem)_minmax(0,1fr)_5rem]">
                <span className="truncate text-sm font-medium">{prayerLabel(t, id)}</span>
                <Picker
                  value={frequency}
                  onChange={(value) => {
                    const item = FREQUENCIES.find((entry) => entry.id === value);
                    if (item) setPercent((current) => ({ ...current, [id]: String(item.percent) }));
                  }}
                  selectorName={`qada:frequency:${id}`}
                  ariaLabel={prayerLabel(t, id)}
                >
                  {FREQUENCIES.map((item) => <option key={item.id} value={item.id}>{t(`qadaFreq_${item.id}`)}</option>)}
                  {frequency === "custom" ? <option value="custom">{t("qadaFreq_custom")}</option> : null}
                </Picker>
                <div className="col-span-2 flex items-center gap-1 sm:col-span-1">
                  <NumberInput value={percent[id]} onChange={(value) => setPercent((current) => ({ ...current, [id]: value }))} min={0} max={100} selectorName={`qada:percent:${id}`} />
                  <span className="text-xs text-muted-foreground">%</span>
                </div>
              </div>
            );
          })}
        </div>
      ) : null}

      <Toggle checked={includeWitr} onChange={setIncludeWitr} label={t("qadaIncludeWitr")} selectorName="qada:segment-witr" />
      <Toggle checked={showExcused} onChange={setShowExcused} label={t("qadaExcusedToggle")} selectorName="qada:excused-toggle" />
      {showExcused ? (
        <div className="grid gap-2 sm:grid-cols-2">
          <Field label={t("qadaExcusedPerMonth")} hint={t("qadaExcusedPerMonthHint")}>
            <NumberInput value={excused} onChange={setExcused} min={0} max={30} step={0.5} selectorName="qada:excused" />
          </Field>
          <Field label={t("qadaOtherExcused")} hint={t("qadaOtherExcusedHint")}>
            <NumberInput value={otherExcused} onChange={setOtherExcused} min={0} selectorName="qada:other-excused" />
          </Field>
        </div>
      ) : null}
      <Field label={t("qadaNote")}><TextInput value={note} onChange={setNote} selectorName="qada:note" /></Field>

      {preview ? (
        <div className="flex flex-col gap-2 rounded-lg bg-muted/60 p-3 text-sm" data-selector-name="qada:preview">
          <div className="flex flex-wrap items-baseline gap-x-2">
            {preview.dated ? <Num value={`${preview.from} → ${preview.to}`} className="whitespace-nowrap font-medium" /> : null}
            <span className={preview.dated ? "text-muted-foreground" : "font-medium"}>{fill(t("qadaDaysCounted"), { n: preview.effectiveDays })}</span>
          </div>
          <div className="flex flex-wrap gap-x-3 gap-y-1">{countsLine(t, preview.counts) ?? t("qadaNothingOwed")}</div>
          {overlaps.length ? (
            <div className="flex flex-col gap-2 border-t border-border pt-2" data-selector-name="qada:overlap">
              <span>{t("qadaOverlapTitle")}</span>
              {overlaps.map((item) => (
                <span key={item.id} className="text-xs text-muted-foreground">
                  <Num value={`${item.from} → ${item.to}`} className="whitespace-nowrap" /> · {fill(t("qadaOverlapDays"), { n: item.days })}
                </span>
              ))}
              <div className="flex flex-wrap gap-2">
                <button type="button" data-selector-name="qada:overlap-trim" disabled={once.pending} onClick={() => submit("trim")} className="rounded-lg bg-primary px-3 py-2 text-sm font-semibold text-primary-foreground">
                  {fill(t("qadaOverlapTrim"), { n: preview.trimmedEffectiveDays })}
                </button>
                <button type="button" data-selector-name="qada:overlap-replace" disabled={once.pending} onClick={() => submit("replace")} className="rounded-lg border border-border px-3 py-2 text-sm">
                  {t("qadaOverlapReplace")}
                </button>
                <button type="button" data-selector-name="qada:overlap-keep" disabled={once.pending} onClick={() => submit("keep")} className="rounded-lg border border-border px-3 py-2 text-sm">
                  {t("qadaOverlapKeep")}
                </button>
              </div>
            </div>
          ) : (
            <button type="button" data-selector-name="qada:confirm" disabled={once.pending} onClick={() => submit()} className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground">
              {editing ? t("qadaSaveChanges") : t("qadaConfirmAdd")}
            </button>
          )}
          <p className="text-xs text-muted-foreground">{t("qadaPreviewEditable")}</p>
        </div>
      ) : (
        <button
          type="button"
          data-selector-name="qada:preview-button"
          disabled={once.pending}
          onClick={() => once.run(async () => setPreview(await qada.preview(input())))}
          className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
        >
          {t("qadaCalculate")}
        </button>
      )}
    </div>
  );
}

function CountsGrid({ t, prayers, values, onChange, prefix }: { t: T; prayers: QadaPrayerId[]; values: Record<string, string>; onChange: (id: QadaPrayerId, value: string) => void; prefix: string }) {
  return (
    <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
      {prayers.map((id) => (
        <Field key={id} label={prayerLabel(t, id)}>
          <NumberInput value={values[id] ?? ""} onChange={(value) => onChange(id, value)} min={0} selectorName={`${prefix}:${id}`} />
        </Field>
      ))}
    </div>
  );
}

function countsFrom(values: Record<string, string>, sign = 1): QadaCounts {
  const counts: QadaCounts = {};
  for (const id of ALL_PRAYERS) {
    const value = toInt(values[id] ?? "");
    if (value > 0) counts[id] = value * sign;
  }
  return counts;
}

function visiblePrayers(data: QadaSnapshot): QadaPrayerId[] {
  return ALL_PRAYERS.filter((id) => id !== "witr" || data.preferences.includeWitr || data.prayers.some((p) => p.id === "witr"));
}

function ManualForm({ t, data, qada, onDone }: { t: T; data: QadaSnapshot; qada: Qada; onDone: (s: QadaSnapshot | null, m: string) => void }) {
  const [direction, setDirection] = useState<"add" | "lower">("add");
  const once = useSingleFlight();
  const [values, setValues] = useState<Record<string, string>>({});
  const [note, setNote] = useState("");
  const counts = countsFrom(values, direction === "add" ? 1 : -1);
  return (
    <div className="flex flex-col gap-3">
      <SegmentedControl
        value={direction}
        onChange={(id) => setDirection(id as "add" | "lower")}
        options={[{ id: "add", label: t("qadaManualAdd") }, { id: "lower", label: t("qadaManualLower") }]}
        selectorPrefix="qada:manual-direction"
        className="self-start"
      />
      <CountsGrid t={t} prayers={visiblePrayers(data)} values={values} onChange={(id, value) => setValues((current) => ({ ...current, [id]: value }))} prefix="qada:manual" />
      <Field label={t("qadaNote")}><TextInput value={note} onChange={setNote} selectorName="qada:manual-note" /></Field>
      <button
        type="button"
        disabled={!Object.keys(counts).length || once.pending}
        data-selector-name="qada:manual-save"
        onClick={() => once.run(async () => {
          const snapshot = await qada.addManual(counts, note.trim() || undefined);
          if (snapshot) { setValues({}); setNote(""); onDone(snapshot, t("qadaRecordedManual")); }
        })}
        className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
      >
        {direction === "add" ? t("qadaConfirmAdd") : t("qadaConfirmLower")}
      </button>
    </div>
  );
}

function ImportForm({ t, data, qada, onDone }: { t: T; data: QadaSnapshot; qada: Qada; onDone: (s: QadaSnapshot | null, m: string) => void }) {
  const [owed, setOwed] = useState<Record<string, string>>({});
  const once = useSingleFlight();
  const [prayed, setPrayed] = useState<Record<string, string>>({});
  const [note, setNote] = useState("");
  const owedCounts = countsFrom(owed);
  const prayedCounts = countsFrom(prayed);
  const prayers = visiblePrayers(data);
  return (
    <div className="flex flex-col gap-3">
      <span className="text-xs font-medium text-muted-foreground">{t("qadaImportOwed")}</span>
      <CountsGrid t={t} prayers={prayers} values={owed} onChange={(id, value) => setOwed((current) => ({ ...current, [id]: value }))} prefix="qada:import-owed" />
      <span className="text-xs font-medium text-muted-foreground">{t("qadaImportPrayed")}</span>
      <CountsGrid t={t} prayers={prayers} values={prayed} onChange={(id, value) => setPrayed((current) => ({ ...current, [id]: value }))} prefix="qada:import-prayed" />
      <Field label={t("qadaNote")}><TextInput value={note} onChange={setNote} selectorName="qada:import-note" /></Field>
      <button
        type="button"
        disabled={(!Object.keys(owedCounts).length && !Object.keys(prayedCounts).length) || once.pending}
        data-selector-name="qada:import-save"
        onClick={() => once.run(async () => {
          const snapshot = await qada.importBalance(owedCounts, prayedCounts, note.trim() || undefined);
          if (snapshot) { setOwed({}); setPrayed({}); setNote(""); onDone(snapshot, t("qadaRecordedImport")); }
        })}
        className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
      >
        {t("qadaConfirmAdd")}
      </button>
    </div>
  );
}

function MarginForm({ t, qada, onDone }: { t: T; qada: Qada; onDone: (s: QadaSnapshot | null, m: string) => void }) {
  const [percent, setPercent] = useState("10");
  const once = useSingleFlight();
  const value = toInt(percent);
  return (
    <div className="flex flex-col gap-3">
      <div className="flex flex-wrap gap-2">
        {[5, 10, 20].map((option) => (
          <button
            key={option}
            type="button"
            data-selector-name={`qada:margin-${option}`}
            onClick={() => setPercent(String(option))}
            className={cn("rounded-full border px-3 py-1.5 text-sm", value === option ? "border-primary bg-primary/15 text-primary" : "border-border")}
          >
            <Num value={`+${option}%`} />
          </button>
        ))}
      </div>
      <Field label={t("qadaMarginPercent")}>
        <NumberInput value={percent} onChange={setPercent} min={1} max={100} selectorName="qada:margin-percent" />
      </Field>
      <button
        type="button"
        disabled={value <= 0 || value > 100 || once.pending}
        data-selector-name="qada:margin-save"
        onClick={() => once.run(async () => {
          const snapshot = await qada.setMargin(value);
          if (snapshot) onDone(snapshot, t("qadaRecordedMargin"));
        })}
        className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
      >
        {t("qadaConfirmAdd")}
      </button>
    </div>
  );
}

// ---------- Periods, preferences, history ----------

function PeriodsCard({ t, data, qada, onEdit }: { t: T; data: QadaSnapshot; qada: Qada; onEdit: (segment: QadaSegment) => void }) {
  const [confirming, setConfirming] = useState<string | null>(null);
  const once = useSingleFlight();
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:periods">
      <CardTitle>{t("qadaPeriods")}</CardTitle>
      <ul className="flex flex-col gap-2">
        {data.segments.map((segment) => (
          <li key={segment.id} className="flex flex-col gap-1 rounded-lg bg-muted/60 px-3 py-2 text-sm">
            <div className="flex items-center justify-between gap-2">
              <span className="flex min-w-0 flex-col">
                <span className="font-medium">{t(`qadaMode_${segment.method === "full" ? "period" : "estimate"}`)}</span>
                <span className="whitespace-nowrap text-xs text-muted-foreground">
                  {segment.dated ? <Num value={`${segment.from} → ${segment.to}`} /> : durationText(t, segment)}
                </span>
              </span>
              <span className="flex shrink-0 items-center gap-1">
                <button type="button" aria-label={t("qadaEditPeriod")} data-selector-name={`qada:edit-period:${segment.id}`} onClick={() => onEdit(segment)} className="rounded-full p-1.5 text-muted-foreground hover:bg-card hover:text-foreground">
                  <Pencil className="h-3.5 w-3.5" />
                </button>
                {confirming === segment.id ? (
                  <button
                    type="button"
                    data-selector-name={`qada:remove-period-confirm:${segment.id}`}
                    onClick={() => once.run(async () => { setConfirming(null); await qada.removeSegment(segment.id); })}
                    className="rounded-full bg-card px-2.5 py-1 text-xs font-semibold"
                  >
                    {t("qadaRemoveConfirm")}
                  </button>
                ) : (
                  <button type="button" aria-label={t("remove")} data-selector-name={`qada:remove-period:${segment.id}`} onClick={() => setConfirming(segment.id)} className="rounded-full p-1.5 text-muted-foreground hover:bg-card hover:text-foreground">
                    <Trash2 className="h-3.5 w-3.5" />
                  </button>
                )}
              </span>
            </div>
            <span className="min-w-0 text-xs text-muted-foreground [overflow-wrap:anywhere]">{fill(t("qadaDaysCounted"), { n: segment.effectiveDays })}{segment.note ? <> · <bdi>{segment.note}</bdi></> : null}</span>
            {segment.counts ? <span className="flex flex-wrap gap-x-3 gap-y-1 text-xs">{countsLine(t, segment.counts)}</span> : null}
          </li>
        ))}
      </ul>
    </Card>
  );
}

function durationText(t: T, segment: QadaSegment): ReactNode {
  const parts = [
    [segment.years, "qadaDurationYears"],
    [segment.months, "qadaDurationMonths"],
    [segment.durationDays, "qadaDurationDays"],
  ] as const;
  return parts.filter(([value]) => value > 0).map(([value, key], index) => (
    <Fragment key={key}>{index > 0 ? " · " : ""}{fill(t(key), { n: value })}</Fragment>
  ));
}

/** Today's plan, said gently: never a "behind" figure, and nothing carried over from earlier days. */
/** "2 / 3" while today's suggestion for this prayer is open, "4 ✓" once it is reached. */
function planMark(prayed: number, planned: number | undefined) {
  if (!planned) return prayed;
  return prayed >= planned ? `${prayed} ✓` : `${prayed} / ${planned}`;
}

function TodayPlanLine({ t, plan }: { t: T; plan: QadaSnapshot["todayPlan"] }) {
  if (!plan || plan.finished) return null;
  const text = plan.rest ? t("qadaRestDay")
    : plan.expired ? t("qadaPlanExpired")
    : plan.complete ? t("qadaTodayPlanDone")
    : null;
  return (
    <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-1 rounded-lg bg-muted/60 px-3 py-2 text-sm" data-selector-name="qada:today-plan">
      {text ? <span>{text}</span> : (
        <>
          <span>{fill(t("qadaTodayPlan"), { n: plan.total })}</span>
          <span className="text-muted-foreground">{fill(t("qadaTodayPlanProgress"), { done: plan.done, n: plan.total })}</span>
        </>
      )}
      {plan.daysLeft != null && !plan.rest && !plan.expired ? (
        <span className="w-full text-xs text-muted-foreground">{fill(t("qadaPlanDaysLeft"), { n: plan.daysLeft })}</span>
      ) : null}
    </div>
  );
}

const PLAN_MODES: readonly QadaPlanMode[] = ["none", "eachFard", "daily", "finishBy"];
/** Monday first; values are JavaScript/.NET weekday numbers (0 = Sunday). */
const WEEK: readonly number[] = [1, 2, 3, 4, 5, 6, 0];

function addDays(day: string, days: number) {
  const date = new Date(`${day}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}

function PlanCard({ t, data, qada }: { t: T; data: QadaSnapshot; qada: Qada }) {
  const language = useAppStore((state) => state.language);
  const saved = data.plan;
  const [mode, setMode] = useState<QadaPlanMode>(saved.mode);
  const [daily, setDaily] = useState(String(saved.dailyCount));
  const tomorrow = addDays(data.today, 1);
  const [finishBy, setFinishBy] = useState(saved.finishBy && saved.finishBy >= tomorrow ? saved.finishBy : "");
  const [distribution, setDistribution] = useState(saved.distribution);
  const [rest, setRest] = useState<number[]>(saved.restDays);
  const [done, setDone] = useState(false);
  const [failed, setFailed] = useState(false);
  const once = useSingleFlight();
  const weekday = (day: number) => new Intl.DateTimeFormat(language, { weekday: "short", timeZone: "UTC" }).format(new Date(Date.UTC(2023, 0, 1 + day)));
  const hijri = (() => {
    if (!finishBy) return null;
    try {
      return new Intl.DateTimeFormat(`${language}-u-ca-islamic-umalqura-nu-latn`, { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" }).format(new Date(`${finishBy}T00:00:00Z`));
    } catch { return null; }
  })();
  const changed = mode !== saved.mode || (mode === "daily" && Number(daily) !== saved.dailyCount)
    || (mode === "finishBy" && finishBy !== saved.finishBy) || distribution !== saved.distribution
    || rest.join(",") !== saved.restDays.join(",");
  const save = () => once.run(async () => {
    setDone(false);
    const patch: Partial<QadaPlan> = { mode, distribution, restDays: rest };
    if (mode === "daily") patch.dailyCount = daily.trim() === "" ? 0 : Number(daily);
    if (mode === "finishBy") patch.finishBy = finishBy;
    const result = await qada.setPlan(patch);
    setDone(!!result);
    setFailed(!result);
  });
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:plan">
      <CardTitle>{t("qadaPlanTitle")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("qadaPlanNote")}</p>
      <div className="flex flex-wrap gap-2" role="radiogroup">
        {PLAN_MODES.map((id) => (
          <button
            key={id}
            type="button"
            role="radio"
            aria-checked={mode === id}
            data-selector-name={`qada:plan-mode:${id}`}
            onClick={() => { setMode(id); setDone(false); }}
            className={cn(
              "rounded-full border px-3 py-1.5 text-sm font-medium transition-colors",
              mode === id ? "border-primary bg-primary/15 text-primary" : "border-border text-muted-foreground hover:text-foreground",
            )}
          >
            {t(`qadaPlanMode_${id}`)}
          </button>
        ))}
      </div>
      {mode === "daily" ? (
        <Field label={t("qadaPlanDailyCount")}>
          <NumberInput value={daily} onChange={(value) => { setDaily(value); setDone(false); }} min={1} max={1000} selectorName="qada:plan-daily" />
        </Field>
      ) : null}
      {mode === "finishBy" ? (
        <Field label={t("qadaPlanFinishBy")}>
          <div className="flex flex-col gap-1">
            <TextInput type="date" value={finishBy} onChange={(value) => { setFinishBy(value); setDone(false); }} min={tomorrow} selectorName="qada:plan-finish" />
            {hijri ? <span className="text-xs text-muted-foreground"><bdi>{hijri}</bdi></span> : null}
          </div>
        </Field>
      ) : null}
      {mode === "daily" || mode === "finishBy" ? (
        <Field label={t("qadaPlanDistribution")}>
          <SegmentedControl
            value={distribution}
            onChange={(id) => { setDistribution(id as QadaPlan["distribution"]); setDone(false); }}
            options={[{ id: "balanced", label: t("qadaDist_balanced") }, { id: "largest", label: t("qadaDist_largest") }]}
            selectorPrefix="qada:plan-dist"
            className="self-start"
          />
        </Field>
      ) : null}
      {mode !== "none" ? (
        <Field label={t("qadaPlanRestDays")}>
          <div className="flex flex-wrap gap-1.5">
            {WEEK.map((day) => {
              const on = rest.includes(day);
              return (
                <button
                  key={day}
                  type="button"
                  aria-pressed={on}
                  data-selector-name={`qada:plan-rest:${day}`}
                  onClick={() => { setRest((value) => (on ? value.filter((item) => item !== day) : [...value, day]).sort((a, b) => a - b)); setDone(false); }}
                  className={cn(
                    "min-w-11 rounded-full border px-2.5 py-1 text-xs font-medium transition-colors",
                    on ? "border-primary bg-primary/15 text-primary" : "border-border text-muted-foreground hover:text-foreground",
                  )}
                >
                  {weekday(day)}
                </button>
              );
            })}
          </div>
        </Field>
      ) : null}
      <div className="flex flex-wrap items-center gap-3">
        <button
          type="button"
          data-selector-name="qada:plan-save"
          disabled={once.pending || !changed}
          onClick={save}
          className="rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
        >
          {t("qadaPlanSave")}
        </button>
        {done && !changed ? <span className="text-sm text-muted-foreground" role="status">{t("qadaPlanSaved")}</span> : null}
      </div>
      <CardError message={failed ? qada.error : null} />
    </Card>
  );
}

/** A save error shown next to the button that caused it (the page-level message can be far above on a phone). */
function CardError({ message }: { message: string | null | undefined }) {
  return message ? <p className="text-sm text-destructive [overflow-wrap:anywhere]" role="alert">{message}</p> : null;
}

const REMINDER_ANCHORS: QadaReminderAnchor[] = ["time", "fajr", "dhuhr", "asr", "maghrib", "isha"];
const MAX_REMINDERS = 3;
type ReminderDraft = { anchor: QadaReminderAnchor; time: string; minutes: string };
const toDraft = (item: QadaReminderItem): ReminderDraft => ({ anchor: item.anchor, time: item.time, minutes: String(item.minutes) });
const fromDraft = (item: ReminderDraft): QadaReminderItem => ({ anchor: item.anchor, time: item.time, minutes: item.minutes.trim() === "" ? -1 : Number(item.minutes) });
const sameReminders = (a: QadaReminderItem[], b: QadaReminderItem[]) =>
  a.length === b.length && a.every((item, index) => item.anchor === b[index].anchor && (item.anchor === "time" ? item.time === b[index].time : item.minutes === b[index].minutes));

/**
 * Gentle reminders: a quiet notification at a fixed time or some minutes after a prayer. Core decides the days
 * (none on rest days, none once today's plan is done) and the text, which never mentions how many are owed.
 */
function RemindersCard({ t, data, qada }: { t: T; data: QadaSnapshot; qada: Qada }) {
  const saved = data.reminders ?? { enabled: false, items: [] };
  const [items, setItems] = useState<ReminderDraft[]>(() => saved.items.map(toDraft));
  const [eachMinutes, setEachMinutes] = useState(() => String(saved.eachPrayerMinutes ?? 15));
  const [done, setDone] = useState(false);
  const [failed, setFailed] = useState(false);
  const [testStatus, setTestStatus] = useState("");
  const once = useSingleFlight();
  const browser = !nativeBackendReady();
  const eachMinutesValue = Math.min(240, Math.max(0, Math.round(Number(eachMinutes) || 0)));
  const changed = !sameReminders(items.map(fromDraft), saved.items) || (Boolean(saved.eachPrayer) && eachMinutesValue !== (saved.eachPrayerMinutes ?? 15));
  const toggleEach = (eachPrayer: boolean) => once.run(async () => {
    setDone(false);
    if (eachPrayer) askPermission();
    const result = await qada.setReminders({ eachPrayer, eachPrayerMinutes: eachMinutesValue });
    setFailed(!result);
  });
  const askPermission = () => {
    // Asked from the tap itself: browsers only show the prompt for a user gesture.
    if (browser && typeof Notification !== "undefined" && Notification.permission === "default") void Notification.requestPermission().catch(() => undefined);
  };
  const toggle = (enabled: boolean) => once.run(async () => {
    setDone(false);
    if (enabled) askPermission();
    const first = items.length ? undefined : [{ anchor: "time" as const, time: "20:00", minutes: 15 }];
    const result = await qada.setReminders(first ? { enabled, items: first } : { enabled });
    setFailed(!result);
    if (result && first) setItems(first.map(toDraft));
  });
  const update = (index: number, patch: Partial<ReminderDraft>) => {
    setDone(false);
    setItems((value) => value.map((item, i) => (i === index ? { ...item, ...patch } : item)));
  };
  const save = () => once.run(async () => {
    setDone(false);
    const result = await qada.setReminders(saved.eachPrayer ? { items: items.map(fromDraft), eachPrayerMinutes: eachMinutesValue } : { items: items.map(fromDraft) });
    setDone(!!result);
    setFailed(!result);
  });
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:reminders">
      <CardTitle>{t("qadaRemindersTitle")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("qadaRemindersHint")}</p>
      <Toggle checked={saved.enabled} onChange={(value) => void toggle(value)} label={t("qadaRemindersEnable")} selectorName="qada:reminders-enable" />
      {saved.enabled ? (
        <>
          <div className="flex flex-col gap-2 rounded-xl border border-border p-3" data-selector-name="qada:reminders-each">
            <Toggle checked={Boolean(saved.eachPrayer)} onChange={(value) => void toggleEach(value)} label={t("qadaRemindersEachPrayer")} selectorName="qada:reminders-each-enable" />
            <p className="text-xs text-muted-foreground">{t("qadaRemindersEachPrayerHint")}</p>
            {saved.eachPrayer ? (
              <label className="flex max-w-[14rem] flex-col gap-1 text-xs text-muted-foreground">
                {t("qadaRemindersEachPrayerMinutes")}
                <NumberInput value={eachMinutes} onChange={(value) => { setDone(false); setEachMinutes(value); }} min={0} max={240} selectorName="qada:reminders-each-minutes" />
              </label>
            ) : null}
          </div>
          {items.map((item, index) => (
            <div key={index} className="flex flex-wrap items-end gap-2" data-selector-name={`qada:reminder:${index}`}>
              <Picker
                value={item.anchor}
                onChange={(anchor) => update(index, { anchor: anchor as QadaReminderAnchor })}
                selectorName={`qada:reminder-anchor:${index}`}
                ariaLabel={t("qadaRemindersTitle")}
                className="min-w-0 flex-[1_1_10rem]"
              >
                {REMINDER_ANCHORS.map((anchor) => (
                  <option key={anchor} value={anchor}>{anchor === "time" ? t("qadaReminderAtTime") : t("qadaReminderAfterPrayer").replace("{0}", prayerLabel(t, anchor))}</option>
                ))}
              </Picker>
              <div className="min-w-0 flex-[1_1_7rem]">
                {item.anchor === "time" ? (
                  <TextInput type="time" value={item.time} onChange={(time) => update(index, { time })} selectorName={`qada:reminder-time:${index}`} />
                ) : (
                  <label className="flex flex-col gap-1 text-xs text-muted-foreground">
                    {t("qadaReminderMinutesAfter")}
                    <NumberInput value={item.minutes} onChange={(minutes) => update(index, { minutes })} min={0} max={240} selectorName={`qada:reminder-minutes:${index}`} />
                  </label>
                )}
              </div>
              <button
                type="button"
                data-selector-name={`qada:reminder-remove:${index}`}
                onClick={() => { setDone(false); setItems((value) => value.filter((_, i) => i !== index)); }}
                className="inline-flex items-center gap-1 rounded-lg border border-border px-2.5 py-2 text-sm text-muted-foreground hover:text-foreground"
                aria-label={t("qadaReminderRemove")}
              >
                <Trash2 className="h-4 w-4" aria-hidden />
              </button>
            </div>
          ))}
          <div className="flex flex-wrap items-center gap-3">
            {items.length < MAX_REMINDERS ? (
              <button
                type="button"
                data-selector-name="qada:reminder-add"
                onClick={() => { setDone(false); setItems((value) => [...value, { anchor: "isha", time: "20:00", minutes: "15" }]); }}
                className="inline-flex items-center gap-1 rounded-lg border border-border px-3 py-2 text-sm font-medium"
              >
                <Plus className="h-4 w-4" aria-hidden />
                {t("qadaReminderAdd")}
              </button>
            ) : null}
            <button
              type="button"
              data-selector-name="qada:reminders-save"
              disabled={once.pending || !changed}
              onClick={save}
              className="rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-50"
            >
              {t("save")}
            </button>
            {done && !changed ? <span className="text-sm text-muted-foreground" role="status">{t("qadaRemindersSaved")}</span> : null}
          </div>
          {browser ? <p className="text-xs text-muted-foreground">{t("qadaRemindersBrowserNote")}</p> : null}
          {/* A real reminder, as it will arrive (moved here from Settings → Notifications). */}
          <div className="flex flex-wrap items-center gap-2">
            <button
              type="button"
              data-selector-name="qada:reminders-test"
              onClick={() => { setTestStatus(""); void platformIntents.testQadaNotification().then((response) => setTestStatus(response.ok ? t("status_testQadaNotification") : t("status_error"))); }}
              className="rounded-lg border border-border px-4 py-2 text-sm font-medium hover:bg-muted"
            >
              {t("testQadaNotification")}
            </button>
            {testStatus ? <span role="status" className="text-sm text-muted-foreground">{testStatus}</span> : null}
          </div>
        </>
      ) : null}
      <CardError message={failed ? qada.error : null} />
    </Card>
  );
}

/**
 * Backup and restore. Saving a file works in browsers and on Windows; copying the text works everywhere
 * (Android's WebView ignores file downloads). Restore always shows a preview first, and can be undone right after.
 */
function BackupCard({ t, data, qada }: { t: T; data: QadaSnapshot; qada: Qada }) {
  const language = useAppStore((state) => state.language);
  const quiet = data.preferences.quietMode;
  const fileInput = useRef<HTMLInputElement>(null);
  const [copyText, setCopyText] = useState<string | null>(null);
  const [copied, setCopied] = useState(false);
  const [pasting, setPasting] = useState(false);
  const [pasted, setPasted] = useState("");
  const [candidate, setCandidate] = useState<{ json: string; preview: { backup: QadaBackupSummary; current: QadaBackupSummary } } | null>(null);
  const [previous, setPrevious] = useState<string | null>(null);
  const [status, setStatus] = useState<string | null>(null);
  const once = useSingleFlight();

  const saveFile = () => once.run(async () => {
    const result = await qada.exportBackup();
    if (!result) return;
    const url = URL.createObjectURL(new Blob([result.json], { type: "application/json" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = result.fileName;
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
  });
  const copy = () => once.run(async () => {
    setCopied(false);
    const result = await qada.exportBackup();
    if (!result) return;
    try {
      await navigator.clipboard.writeText(result.json);
      setCopyText(null);
      setCopied(true);
    } catch {
      // No clipboard access (e.g. file:// pages): show the text to copy by hand.
      setCopyText(result.json);
    }
  });
  const check = (json: string) => once.run(async () => {
    setStatus(null);
    const preview = await qada.previewBackup(json);
    setCandidate(preview ? { json, preview } : null);
  });
  const restore = () => once.run(async () => {
    if (!candidate) return;
    const before = await qada.exportBackup();
    if (!before) return;
    if (await qada.importBackup(candidate.json)) {
      setPrevious(before.json);
      setCandidate(null);
      setPasted("");
      setPasting(false);
      setStatus(t("qadaBackupRestored"));
    }
  });
  const undoRestore = () => once.run(async () => {
    if (!previous) return;
    if (await qada.importBackup(previous)) {
      setPrevious(null);
      setStatus(t("qadaBackupUndone"));
    }
  });
  const stats = (summary: QadaBackupSummary) => fill(t(quiet ? "qadaBackupStatsQuiet" : "qadaBackupStats"), {
    entries: summary.entries, periods: summary.segments, prayed: summary.prayed, left: summary.remaining,
  });
  const when = (at: string | null) => {
    if (!at) return "";
    const date = new Date(at);
    return Number.isNaN(date.getTime()) ? at : new Intl.DateTimeFormat(`${language}-u-nu-latn`, { dateStyle: "medium", timeStyle: "short" }).format(date);
  };
  const button = "flex items-center justify-center gap-1.5 rounded-xl border border-border px-3 py-2 text-sm hover:border-primary disabled:opacity-50";

  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:backup">
      <CardTitle>{t("qadaBackup")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("qadaBackupNote")}</p>
      <div className="grid gap-2 sm:grid-cols-2">
        <button type="button" disabled={once.pending} onClick={saveFile} className={button} data-selector-name="qada:backup-save">{t("qadaBackupSave")}</button>
        <button type="button" disabled={once.pending} onClick={copy} className={button} data-selector-name="qada:backup-copy">{t("qadaBackupCopy")}</button>
      </div>
      {copied ? <p className="text-xs text-muted-foreground" role="status">{t("qadaBackupCopied")}</p> : null}
      {copyText ? (
        <div className="flex flex-col gap-1">
          <span className="text-xs text-muted-foreground">{t("qadaBackupCopyFallback")}</span>
          <textarea readOnly dir="ltr" value={copyText} onFocus={(event) => event.currentTarget.select()} rows={4}
            className="w-full rounded-md border border-input bg-card p-2 font-mono text-xs" data-selector-name="qada:backup-text" />
        </div>
      ) : null}
      <div className="grid gap-2 sm:grid-cols-2">
        <button type="button" disabled={once.pending} onClick={() => fileInput.current?.click()} className={button} data-selector-name="qada:backup-choose">{t("qadaBackupChoose")}</button>
        <button type="button" disabled={once.pending} onClick={() => setPasting((value) => !value)} className={button} data-selector-name="qada:backup-paste">{t("qadaBackupPaste")}</button>
      </div>
      <input
        ref={fileInput}
        type="file"
        accept="application/json,.json"
        className="hidden"
        data-selector-name="qada:backup-file"
        onChange={(event) => {
          const file = event.currentTarget.files?.[0];
          event.currentTarget.value = "";
          if (file) void file.text().then(check);
        }}
      />
      {pasting ? (
        <div className="flex flex-col gap-2">
          <textarea dir="ltr" value={pasted} onChange={(event) => setPasted(event.currentTarget.value)} rows={4}
            className="w-full rounded-md border border-input bg-card p-2 font-mono text-xs" data-selector-name="qada:backup-input" />
          <button type="button" disabled={once.pending || !pasted.trim()} onClick={() => check(pasted)} className={cn(button, "self-start")} data-selector-name="qada:backup-check">{t("qadaBackupCheck")}</button>
        </div>
      ) : null}
      {candidate ? (
        <div className="flex flex-col gap-2 rounded-lg bg-muted/60 p-3 text-sm" data-selector-name="qada:backup-preview">
          <div className="flex flex-col gap-0.5">
            <span className="font-semibold">{fill(t("qadaBackupFrom"), { date: when(candidate.preview.backup.exportedAt) })}</span>
            <span className="text-muted-foreground">{stats(candidate.preview.backup)}</span>
          </div>
          <div className="flex flex-col gap-0.5">
            <span className="font-semibold">{t("qadaBackupHere")}</span>
            <span className="text-muted-foreground">{stats(candidate.preview.current)}</span>
          </div>
          <button type="button" disabled={once.pending} onClick={restore} className="self-start rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground disabled:opacity-60" data-selector-name="qada:backup-replace">
            {t("qadaBackupReplace")}
          </button>
        </div>
      ) : null}
      {status ? (
        <div className="flex flex-wrap items-center gap-3 text-sm" role="status" data-selector-name="qada:backup-status">
          <span>{status}</span>
          {previous ? (
            <button type="button" disabled={once.pending} onClick={undoRestore} className="inline-flex items-center gap-1.5 rounded-full px-3 py-1 font-semibold text-primary hover:bg-primary/10" data-selector-name="qada:backup-undo">
              <Undo2 className="h-4 w-4" />{t("qadaUndo")}
            </button>
          ) : null}
        </div>
      ) : null}
    </Card>
  );
}

function PreferencesCard({ t, data, qada }: { t: T; data: QadaSnapshot; qada: Qada }) {
  const prefs = data.preferences;
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:preferences">
      <CardTitle>{t("qadaPreferences")}</CardTitle>
      <p className="text-xs text-muted-foreground">{t("qadaPreferencesNote")}</p>
      <Field label={t("qadaPreset")}>
        <Picker value={prefs.preset} onChange={(preset) => qada.setPreferences({ preset: preset as typeof prefs.preset })} selectorName="qada:preset" ariaLabel={t("qadaPreset")}>
          {data.presets.map((preset) => <option key={preset} value={preset}>{t(`qadaPreset_${preset}`)}</option>)}
        </Picker>
      </Field>
      <Toggle checked={prefs.includeWitr} onChange={(includeWitr) => qada.setPreferences({ includeWitr })} label={t("qadaIncludeWitr")} selectorName="qada:pref-witr" />
      <Toggle checked={prefs.showAsDays} onChange={(showAsDays) => qada.setPreferences({ showAsDays })} label={t("qadaShowAsDays")} selectorName="qada:pref-days" />
      <div className="flex flex-col gap-1">
        <Toggle checked={prefs.quietMode} onChange={(quietMode) => qada.setPreferences({ quietMode })} label={t("qadaQuietMode")} selectorName="qada:pref-quiet" />
        <span className="text-xs text-muted-foreground">{t("qadaQuietModeSub")}</span>
      </div>
    </Card>
  );
}

function HistoryCard({ t, data, qada, onUndoable }: { t: T; data: QadaSnapshot; qada: Qada; onUndoable: (s: QadaSnapshot | null, m: string) => void }) {
  const [more, setMore] = useState<QadaHistoryRow[] | null>(null);
  const once = useSingleFlight();
  const rows = more ?? data.recent;
  useEffect(() => { setMore(null); }, [data.recent]);
  const quiet = data.preferences.quietMode;
  const visible = quiet ? rows.filter((row) => row.kind === "prayed") : rows;
  return (
    <Card className="flex flex-col gap-3" data-selector-name="qada:history">
      <CardTitle className="flex items-center gap-2"><History className="h-4 w-4" />{t("qadaHistory")}</CardTitle>
      <ul className="flex flex-col divide-y divide-border">
        {visible.map((row) => (
          <li key={row.id} className={cn("flex items-start justify-between gap-2 py-2 text-sm", row.reverted && "opacity-60")}>
            <div className="flex min-w-0 flex-col gap-0.5">
              <span className="flex flex-wrap items-center gap-x-2">
                <span className="font-medium">{t(`qadaSource_${row.source}`)}</span>
                <span className="text-xs text-muted-foreground"><Num value={row.day} /></span>
                {row.reverted ? <span className="text-xs text-muted-foreground">· {t("qadaReverted")}</span> : null}
              </span>
              <span className="flex flex-wrap gap-x-2 gap-y-0.5 text-xs">{countsLine(t, row.counts, row.kind === "owed")}</span>
              {row.note ? <bdi className="min-w-0 text-xs text-muted-foreground [overflow-wrap:anywhere]">{row.note}</bdi> : null}
            </div>
            {row.revertible ? (
              <button
                type="button"
                data-selector-name={`qada:revert:${row.id}`}
                disabled={once.pending}
                onClick={() => once.run(async () => onUndoable(await qada.revert(row.id), t("qadaRecordedRevert")))}
                className="inline-flex shrink-0 items-center gap-1 rounded-full px-2 py-1 text-xs text-muted-foreground hover:bg-muted/60 hover:text-foreground"
              >
                <RotateCcw className="h-3.5 w-3.5" />
                {t("qadaRevert")}
              </button>
            ) : null}
          </li>
        ))}
      </ul>
      {data.historyCount > rows.length ? (
        <button
          type="button"
          data-selector-name="qada:history-more"
          onClick={async () => {
            const page = await qada.history(0, rows.length + 50);
            if (page) setMore(page.items);
          }}
          className="self-start rounded-lg px-3 py-1.5 text-sm text-primary hover:bg-primary/10"
        >
          {t("qadaShowMore")}
        </button>
      ) : null}
    </Card>
  );
}
