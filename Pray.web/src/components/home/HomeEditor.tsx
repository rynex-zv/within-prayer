import { useRef, useState } from "react";
import { Check, Download, Upload, RotateCcw, Copy, Trash2, Plus } from "lucide-react";
import { HomeGrid, HOME_ROW_HEIGHT } from "@/components/home/HomeGrid";
import { HOME_WIDGETS } from "@/components/home/HomeWidgets";
import { WidgetExampleContext } from "@/components/home/widgetExample";
import { useDeviceClass, useHome, type HomeDeviceId, type HomeSize } from "@/domains/home/homeClient";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { cn } from "@/lib/utils";

/** Editor row height: smaller than the real Home so a whole layout fits while editing. */
const EDIT_ROW_HEIGHT: Record<HomeDeviceId, number> = { phone: 110, tablet: 120, desktop: 110, wide: 110 };
const MIN_CELL_WIDTH = 76;

/**
 * Editing Home where it is: the Edit button on Home opens this in place of the widgets, Done goes back. The device
 * being edited is this one; other devices, copying and import/export are under "More options".
 */
export function HomeEditor({ onDone }: { onDone: () => void }) {
  usePageLog("home.edit");
  const L = useAppLabels();
  const current = useDeviceClass();
  const home = useHome(true);
  const [device, setDevice] = useState<HomeDeviceId>(current);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [extraRows, setExtraRows] = useState(1);
  const [addCell, setAddCell] = useState<{ column: number; row: number } | null>(null);
  const [notice, setNotice] = useState("");
  // The size each library example shows: the one pointed at, else the widget's first size.
  const [previewSizes, setPreviewSizes] = useState<Record<string, HomeSize>>({});
  const fileInput = useRef<HTMLInputElement>(null);

  const data = home.data;
  if (!data) return <div className="h-40 animate-pulse rounded-xl bg-muted" />;
  const layout = data.devices[device];
  const selected = layout.items.find((item) => item.id === selectedId) ?? null;
  const flash = (text: string) => { setNotice(text); window.setTimeout(() => setNotice(""), 2500); };

  const add = async (widget: string, size: HomeSize) => {
    const ok = await home.addWidget(device, widget, size, addCell ?? undefined);
    if (ok) setAddCell(null);
  };

  const exportLayout = async () => {
    const result = await home.exportJson();
    if (!result) return;
    const url = URL.createObjectURL(new Blob([result.json], { type: "application/json" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = result.fileName;
    link.click();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
    try { await navigator.clipboard?.writeText(result.json); } catch { /* clipboard is optional */ }
  };

  const importLayout = async (file: File | undefined) => {
    if (!file) return;
    const ok = await home.importJson(await file.text());
    if (fileInput.current) fileInput.current.value = "";
    if (ok) flash(L("homeImported"));
  };

  const tools = (
    <details className="rounded-3xl border border-border bg-card" data-selector-name="home:more">
      <summary className="cursor-pointer px-4 py-3 text-sm font-medium">{L("homeMoreOptions")}</summary>
      <section className="flex flex-col gap-3 border-t border-border p-4">
      <div className="flex flex-col gap-1.5">
        <span className="text-xs text-muted-foreground">{L("homeDeviceHint")}</span>
        <div role="tablist" aria-label={L("homeDeviceHint")} className="flex flex-wrap rounded-2xl border border-border bg-background p-1">
          {data.deviceOrder.map((id) => (
            <button
              key={id}
              type="button"
              role="tab"
              aria-selected={device === id}
              onClick={() => { setDevice(id); setSelectedId(null); setAddCell(null); }}
              className={cn("rounded-full px-3 py-1.5 text-sm transition", device === id ? "bg-primary/15 font-semibold text-primary" : "text-muted-foreground hover:text-foreground")}
              data-selector-name={`home:device:${id}`}
            >
              {data.devices[id].label} <span dir="ltr" className="text-xs opacity-70">· {data.devices[id].columns}</span>
            </button>
          ))}
        </div>
      </div>
      <label className="flex items-center gap-2 text-sm">
        <Copy className="h-4 w-4 text-muted-foreground" />
        <span className="shrink-0">{L("homeCopyFrom")}</span>
        <select
          className="min-w-0 flex-1 rounded-lg border border-border bg-background px-2 py-1.5"
          value=""
          onChange={(event) => { if (event.target.value) void home.copyLayout(event.target.value as HomeDeviceId, device); }}
          data-selector-name="home:copy-from"
        >
          <option value="">—</option>
          {data.deviceOrder.filter((id) => id !== device).map((id) => <option key={id} value={id}>{data.devices[id].label}</option>)}
        </select>
      </label>
      <div className="grid grid-cols-2 gap-2">
        <button type="button" onClick={() => { void exportLayout(); }} className="flex items-center justify-center gap-1.5 rounded-xl border border-border py-2 text-sm hover:border-primary" data-selector-name="home:export">
          <Download className="h-4 w-4" />{L("homeExport")}
        </button>
        <button type="button" onClick={() => fileInput.current?.click()} className="flex items-center justify-center gap-1.5 rounded-xl border border-border py-2 text-sm hover:border-primary" data-selector-name="home:import">
          <Upload className="h-4 w-4" />{L("homeImport")}
        </button>
      </div>
      <input ref={fileInput} type="file" accept="application/json,.json" className="hidden" onChange={(event) => { void importLayout(event.target.files?.[0]); }} data-selector-name="home:import-file" />
      <button type="button" onClick={() => { void home.reset(device); setSelectedId(null); }} className="flex items-center justify-center gap-1.5 rounded-xl py-2 text-sm text-muted-foreground hover:text-foreground" data-selector-name="home:reset">
        <RotateCcw className="h-4 w-4" />{L("homeReset")}
      </button>
      </section>
    </details>
  );

  return (
    <div className="@container flex flex-col gap-4 pb-6" data-selector-name="settings:home">
      <header className="flex flex-wrap items-center gap-3">
        <h1 className="me-auto text-xl font-bold" data-selector-name="home:edit-title">{L("homeEditTitle")}</h1>
        <div className="flex rounded-full border border-border bg-card p-1" role="group" aria-label={L("homeScreen")}>
          {data.modes.map((mode) => (
            <button
              key={mode}
              type="button"
              aria-pressed={layout.mode === mode}
              onClick={() => { void home.setMode(device, mode); }}
              className={cn("rounded-full px-4 py-1.5 text-sm transition", layout.mode === mode ? "bg-primary/15 font-semibold text-primary" : "text-muted-foreground hover:text-foreground")}
              data-selector-name={`home:mode:${mode}`}
            >
              {L(mode === "today" ? "homeModeToday" : "homeModeCustom")}
            </button>
          ))}
        </div>
        <button type="button" onClick={onDone} className="inline-flex items-center gap-1.5 rounded-full bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground" data-selector-name="home:done">
          <Check className="h-4 w-4" aria-hidden="true" />{L("done")}
        </button>
      </header>
      {device !== current ? (
        <p className="rounded-xl bg-muted px-4 py-2 text-sm text-muted-foreground" data-selector-name="home:other-device">{L("homeEditingOtherDevice").replace("{0}", data.devices[device].label)}</p>
      ) : null}

      {home.error ? (
        <div role="alert" className="rounded-xl border border-destructive/40 bg-destructive/10 px-4 py-2 text-sm text-destructive">{home.error}</div>
      ) : null}
      {notice ? <div role="status" className="rounded-xl bg-primary/15 px-4 py-2 text-sm text-primary">{notice}</div> : null}

      {layout.mode === "today" ? (
        <section className="flex flex-col items-center gap-4 rounded-3xl border border-dashed border-border px-6 py-12 text-center" data-selector-name="home:today-locked">
          <p className="max-w-xl text-base text-muted-foreground">{L("homeTodayLocked")}</p>
          <button
            type="button"
            onClick={() => { void home.setMode(device, "custom"); }}
            className="rounded-full bg-primary px-5 py-2.5 text-sm font-semibold text-primary-foreground"
            data-selector-name="home:use-custom"
          >
            {L("homeUseCustom")}
          </button>
          <div className="w-full max-w-sm text-start">{tools}</div>
        </section>
      ) : (
      <div className="flex flex-col gap-4 @6xl:flex-row @6xl:items-start">
        <section className="min-w-0 flex-1 rounded-3xl border border-border bg-background/60 p-3" aria-label={L("homeEditLayout")}>
          <p className="mb-3 text-xs text-muted-foreground">{L("homeSwapHint")}</p>
          <div className="overflow-x-auto">
            <div style={{ minWidth: layout.columns * MIN_CELL_WIDTH }}>
              <HomeGrid
                device={layout}
                editing
                rowHeight={EDIT_ROW_HEIGHT[device]}
                extraRows={extraRows}
                selectedId={selectedId}
                onSelect={setSelectedId}
                onMove={(id, column, row) => { void home.moveWidget(device, id, column, row); }}
                onSwap={(first, second) => { void home.swapWidgets(device, first, second); }}
                onResize={(id, size) => { void home.resizeWidget(device, id, size); }}
                onAddAt={(column, row) => {
                  setAddCell({ column, row });
                  setSelectedId(null);
                  // On phones the library sits below the grid: bring it into view so the "+" visibly does something.
                  requestAnimationFrame(() => document.querySelector('[data-selector-name="home:library"]')?.scrollIntoView({ behavior: "smooth", block: "start" }));
                }}
                onRemove={(id) => { void home.removeWidget(device, id); if (selectedId === id) setSelectedId(null); }}
              />
            </div>
          </div>
          <button
            type="button"
            onClick={() => setExtraRows((rows) => rows + 1)}
            className="mt-3 w-full rounded-2xl border border-dashed border-border py-2.5 text-sm text-muted-foreground hover:border-primary hover:text-primary"
            data-selector-name="home:new-row"
          >
            + {L("homeNewRow")}
          </button>
        </section>

        <aside className="grid w-full gap-4 @3xl:grid-cols-2 @6xl:flex @6xl:w-80 @6xl:flex-col">
          {selected ? (
            <section className="flex flex-col gap-3 rounded-3xl border border-border bg-card p-4" aria-label={selected.label} data-selector-name="home:selected">
              <div className="flex items-center justify-between gap-2">
                <h2 className="font-semibold">{selected.label}</h2>
                <button
                  type="button"
                  onClick={() => { void home.removeWidget(device, selected.id); setSelectedId(null); }}
                  className="flex items-center gap-1 rounded-full border border-destructive/40 px-3 py-1 text-xs text-destructive"
                  data-selector-name="home:remove"
                >
                  <Trash2 className="h-3.5 w-3.5" />{L("homeRemove")}
                </button>
              </div>
              <span className="text-xs text-muted-foreground">{L("homeSize")}</span>
              <div className="flex flex-wrap gap-2">
                {selected.sizes.map((size) => {
                  const active = size.width === selected.width && size.height === selected.height;
                  return (
                    <button
                      key={`${size.width}x${size.height}`}
                      type="button"
                      dir="ltr"
                      aria-pressed={active}
                      onClick={() => { void home.resizeWidget(device, selected.id, size); }}
                      className={cn("rounded-full px-4 py-1.5 text-sm", active ? "bg-primary font-semibold text-primary-foreground" : "border border-border hover:border-primary")}
                      data-selector-name={`home:size:${size.width}x${size.height}`}
                    >
                      {size.width}×{size.height}
                    </button>
                  );
                })}
              </div>
            </section>
          ) : null}

          <section className="flex flex-col gap-1 rounded-3xl border border-border bg-card p-4 @3xl:col-span-2 @6xl:col-span-1" aria-label={L("homeLibrary")} data-selector-name="home:library">
            <h2 className="mb-1 text-sm font-semibold">
              {addCell ? `${L("homeAddWidget")} · ${addCell.column + 1}×${addCell.row + 1}` : L("homeLibrary")}
            </h2>
            {data.catalog.map((entry) => {
              const sizes = entry.sizesByDevice[device] ?? [];
              if (!sizes.length) return null;
              const shown = sizes.find((size) => size.width === previewSizes[entry.id]?.width && size.height === previewSizes[entry.id]?.height) ?? sizes[0];
              const point = (size: HomeSize) => setPreviewSizes((current) => ({ ...current, [entry.id]: size }));
              return (
                <div key={entry.id} className="flex min-w-0 flex-col gap-1.5 border-b border-border py-2.5 last:border-0">
                  <div className="min-w-0">
                    <div className="text-sm font-semibold">{entry.label}</div>
                    <div className="text-xs text-muted-foreground">{entry.description}</div>
                  </div>
                  <WidgetExample widget={entry.id} size={shown} rowHeight={HOME_ROW_HEIGHT[device] ?? 170} />
                  <div className="flex flex-wrap gap-1.5">
                    {sizes.map((size) => (
                      <button
                        key={`${size.width}x${size.height}`}
                        type="button"
                        dir="ltr"
                        onClick={() => { void add(entry.id, size); }}
                        onMouseEnter={() => point(size)}
                        onFocus={() => point(size)}
                        className="flex items-center gap-0.5 rounded-full bg-primary/15 px-2 py-1 text-xs font-semibold text-primary hover:bg-primary hover:text-primary-foreground"
                        aria-label={`${L("homeAddWidget")}: ${entry.label} ${size.width}×${size.height}`}
                        data-selector-name={`home:add-widget:${entry.id}:${size.width}x${size.height}`}
                      >
                        <Plus className="h-3 w-3" />{size.width}×{size.height}
                      </button>
                    ))}
                  </div>
                </div>
              );
            })}
          </section>

          {tools}
        </aside>
      </div>
      )}
    </div>
  );
}

/**
 * One cell of the example at a real Home cell's size (phone cells are about 180px wide, rows as on Home), so the
 * widget lays out exactly as it will on Home and is then only scaled down as a picture.
 */
const EXAMPLE_CELL_WIDTH = 180;
const EXAMPLE_GAP = 12;
const EXAMPLE_MAX = { width: 280, height: 190 };

/**
 * A live, scaled-down example of a library widget with the person's real data, at the size pointed at.
 * It is only a picture: `inert` keeps taps (e.g. qada +1) and focus out of it.
 */
function WidgetExample({ widget, size, rowHeight }: { widget: string; size: HomeSize; rowHeight: number }) {
  const Widget = HOME_WIDGETS[widget];
  if (!Widget) return null;
  const width = size.width * EXAMPLE_CELL_WIDTH + (size.width - 1) * EXAMPLE_GAP;
  const height = size.height * rowHeight + (size.height - 1) * EXAMPLE_GAP;
  const scale = Math.min(1, EXAMPLE_MAX.width / width, EXAMPLE_MAX.height / height);
  return (
    <div
      inert
      aria-hidden
      className="relative overflow-hidden rounded-3xl"
      style={{ width: width * scale, height: height * scale }}
      data-selector-name={`home:example:${widget}`}
    >
      <div className="pointer-events-none absolute left-0 top-0 origin-top-left" style={{ width, height, transform: `scale(${scale})` }}>
        <WidgetExampleContext.Provider value>
          <Widget width={size.width} height={size.height} />
        </WidgetExampleContext.Provider>
      </div>
    </div>
  );
}
