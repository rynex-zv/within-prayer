import { executeCommand } from "@/client/applicationClient";
import { useEffect, useState } from "react";
import type { WebUpdateSnapshot } from "@/native/webUpdateTypes";
import { canReloadLegacyWindowsUpdate, legacyWindowsReloadUrl, normalizeNativeWebUpdate } from "@/native/legacyWindowsUpdate";

const emptySnapshot: WebUpdateSnapshot = {
  status: "idle",
  currentVersion: "",
  latestVersion: "",
  availableVersion: "",
  required: false,
  error: "",
};

export function useWebUpdate(): WebUpdateSnapshot & { apply: () => Promise<void> } {
  const [snapshot, setSnapshot] = useState<WebUpdateSnapshot>(() => getWebUpdateSnapshot());

  useEffect(() => {
    const api = window.__prayWebUpdate;
    if (api) return api.subscribe(setSnapshot);
    const onNativeUpdate = () => setSnapshot(getWebUpdateSnapshot());
    window.addEventListener("pray:native-web-update", onNativeUpdate);
    onNativeUpdate();
    return () => window.removeEventListener("pray:native-web-update", onNativeUpdate);
  }, []);

  return {
    ...snapshot,
    apply: async () => {
      if (window.__prayWebUpdate) await window.__prayWebUpdate.apply();
      else if (window.__prayNativeWebUpdate?.availableVersion) {
        setSnapshot(value => ({ ...value, status: "applying" }));
        const result = await executeCommand("mauiWebber.pullRemote");
        if (!result.ok) {
          const bundledVersion = document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content ?? "";
          if (canReloadLegacyWindowsUpdate(result.error, location.hostname, bundledVersion)) {
            location.replace(legacyWindowsReloadUrl(location.href));
            return;
          }
          setSnapshot(value => ({ ...value, status: "ready", error: result.error }));
          throw new Error(result.error);
        }
      }
    },
  };
}

export function getWebUpdateSnapshot(): WebUpdateSnapshot {
  if (window.__prayWebUpdate) return window.__prayWebUpdate.getSnapshot();
  const bundledVersion = document.querySelector<HTMLMetaElement>('meta[name="pray-web-version"]')?.content ?? "";
  return normalizeNativeWebUpdate(window.__prayNativeWebUpdate ?? emptySnapshot, bundledVersion);
}
