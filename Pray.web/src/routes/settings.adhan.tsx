import { createFileRoute } from "@tanstack/react-router";
import { SettingsHeader } from "@/components/SettingsHeader";
import { AdhanSoundLibrary } from "@/components/alerts/AdhanSoundLibrary";
import { useAppLabels } from "@/hooks/useAppLabels";

/** Adhan sounds: download more, add your own, the volume. Opened from a prayer's sound picker on Today. */
export const Route = createFileRoute("/settings/adhan")({
  component: AdhanSoundsPage,
});

function AdhanSoundsPage() {
  const t = useAppLabels();
  return (
    <div className="flex flex-col gap-3">
      <SettingsHeader title={t("adhanSounds")} logPage="settings.adhan" backTo="/" />
      <AdhanSoundLibrary />
    </div>
  );
}
