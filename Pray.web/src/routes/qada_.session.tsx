import { createFileRoute, useNavigate } from "@tanstack/react-router";
import { useRef, useState } from "react";
import { ArrowLeft, Check, SkipForward, Undo2 } from "lucide-react";
import { Card } from "@/components/Card";
import { Field } from "@/components/Field";
import { Toggle } from "@/components/Toggle";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { cn } from "@/lib/utils";
import { useQada, type QadaLastAction, type QadaPrayerId, type QadaSnapshot } from "@/domains/qada/qadaClient";
import { Num, fill } from "@/domains/qada/qadaText";

/** Guided qada session: a calm, focused flow for praying several qada prayers in a row (spec §7). */
export const Route = createFileRoute("/qada_/session")({
  head: () => ({ meta: [] }),
  component: QadaSessionPage,
});

type T = (key: string) => string;
type Source = "plan" | "days" | "prayer";
type Step = { prayer: QadaPrayerId; state: "open" | "done" | "skipped"; action?: QadaLastAction };

const ORDER: readonly QadaPrayerId[] = ["fajr", "dhuhr", "asr", "maghrib", "isha", "witr"];
const RAKAT: Record<QadaPrayerId, number | null> = { fajr: 2, dhuhr: 4, asr: 4, maghrib: 3, isha: 4, witr: null };
/** A session is a sitting, not a backlog: keep it to a size one can pray in one go. */
const MAX_STEPS = 200;

/** Prayers in the usual daily order, one round at a time (Fajr, Dhuhr, … then Fajr again). */
function inRounds(counts: Partial<Record<QadaPrayerId, number>>) {
  const left = { ...counts };
  const steps: QadaPrayerId[] = [];
  while (steps.length < MAX_STEPS && ORDER.some((id) => (left[id] ?? 0) > 0)) {
    for (const id of ORDER) {
      if ((left[id] ?? 0) > 0 && steps.length < MAX_STEPS) {
        steps.push(id);
        left[id]! -= 1;
      }
    }
  }
  return steps;
}

function planLeft(data: QadaSnapshot) {
  const plan = data.todayPlan;
  if (!plan || plan.rest || plan.expired || plan.finished) return {};
  const today = Object.fromEntries(data.prayers.map((prayer) => [prayer.id, prayer.prayedToday]));
  const left: Partial<Record<QadaPrayerId, number>> = {};
  for (const [id, count] of Object.entries(plan.counts) as [QadaPrayerId, number][]) {
    const open = count - (today[id] ?? 0);
    if (open > 0) left[id] = open;
  }
  return left;
}

function rakatText(t: T, prayer: QadaPrayerId, data: QadaSnapshot) {
  // Witr's count differs between schools; only the Hanafi preset (3) is stated, otherwise none is shown.
  const rakat = prayer === "witr" ? (data.preferences.preset === "hanafi" ? 3 : null) : RAKAT[prayer];
  if (rakat == null) return null;
  return rakat === 2 ? t("qadaRakatTwo") : fill(t("qadaRakat"), { n: rakat });
}

function QadaSessionPage() {
  usePageLog("qada-session");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const navigate = useNavigate();
  const qada = useQada();
  const [steps, setSteps] = useState<Step[] | null>(null);
  const [ended, setEnded] = useState(false);
  const [intention, setIntention] = useState(false);
  const back = () => void navigate({ to: "/qada" });

  if (!qada.data) return <div className="mx-auto h-80 w-full max-w-xl animate-pulse rounded-xl bg-muted" />;
  const data = qada.data;

  return (
    <div className="mx-auto flex w-full max-w-xl flex-col gap-3" data-selector-name="qada-session:page" dir={direction}>
      <div className="flex items-center gap-2">
        <button type="button" onClick={back} aria-label={t("qadaSessionBack")} data-selector-name="qada-session:back" className="rounded-full p-2 text-muted-foreground hover:bg-muted/60 hover:text-foreground">
          <ArrowLeft className="h-5 w-5 rtl:rotate-180" />
        </button>
        <h1 className="text-xl font-bold">{t("qadaSession")}</h1>
      </div>
      {qada.error ? (
        <div className="rounded-lg border border-border bg-card p-3 text-sm text-muted-foreground" data-selector-name="qada-session:error" role="status">{qada.error}</div>
      ) : null}
      {!steps ? (
        <SessionSetup t={t} data={data} intention={intention} onIntention={setIntention} onStart={(list) => { setSteps(list.map((prayer) => ({ prayer, state: "open" }))); setEnded(false); }} />
      ) : ended || steps.every((step) => step.state !== "open") ? (
        <SessionSummary t={t} steps={steps} onBack={back} />
      ) : (
        <SessionStep t={t} data={data} qada={qada} steps={steps} setSteps={(update) => setSteps((list) => (list ? update(list) : list))} intention={intention} onEnd={() => setEnded(true)} />
      )}
    </div>
  );
}

function SessionSetup({ t, data, intention, onIntention, onStart }: {
  t: T; data: QadaSnapshot; intention: boolean; onIntention: (value: boolean) => void; onStart: (steps: QadaPrayerId[]) => void;
}) {
  const fromPlan = inRounds(planLeft(data));
  const shown = data.prayers.map((prayer) => prayer.id);
  const sources: Source[] = data.todayPlan ? ["plan", "days", "prayer"] : ["days", "prayer"];
  const [source, setSource] = useState<Source>(sources[0]);
  const [days, setDays] = useState("1");
  const [prayer, setPrayer] = useState<QadaPrayerId>(shown[0] ?? "fajr");
  const [count, setCount] = useState("1");
  const clampInt = (value: string, max: number) => Math.min(Math.max(Number.parseInt(value, 10) || 0, 0), max);
  const list = source === "plan" ? fromPlan
    : source === "days" ? inRounds(Object.fromEntries(shown.map((id) => [id, clampInt(days, 40)])))
    : inRounds({ [prayer]: clampInt(count, MAX_STEPS) });
  return (
    <Card className="flex flex-col gap-4" data-selector-name="qada-session:setup">
      <p className="text-sm text-muted-foreground">{t("qadaSessionNote")}</p>
      <div className="flex flex-wrap gap-2" role="radiogroup">
        {sources.map((id) => (
          <button
            key={id}
            type="button"
            role="radio"
            aria-checked={source === id}
            data-selector-name={`qada-session:source:${id}`}
            onClick={() => setSource(id)}
            className={cn(
              "rounded-full border px-3 py-1.5 text-sm font-medium transition-colors",
              source === id ? "border-primary bg-primary/15 text-primary" : "border-border text-muted-foreground hover:text-foreground",
            )}
          >
            {t(`qadaSessionFrom_${id}`)}
          </button>
        ))}
      </div>
      {source === "plan" && !fromPlan.length ? <p className="text-sm">{t("qadaSessionPlanEmpty")}</p> : null}
      {source === "days" ? (
        <Field label={t("qadaSessionDays")}>
          <SmallNumber value={days} onChange={setDays} max={40} selectorName="qada-session:days" />
        </Field>
      ) : null}
      {source === "prayer" ? (
        <>
          <div className="flex flex-wrap gap-2">
            {shown.map((id) => (
              <button
                key={id}
                type="button"
                aria-pressed={prayer === id}
                data-selector-name={`qada-session:prayer:${id}`}
                onClick={() => setPrayer(id)}
                className={cn(
                  "rounded-full border px-3 py-1.5 text-sm font-medium transition-colors",
                  prayer === id ? "border-primary bg-primary/15 text-primary" : "border-border text-muted-foreground hover:text-foreground",
                )}
              >
                {t(id)}
              </button>
            ))}
          </div>
          <Field label={t("qadaSessionCount")}>
            <SmallNumber value={count} onChange={setCount} max={MAX_STEPS} selectorName="qada-session:count" />
          </Field>
        </>
      ) : null}
      <Toggle checked={intention} onChange={onIntention} label={t("qadaSessionIntention")} selectorName="qada-session:intention" />
      <button
        type="button"
        data-selector-name="qada-session:begin"
        disabled={!list.length}
        onClick={() => onStart(list)}
        className="inline-flex items-center justify-center gap-2 rounded-xl bg-primary px-4 py-3 text-sm font-semibold text-primary-foreground disabled:opacity-50"
      >
        {t("qadaSessionBegin")}
        {list.length ? <Num value={`· ${list.length}`} /> : null}
      </button>
    </Card>
  );
}

function SmallNumber({ value, onChange, max, selectorName }: { value: string; onChange: (value: string) => void; max: number; selectorName: string }) {
  return (
    <input
      type="number"
      inputMode="numeric"
      dir="ltr"
      min={1}
      max={max}
      value={value}
      onChange={(event) => onChange(event.currentTarget.value)}
      data-selector-name={selectorName}
      className="min-h-9 w-28 rounded-md border border-input bg-card px-3 py-2 text-sm tabular-nums text-card-foreground"
    />
  );
}

function SessionStep({ t, data, qada, steps, setSteps, intention, onEnd }: {
  t: T; data: QadaSnapshot; qada: ReturnType<typeof useQada>; steps: Step[];
  setSteps: (update: (steps: Step[]) => Step[]) => void; intention: boolean; onEnd: () => void;
}) {
  const index = steps.findIndex((step) => step.state === "open");
  const step = steps[index];
  const busy = useRef(false);
  const [pending, setPending] = useState(false);
  const lastDone = steps.map((item, at) => ({ item, at })).filter(({ item }) => item.state === "done").at(-1);
  // One request at a time: a double tap on Done records one prayer, never two.
  const guarded = async (work: () => Promise<void>) => {
    if (busy.current) return;
    busy.current = true;
    setPending(true);
    try { await work(); } finally { busy.current = false; setPending(false); }
  };
  const done = () => guarded(async () => {
    const snapshot = await qada.pray({ [step.prayer]: 1 });
    if (!snapshot?.lastAction) return;
    const action = snapshot.lastAction;
    setSteps((list) => list.map((item, at) => (at === index ? { ...item, state: "done", action } : item)));
  });
  const skip = () => setSteps((list) => list.map((item, at) => (at === index ? { ...item, state: "skipped" } : item)));
  const undoLast = () => guarded(async () => {
    if (!lastDone?.item.action) return;
    if (!(await qada.undo(lastDone.item.action))) return;
    setSteps((list) => list.map((item, at) => (at === lastDone.at ? { prayer: item.prayer, state: "open" } : item)));
  });
  const rakat = rakatText(t, step.prayer, data);
  return (
    <Card className="flex flex-col items-center gap-5 py-8 text-center" data-selector-name="qada-session:step">
      <span className="text-sm text-muted-foreground" data-selector-name="qada-session:progress">{fill(t("qadaSessionStep"), { i: index + 1, n: steps.length })}</span>
      <div className="flex flex-col items-center gap-1">
        <h2 className="text-3xl font-bold" data-selector-name="qada-session:prayer">{t(step.prayer)}</h2>
        {rakat ? <span className="text-base text-muted-foreground">{rakat}</span> : null}
      </div>
      {intention ? <p className="max-w-sm text-base leading-relaxed" data-selector-name="qada-session:intention-text">{t("qadaIntention").replace("{prayer}", t(step.prayer))}</p> : null}
      <div className="flex w-full max-w-sm flex-col gap-2">
        <button type="button" disabled={pending} onClick={done} data-selector-name="qada-session:done" className="inline-flex items-center justify-center gap-2 rounded-xl bg-primary px-4 py-3 text-base font-semibold text-primary-foreground disabled:opacity-60">
          <Check className="h-5 w-5" />{t("qadaSessionDone")}
        </button>
        <div className="grid grid-cols-2 gap-2">
          <button type="button" disabled={pending} onClick={skip} data-selector-name="qada-session:skip" className="inline-flex items-center justify-center gap-2 rounded-xl border border-border px-4 py-2.5 text-sm">
            <SkipForward className="h-4 w-4 rtl:rotate-180" />{t("qadaSessionSkip")}
          </button>
          <button type="button" disabled={pending} onClick={onEnd} data-selector-name="qada-session:end" className="rounded-xl border border-border px-4 py-2.5 text-sm">
            {t("qadaSessionEnd")}
          </button>
        </div>
        {lastDone ? (
          <button type="button" disabled={pending} onClick={undoLast} data-selector-name="qada-session:undo" className="inline-flex items-center justify-center gap-1.5 self-center rounded-full px-3 py-1 text-sm text-primary hover:bg-primary/10">
            <Undo2 className="h-4 w-4" />{t("qadaSessionUndoLast")}
          </button>
        ) : null}
      </div>
    </Card>
  );
}

function SessionSummary({ t, steps, onBack }: { t: T; steps: Step[]; onBack: () => void }) {
  const done = steps.filter((step) => step.state === "done").length;
  const skipped = steps.filter((step) => step.state === "skipped").length;
  return (
    <Card className="flex flex-col items-center gap-4 py-8 text-center" data-selector-name="qada-session:summary">
      <p className="text-lg font-semibold">{done === 1 ? t("qadaSessionSummaryOne") : fill(t("qadaSessionSummary"), { n: done })}</p>
      {skipped ? <p className="text-sm text-muted-foreground">{fill(t("qadaSessionSkipped"), { n: skipped })}</p> : null}
      <figure className="flex max-w-md flex-col gap-1 rounded-lg bg-muted/60 px-4 py-3">
        <blockquote className="text-base leading-relaxed">{t("qadaSessionMercy")}</blockquote>
        <figcaption className="text-xs text-muted-foreground">{t("qadaSessionMercyRef")}</figcaption>
      </figure>
      <button type="button" onClick={onBack} data-selector-name="qada-session:finish" className="rounded-xl bg-primary px-5 py-2.5 text-sm font-semibold text-primary-foreground">
        {t("qadaSessionBack")}
      </button>
    </Card>
  );
}
