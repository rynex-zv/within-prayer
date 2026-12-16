import { createFileRoute } from "@tanstack/react-router";
import { useCallback, useEffect, useRef, useState, type PointerEvent } from "react";
import { Card } from "@/components/Card";
import { Field } from "@/components/Field";
import { SegmentedControl } from "@/components/SegmentedControl";
import { SettingsHeader } from "@/components/SettingsHeader";
import { Toggle } from "@/components/Toggle";
import { useAppLabels } from "@/hooks/useAppLabels";
import { executeCommand, nativeBackendReady, platformIntents } from "@/client/applicationClient";
import { cn } from "@/lib/utils";

export type WallpaperOptions = {
  clock: "dial" | "dial12" | "ring" | "digital" | "none";
  nextPrayer: boolean;
  times: boolean;
  hijri: boolean;
  numbers?: boolean;
  ring24?: boolean;
  face?: boolean;
  remaining?: boolean;
  backdrop: "shade" | "card" | "none";
  position: number;
  size: number;
  color: string;
};

export type WallpaperState = {
  supported: boolean;
  active: boolean;
  hasImage: boolean;
  options?: WallpaperOptions;
  screen?: { width: number; height: number };
};

const DEFAULTS: WallpaperOptions = { clock: "dial", nextPrayer: true, times: true, hijri: true, numbers: false, ring24: false, face: true, remaining: false, backdrop: "shade", position: 0.6, size: 1, color: "#FFFFFF" };
const COLORS = ["#FFFFFF", "#F5D7A1", "#F2C14E", "#7FE3C4", "#9CC9FF", "#FFB3C1"];

export const Route = createFileRoute("/settings/wallpaper")({
  component: WallpaperEditor,
});

/**
 * Lock screen wallpaper editor (Android): the phone draws the preview with the wallpaper's own code, so it is exactly
 * what the lock screen will show. Every change shows at once and is kept; drag the preview to move the clock.
 */
function WallpaperEditor() {
  const t = useAppLabels();
  const [state, setState] = useState<WallpaperState | null>(null);
  const [options, setOptions] = useState<WallpaperOptions>(DEFAULTS);
  const [image, setImage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [dragY, setDragY] = useState<number | null>(null);
  const frame = useRef<HTMLDivElement>(null);
  const latest = useRef(options);
  const rendering = useRef(false);
  const renderAgain = useRef(false);
  const saveTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);

  const loadState = useCallback(async (adoptOptions: boolean) => {
    if (!nativeBackendReady()) { setState({ supported: false, active: false, hasImage: false }); return; }
    const response = await executeCommand<WallpaperState>("wallpaper.getState");
    const next = response.ok && response.data?.supported === true ? response.data : { supported: false, active: false, hasImage: false };
    setState(next);
    if (adoptOptions && next.options) { latest.current = { ...DEFAULTS, ...next.options }; setOptions(latest.current); }
  }, []);

  // One preview in flight at a time; while it renders only the newest options wait for the next one.
  const render = useCallback(async () => {
    if (rendering.current) { renderAgain.current = true; return; }
    rendering.current = true;
    try {
      do {
        renderAgain.current = false;
        const width = Math.round(Math.min(720, (frame.current?.clientWidth ?? 360) * (globalThis.devicePixelRatio || 2)));
        const response = await executeCommand<{ image?: string | null }>("wallpaper.getPreview", { options: latest.current, width });
        if (response.ok && response.data?.image) setImage(response.data.image);
      } while (renderAgain.current);
    } finally {
      rendering.current = false;
    }
  }, []);

  useEffect(() => {
    void loadState(true).then(() => void render());
    // The system wallpaper screen and the picture picker are other apps: look again on return.
    const onVisible = () => { if (document.visibilityState === "visible") void loadState(false).then(() => void render()); };
    document.addEventListener("visibilitychange", onVisible);
    return () => {
      document.removeEventListener("visibilitychange", onVisible);
      if (saveTimer.current) clearTimeout(saveTimer.current);
    };
  }, [loadState, render]);

  const change = (patch: Partial<WallpaperOptions>, saveDelay = 350) => {
    latest.current = { ...latest.current, ...patch };
    setOptions(latest.current);
    void render();
    if (saveTimer.current) clearTimeout(saveTimer.current);
    saveTimer.current = setTimeout(() => {
      void executeCommand<WallpaperState>("wallpaper.setOptions", { options: latest.current }).then((response) => {
        if (response.ok && response.data?.supported) setState(response.data);
      });
    }, saveDelay);
  };

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    try { await action(); } finally {
      setBusy(false);
      await loadState(false);
      void render();
    }
  };

  // Drag up or down on the preview to move the clock.
  const positionAt = (event: PointerEvent<HTMLDivElement>) => {
    const box = frame.current?.getBoundingClientRect();
    if (!box) return null;
    return Math.min(0.9, Math.max(0.15, (event.clientY - box.top) / box.height));
  };
  const onDown = (event: PointerEvent<HTMLDivElement>) => {
    event.currentTarget.setPointerCapture(event.pointerId);
    const position = positionAt(event);
    if (position == null) return;
    setDragY(position);
    change({ position }, 600);
  };
  const onMove = (event: PointerEvent<HTMLDivElement>) => {
    if (dragY == null) return;
    const position = positionAt(event);
    if (position == null) return;
    setDragY(position);
    change({ position }, 600);
  };
  const onUp = () => setDragY(null);

  if (!state) return <SettingsHeader title={t("liveWallpaperTitle")} logPage="settings.wallpaper" />;
  if (!state.supported) {
    return (
      <div className="flex flex-col gap-4" data-selector-name="wallpaper:page">
        <SettingsHeader title={t("liveWallpaperTitle")} logPage="settings.wallpaper" />
        <p className="text-sm text-muted-foreground" data-selector-name="wallpaper:unsupported">{t("liveWallpaperHint")}</p>
      </div>
    );
  }

  const screenW = state.screen?.width ?? 9;
  const screenH = state.screen?.height ?? 19;
  const ratio = `${screenW} / ${screenH}`;
  const button = "rounded-md border border-border bg-card px-3 py-2 text-sm disabled:opacity-60";
  return (
    <div className="flex flex-col gap-4" data-selector-name="wallpaper:page">
      <SettingsHeader title={t("liveWallpaperTitle")} logPage="settings.wallpaper" />
      <div className="grid gap-4 md:grid-cols-[minmax(0,22rem)_minmax(0,1fr)] md:items-start">
        <div className="flex flex-col items-center gap-2 md:sticky md:top-0">
          <div
            ref={frame}
            onPointerDown={onDown}
            onPointerMove={onMove}
            onPointerUp={onUp}
            onPointerCancel={onUp}
            data-selector-name="wallpaper:preview"
            className="relative touch-none select-none overflow-hidden rounded-[2rem] border border-border bg-black"
            // Width follows the height limit, so the whole screen shows (no cropping at the top or bottom).
            style={{ aspectRatio: ratio, width: `min(100%, 22rem, calc(62vh * ${screenW} / ${screenH}))` }}
          >
            {image ? <img src={image} alt="" draggable={false} className="pointer-events-none h-full w-full object-contain" /> : null}
            {dragY != null ? <div className="pointer-events-none absolute inset-x-6 h-0.5 rounded-full bg-white/70" style={{ top: `${dragY * 100}%` }} /> : null}
          </div>
          <p className="text-center text-xs text-muted-foreground">{t("wallpaperDragHint")}</p>
        </div>

        <div className="flex flex-col gap-3">
          <Card className="flex flex-col gap-3">
            {state.active
              ? <p className="text-sm font-semibold text-primary" data-selector-name="wallpaper:active">{t("liveWallpaperActive")}</p>
              : <button type="button" disabled={busy} onClick={() => void run(platformIntents.applyWallpaper)} data-selector-name="wallpaper:apply" className="rounded-md bg-primary px-3 py-2.5 text-sm font-semibold text-primary-foreground disabled:opacity-60">
                  {t("liveWallpaperApply")}
                </button>}
            <Field label={t("wallpaperPicture")}>
              <div className="grid grid-cols-2 gap-2">
                <button type="button" disabled={busy} onClick={() => void run(platformIntents.pickWallpaperImage)} data-selector-name="wallpaper:pick-image" className={button}>
                  {t("liveWallpaperPickImage")}
                </button>
                <button type="button" disabled={busy || !state.hasImage} onClick={() => void run(() => executeCommand("wallpaper.clearImage"))} data-selector-name="wallpaper:clear-image" className={button}>
                  {t("liveWallpaperClearImage")}
                </button>
              </div>
            </Field>
          </Card>

          <Card className="flex flex-col gap-3">
            <Field label={t("wallpaperClock")}>
              <SegmentedControl
                value={options.clock}
                onChange={(clock) => change({ clock: clock as WallpaperOptions["clock"] })}
                selectorPrefix="wallpaper:clock"
                options={(["dial", "dial12", "ring", "digital", "none"] as const).map((id) => ({ id, label: t(`wallpaperClock_${id}`) }))}
              />
            </Field>
            <Field label={t("wallpaperShow")}>
              <div className="flex flex-col gap-2">
                <Toggle checked={options.nextPrayer} onChange={(nextPrayer) => change({ nextPrayer })} label={t("nextPrayer")} selectorName="wallpaper:next-prayer" />
                <Toggle checked={options.times} onChange={(times) => change({ times })} label={t("wallpaperTimes")} selectorName="wallpaper:times" />
                <Toggle checked={options.hijri} onChange={(hijri) => change({ hijri })} label={t("wallpaperHijri")} selectorName="wallpaper:hijri" />
                {options.clock === "dial" ? (
                  <Toggle checked={options.remaining === true} onChange={(remaining) => change({ remaining })} label={t("wallpaperRemaining")} selectorName="wallpaper:remaining" />
                ) : null}
                {options.clock === "dial" ? (
                  <Toggle checked={options.face !== false} onChange={(face) => change({ face })} label={t("wallpaperFace")} selectorName="wallpaper:face" />
                ) : null}
                {(options.clock === "dial" && options.face !== false) || options.clock === "dial12" ? (
                  <Toggle checked={options.numbers === true} onChange={(numbers) => change({ numbers })} label={t("wallpaperNumbers")} selectorName="wallpaper:numbers" />
                ) : null}
                {options.clock === "dial" ? (
                  <Toggle checked={options.ring24 === true} onChange={(ring24) => change({ ring24 })} label={t("wallpaperRing24")} selectorName="wallpaper:ring24" />
                ) : null}
              </div>
            </Field>
            <Field label={t("wallpaperBackdrop")}>
              <SegmentedControl
                value={options.backdrop}
                onChange={(backdrop) => change({ backdrop: backdrop as WallpaperOptions["backdrop"] })}
                selectorPrefix="wallpaper:backdrop"
                options={(["shade", "card", "none"] as const).map((id) => ({ id, label: t(`wallpaperBackdrop_${id}`) }))}
              />
            </Field>
          </Card>

          <Card className="flex flex-col gap-3">
            <Field label={t("wallpaperSize")}>
              <input
                type="range"
                min={60}
                max={150}
                step={5}
                value={Math.round(options.size * 100)}
                onChange={(event) => change({ size: Number(event.target.value) / 100 }, 600)}
                data-selector-name="wallpaper:size"
                className="w-full accent-[hsl(var(--primary))]"
              />
            </Field>
            <Field label={t("wallpaperColor")}>
              <div className="flex flex-wrap items-center gap-2">
                {COLORS.map((color) => (
                  <button
                    key={color}
                    type="button"
                    aria-label={color}
                    onClick={() => change({ color })}
                    data-selector-name={`wallpaper:color:${color.slice(1)}`}
                    className={cn("h-9 w-9 rounded-full border-2", options.color.toUpperCase() === color ? "border-primary" : "border-border")}
                    style={{ backgroundColor: color }}
                  />
                ))}
                <input
                  type="color"
                  value={options.color}
                  onChange={(event) => change({ color: event.target.value.toUpperCase() }, 600)}
                  data-selector-name="wallpaper:color:custom"
                  className="h-9 w-12 cursor-pointer rounded-md border border-border bg-card"
                />
              </div>
            </Field>
            <button type="button" onClick={() => change({ ...DEFAULTS })} data-selector-name="wallpaper:reset" className={button}>
              {t("wallpaperReset")}
            </button>
          </Card>
          <p className="text-xs text-muted-foreground">{t("liveWallpaperHint")}</p>
        </div>
      </div>
    </div>
  );
}
