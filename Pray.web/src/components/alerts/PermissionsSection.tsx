import { SectionBlock } from "@/components/SettingsFormControls";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { platformIntents } from "@/client/applicationClient";
import { watchPermissionChanges } from "@/native/webPlatformAdapter";
import { useEffect, useRef } from "react";
import { Check } from "lucide-react";
import { DiagnosticReportsSetting } from "@/components/DiagnosticReportsSetting";

type PermissionsSnapshot = {
  alarmMode: { title: string; status: string; description: string };
  items: { id: string; title: string; role: string; description: string; fallback: string; status: string; action: string; isGranted?: boolean; permissionState?: string }[];
};

/** What the system lets the app do, first on Alerts & system: the usual answer to "why did the adhan not sound?". */
export function PermissionsSection() {
  const t = useAppLabels();
  const { data, refresh } = useProjection<PermissionsSnapshot>("settings.getSnapshot", { section: "permissions" }, "settings.permissions");
  useEffect(() => watchPermissionChanges(() => { void refresh(true); }), [refresh]);
  // The order is decided once, when the list first shows: granting a permission must not make the list jump.
  const order = useRef<string[] | null>(null);
  if (!data) return null;
  const alarmMode = data.alarmMode ?? { title: t("permissions"), status: t("status_error"), description: "" };
  // First showing: the program's order with anything already granted at the end (a stable sort keeps the rest in
  // place). After that the same order is kept; a permission that appears later goes last.
  const items = Array.isArray(data.items) ? data.items : [];
  if (!order.current) {
    order.current = items.slice().sort((x, y) => Number(Boolean(x.isGranted)) - Number(Boolean(y.isGranted))).map((item) => item.id);
  }
  const known = order.current;
  const rank = (id: string) => { const index = known.indexOf(id); return index < 0 ? known.length : index; };
  const permissions = items.slice().sort((x, y) => rank(x.id) - rank(y.id));

  const request = (id: string) => {
    void platformIntents.requestPermission(id).then(() => refresh(true));
  };

  return (
    <div data-selector-name="permissions:page" className="flex flex-col gap-3">
      <SectionBlock title={alarmMode.title}>
        <div data-selector-name="permissions:alarm-mode" className="text-sm text-card-foreground">
          <div className="font-semibold">{alarmMode.status}</div>
          <div className="mt-1 text-xs text-muted-foreground">{alarmMode.description}</div>
        </div>
      </SectionBlock>

      <SectionBlock title={t("systemPermissions")}>
        {permissions.map((permission) => (
          <div key={permission.id} className="rounded-md border border-border bg-background p-3 text-sm text-card-foreground">
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0 flex-1">
                <div className="font-semibold">{permission.title}</div>
                <div className="mt-1 text-xs text-muted-foreground">{permission.description}</div>
                {permission.fallback ? <div className="mt-1 text-xs text-muted-foreground">{permission.fallback}</div> : null}
                {permission.isGranted ? null : <div data-selector-name={`permissions:status:${permission.id}`} className={`mt-2 text-xs font-medium ${permission.permissionState === "unsupported" ? "text-primary" : "text-red-600 dark:text-red-300"}`}>
                  {permission.isGranted ? t("permissionGranted") : permission.permissionState === "denied" ? t("permissionDenied") : permission.permissionState === "unsupported" ? t("permissionUnavailable") : t("permissionNotGranted")}
                </div>}
              </div>
              {/* Granted: nothing left to do here, so no button (it used to open the system page of a permission already given). */}
              {permission.isGranted ? (
                <span className="inline-flex shrink-0 items-center gap-1 whitespace-nowrap text-xs font-medium text-primary" data-selector-name={`permissions:granted:${permission.id}`}>
                  <Check className="h-4 w-4" aria-hidden />{t("permissionGranted")}
                </span>
              ) : permission.permissionState === "unsupported" ? null : (
                <button
                  type="button"
                  onClick={() => request(permission.id)}
                  data-selector-name={`permissions:request:${permission.id}`}
                  className="shrink-0 rounded-md bg-primary px-3 py-2 text-xs font-medium text-primary-foreground"
                >
                  {permission.action}
                </button>
              )}
            </div>
          </div>
        ))}
        {permissions.length === 0 ? <div className="text-sm text-muted-foreground">{t("status_error")}</div> : null}
      </SectionBlock>

      <SectionBlock title={t("diagnosticReports")}>
        <DiagnosticReportsSetting selectorPrefix="permissions" />
      </SectionBlock>
    </div>
  );
}
