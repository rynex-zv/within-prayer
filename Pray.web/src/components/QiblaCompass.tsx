import { useRef, useState, useEffect, useLayoutEffect } from "react";
import { cn } from "@/lib/utils";
import type { SkyGuide } from "@/domains/qibla/useSkyGuides";
import { MoonMark, ShadowMark, SunMark } from "@/components/SkyGuideIcons";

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
  /** Sun, moon and shadow, drawn on the bezel at their true azimuth so they turn with the dial. */
  sky?: SkyGuide[];
  southern?: boolean;
};

/** Compass drawing size (px) and the face inset: the bezel band between them carries the sky marks. */
const DIAL = 280;
const FACE_INSET = 24;

export function QiblaCompass({ bearing, needleRotation, compassRotation, state, visualFilter = "None", cardinalLabels, manual, onDrag, onDragEnd, sky = [], southern = false }: Props) {
  const ref = useRef<HTMLDivElement>(null);
  const [startX, setStartX] = useState<number | null>(null);
  const [dragDelta, setDragDelta] = useState(0);
  const dragDeltaRef = useRef(0);
  // No live heading: never draw a needle that looks like a direction.
  const noHeading = state === "searching" || state === "unsupported" || state === "permission" || state === "permissionMissing" || state === "noLocation";
  const muted = noHeading || state === "calibrate";
  const aligned = state === "aligned";
  const ringRotation = manual ? compassRotation - dragDelta : compassRotation;
  const labelBlocked = !noHeading && sky.some((guide) => {
    if (guide.state.kind !== "visible") return false;
    const onScreen = (((guide.state.azimuth + ringRotation) % 360) + 360) % 360;
    return Math.abs(onScreen - 180) < 16;
  });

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
      setStartX(null);
      // Keep the dragged position on screen until the saved heading comes back (see below); dropping it now
      // showed the old heading for a moment and then jumped: a visible flash on every release.
      if (finalDelta === 0) {
        dragDeltaRef.current = 0;
        setDragDelta(0);
        onDrag?.(0);
      }
      onDragEnd?.(finalDelta);
    };
    window.addEventListener("pointermove", move);
    window.addEventListener("pointerup", up);
    return () => { window.removeEventListener("pointermove", move); window.removeEventListener("pointerup", up); };
  }, [startX, onDrag, onDragEnd]);

  // The new heading has arrived: swap the held drag offset for it in the same paint, so nothing moves.
  useLayoutEffect(() => {
    if (startX !== null || dragDeltaRef.current === 0) return;
    dragDeltaRef.current = 0;
    setDragDelta(0);
    onDrag?.(0);
    // Only a new heading ends the hold.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [compassRotation]);

  // Safety net: if saving failed and no new heading comes, fall back to the saved one instead of staying offset.
  useEffect(() => {
    if (startX !== null || dragDelta === 0) return;
    const timer = window.setTimeout(() => {
      dragDeltaRef.current = 0;
      setDragDelta(0);
      onDrag?.(0);
    }, 3000);
    return () => window.clearTimeout(timer);
  }, [startX, dragDelta, onDrag]);

  const night = visualFilter === "Night";
  const filterStyle = visualFilter === "Contrast" ? { filter: "contrast(1.4) saturate(1.2)" } : undefined;

  return (
    <div
      ref={ref}
      data-selector-name="qibla:dial"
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
          muted ? "border-muted" : aligned ? "border-success shadow-[inset_0_0_12px_-5px_var(--color-success)]" : "border-border",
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
      <div className={cn("absolute inset-6 rounded-full shadow-inner", night ? "bg-background" : "bg-card")} />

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

      {/* Sky guides: on the bezel at their true azimuth, turning with the dial like the cardinal letters. */}
      {!noHeading && sky.length > 0 && (
        <div className="pointer-events-none absolute inset-0" style={{ transform: `rotate(${ringRotation}deg)` }} data-selector-name="qibla:sky-guides">
          {sky.map((guide) => guide.state.kind === "visible" && guide.id === "shadow" ? (
            <svg key="shadow-line" className="absolute inset-0" width={DIAL} height={DIAL} viewBox={`0 0 ${DIAL} ${DIAL}`} aria-hidden>
              {(() => {
                const reach = DIAL / 2 - FACE_INSET - 6;
                const length = Math.max(0.25, Math.min(1, (guide.length ?? 1) / 3)) * reach;
                const a = (guide.state.azimuth * Math.PI) / 180;
                return (
                  <line
                    x1={DIAL / 2} y1={DIAL / 2}
                    x2={DIAL / 2 + Math.sin(a) * length} y2={DIAL / 2 - Math.cos(a) * length}
                    stroke="currentColor" className="text-muted-foreground" strokeWidth="4" strokeLinecap="round" strokeDasharray="7 5" opacity="0.75"
                  />
                );
              })()}
            </svg>
          ) : null)}
          {sky.map((guide) => guide.state.kind === "visible" ? (
            <div key={guide.id} className="absolute inset-0" style={{ transform: `rotate(${guide.state.azimuth}deg)` }}>
              <span
                data-sky-guide={guide.id}
                className="absolute left-1/2 top-[1px] grid place-items-center rounded-full bg-card shadow-sm"
                style={{ transform: `translateX(-50%) rotate(${-(guide.state.azimuth + ringRotation)}deg)` }}
              >
                {guide.id === "sun" ? <SunMark size={22} />
                  : guide.id === "moon" ? <MoonMark size={22} illumination={guide.illumination ?? 1} waxing={guide.waxing ?? true} southern={southern} />
                  : <ShadowMark size={22} />}
              </span>
            </div>
          ) : null)}
        </div>
      )}

      {/* Needle */}
      <div
        className={cn("absolute inset-0", noHeading && "invisible")}
        aria-hidden={noHeading}
        // While the dial is dragged, the needle turns with it so it keeps pointing at the Qibla on the dial.
        style={{ transform: `rotate(${manual ? needleRotation - dragDelta : needleRotation}deg)` }}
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

      {/* Bearing label. The same number is shown large in the header card, so when a sky mark sits on the
          bezel right behind it the mark wins and the label steps aside. */}
      <div className={cn("absolute -bottom-1 left-1/2 -translate-x-1/2 rounded-full bg-card px-3 py-1 text-xs font-semibold shadow-sm transition-opacity", labelBlocked && "opacity-0")}>
        {Math.round(bearing)}°
      </div>
    </div>
  );
}
