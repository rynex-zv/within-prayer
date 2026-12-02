import { useCallback, useEffect, useState } from "react";
import { useConfirmedProjection } from "@/hooks/useProjection";
import { appClient } from "@/client/appClient";
import { getClientState } from "@/client/clientStore";

export type HomeDeviceId = "phone" | "tablet" | "desktop" | "wide";
export type HomeMode = "today" | "custom";
export type HomeSize = { width: number; height: number };

export type HomeItem = HomeSize & {
  id: string;
  widget: string;
  label: string;
  column: number;
  row: number;
  /** Sizes this widget may take on this device (Core filters out sizes wider than the grid). */
  sizes: HomeSize[];
};

export type HomeDevice = {
  device: HomeDeviceId;
  label: string;
  columns: number;
  mode: HomeMode;
  rows: number;
  items: HomeItem[];
};

export type HomeCatalogEntry = {
  id: string;
  label: string;
  description: string;
  sizes: HomeSize[];
  sizesByDevice: Record<HomeDeviceId, HomeSize[]>;
};

export type HomeSnapshot = {
  deviceOrder: HomeDeviceId[];
  modes: HomeMode[];
  devices: Record<HomeDeviceId, HomeDevice>;
  catalog: HomeCatalogEntry[];
};

const PROJECTION = "home.snapshot";

/** Device class from the viewport width; each class has its own independent Home layout in Core. */
export function deviceClassForWidth(width: number): HomeDeviceId {
  if (width < 700) return "phone";
  if (width < 1200) return "tablet";
  if (width < 1900) return "desktop";
  return "wide";
}

export function useDeviceClass(): HomeDeviceId {
  const [device, setDevice] = useState<HomeDeviceId>(() =>
    typeof window === "undefined" ? "phone" : deviceClassForWidth(window.innerWidth));
  useEffect(() => {
    const update = () => setDevice(deviceClassForWidth(window.innerWidth));
    window.addEventListener("resize", update);
    return () => window.removeEventListener("resize", update);
  }, []);
  return device;
}

export function useHome() {
  const data = useConfirmedProjection<HomeSnapshot>(PROJECTION);
  const [error, setError] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    await appClient.query<HomeSnapshot>({ name: "home.getSnapshot", domain: "home", projectionKey: PROJECTION });
  }, []);
  useEffect(() => { if (!getClientState().confirmed[PROJECTION]) void refresh(); }, [refresh]);

  const run = useCallback(async (name: string, payload?: unknown) => {
    setError(null);
    const result = await appClient.command<HomeSnapshot>({ name, payload, domain: "home", projectionKey: PROJECTION });
    if (!result.ok) setError(result.error.message || name);
    return result.ok;
  }, []);

  const exportJson = useCallback(async () => {
    const result = await appClient.query<{ json: string; fileName: string }>({ name: "home.export", domain: "home", projectionKey: "home.export" });
    return result.ok ? result.data : null;
  }, []);

  return {
    data,
    error,
    clearError: () => setError(null),
    refresh,
    setMode: (device: HomeDeviceId, mode: HomeMode) => run("home.setMode", { device, mode }),
    addWidget: (device: HomeDeviceId, widget: string, size?: HomeSize, cell?: { column: number; row: number }) =>
      run("home.addWidget", { device, widget, ...size, ...cell }),
    moveWidget: (device: HomeDeviceId, id: string, column: number, row: number) => run("home.moveWidget", { device, id, column, row }),
    swapWidgets: (device: HomeDeviceId, first: string, second: string) => run("home.swapWidgets", { device, first, second }),
    resizeWidget: (device: HomeDeviceId, id: string, size: HomeSize) => run("home.resizeWidget", { device, id, ...size }),
    removeWidget: (device: HomeDeviceId, id: string) => run("home.removeWidget", { device, id }),
    copyLayout: (from: HomeDeviceId, to: HomeDeviceId) => run("home.copyLayout", { from, to }),
    reset: (device: HomeDeviceId) => run("home.reset", { device }),
    importJson: (json: string) => run("home.import", { json }),
    exportJson,
  };
}
