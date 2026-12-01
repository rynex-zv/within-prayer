import { RefreshCw } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useWebUpdate } from "@/hooks/useWebUpdate";

export function UpdateBadge() {
  const update = useWebUpdate();
  const t = useAppLabels();
  if (update.status !== "ready" && update.status !== "applying" && !(update.status === "error" && update.availableVersion)) return null;
  const label = t("webUpdateButton").replace("{0}", update.availableVersion || update.latestVersion);
  return <span data-selector-name="update:badge" role="img" aria-label={label} title={label}
    className="pointer-events-none absolute -end-1 -top-1 rounded-full bg-card text-red-500 ring-2 ring-card">
    <RefreshCw className="h-3.5 w-3.5" strokeWidth={2.5} aria-hidden="true" />
  </span>;
}
