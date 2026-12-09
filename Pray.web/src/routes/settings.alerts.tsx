import { createFileRoute } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { NotificationSections } from "@/components/alerts/NotificationSections";
import { useAppLabels } from "@/hooks/useAppLabels";

/** Alerts: how they behave app-wide (kind, vibration, reminders, lock screen, Windows). Nothing else lives here. */
export const Route = createFileRoute("/settings/alerts")({
  component: AlertsPage,
});

function AlertsPage() {
  const t = useAppLabels();
  return (
    <div data-selector-name="alerts:page" className="flex flex-col gap-4">
      <SettingsHeader title={t("alertsAndSystem")} logPage="settings.alerts" />
      <NotificationSections />
    </div>
  );
}
