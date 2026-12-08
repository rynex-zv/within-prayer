import { createFileRoute } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { PermissionsSection } from "@/components/alerts/PermissionsSection";
import { NotificationSections } from "@/components/alerts/NotificationSections";
import { AdhanSoundLibrary } from "@/components/alerts/AdhanSoundLibrary";
import { useAppLabels } from "@/hooks/useAppLabels";

/**
 * Alerts & system: everything app-wide about the adhan that has no page of its own, in one place. A single prayer's
 * alert is changed from its bell and sheet on Today; this page holds the defaults, permissions and system options.
 */
export const Route = createFileRoute("/settings/alerts")({
  component: AlertsPage,
});

function AlertsPage() {
  const t = useAppLabels();
  return (
    <div data-selector-name="alerts:page" className="flex flex-col gap-4">
      <SettingsHeader title={t("alertsAndSystem")} logPage="settings.alerts" />
      <p className="text-sm text-muted-foreground">{t("alertsIntro")}</p>
      <PermissionsSection />
      <NotificationSections sounds={<AdhanSoundLibrary />} />
    </div>
  );
}
