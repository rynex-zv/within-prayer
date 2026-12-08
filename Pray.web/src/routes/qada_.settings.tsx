import { createFileRoute } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { useQada } from "@/domains/qada/qadaClient";
import { BackupCard, PreferencesCard } from "@/components/qada/QadaCards";

/** How the tracker counts and shows things, and saving or restoring its data. */
export const Route = createFileRoute("/qada_/settings")({
  head: () => ({ meta: [] }),
  component: QadaSettingsPage,
});

function QadaSettingsPage() {
  usePageLog("qada-settings");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const qada = useQada();
  const data = qada.data;
  return (
    <div className="mx-auto flex w-full max-w-2xl flex-col gap-3" data-selector-name="qada-settings:page" dir={direction}>
      <SettingsHeader title={t("qadaSettings")} logPage="qada.settings" backTo="/qada" />
      {!data ? <div className="h-80 animate-pulse rounded-xl bg-muted" /> : (
        <>
          <PreferencesCard t={t} data={data} qada={qada} />
          <BackupCard t={t} data={data} qada={qada} />
        </>
      )}
    </div>
  );
}
