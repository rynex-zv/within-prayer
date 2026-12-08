import { createFileRoute } from "@tanstack/react-router";
import { Card } from "@/components/Card";
import { SettingsHeader } from "@/components/SettingsHeader";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useQada } from "@/domains/qada/qadaClient";
import { ActivityCard, HistoryCard, useQadaUndo } from "@/components/qada/QadaCards";

/** What was recorded: the last six months at a glance, then every entry (each can be taken back). */
export const Route = createFileRoute("/qada_/history")({
  head: () => ({ meta: [] }),
  component: QadaHistoryPage,
});

function QadaHistoryPage() {
  usePageLog("qada-history");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const qada = useQada();
  const { offerUndo, toast } = useQadaUndo(t, qada);
  const data = qada.data;
  return (
    <div className="mx-auto flex w-full max-w-2xl flex-col gap-3" data-selector-name="qada-history:page" dir={direction}>
      <SettingsHeader title={t("qadaHistory")} logPage="qada.history" backTo="/qada" />
      {!data ? <div className="h-80 animate-pulse rounded-xl bg-muted" /> : !data.hasData ? (
        <Card className="text-sm text-muted-foreground">{t("qadaHistoryEmpty")}</Card>
      ) : (
        <>
          <ActivityCard t={t} data={data} />
          <HistoryCard t={t} data={data} qada={qada} onUndoable={offerUndo} />
        </>
      )}
      {toast}
    </div>
  );
}
