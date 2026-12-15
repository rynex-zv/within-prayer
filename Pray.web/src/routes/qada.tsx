import { createFileRoute } from "@tanstack/react-router";
import { AppLink } from "@/components/AppLink";
import { CalendarClock, ChevronRight, History, Plus, SlidersHorizontal } from "lucide-react";
import { Card } from "@/components/Card";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useQada } from "@/domains/qada/qadaClient";
import { ActivityCard, EmptyCard, PrayersCard, SummaryCard, useQadaUndo, type T } from "@/components/qada/QadaCards";

export const Route = createFileRoute("/qada")({
  head: () => ({ meta: [] }),
  component: QadaPage,
});

/**
 * The Qada page does one job: what is left, how it has been going, and recording what was prayed today. Everything else has its own page,
 * one row each: adding missed prayers, the plan and reminders, the history, and preferences with backup.
 */
function QadaPage() {
  usePageLog("qada");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const qada = useQada();
  const { data } = qada;
  const { offerUndo, toast } = useQadaUndo(t, qada);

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

      {data.hasData ? (
        <div className="grid gap-3 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)] lg:items-start lg:gap-4">
          <div className="flex min-w-0 flex-col gap-3">
            <SummaryCard t={t} data={data} />
            <ActivityCard t={t} data={data} qada={qada} />
          </div>
          <div className="flex min-w-0 flex-col gap-3">
            <PrayersCard t={t} data={data} qada={qada} onUndoable={offerUndo} />
            <QadaMenu t={t} direction={direction} />
          </div>
        </div>
      ) : (
        <div className="mx-auto flex w-full max-w-2xl flex-col gap-3">
          <EmptyCard t={t} />
          <QadaMenu t={t} direction={direction} onlySettings />
        </div>
      )}

      {toast}
    </div>
  );
}

const MENU = [
  { to: "/qada/add", icon: Plus, title: "qadaAdd", sub: "qadaAddSub" },
  { to: "/qada/plan", icon: CalendarClock, title: "qadaPlanAndReminders", sub: "qadaPlanAndRemindersSub" },
  { to: "/qada/history", icon: History, title: "qadaHistory", sub: "qadaHistorySub" },
  { to: "/qada/settings", icon: SlidersHorizontal, title: "qadaSettings", sub: "qadaSettingsSub" },
] as const;

function QadaMenu({ t, direction, onlySettings = false }: { t: T; direction: string; onlySettings?: boolean }) {
  const rows = onlySettings ? MENU.filter((row) => row.to === "/qada/settings") : MENU;
  return (
    <Card className="divide-y divide-border p-0" data-selector-name="qada:menu">
      {rows.map(({ to, icon: Icon, title, sub }) => (
        <AppLink
          key={to}
          to={to}
          data-selector-name={`qada:menu:${to.slice(6)}`}
          className="flex w-full items-center gap-3 px-4 py-3 text-start transition-colors hover:bg-muted/60"
        >
          <span className="flex h-9 w-9 shrink-0 items-center justify-center rounded-full bg-secondary text-secondary-foreground">
            <Icon className="h-4 w-4" />
          </span>
          <span className="min-w-0 flex-1">
            <span className="block text-sm font-semibold">{t(title)}</span>
            <span className="block text-xs text-muted-foreground">{t(sub)}</span>
          </span>
          <ChevronRight className={direction === "rtl" ? "h-4 w-4 rotate-180 text-muted-foreground" : "h-4 w-4 text-muted-foreground"} />
        </AppLink>
      ))}
    </Card>
  );
}
