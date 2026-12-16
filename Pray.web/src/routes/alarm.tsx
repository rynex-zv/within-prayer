import { useEffect, useRef, useState } from "react";
import { createFileRoute, Navigate } from "@tanstack/react-router";
import { AlarmClock, Minus, Plus } from "lucide-react";

import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useProjection } from "@/hooks/useProjection";
import { executeCommand } from "@/client/applicationClient";
import { useAppStore } from "@/state/appStore";

export const Route = createFileRoute("/alarm")({
  head: () => ({ meta: [] }),
  component: AlarmPage,
});

type AlarmSnapshot = {
  isActive: boolean;
  prayerClock: string;
  delayFromBase: string;
  prayerName: string;
  reminderText: string;
  canSnooze: boolean;
  minDelayMinutes: number;
  maxDelayMinutes: number;
  selectedDelayMinutes: number;
};

type AlarmActionResult = AlarmSnapshot | { snapshot: AlarmSnapshot; closeApp: boolean };

/** Waits until the app has left /alarm and the next page has painted (two frames); gives up after a second. */
async function todayPainted(): Promise<void> {
  const frame = () => new Promise<void>((resolve) => requestAnimationFrame(() => resolve()));
  const until = Date.now() + 1000;
  while (/\/alarm\/?$/.test(window.location.pathname) && Date.now() < until) await frame();
  await frame();
  await frame();
}

function AlarmPage() {
  usePageLog("alarm");
  const { data, refresh, setData } = useProjection<AlarmSnapshot>("alarm.getSnapshot");
  // Texts come from the interface's own language file, never from the program.
  const L = useAppStore((state) => state.languageObject.labels);
  const labels = { title: L.AlarmScreenTitle, snooze: L.AlarmSnoozeButton, stop: L.AlarmStopButton, noActiveAlarm: L.AlarmNoActive, delayTemplate: L.SnoozeDelayLabel ?? "{0}" };
  const [delayMinutes, setDelayMinutes] = useState(0);
  const [submitting, setSubmitting] = useState(false);
  const [entryRefreshComplete, setEntryRefreshComplete] = useState(false);
  const alarmActiveRef = useRef(data?.isActive ?? false);

  useEffect(() => {
    if (data) {
      setDelayMinutes(data.selectedDelayMinutes);
    }
  }, [data?.selectedDelayMinutes]);

  useEffect(() => {
    alarmActiveRef.current = data?.isActive ?? false;
  }, [data?.isActive]);

  useEffect(() => {
    let cancelled = false;
    let timer = 0;
    const poll = async () => {
      await refresh(true);
      if (!cancelled) {
        setEntryRefreshComplete(true);
        timer = window.setTimeout(poll, alarmActiveRef.current ? 1000 : 10_000);
      }
    };
    // A cached inactive snapshot must never be rendered when Android has just
    // opened /alarm. Native activation happens before route navigation, so an
    // immediate query returns the authoritative active projection in one RPC.
    void poll();
    return () => {
      cancelled = true;
      window.clearTimeout(timer);
    };
  }, [refresh]);

  const run = async (method: "alarm.snooze" | "alarm.stop", payload?: { minutes: number }) => {
    if (submitting) return;
    setSubmitting(true);
    try {
      const result = await executeCommand<AlarmActionResult>(method, { ...payload, closeFromFrontend: true });
      if (!result.ok) return;
      if ("snapshot" in result.data) {
        if (result.data.closeApp) {
          // The fresh inactive snapshot hands the page to Today (below); leave only once Today is painted. Android
          // shows its last picture of the app when it is opened again: Today, not the adhan that was just stopped.
          setSubmitting(false);
          setData(result.data.snapshot);
          await todayPainted();
          await executeCommand<{ closed: boolean }>("app.close");
          return;
        }
        setData(result.data.snapshot);
      } else {
        setData(result.data);
      }
    } finally {
      setSubmitting(false);
    }
  };

  if (!data || !entryRefreshComplete || (!data.isActive && submitting)) {
    return (
      <div className="flex min-h-[70vh] flex-col items-center justify-center">
        <AlarmClock className="h-20 w-20 text-primary" aria-hidden="true" />
      </div>
    );
  }

  // With nothing ringing (opened by hand, or just stopped) the adhan screen hands the app back to Today.
  if (!data.isActive) return <Navigate to="/" replace />;

  const delayLabel = labels.delayTemplate.replace("{0}", String(delayMinutes));
  const canDecrease = data.canSnooze && delayMinutes > data.minDelayMinutes && !submitting;
  const canIncrease = data.canSnooze && delayMinutes < data.maxDelayMinutes && !submitting;

  return (
    <div className="flex min-h-[70vh] flex-col items-center justify-center gap-6 text-center">
      <div className="flex w-full items-center justify-end"><PageLog page="alarm" /></div>
      <AlarmClock className="h-20 w-20 text-primary" aria-hidden="true" />
      <div>
        <p className="text-sm font-medium text-muted-foreground">{labels.title}</p>
        <h1 className="mt-2 text-3xl font-bold">{data.prayerName}</h1>
      </div>
      <div className="text-6xl font-bold tabular-nums text-primary" dir="auto">{data.prayerClock}</div>
      {data.delayFromBase ? <p className="text-lg font-semibold">{data.delayFromBase}</p> : null}
      {data.reminderText ? <p className="max-w-sm text-sm text-muted-foreground">{data.reminderText}</p> : null}

      {data.canSnooze ? (
        <div className="flex items-center gap-4">
          <button
            type="button"
            data-selector-name="alarm.delay.decrease"
            aria-label={labels.snooze}
            disabled={!canDecrease}
            onClick={() => setDelayMinutes((value) => Math.max(data.minDelayMinutes, value - 1))}
            className="grid h-12 w-12 place-items-center rounded-full bg-secondary text-secondary-foreground disabled:opacity-40"
          >
            <Minus className="h-5 w-5" />
          </button>
          <span className="min-w-40 text-base font-semibold tabular-nums">{delayLabel}</span>
          <button
            type="button"
            data-selector-name="alarm.delay.increase"
            aria-label={labels.snooze}
            disabled={!canIncrease}
            onClick={() => setDelayMinutes((value) => Math.min(data.maxDelayMinutes, value + 1))}
            className="grid h-12 w-12 place-items-center rounded-full bg-secondary text-secondary-foreground disabled:opacity-40"
          >
            <Plus className="h-5 w-5" />
          </button>
        </div>
      ) : null}

      <div className="flex w-full max-w-sm flex-col gap-3">
        {data.canSnooze ? (
          <button
            type="button"
            data-selector-name="alarm.snooze"
            disabled={submitting}
            onClick={() => void run("alarm.snooze", { minutes: delayMinutes })}
            className="rounded-full bg-secondary px-6 py-4 text-lg font-semibold text-secondary-foreground shadow-md disabled:opacity-50"
          >
            {labels.snooze}
          </button>
        ) : null}
        <button
          type="button"
          data-selector-name="alarm.stop"
          disabled={submitting}
          onClick={() => void run("alarm.stop")}
          className="rounded-full bg-destructive px-6 py-4 text-lg font-semibold text-destructive-foreground shadow-md disabled:opacity-50"
        >
          {labels.stop}
        </button>
      </div>
    </div>
  );
}
