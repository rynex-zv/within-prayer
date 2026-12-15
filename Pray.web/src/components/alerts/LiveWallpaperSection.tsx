import { useNavigate } from "@tanstack/react-router";
import { useCallback, useEffect, useState } from "react";
import { SectionBlock } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { executeCommand, nativeBackendReady } from "@/client/applicationClient";

type WallpaperState = { supported: boolean; active: boolean };

/**
 * The "next prayer" live wallpaper (Android): the lock screen of phones that take no app widgets there. Shown only
 * when the app answers wallpaper.getState with supported: an older app does not know the method, the browser says no.
 * The editing itself is its own page (Settings → Lock screen wallpaper).
 */
export function LiveWallpaperSection() {
  const t = useAppLabels();
  const navigate = useNavigate();
  const [state, setState] = useState<WallpaperState | null>(null);

  const load = useCallback(async () => {
    if (!nativeBackendReady()) return;
    const response = await executeCommand<WallpaperState>("wallpaper.getState");
    setState(response.ok && response.data?.supported === true ? response.data : null);
  }, []);

  useEffect(() => {
    void load();
    const onVisible = () => { if (document.visibilityState === "visible") void load(); };
    document.addEventListener("visibilitychange", onVisible);
    return () => document.removeEventListener("visibilitychange", onVisible);
  }, [load]);

  if (!state) return null;
  return (
    <SectionBlock title={t("liveWallpaperTitle")}>
      <p className="text-xs text-muted-foreground">{t("liveWallpaperHint")}</p>
      {state.active ? <p className="text-sm font-semibold text-primary" data-selector-name="wallpaper:active">{t("liveWallpaperActive")}</p> : null}
      <button type="button" onClick={() => void navigate({ to: "/settings/wallpaper" })} data-selector-name="wallpaper:edit" className="rounded-md bg-primary px-3 py-2 text-sm font-semibold text-primary-foreground">
        {t("wallpaperEdit")}
      </button>
    </SectionBlock>
  );
}
