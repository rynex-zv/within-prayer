import { useRef, useState, useEffect } from "react";
import { cn } from "@/lib/utils";

type Props = {
  bearing: number;
  needleRotation: number;
  compassRotation: number;
  state: string;
  visualFilter?: string;
  cardinalLabels: { north: string; east: string; south: string; west: string };
  manual?: boolean;
  onDrag?: (delta: number) => void;
  onDragEnd?: (delta: number) => void;
};

export function QiblaCompass({ bearing, needleRotation, compassRotation, state, visualFilter = "None", cardinalLabels, manual, onDrag, onDragEnd }: Props) {
  const ref = useRef<HTMLDivElement>(null);
  const [startX, setStartX] = useState<number | null>(null);
  const [dragDelta, setDragDelta] = useState(0);
  const dragDeltaRef = useRef(0);
  // No live heading: never draw a needle that looks like a direction.
  const noHeading = state === "searching" || state === "unsupported" || state === "permission" || state === "permissionMissing" || state === "noLocation";
  const muted = noHeading || state === "calibrate";
  const aligned = state === "aligned";
  const ringRotation = manual ? compassRotation - dragDelta : compassRotation;

  useEffect(() => {
    if (startX === null) return;
    const move = (e: PointerEvent) => {
      const delta = (e.clientX - startX) * 0.5;
      dragDeltaRef.current = delta;
      setDragDelta(delta);
      onDrag?.(delta);
    };
    const up = () => {
      const finalDelta = dragDeltaRef.current;
      dragDeltaRef.current = 0;
      setStartX(null);
      setDragDelta(0);
      onDragEnd?.(finalDelta);
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    return () => { window.removeEventListener("pointermove", move); window.removeEventListener("pointerup", up); };
  }, [startX, onDrag, onDragEnd]);

  const filterStyle =
    visualFilter === "Night" ? { filter: "brightness(0.6) saturate(0.8)" } :
    visualFilter === "Contrast" ? { filter: "contrast(1.4) saturate(1.2)" } : undefined;

  return (
    <div
      ref={ref}
      onPointerDown={manual ? (e) => setStartX(e.clientX) : undefined}
      className={cn("relative mx-auto aspect-square w-full max-w-[280px] select-none touch-none", manual && "cursor-grab active:cursor-grabbing")}
      style={filterStyle}
    >
      {/* Outer ring */}
      <div
        className={cn(
          // Only colours animate. Rotation is already smoothed by Core's filter; a CSS transition would add lag
          // and spin the long way round when the heading wraps from 359° to 0°.
          "absolute inset-0 rounded-full border-[3px] transition-[border-color,box-shadow] duration-300",
          muted ? "border-muted" : aligned ? "border-success shadow-[0_0_40px_-8px_var(--color-success)]" : "border-border",
        )}
        style={{ transform: `rotate(${ringRotation}deg)`, transformOrigin: "center" }}
      >
        {/* Tick marks */}
        {Array.from({ length: 36 }).map((_, i) => (
          <div
            key={i}
            className={cn("absolute left-1/2 top-0 h-3 w-[2px] -translate-x-1/2 origin-[1px_140px]", i % 9 === 0 ? "bg-foreground" : "bg-muted-foreground/40")}
            style={{ transform: `rotate(${i * 10}deg)` }}
          />
        ))}
        {/* Cardinals */}
      </div>

      {/* Center face */}
      <div className="absolute inset-6 rounded-full bg-card shadow-inner" />

      {/* Cardinal letters: above the face, turning with the ring, each kept upright. */}
      <div className="pointer-events-none absolute inset-0" style={{ transform: `rotate(${ringRotation}deg)` }}>
          {/* Each letter sits on the ring at its bearing (rotated about the compass centre) and is
              counter-rotated so it stays upright while the ring turns. */}
          {[
            { l: cardinalLabels.north, a: 0 }, { l: cardinalLabels.east, a: 90 }, { l: cardinalLabels.south, a: 180 }, { l: cardinalLabels.west, a: 270 },
          ].map((c) => (
            <div key={c.a} className="absolute inset-0" style={{ transform: `rotate(${c.a}deg)` }}>
              <span
                data-cardinal={c.a}
                className="absolute left-1/2 top-8 text-xs font-bold"
                style={{ transform: `translateX(-50%) rotate(${-(c.a + ringRotation)}deg)` }}
              >
                {c.l}
              </span>
            </div>
          ))}
      </div>

      {/* Needle */}
      <div
        className={cn("absolute inset-0", noHeading && "invisible")}
        aria-hidden={noHeading}
        style={{ transform: `rotate(${needleRotation}deg)` }}
      >
        <div className={cn("absolute left-1/2 top-4 h-[45%] w-1 -translate-x-1/2 rounded-full", muted ? "bg-muted-foreground" : "bg-primary")}>
          <div className={cn("absolute -top-2 left-1/2 h-0 w-0 -translate-x-1/2 border-x-[10px] border-b-[14px] border-x-transparent",
            muted ? "border-b-muted-foreground" : "border-b-primary")} />
        </div>
        {/* Kaaba marker */}
        <div className="absolute left-1/2 top-8 -translate-x-1/2 text-lg">🕋</div>
      </div>

      {/* Center dot */}
      <div className="absolute left-1/2 top-1/2 h-4 w-4 -translate-x-1/2 -translate-y-1/2 rounded-full bg-foreground" />

      {/* Bearing label */}
      <div className="absolute -bottom-1 left-1/2 -translate-x-1/2 rounded-full bg-card px-3 py-1 text-xs font-semibold shadow-sm">
        {Math.round(bearing)}°
      </div>
    </div>
  );
}
