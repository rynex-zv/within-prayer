import { useEffect, useMemo, useRef, useState, type PointerEvent as ReactPointerEvent } from "react";
import { Plus, ArrowLeftRight, X } from "lucide-react";
import type { HomeDevice, HomeItem, HomeSize } from "@/domains/home/homeClient";
import { HOME_WIDGETS } from "@/components/home/HomeWidgets";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";
import { cn } from "@/lib/utils";

export const HOME_ROW_HEIGHT: Record<string, number> = { phone: 150, tablet: 190, desktop: 170, wide: 210 };
const GAP = 16;
const LONG_PRESS_MS = 350;
const PRESS_SLOP_PX = 8;

type Drag = {
  id: string;
  kind: "move" | "resize";
  pointerId: number;
  startX: number;
  startY: number;
  dx: number;
  dy: number;
  grabColumn: number;
  grabRow: number;
  moved: boolean;
};

type Props = {
  device: HomeDevice;
  editing?: boolean;
  rowHeight?: number;
  extraRows?: number;
  selectedId?: string | null;
  onSelect?: (id: string | null) => void;
  onMove?: (id: string, column: number, row: number) => void;
  onSwap?: (first: string, second: string) => void;
  onResize?: (id: string, size: HomeSize) => void;
  onAddAt?: (column: number, row: number) => void;
  onRemove?: (id: string) => void;
};

/**
 * The Home widget grid. Columns come from Core per device; rows grow without limit. In edit mode a widget is dragged
 * with the pointer (mouse or touch): dropped on another widget it swaps places, dropped on free cells it moves there,
 * and its corner handle snaps to the nearest size the widget allows. On a touch screen a swipe scrolls the page and a
 * widget is picked up by holding it (LONG_PRESS_MS); the corner handle resizes straight away.
 */
export function HomeGrid({ device, editing = false, rowHeight, extraRows = 0, selectedId, onSelect, onMove, onSwap, onResize, onAddAt, onRemove }: Props) {
  const L = useAppLabels();
  const rtl = useAppStore((state) => state.direction) === "rtl";
  const gridRef = useRef<HTMLDivElement>(null);
  const [drag, setDrag] = useState<Drag | null>(null);
  // A touch on a widget that may become a drag once it is held long enough; moving first means the user scrolls.
  const press = useRef<{ pointerId: number; x: number; y: number; timer: number } | null>(null);
  const cancelPress = () => {
    if (press.current) window.clearTimeout(press.current.timer);
    press.current = null;
  };
  useEffect(() => cancelPress, []);
  // While a widget is carried the page must not scroll under the finger.
  useEffect(() => {
    if (!drag) return;
    const stop = (event: TouchEvent) => { if (event.cancelable) event.preventDefault(); };
    document.addEventListener("touchmove", stop, { passive: false });
    return () => document.removeEventListener("touchmove", stop);
  }, [drag]);
  const rowH = rowHeight ?? HOME_ROW_HEIGHT[device.device] ?? 170;
  const rows = Math.max(device.rows, 1) + (editing ? Math.max(extraRows, 1) : 0);

  const occupied = useMemo(() => {
    const cells = new Map<string, string>();
    for (const item of device.items) {
      for (let r = item.row; r < item.row + item.height; r++) {
        for (let c = item.column; c < item.column + item.width; c++) cells.set(`${c}:${r}`, item.id);
      }
    }
    return cells;
  }, [device.items]);

  const metrics = () => {
    const rect = gridRef.current?.getBoundingClientRect();
    if (!rect) return null;
    const cellW = (rect.width - GAP * (device.columns - 1)) / device.columns;
    return { rect, cellW };
  };

  /** Logical cell under a viewport point (column counted from the reading-start side). */
  const cellAt = (clientX: number, clientY: number) => {
    const m = metrics();
    if (!m) return null;
    const fromStart = rtl ? m.rect.right - clientX : clientX - m.rect.left;
    return {
      column: Math.max(0, Math.min(device.columns - 1, Math.floor(fromStart / (m.cellW + GAP)))),
      row: Math.max(0, Math.floor((clientY - m.rect.top) / (rowH + GAP))),
    };
  };

  const begin = (event: ReactPointerEvent, item: HomeItem, kind: Drag["kind"]) => {
    if (!editing) return;
    event.stopPropagation();
    if (event.pointerType === "touch" && kind === "move") {
      cancelPress();
      const element = event.currentTarget as HTMLElement;
      const { pointerId, clientX, clientY } = event;
      press.current = {
        pointerId, x: clientX, y: clientY,
        timer: window.setTimeout(() => {
          press.current = null;
          navigator.vibrate?.(15);
          start(element, pointerId, clientX, clientY, item, kind);
        }, LONG_PRESS_MS),
      };
      return;
    }
    start(event.currentTarget as HTMLElement, event.pointerId, event.clientX, event.clientY, item, kind);
  };

  const start = (element: HTMLElement, pointerId: number, clientX: number, clientY: number, item: HomeItem, kind: Drag["kind"]) => {
    try { element.setPointerCapture(pointerId); } catch { /* pointer already released */ }
    const cell = cellAt(clientX, clientY);
    setDrag({
      id: item.id, kind, pointerId, startX: clientX, startY: clientY, dx: 0, dy: 0,
      grabColumn: cell ? cell.column - item.column : 0, grabRow: cell ? cell.row - item.row : 0, moved: false,
    });
    onSelect?.(item.id);
  };

  const update = (event: ReactPointerEvent) => {
    const held = press.current;
    if (held && event.pointerId === held.pointerId && Math.hypot(event.clientX - held.x, event.clientY - held.y) > PRESS_SLOP_PX) cancelPress();
    if (!drag || event.pointerId !== drag.pointerId) return;
    const dx = event.clientX - drag.startX;
    const dy = event.clientY - drag.startY;
    setDrag({ ...drag, dx, dy, moved: drag.moved || Math.hypot(dx, dy) > 6 });
  };

  const target = (() => {
    if (!drag?.moved) return null;
    const item = device.items.find((candidate) => candidate.id === drag.id);
    if (!item) return null;
    const m = metrics();
    if (!m) return null;
    if (drag.kind === "resize") {
      const width = Math.max(1, Math.round(item.width + (rtl ? -drag.dx : drag.dx) / (m.cellW + GAP)));
      const height = Math.max(1, Math.round(item.height + drag.dy / (rowH + GAP)));
      const best = [...item.sizes].sort((a, b) =>
        Math.abs(a.width - width) + Math.abs(a.height - height) - (Math.abs(b.width - width) + Math.abs(b.height - height)))[0];
      return best ? { kind: "resize" as const, item, size: best } : null;
    }
    const pointer = cellAt(drag.startX + drag.dx, drag.startY + drag.dy);
    if (!pointer) return null;
    const over = occupied.get(`${pointer.column}:${pointer.row}`);
    if (over && over !== item.id) return { kind: "swap" as const, item, other: over };
    const column = Math.max(0, Math.min(device.columns - item.width, pointer.column - drag.grabColumn));
    const row = Math.max(0, pointer.row - drag.grabRow);
    return { kind: "move" as const, item, column, row };
  })();

  const finish = (event: ReactPointerEvent) => {
    if (press.current && event.pointerId === press.current.pointerId) {
      // A short tap selects the widget, as a click does.
      const item = device.items.find((candidate) => event.target instanceof Node && gridRef.current?.querySelector(`[data-selector-name="home:item:${candidate.id}"]`)?.contains(event.target));
      cancelPress();
      if (item) onSelect?.(item.id);
      return;
    }
    if (!drag || event.pointerId !== drag.pointerId) return;
    const result = target;
    setDrag(null);
    if (!result) return;
    if (result.kind === "swap") onSwap?.(result.item.id, result.other);
    else if (result.kind === "move" && (result.column !== result.item.column || result.row !== result.item.row)) onMove?.(result.item.id, result.column, result.row);
    else if (result.kind === "resize" && (result.size.width !== result.item.width || result.size.height !== result.item.height)) onResize?.(result.item.id, result.size);
  };

  const freeCells = editing
    ? Array.from({ length: rows * device.columns }, (_, index) => ({ column: index % device.columns, row: Math.floor(index / device.columns) }))
      .filter((cell) => !occupied.has(`${cell.column}:${cell.row}`))
    : [];

  return (
    <div
      ref={gridRef}
      className="grid w-full"
      style={{ gridTemplateColumns: `repeat(${device.columns}, minmax(0, 1fr))`, gridAutoRows: `${rowH}px`, gap: GAP }}
      onPointerMove={update}
      onPointerUp={finish}
      onPointerCancel={() => { cancelPress(); setDrag(null); }}
      data-selector-name={`home:grid:${device.device}`}
    >
      {freeCells.map((cell) => (
        <button
          key={`free-${cell.column}-${cell.row}`}
          type="button"
          onClick={() => onAddAt?.(cell.column, cell.row)}
          aria-label={`${L("homeAddWidget")} ${cell.column + 1}×${cell.row + 1}`}
          className="flex items-center justify-center rounded-3xl border-[1.5px] border-dashed border-border text-muted-foreground transition hover:border-primary hover:text-primary"
          style={{ gridColumn: `${cell.column + 1} / span 1`, gridRow: `${cell.row + 1} / span 1` }}
          data-selector-name={`home:add:${cell.column}:${cell.row}`}
        >
          <Plus className="h-5 w-5" />
        </button>
      ))}

      {target?.kind === "move" ? (
        <div
          aria-hidden="true"
          className="pointer-events-none rounded-3xl border-2 border-dashed border-primary bg-primary/10"
          style={{ gridColumn: `${target.column + 1} / span ${target.item.width}`, gridRow: `${target.row + 1} / span ${target.item.height}` }}
        />
      ) : null}
      {target?.kind === "resize" ? (
        <div
          aria-hidden="true"
          className="pointer-events-none z-10 rounded-3xl border-2 border-dashed border-primary bg-primary/10"
          style={{ gridColumn: `${target.item.column + 1} / span ${Math.min(target.size.width, device.columns - target.item.column)}`, gridRow: `${target.item.row + 1} / span ${target.size.height}` }}
        >
          <span dir="ltr" className="m-3 inline-block rounded-full bg-primary px-3 py-1 text-xs font-semibold text-primary-foreground">{target.size.width}×{target.size.height}</span>
        </div>
      ) : null}

      {device.items.map((item) => {
        const Widget = HOME_WIDGETS[item.widget];
        const dragging = drag?.id === item.id && drag.kind === "move" && drag.moved;
        const swapTarget = target?.kind === "swap" && target.other === item.id;
        const selected = editing && selectedId === item.id;
        return (
          <div
            key={item.id}
            className={cn("relative min-w-0", editing && "select-none", dragging && "z-20 opacity-90")}
            style={{
              gridColumn: `${item.column + 1} / span ${item.width}`,
              gridRow: `${item.row + 1} / span ${item.height}`,
              transform: dragging ? `translate(${drag!.dx}px, ${drag!.dy}px) rotate(-1deg)` : undefined,
            }}
            data-selector-name={`home:item:${item.id}`}
          >
            {Widget ? <Widget width={item.width} height={item.height} /> : null}
            {editing ? (
              <div
                role="button"
                tabIndex={0}
                aria-label={`${item.label} ${item.width}×${item.height}`}
                aria-pressed={selected}
                onPointerDown={(event) => begin(event, item, "move")}
                onKeyDown={(event) => { if (event.key === "Enter" || event.key === " ") onSelect?.(item.id); }}
                style={{ touchAction: drag?.id === item.id ? "none" : "pan-y" }}
                className={cn(
                  "absolute inset-0 cursor-grab rounded-3xl border-2 transition active:cursor-grabbing",
                  selected ? "border-card-foreground" : "border-transparent",
                  swapTarget && "border-dashed border-primary bg-primary/15",
                )}
              >
                <span className="absolute start-3 top-3 flex items-center gap-2 rounded-full bg-background/85 px-3 py-1 text-xs font-semibold backdrop-blur">
                  {item.label}<span dir="ltr" className="text-muted-foreground">{item.width}×{item.height}</span>
                </span>
                {swapTarget ? (
                  <span className="absolute inset-0 flex items-center justify-center gap-2 text-sm font-semibold text-primary">
                    <ArrowLeftRight className="h-5 w-5" />
                  </span>
                ) : null}
                {onRemove ? (
                  <button
                    type="button"
                    aria-label={`${L("homeRemove")}: ${item.label}`}
                    onPointerDown={(event) => event.stopPropagation()}
                    onClick={(event) => { event.stopPropagation(); onRemove(item.id); }}
                    className="absolute -top-2 -end-2 z-10 flex h-8 w-8 items-center justify-center rounded-full border-[3px] border-background bg-destructive text-destructive-foreground shadow"
                    data-selector-name={`home:remove:${item.id}`}
                  >
                    <X className="h-4 w-4" />
                  </button>
                ) : null}
                {item.sizes.length > 1 ? (
                  <span
                    role="presentation"
                    title={L("homeSize")}
                    onPointerDown={(event) => begin(event, item, "resize")}
                    className={cn(
                      "absolute -bottom-2 -end-2 z-10 h-7 w-7 touch-none cursor-nwse-resize rounded-full border-[3px] border-background",
                      selected ? "bg-card-foreground" : "bg-muted-foreground/70",
                    )}
                    data-selector-name={`home:resize:${item.id}`}
                  />
                ) : null}
              </div>
            ) : null}
          </div>
        );
      })}
    </div>
  );
}
