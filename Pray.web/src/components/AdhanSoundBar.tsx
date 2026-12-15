import { useSyncExternalStore } from "react";
import { VolumeX } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { isStorePreviewLoad } from "@/storePreviewPath";
import { adhanSoundBlocked, subscribeAdhanSoundGate } from "@/native/browserPrayerAlerts";

/**
 * Browser only: shown only while an adhan that came due could not play in any open tab (none was tapped and the
 * site's autoplay is not allowed). Never in the showcase. Any tap in the page lifts it, the button is just the obvious one; the hint says how to never need it.
 */
export function AdhanSoundBar() {
  const blocked = useSyncExternalStore(subscribeAdhanSoundGate, adhanSoundBlocked, () => false);
  const t = useAppLabels();
  if (!blocked || isStorePreviewLoad) return null;
  return (
    <div role="status" data-selector-name="alerts:sound-blocked"
      className="flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-amber-500/30 bg-amber-500/10 px-4 py-2 text-sm md:px-8">
      <VolumeX className="h-4 w-4 shrink-0 text-amber-600" aria-hidden="true" />
      <span className="min-w-0 flex-1">
        <span className="font-medium">{t("adhanSoundBlockedText")}</span>{" "}
        <span className="text-muted-foreground">{t("adhanSoundAutoplayHint")}</span>
      </span>
      <button type="button" data-selector-name="alerts:sound-allow"
        className="shrink-0 rounded-md bg-primary px-3 py-1 text-sm font-medium text-primary-foreground">
        {t("adhanSoundAllowButton")}
      </button>
    </div>
  );
}
