import { useEffect, useSyncExternalStore } from "react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { checkHealth, getDiagnosticsState, setConsent, subscribeDiagnostics } from "@/diagnostics/reporter";

/**
 * The opt-in for anonymous crash and performance reports, on Permissions and in About.
 * Stays off (and cannot be turned on) while the report service does not answer its health check.
 */
export function DiagnosticReportsSetting({ selectorPrefix }: { selectorPrefix: string }) {
  const t = useAppLabels();
  const { consent, availability } = useSyncExternalStore(subscribeDiagnostics, getDiagnosticsState, getDiagnosticsState);
  useEffect(() => { void checkHealth(); }, []);
  const available = availability === "available";
  const status = availability === "unavailable" ? t("diagnosticReportsUnavailable")
    : !available ? t("diagnosticReportsChecking")
    : "";

  return (
    <div className="grid gap-2" data-selector-name={`${selectorPrefix}:diagnostic-reports`}>
      <label className={`flex items-start gap-3 rounded-md border border-border bg-card px-3 py-2 text-sm text-card-foreground ${available ? "cursor-pointer" : "opacity-60"}`}>
        <input
          type="checkbox"
          checked={available && consent}
          disabled={!available}
          onChange={(event) => setConsent(event.currentTarget.checked)}
          data-selector-name={`${selectorPrefix}:diagnostic-reports-toggle`}
          className="mt-0.5 h-5 w-5 shrink-0 accent-primary"
        />
        <span className="min-w-0">{t("sendDiagnosticReports")}</span>
      </label>
      <p className="text-xs text-muted-foreground">{t("diagnosticReportsHint")}</p>
      {status ? <p role="status" className="text-xs font-medium text-muted-foreground" data-selector-name={`${selectorPrefix}:diagnostic-reports-status`}>{status}</p> : null}
    </div>
  );
}
