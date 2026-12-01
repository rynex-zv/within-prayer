import { executeCommand } from "@/client/applicationClient";
import { useEffect, useState } from "react";
import type { WebUpdateSnapshot } from "@/native/webUpdateTypes";

const emptySnapshot: WebUpdateSnapshot = {
  status: "idle",
  currentVersion: "",
  latestVersion: "",
  availableVersion: "",
  required: false,
  error: "",
};

export function useWebUpdate(): WebUpdateSnapshot & { apply: () => Promise<void> } {
  const [snapshot, setSnapshot] = useState<WebUpdateSnapshot>(() => window.__prayWebUpdate?.getSnapshot() ?? window.__prayNativeWebUpdate ?? emptySnapshot);

  useEffect(() => {
    const api = window.__prayWebUpdate;
    if (api) return api.subscribe(setSnapshot);
    const onNativeUpdate = () => setSnapshot(window.__prayNativeWebUpdate ?? emptySnapshot);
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
          setSnapshot(value => ({ ...value, status: "ready", error: result.error }));
          throw new Error(result.error);
        }
      }
    },
  };
}

export function getWebUpdateSnapshot(): WebUpdateSnapshot {
  return window.__prayWebUpdate?.getSnapshot() ?? window.__prayNativeWebUpdate ?? emptySnapshot;
}
