import { isBridgeReady, mauiCall, mauiTrace } from "@/native/mauiWebberClient";

export type NativeCrashFile = { at?: string; mechanism?: string; type?: string; message?: string; stack?: string };
export type NativeDevice = { ramGb?: number; cores?: number; arch?: string; cpu?: string; osVersion?: string };
export type NativeCrashBatch = { appVersion?: string; device?: NativeDevice; crashes?: NativeCrashFile[] };

/**
 * Native crashes saved by the app before it closed, handed over once and then deleted by the app.
 * Older apps do not know the call: that is an empty answer, never an error.
 */
export async function takeNativeCrashReports(): Promise<NativeCrashBatch> {
  if (!isBridgeReady()) return {};
  try {
    const response = await mauiCall<NativeCrashBatch>("diagnostics.takeNativeCrashes", {});
    return response.ok && response.data && typeof response.data === "object" ? response.data : {};
  } catch {
    return {};
  }
}

export function traceClient(name: string, detail: Record<string, unknown> = {}): void {
  mauiTrace(name, detail);
}
