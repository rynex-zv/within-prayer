import { createFileRoute } from "@tanstack/react-router";
import { Card } from "@/components/Card";
import { SettingsHeader } from "@/components/SettingsHeader";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useQada } from "@/domains/qada/qadaClient";
import { PlanCard, RemindersCard } from "@/components/qada/QadaCards";

/** How much to make up each day, and the gentle reminders that follow that plan. */
export const Route = createFileRoute("/qada_/plan")({
  head: () => ({ meta: [] }),
  component: QadaPlanPage,
});

function QadaPlanPage() {
  usePageLog("qada-plan");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const qada = useQada();
  const data = qada.data;
  return (
    <div className="mx-auto flex w-full max-w-2xl flex-col gap-3" data-selector-name="qada-plan:page" dir={direction}>
      <SettingsHeader title={t("qadaPlanAndReminders")} logPage="qada.plan" backTo="/qada" />
      {!data ? <div className="h-80 animate-pulse rounded-xl bg-muted" /> : !data.hasData ? (
        <Card className="text-sm text-muted-foreground">{t("qadaPlanNeedsData")}</Card>
      ) : (
        <>
          {data.plan ? <PlanCard t={t} data={data} qada={qada} /> : null}
          <RemindersCard t={t} data={data} qada={qada} />
        </>
      )}
    </div>
  );
}
