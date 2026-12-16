import { useCallback, useEffect, useState } from "react";
import { executeCommand, nativeBackendReady } from "@/client/applicationClient";

/**
 * Whether this device has the "next prayer" live wallpaper (Android): the lock screen of phones that take no app
 * widgets there. True only when the app answers wallpaper.getState with supported: an older app does not know the
 * method, the browser says no. The Settings tab shows its row (Settings → Lock screen wallpaper) only then.
 */
export function useWallpaperSupported(): boolean {
  const [supported, setSupported] = useState(false);

  const load = useCallback(async () => {
    if (!nativeBackendReady()) return;
    const response = await executeCommand<{ supported?: boolean }>("wallpaper.getState");
    setSupported(response.ok && response.data?.supported === true);
  }, []);

  useEffect(() => {
    void load();
    const onVisible = () => { if (document.visibilityState === "visible") void load(); };
    document.addEventListener("visibilitychange", onVisible);
    return () => document.removeEventListener("visibilitychange", onVisible);
  }, [load]);

  return supported;
}
