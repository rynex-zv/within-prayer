export type RequestablePermission = { id?: string; isGranted?: boolean; permissionState?: string; action?: string };

/**
 * The permissions "Grant permissions" still has to ask for, in list order, one at a time: not granted, something the
 * platform can grant, and not marked unavailable. Android opens one prompt or settings screen per permission.
 */
export function permissionsToRequest(items: readonly RequestablePermission[]): string[] {
  return items
    .filter((item) => item.isGranted !== true && item.permissionState !== "unsupported" && item.action?.toLowerCase() !== "unavailable")
    .map((item) => item.id?.toLowerCase() ?? "")
    .filter(Boolean);
}
