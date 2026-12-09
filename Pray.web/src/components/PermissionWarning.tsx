import { useEffect } from "react";
import { Link } from "@tanstack/react-router";
import { AlertTriangle } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { watchPermissionChanges } from "@/native/webPlatformAdapter";

type PermissionItem = { id: string; title: string; role?: string; isGranted?: boolean; permissionState?: string };

/**
 * Shown on Today only while a permission the adhan needs is missing (notifications, exact alarms). Everything else
 * about permissions stays out of sight; this opens the permissions page.
 */
export function PermissionWarning() {
  const t = useAppLabels();
  const { data, refresh } = useProjection<{ items?: PermissionItem[] }>("settings.getSnapshot", { section: "permissions" }, "settings.permissions", false);
  useEffect(() => watchPermissionChanges(() => { void refresh(true); }), [refresh]);
  const missing = (Array.isArray(data?.items) ? data.items : []).filter((item) =>
    item.role === "critical" && item.id !== "location" && !item.isGranted && item.permissionState !== "unsupported");
  if (missing.length === 0) return null;
  return (
    <Link
      to="/settings/permissions"
      data-selector-name="today:permission-warning"
      className="flex items-center gap-3 rounded-2xl border border-destructive/40 bg-destructive/10 p-3 text-sm"
    >
      <AlertTriangle aria-hidden="true" className="h-5 w-5 shrink-0 text-destructive" />
      <span className="min-w-0 flex-1">{t("permissionWarning").replace("{0}", missing.map((item) => item.title).join("، "))}</span>
      <span className="shrink-0 font-medium text-primary">{t("permissionWarningFix")}</span>
    </Link>
  );
}
