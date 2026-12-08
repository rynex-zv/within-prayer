import { createFileRoute } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { PermissionsSection } from "@/components/alerts/PermissionsSection";
import { useAppLabels } from "@/hooks/useAppLabels";

/** What the system lets the app do. Opened from the warning on Today when something stops the adhan. */
export const Route = createFileRoute("/settings/permissions")({
  component: PermissionsPage,
});

function PermissionsPage() {
  const t = useAppLabels();
  return (
    <div className="flex flex-col gap-3">
      <SettingsHeader title={t("permissions")} logPage="settings.permissions" backTo="/" />
      <PermissionsSection />
    </div>
  );
}
