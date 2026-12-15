import { useMemo, useRef, useState } from "react";
import { Plus, Minus, Navigation2 } from "lucide-react";
import type { SkyGuide } from "@/domains/qibla/useSkyGuides";
import { MoonMark, ShadowMark, SunMark } from "@/components/SkyGuideIcons";
import { openOutside } from "@/components/AppLink";

type Props = {
  size?: number;
  latitude: number;
  longitude: number;
  bearing: number;
  locationTitle: string;
  labels: {
    zoomIn: string;
    zoomOut: string;
    attribution: string;
    rotate: string;
    resetNorth: string;
  };
  /** Sun, moon and shadow drawn as rays from the user's position at their true azimuth. */
  sky?: SkyGuide[];
  southern?: boolean;
};

const KAABA_LAT = 21.4225241;
const KAABA_LON = 39.8261818;
const TILE_SIZE = 256;
const MIN_ZOOM = 2;
/** OpenStreetMap's standard tiles go to 19: street level, where buildings show which way to face. */
const MAX_ZOOM = 19;
const DEFAULT_ZOOM = 6;
const DEFAULT_VIEW = 320;
/** Height kept under the map for the rotation slider, so the whole block still fits the size it is given. */
const SLIDER_ROW = 48;

type Vec3 = { x: number; y: number; z: number };
type Point = { x: number; y: number };

function project(lat: number, lon: number, zoom: number): Point {
  const scale = TILE_SIZE * 2 ** zoom;
  const x = ((lon + 180) / 360) * scale;
  const latRad = (lat * Math.PI) / 180;
  const y = ((1 - Math.log(Math.tan(latRad) + 1 / Math.cos(latRad)) / Math.PI) / 2) * scale;
  return { x, y };
}

function toXYZ(lat: number, lon: number): Vec3 {
  const φ = (lat * Math.PI) / 180;
  const λ = (lon * Math.PI) / 180;
  return { x: Math.cos(φ) * Math.cos(λ), y: Math.cos(φ) * Math.sin(λ), z: Math.sin(φ) };
}

function fromXYZ(p: Vec3): { lat: number; lon: number } {
  const lat = (Math.atan2(p.z, Math.sqrt(p.x * p.x + p.y * p.y)) * 180) / Math.PI;
  const lon = (Math.atan2(p.y, p.x) * 180) / Math.PI;
  return { lat, lon };
}

function slerp(a: Vec3, b: Vec3, t: number): Vec3 {
  const dot = Math.max(-1, Math.min(1, a.x * b.x + a.y * b.y + a.z * b.z));
  const omega = Math.acos(dot);
  if (omega < 1e-6) return a;
  const s1 = Math.sin((1 - t) * omega) / Math.sin(omega);
  const s2 = Math.sin(t * omega) / Math.sin(omega);
  return { x: a.x * s1 + b.x * s2, y: a.y * s1 + b.y * s2, z: a.z * s1 + b.z * s2 };
}

function normalizeTile(v: number, zoom: number) {
  const m = 2 ** zoom;
  return ((v % m) + m) % m;
}

function clipSegment(from: Point, to: Point, w: number, h: number): [Point, Point] | null {
  const dx = to.x - from.x;
  const dy = to.y - from.y;
  let enter = 0;
  let exit = 1;
  const edges: [number, number][] = [[-dx, from.x], [dx, w - from.x], [-dy, from.y], [dy, h - from.y]];
  for (const [p, q] of edges) {
    if (p === 0) {
      if (q < 0) return null;
      continue;
    }
    const t = q / p;
    if (p < 0) enter = Math.max(enter, t);
    else exit = Math.min(exit, t);
    if (enter > exit) return null;
  }
  return [
    { x: from.x + dx * enter, y: from.y + dy * enter },
    { x: from.x + dx * exit, y: from.y + dy * exit },
  ];
}

const normalizeRotation = (deg: number) => ((((deg + 180) % 360) + 360) % 360) - 180;

export function QiblaMap({ latitude, longitude, bearing, locationTitle, labels, size = DEFAULT_VIEW, sky = [], southern = false }: Props) {
  // Square viewport in CSS px; desktop passes the space it has so the map fills its card. The slider row is
  // taken from that space so the block never grows past what it was given.
  const VIEW = Math.max(200, Math.round(size) - SLIDER_ROW);
  // The tiles live on a larger square that is rotated inside the viewport; its diagonal must cover the corners.
  const FRAME = Math.ceil(VIEW * Math.SQRT2) + 2;
  const inset = (VIEW - FRAME) / 2;
  const [zoom, setZoom] = useState(DEFAULT_ZOOM);
  const [rotation, setRotation] = useState(0);
  const [pan, setPan] = useState<Point>({ x: 0, y: 0 });
  const drag = useRef<{ pointerId: number; x: number; y: number; pan: Point } | null>(null);
  // Double tap / double click on the rotation row puts north back up. Touch browsers do not reliably send
  // dblclick for a range input, so taps are timed by hand.
  const lastTap = useRef(0);
  const resetOnDoubleTap = () => {
    const now = Date.now();
    if (now - lastTap.current < 350) {
      setRotation(0);
      lastTap.current = 0;
    } else {
      lastTap.current = now;
    }
  };
  const valid =
    Number.isFinite(latitude) &&
    Number.isFinite(longitude) &&
    (latitude !== 0 || longitude !== 0);

  const geometry = useMemo(() => {
    if (!valid) return null;
    const userWorld = project(latitude, longitude, zoom);
    const kaabaWorld = project(KAABA_LAT, KAABA_LON, zoom);
    const originX = userWorld.x - FRAME / 2 - pan.x;
    const originY = userWorld.y - FRAME / 2 - pan.y;
    const worldWidth = TILE_SIZE * 2 ** zoom;
    const userPx = { x: userWorld.x - originX, y: userWorld.y - originY };

    // pick the kaaba copy nearest the user (handle antimeridian)
    let kaabaX = kaabaWorld.x;
    while (kaabaX - userWorld.x > worldWidth / 2) kaabaX -= worldWidth;
    while (kaabaX - userWorld.x < -worldWidth / 2) kaabaX += worldWidth;
    const kaabaPx: Point = { x: kaabaX - originX, y: kaabaWorld.y - originY };

    // tiles
    const startTileX = Math.floor(originX / TILE_SIZE);
    const startTileY = Math.floor(originY / TILE_SIZE);
    const endTileX = Math.floor((originX + FRAME) / TILE_SIZE);
    const endTileY = Math.floor((originY + FRAME) / TILE_SIZE);
    const tiles: { key: string; url: string; left: number; top: number }[] = [];
    for (let ty = startTileY; ty <= endTileY; ty++) {
      for (let tx = startTileX; tx <= endTileX; tx++) {
        const nx = normalizeTile(tx, zoom);
        if (ty < 0 || ty >= 2 ** zoom) continue;
        tiles.push({
          key: `${zoom}:${tx}:${ty}`,
          url: `https://tile.openstreetmap.org/${zoom}/${nx}/${ty}.png`,
          left: tx * TILE_SIZE - originX,
          top: ty * TILE_SIZE - originY,
        });
      }
    }

    // Great-circle waypoints, dense near the user: at street zoom the first few metres decide which way
    // the line leaves the marker, and a straight chord over a long first step would bend it.
    const a = toXYZ(latitude, longitude);
    const b = toXYZ(KAABA_LAT, KAABA_LON);
    const N = 160;
    const path: Point[] = [];
    let prevX: number | null = null;
    for (let i = 0; i <= N; i++) {
      const p = slerp(a, b, (i / N) ** 2.5);
      const ll = fromXYZ(p);
      const w = project(ll.lat, ll.lon, zoom);
      let px = w.x - originX;
      if (prevX !== null) {
        while (px - prevX > worldWidth / 2) px -= worldWidth;
        while (px - prevX < -worldWidth / 2) px += worldWidth;
      }
      prevX = px;
      path.push({ x: px, y: w.y - originY });
    }

    const inFrame = (p: Point) => p.x >= 0 && p.x <= FRAME && p.y >= 0 && p.y <= FRAME;
    const kaabaVisible = inFrame(kaabaPx);

    const visible: Point[] = [];
    for (let i = 1; i < path.length; i++) {
      const clipped = clipSegment(path[i - 1], path[i], FRAME, FRAME);
      if (!clipped) continue;
      if (visible.length === 0) {
        visible.push(clipped[0]);
      }
      visible.push(clipped[1]);
    }

    return { tiles, userPx, kaabaPx, kaabaVisible, path: visible, userVisible: inFrame(userPx) };
  }, [latitude, longitude, zoom, pan.x, pan.y, valid, FRAME]);

  if (!valid || !geometry) {
    return (
      <div className="flex h-72 items-center justify-center rounded-2xl bg-muted/50 text-sm text-muted-foreground">
        —
      </div>
    );
  }

  const { tiles, userPx, kaabaPx, kaabaVisible, path, userVisible } = geometry;
  const d = path.map((p, i) => `${i === 0 ? "M" : "L"} ${p.x.toFixed(1)} ${p.y.toFixed(1)}`).join(" ");
  const theta = (rotation * Math.PI) / 180;
  const changeZoom = (step: number) => {
    const next = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, zoom + step));
    if (next === zoom) return;
    // Keep what is in the middle of the view in the middle.
    const factor = 2 ** (next - zoom);
    setPan((current) => ({ x: current.x * factor, y: current.y * factor }));
    setZoom(next);
  };
  const rayLength = VIEW * 0.36;
  const visibleSky = sky.filter((guide) => guide.state.kind === "visible");

  return (
    <div className="mx-auto flex flex-col items-stretch gap-2" style={{ width: VIEW }} data-selector-name="qibla:map">
    <div
      className="relative overflow-hidden rounded-2xl border border-border bg-muted shadow-inner"
      style={{ width: VIEW, height: VIEW, touchAction: "none" }}
      onPointerDown={(event) => {
        event.currentTarget.setPointerCapture(event.pointerId);
        drag.current = { pointerId: event.pointerId, x: event.clientX, y: event.clientY, pan };
      }}
      onPointerMove={(event) => {
        const start = drag.current;
        if (!start || start.pointerId !== event.pointerId) return;
        // The drag is on screen; the map underneath is turned, so turn the movement back into map axes.
        const dx = event.clientX - start.x;
        const dy = event.clientY - start.y;
        setPan({
          x: start.pan.x + dx * Math.cos(theta) + dy * Math.sin(theta),
          y: start.pan.y - dx * Math.sin(theta) + dy * Math.cos(theta),
        });
      }}
      onPointerUp={(event) => {
        if (drag.current?.pointerId === event.pointerId) drag.current = null;
        event.currentTarget.releasePointerCapture(event.pointerId);
      }}
      onPointerCancel={() => { drag.current = null; }}
    >
      {/* Rotated layer: tiles, path, markers and sky rays all turn together around the viewport centre. */}
      <div
        className="absolute"
        style={{ left: inset, top: inset, width: FRAME, height: FRAME, transform: `rotate(${rotation}deg)`, transformOrigin: "center" }}
      >
        {tiles.map((t) => (
          <img
            key={t.key}
            src={t.url}
            alt=""
            draggable={false}
            // max-w-none: the global img rule (max-width: 100%) shrank tiles on maps narrower than a tile,
            // leaving dark stripes between them.
            className="absolute max-w-none select-none opacity-95"
            style={{ left: t.left, top: t.top, width: TILE_SIZE, height: TILE_SIZE }}
          />
        ))}

        <svg className="pointer-events-none absolute inset-0" width={FRAME} height={FRAME} aria-hidden>
          <defs>
            <marker id="qibla-arrow" viewBox="0 0 12 12" refX="9" refY="6" markerWidth="7" markerHeight="7" orient="auto">
              <path d="M0 0 L12 6 L0 12 L3 6 Z" fill="var(--color-primary)" />
            </marker>
          </defs>
          {/* Sky rays from the user's position at the true azimuth (Mercator keeps directions). */}
          {visibleSky.map((guide) => {
            if (guide.state.kind !== "visible") return null;
            const az = (guide.state.azimuth * Math.PI) / 180;
            return (
              <line
                key={guide.id}
                x1={userPx.x}
                y1={userPx.y}
                x2={userPx.x + Math.sin(az) * rayLength}
                y2={userPx.y - Math.cos(az) * rayLength}
                stroke={guide.id === "sun" ? "#f5b301" : guide.id === "moon" ? "#c9d6e3" : "#26323d"}
                strokeWidth="3"
                strokeLinecap="round"
                strokeDasharray={guide.id === "shadow" ? "7 5" : "2 6"}
                style={{ filter: "drop-shadow(0 1px 1px rgba(0,0,0,0.45))" }}
              />
            );
          })}
          <path
            d={d}
            fill="none"
            stroke="var(--color-primary)"
            strokeWidth="3.5"
            strokeLinecap="round"
            strokeLinejoin="round"
            markerEnd={path.length > 1 ? "url(#qibla-arrow)" : undefined}
            style={{ filter: "drop-shadow(0 1px 2px rgba(0,0,0,0.35))" }}
          />
        </svg>

        {visibleSky.map((guide) => {
          if (guide.state.kind !== "visible") return null;
          const az = (guide.state.azimuth * Math.PI) / 180;
          return (
            <span
              key={guide.id}
              data-sky-guide={guide.id}
              className="pointer-events-none absolute z-10 grid place-items-center rounded-full bg-card/90 p-0.5 shadow"
              style={{
                left: userPx.x + Math.sin(az) * rayLength,
                top: userPx.y - Math.cos(az) * rayLength,
                transform: `translate(-50%, -50%) rotate(${-rotation}deg)`,
              }}
            >
              {guide.id === "sun" ? <SunMark size={20} />
                : guide.id === "moon" ? <MoonMark size={20} illumination={guide.illumination ?? 1} waxing={guide.waxing ?? true} southern={southern} />
                : <ShadowMark size={20} />}
            </span>
          );
        })}

        {/* The user's position: a small dot so the streets around it stay readable. */}
        {userVisible ? (
          <div
            className="pointer-events-none absolute z-10"
            style={{ left: userPx.x, top: userPx.y, transform: "translate(-50%, -50%)" }}
            data-selector-name="qibla:map:user"
          >
            <div className="absolute left-1/2 top-1/2 h-7 w-7 -translate-x-1/2 -translate-y-1/2 rounded-full bg-primary/25" />
            <div className="relative h-3.5 w-3.5 rounded-full bg-primary shadow ring-2 ring-white" />
          </div>
        ) : null}

        {kaabaVisible ? (
          <div
            className="pointer-events-none absolute z-10 flex h-9 w-9 items-center justify-center rounded-full bg-card text-lg shadow-lg ring-2 ring-primary"
            style={{ left: kaabaPx.x, top: kaabaPx.y, transform: `translate(-50%, -50%) rotate(${-rotation}deg)` }}
          >
            🕋
          </div>
        ) : null}
      </div>

      {/* soft radial vignette */}
      <div
        className="pointer-events-none absolute inset-0"
        style={{
          background:
            "radial-gradient(circle at center, transparent 55%, color-mix(in oklab, var(--color-background) 45%, transparent) 100%)",
        }}
      />

      {/* zoom controls and the north arrow (tap: north up again) */}
      <div
        className="absolute right-2 top-2 z-20 flex flex-col gap-1"
        onPointerDown={(event) => event.stopPropagation()}
      >
        <button
          type="button"
          aria-label={labels.zoomIn}
          title={labels.zoomIn}
          data-selector-name="qibla:map:zoom-in"
          disabled={zoom >= MAX_ZOOM}
          onClick={() => changeZoom(1)}
          className="grid h-8 w-8 place-items-center rounded-md bg-card/95 shadow ring-1 ring-border hover:bg-card disabled:opacity-40"
        >
          <Plus className="h-4 w-4" />
        </button>
        <button
          type="button"
          aria-label={labels.zoomOut}
          title={labels.zoomOut}
          data-selector-name="qibla:map:zoom-out"
          disabled={zoom <= MIN_ZOOM}
          onClick={() => changeZoom(-1)}
          className="grid h-8 w-8 place-items-center rounded-md bg-card/95 shadow ring-1 ring-border hover:bg-card disabled:opacity-40"
        >
          <Minus className="h-4 w-4" />
        </button>
        <button
          type="button"
          aria-label={labels.resetNorth}
          title={labels.resetNorth}
          data-selector-name="qibla:map:north"
          onClick={() => setRotation(0)}
          className="grid h-8 w-8 place-items-center rounded-md bg-card/95 shadow ring-1 ring-border hover:bg-card"
        >
          <Navigation2 className="h-4 w-4 text-destructive" style={{ transform: `rotate(${rotation}deg)` }} fill="currentColor" />
        </button>
      </div>

      {/* location + bearing badges */}
      <div className="absolute bottom-2 left-2 z-20 max-w-[60%] truncate rounded-full bg-card/95 px-3 py-1.5 text-xs font-medium shadow-md backdrop-blur">
        {locationTitle}
      </div>
      <div
        className="absolute bottom-2 right-2 z-20 rounded-full bg-primary px-3 py-1.5 text-xs font-semibold text-primary-foreground shadow-md tabular-nums"
        dir="ltr"
      >
        {Math.round(bearing)}°
      </div>

      <button
        type="button"
        onClick={() => openOutside("https://www.openstreetmap.org/copyright")}
        onPointerDown={(event) => event.stopPropagation()}
        className="absolute left-2 top-2 z-20 rounded-md bg-card/85 px-1.5 py-0.5 text-[10px] text-muted-foreground shadow-sm backdrop-blur"
        dir="ltr"
      >
        {labels.attribution}
      </button>
    </div>

    {/* Turn the map so a street or building in front of you lines up with it. */}
    <label
      className="flex h-10 select-none items-center gap-3 px-1 text-xs text-muted-foreground"
      onPointerUp={resetOnDoubleTap}
      title={labels.resetNorth}
    >
      <span className="shrink-0">{labels.rotate}</span>
      <input
        type="range"
        min={-180}
        max={180}
        step={1}
        value={rotation}
        dir="ltr"
        aria-label={labels.rotate}
        data-selector-name="qibla:map:rotate"
        onChange={(event) => setRotation(normalizeRotation(Number(event.target.value)))}
        className="min-w-0 flex-1 accent-[var(--color-primary)]"
      />
      <bdi dir="ltr" className="w-10 shrink-0 text-end tabular-nums">{Math.round(rotation)}°</bdi>
    </label>
    </div>
  );
}
