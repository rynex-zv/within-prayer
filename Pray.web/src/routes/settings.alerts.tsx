import { createFileRoute } from "@tanstack/react-router";
import { useEffect } from "react";
import { SettingsHeader } from "@/components/SettingsHeader";
import { PermissionsSection } from "@/components/alerts/PermissionsSection";
import { NotificationSections } from "@/components/alerts/NotificationSections";
import { AdhanSoundLibrary } from "@/components/alerts/AdhanSoundLibrary";
import { useAppLabels } from "@/hooks/useAppLabels";

/**
 * Alerts & system: everything app-wide about the adhan that has no page of its own, in one place. A single prayer's
 * alert is changed from its bell and sheet on Today; this page holds the defaults, permissions and system options.
 */
type AlertsSearch = { section?: "sounds" };

export const Route = createFileRoute("/settings/alerts")({
  validateSearch: (search: Record<string, unknown>): AlertsSearch => (search.section === "sounds" ? { section: "sounds" } : {}),
  component: AlertsPage,
});

function AlertsPage() {
  const t = useAppLabels();
  const { section } = Route.useSearch();
  // From a prayer's sound picker: go straight to the sounds (download more, add your own). They load after the page.
  useEffect(() => {
    if (section !== "sounds") return;
    let tries = 0;
    const timer = window.setInterval(() => {
      const target = document.querySelector('[data-selector-name="adhan:page"]');
      if (target || ++tries > 40) { window.clearInterval(timer); target?.scrollIntoView({ block: "start" }); }
    }, 100);
    return () => window.clearInterval(timer);
  }, [section]);
  return (
    <div data-selector-name="alerts:page" className="flex flex-col gap-4">
      <SettingsHeader title={t("alertsAndSystem")} logPage="settings.alerts" />
      <p className="text-sm text-muted-foreground">{t("alertsIntro")}</p>
      <PermissionsSection />
      <NotificationSections sounds={<AdhanSoundLibrary />} />
    </div>
  );
}
