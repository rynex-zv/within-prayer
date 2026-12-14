import { type PointerEvent, useEffect, useId, useLayoutEffect, useRef, useState } from "react";
import { cn } from "@/lib/utils";

/**
 * A close-up of a real tasbih: a strand of beads along a wide arc, the next beads on one side of the thumb gap and the
 * counted ones on the other, with the two separators (after beads 11 and 22) and the imam bead with its tassel passing
 * by as the count goes round. On a count only the bead under the thumb moves at first: it is lifted over the gap, and
 * when it reaches the bead opposite it pushes, and that push slides the strand one bead along; the tassel swings. A swipe
 * carries that bead with the finger. A reset or any other jump rolls the strand back along the string.
 *
 * Sizes come from the measured width (and, with fitHeight, the measured height) so it fits every screen: phones,
 * tablets, desktop panes and wide screens. Colours follow the theme's primary colour.
 */

type Props = {
  count: number;
  currentPhrase: string;
  progressText: string;
  onIncrement: () => void | Promise<void>;
  /** On big screens the strand fills its parent's height and shrinks to fit it; on phones it takes its natural height. */
  fitHeight?: boolean;
  className?: string;
};

type Kind = "bead" | "sep" | "imam";
type Slot = { kind: Kind; s: number };
type Geometry = ReturnType<typeof geometry>;

const BEADS = 33;
const MAX_STRAND_WIDTH = 1400;
const MAX_UNIT = 1100;
const SWIPE_THRESHOLD = 22;
/** Share of a stroke spent carrying the bead over the gap; the push takes the rest. */
const CONTACT = 0.42;

const clamp = (value: number, min: number, max: number) => Math.max(min, Math.min(max, value));
const clamp01 = (value: number) => clamp(value, 0, 1);
const easeInOut = (x: number) => (x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2);
const easeOut = (x: number) => 1 - Math.pow(1 - x, 3);
const easeSine = (x: number) => (1 - Math.cos(Math.PI * x)) / 2;
/** Decelerates past the end a touch and comes back, like a pushed strand settling. */
const pushOut = (x: number) => 1 + 2.2 * Math.pow(x - 1, 3) + 1.2 * Math.pow(x - 1, 2);

/** What sits on the string just before bead g of the endless strand: the imam bead, a separator, or nothing. */
function markerBefore(g: number): Kind | null {
  const m = ((g % BEADS) + BEADS) % BEADS;
  if (m === 0) return "imam";
  return m === 11 || m === 22 ? "sep" : null;
}

function geometry(strandWidth: number, unit: number) {
  const d = clamp(unit / 10, 30, 64);
  const R = Math.max(strandWidth, unit) * 1.03;
  const half = strandWidth / 2;
  const top = d * 0.95;
  const sag = R - Math.sqrt(Math.max(0, R * R - half * half));
  return {
    d,
    scale: d / 22,
    gap: d * 1.1,
    len: { sep: d * 0.385, imam: d * 1.56, bead: d } as Record<Kind, number>,
    R,
    cx: half,
    cy: top + R,
    width: strandWidth,
    height: Math.ceil(top + sag + d * 3.9),
    reach: R * Math.asin(Math.min(1, (half + d) / R)) + d,
  };
}

function textSizes(unit: number, phraseLength: number, maxTextWidth: number) {
  const count = clamp(unit * 0.3, 84, 168) * (phraseLength > 30 ? 0.78 : 1);
  const base = clamp(unit * 0.082, 24, 40);
  const phrase = base * (phraseLength <= 14 ? 1 : phraseLength <= 30 ? 0.82 : phraseLength <= 60 ? 0.66 : 0.6);
  const progress = clamp(phrase * 0.6, 14, 20);
  const lines = clamp(Math.ceil((phraseLength * phrase * 0.5) / Math.max(120, maxTextWidth)), 1, 3);
  const height = 8 + lines * phrase * 1.35 + 6 + count + 6 + progress * 1.4;
  return { count, phrase, progress, height };
}

/** Where every bead, separator and imam bead sits along the string for a count (s = arc length from the thumb gap). */
function layout(count: number, geo: Geometry): Map<string, Slot> {
  const slots = new Map<string, Slot>();
  let s = geo.gap / 2;
  for (let g = count; s < geo.reach; g++) {
    const marker = markerBefore(g);
    if (marker) {
      slots.set(marker + g, { kind: marker, s: s + geo.len[marker] / 2 });
      s += geo.len[marker];
    }
    slots.set("b" + g, { kind: "bead", s: s + geo.d / 2 });
    s += geo.d;
  }
  s = -geo.gap / 2;
  for (let g = count - 1; s > -geo.reach; g--) {
    slots.set("b" + g, { kind: "bead", s: s - geo.d / 2 });
    s -= geo.d;
    const marker = markerBefore(g);
    if (marker) {
      slots.set(marker + g, { kind: marker, s: s - geo.len[marker] / 2 });
      s -= geo.len[marker];
    }
  }
  return slots;
}

function pageDirection(): 1 | -1 {
  if (typeof document === "undefined") return 1;
  const dir = document.documentElement.getAttribute("dir") || window.getComputedStyle(document.documentElement).direction || "ltr";
  // Right-to-left: the next beads come from the right and counted beads go to the left; left-to-right is the mirror.
  return dir.toLowerCase() === "rtl" ? 1 : -1;
}

type Anim = { from: number; to: number; t: number; offset: number };

export function TasbihStrand({ count, currentPhrase, progressText, onIncrement, fitHeight = false, className }: Props) {
  const uid = useId().replace(/[^a-zA-Z0-9_-]/g, "");
  const rootRef = useRef<HTMLDivElement>(null);
  const [box, setBox] = useState({ width: 343, height: 0 });
  const [direction, setDirection] = useState<1 | -1>(1);
  const [anim, setAnim] = useState<Anim>({ from: count, to: count, t: 1, offset: 0 });
  /** How far a sideways drag has carried the bead under the finger toward the bead opposite (0 to 1). */
  const [drag, setDrag] = useState(0);
  /** How far the whole strand has been pulled along the string by a drag the other way, or while beads are moving. */
  const [follow, setFollow] = useState(0);
  const followRaf = useRef(0);

  const raf = useRef(0);
  const releaseStart = useRef(0);
  const dragRaf = useRef(0);
  const dragClear = useRef(0);
  const busy = useRef(false);
  const pendingTaps = useRef(0);
  const ignoreNextClick = useRef(false);
  const pointer = useRef<{ x: number; y: number; dx: number; dy: number } | null>(null);

  useLayoutEffect(() => {
    setDirection(pageDirection());
    const element = rootRef.current;
    if (!element) return;
    const measure = () => {
      const rect = element.getBoundingClientRect();
      setBox((prev) => (Math.abs(prev.width - rect.width) < 1 && Math.abs(prev.height - rect.height) < 1 ? prev : { width: rect.width, height: rect.height }));
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  // The count the strand shows. While tapping fast it may trail the counter by a stroke or two: a stroke is never cut
  // off by the next tap (that made the beads snap); taps queue up and the strokes get quicker the more are waiting.
  const shown = useRef(count);
  const target = useRef(count);
  const running = useRef(false);

  const startNext = () => {
    const from = shown.current;
    const diff = target.current - from;
    if (diff === 0) {
      running.current = false;
      return;
    }
    if (window.matchMedia?.("(prefers-reduced-motion: reduce)").matches) {
      shown.current = target.current;
      running.current = false;
      setAnim({ from: target.current, to: target.current, t: 1, offset: 0 });
      return;
    }
    // One more, or a few taps waiting: one stroke at a time. Anything else (reset, a preset change, the repeat mode
    // starting over, a count from a widget) rolls the strand along the string to its new place.
    const stroke = diff >= 1 && diff <= 10;
    // Every bead looks the same, so a bead moving more than about half its width per frame reads as flicker. Strokes
    // therefore never go faster than 320 ms, and a roll goes only the shortest way round: the strand repeats every 33
    // beads, so rolling to the same place in the pattern looks exactly like the real count (swapped in at the end).
    const wrap = ((((target.current - from) % BEADS) + BEADS + 16) % BEADS) - 16;
    const to = stroke ? from + 1 : from + wrap;
    // A swipe already carried the bead part of the way: the stroke carries on from there.
    const start = stroke ? releaseStart.current : 0;
    releaseStart.current = 0;
    // In a roll the bead crossing the thumb gap travels the gap as well as a bead, about twice as far as the others.
    const ms = stroke ? [560, 560, 400, 340][diff] ?? 320 : clamp(Math.abs(wrap) * 160, 480, 2200);
    shown.current = to;
    running.current = true;
    setAnim({ from, to, t: start, offset: 0 });
    const now = performance.now();
    const remaining = ms * (1 - start);
    const step = (time: number) => {
      const t = start + (1 - start) * clamp01((time - now) / remaining);
      setAnim((a) => ({ ...a, t }));
      if (t < 1) {
        raf.current = requestAnimationFrame(step);
        return;
      }
      if (!stroke && shown.current !== target.current && (target.current - shown.current) % BEADS === 0) {
        // the roll ended on the same place in the pattern: show the real count (identical picture)
        shown.current = target.current;
        setAnim({ from: target.current, to: target.current, t: 1, offset: 0 });
      }
      startNext();
    };
    raf.current = requestAnimationFrame(step);
  };

  useEffect(() => {
    if (target.current === count) return;
    target.current = count;
    cancelAnimationFrame(dragRaf.current);
    window.clearTimeout(dragClear.current);
    setDrag(0);
    if (!running.current) startNext();
  }, [count]);

  useEffect(() => () => { cancelAnimationFrame(followRaf.current); cancelAnimationFrame(raf.current); cancelAnimationFrame(dragRaf.current); window.clearTimeout(dragClear.current); }, []);

  // Every tap counts: taps that arrive while one is in flight are queued and sent in order.
  const incrementOnce = async () => {
    pendingTaps.current += 1;
    if (busy.current) return;
    busy.current = true;
    try {
      while (pendingTaps.current > 0) {
        pendingTaps.current -= 1;
        await onIncrement();
      }
    } finally {
      busy.current = false;
    }
  };

  // Sizes: the strand spans the width (up to a limit); beads and text grow with it, and on big screens shrink
  // until everything fits the height.
  const strandWidth = Math.max(240, Math.min(box.width, MAX_STRAND_WIDTH));
  const maxTextWidth = Math.min(strandWidth - 32, 720);
  let unit = Math.min(strandWidth, MAX_UNIT);
  let geo = geometry(strandWidth, unit);
  let text = textSizes(unit, currentPhrase.length, maxTextWidth);
  if (fitHeight && box.height > 200) {
    for (let i = 0; i < 24 && unit > 240 && geo.height + text.height > box.height; i++) {
      unit *= 0.94;
      geo = geometry(strandWidth, unit);
      text = textSizes(unit, currentPhrase.length, maxTextWidth);
    }
  }

  const pos = (s: number, lift = 0) => {
    const a = -Math.PI / 2 + (s * direction) / geo.R;
    const r = geo.R + lift;
    return { x: geo.cx + r * Math.cos(a), y: geo.cy + r * Math.sin(a), deg: (a * 180) / Math.PI + 90 };
  };

  const view = drag > 0 && anim.t >= 1 ? { from: anim.to, to: anim.to + 1, t: CONTACT * drag } : anim;
  const single = view.to - view.from === 1;
  const t = view.t;
  // Any other change (reset, preset change, a count from elsewhere) rolls the strand along the string from exactly where
  // it was, through every count in between, so nothing jumps and no beads of another count are left on top.
  const rolling = !single && t < 1;
  const along = rolling ? view.from + (view.to - view.from) * easeSine(t) : view.to;
  const step = Math.floor(along);
  const frac = along - step;
  const from = single ? layout(view.from, geo) : layout(rolling ? step : view.to, geo);
  const to = single ? layout(view.to, geo) : layout(rolling ? step + 1 : view.to, geo);
  // One count: the bead moves on its own across the gap; when it reaches the bead opposite it pushes, and that push is
  // what moves the strand by one bead. Nothing else moves before the contact.
  const contact = CONTACT;

  const beads: { id: string; kind: Kind; transform: string }[] = [];
  const tassels: { id: string; transform: string }[] = [];
  const ids = new Set([...from.keys(), ...to.keys()]);
  for (const id of ids) {
    const a = from.get(id);
    const b = to.get(id);
    const kind = (a ?? b)!.kind;
    // Once a stroke or a roll has finished, only the beads of the current count are drawn.
    if (!b && t >= 1) continue;
    const s0 = a ? a.s : b!.s + geo.d;
    const s1 = b ? b.s : a!.s - geo.d;
    let s: number;
    let lift = 0;
    let grow = 1;
    if (!single) {
      s = rolling ? s0 + (s1 - s0) * frac : s1;
    } else {
      const crossing = s0 > 0 && s1 < 0;
      const p1 = clamp01(t / contact);
      const p2 = clamp01((t - contact) / (1 - contact));
      const atContact = crossing ? s0 - geo.gap : s0;
      if (t < contact) {
        // Only the bead under the thumb moves: lifted a little and carried over the gap to the bead opposite.
        s = crossing ? s0 - geo.gap * easeInOut(p1) : s0;
        if (crossing) {
          lift = geo.d * 0.23 * Math.sin(Math.PI * p1);
          grow = 1 + 0.05 * Math.sin(Math.PI * p1);
        }
      } else {
        // The push: the whole strand slides one bead along and settles.
        s = atContact + (s1 - atContact) * pushOut(p2);
      }
    }
    s += follow;
    const p = pos(s, lift);
    const rotate = kind === "bead" ? "" : ` rotate(${p.deg.toFixed(2)})`;
    beads.push({ id, kind, transform: `translate(${p.x.toFixed(1)} ${p.y.toFixed(1)})${rotate} scale(${(geo.scale * grow).toFixed(3)})` });
    if (kind === "imam") {
      // The tassel hangs straight down and swings behind the moving string, then comes to rest.
      const v = clamp(((s1 - s0) * direction) / geo.d, -1, 1);
      const p2 = single ? clamp01((t - contact) / (1 - contact)) : t;
      const swing = (single ? 1 : 0.5) * v * 16 * Math.sin(Math.PI * Math.min(1, p2 * 1.5)) * Math.exp(-p2 * 2.2)
        + (p2 > 0.66 ? -4 * v * Math.exp(-(p2 - 0.66) * 7) * Math.sin((p2 - 0.66) * 20) : 0);
      tassels.push({ id, transform: `translate(${p.x.toFixed(1)} ${p.y.toFixed(1)}) rotate(${(-swing).toFixed(2)}) scale(${geo.scale.toFixed(3)})` });
    }
  }

  const a0 = pos(-geo.reach * direction);
  const a1 = pos(geo.reach * direction);
  const stringPath = `M ${a0.x.toFixed(1)} ${a0.y.toFixed(1)} A ${geo.R.toFixed(1)} ${geo.R.toFixed(1)} 0 0 1 ${a1.x.toFixed(1)} ${a1.y.toFixed(1)}`;

  const handlePointerDown = (e: PointerEvent<HTMLDivElement>) => {
    e.currentTarget.setPointerCapture(e.pointerId);
    pointer.current = { x: e.clientX, y: e.clientY, dx: 0, dy: 0 };
    ignoreNextClick.current = false;
  };
  const handlePointerMove = (e: PointerEvent<HTMLDivElement>) => {
    const p = pointer.current;
    if (!p) return;
    p.dx = e.clientX - p.x;
    p.dy = e.clientY - p.y;
    cancelAnimationFrame(dragRaf.current);
    cancelAnimationFrame(followRaf.current);
    const along = Math.abs(p.dx) > Math.abs(p.dy) ? p.dx * direction : 0;
    if (along < 0 && !running.current) {
      // Toward the counted beads: only the bead under the finger is carried toward the bead opposite.
      setDrag(clamp(-along / geo.gap, 0, 1));
      setFollow(0);
    } else {
      // The other way, or while beads are still moving: the strand gives a little under the finger, as beads do.
      setDrag(0);
      setFollow(clamp(along * 0.6, -geo.d * 0.6, geo.d * 0.6));
    }
  };
  const handlePointerUp = () => {
    const p = pointer.current;
    pointer.current = null;
    const counted = !!p && Math.max(Math.abs(p.dx), Math.abs(p.dy)) > SWIPE_THRESHOLD;
    // A strand pulled by the finger springs back to its place.
    const pulled = follow;
    if (pulled !== 0) {
      const f0 = performance.now();
      const springBack = (time: number) => {
        const k = clamp01((time - f0) / 260);
        setFollow(pulled * (1 - easeOut(k)));
        if (k < 1) followRaf.current = requestAnimationFrame(springBack);
      };
      followRaf.current = requestAnimationFrame(springBack);
    }
    if (counted) {
      ignoreNextClick.current = true;
      // Keep the bead where the finger left it; the count's stroke picks it up from there.
      releaseStart.current = CONTACT * drag;
      window.clearTimeout(dragClear.current);
      dragClear.current = window.setTimeout(() => setDrag(0), 1500);
      void incrementOnce();
      return;
    }
    // Not far enough to count: the bead slides back to its place.
    const back = drag;
    if (back <= 0) return;
    const t0 = performance.now();
    const settleBack = (time: number) => {
      const k = clamp01((time - t0) / 180);
      setDrag(back * (1 - easeOut(k)));
      if (k < 1) dragRaf.current = requestAnimationFrame(settleBack);
    };
    dragRaf.current = requestAnimationFrame(settleBack);
  };
  const handleClick = () => {
    if (ignoreNextClick.current) {
      ignoreNextClick.current = false;
      return;
    }
    void incrementOnce();
  };

  const primary = "var(--color-primary)";
  const mix = (percent: number, other: string) => `color-mix(in oklab, ${primary} ${percent}%, ${other})`;
  // The shading goes toward --bead-shade: black on a dark page, a dark tint of the bead's own colour on a light page,
  // where black rims and shadows made the strand look heavy (styles.css).
  const shade = "var(--bead-shade, black)";
  const tasselColors = [primary, mix(70, shade), mix(65, "white"), mix(55, shade)];
  const tassel = Array.from({ length: 28 }, (_, i) => {
    const f = i / 27 - 0.5;
    const x0 = f * 8;
    const x1 = f * 30 + Math.sin(i * 2.3) * 2.5;
    const y1 = 52 + Math.sin(i * 1.7) * 4;
    return { d: `M ${x0.toFixed(1)} 0 Q ${(x0 * 1.6).toFixed(1)} ${(y1 * 0.5).toFixed(1)} ${x1.toFixed(1)} ${y1.toFixed(1)}`, color: tasselColors[i % 4] };
  });
  const ref = (name: string) => `${uid}-${name}`;

  return (
    <div ref={rootRef} className={cn("relative w-full min-w-0", fitHeight && "h-full min-h-0", className)}>
      <div
        role="button"
        tabIndex={0}
        aria-label={`${currentPhrase}. ${progressText}. ${count}`}
        data-selector-name="tasbih:increment"
        onClick={handleClick}
        onPointerDown={handlePointerDown}
        onPointerMove={handlePointerMove}
        onPointerUp={handlePointerUp}
        onPointerCancel={handlePointerUp}
        onKeyDown={(e) => {
          if (e.key === "Enter" || e.key === " ") {
            e.preventDefault();
            void incrementOnce();
          }
        }}
        className={cn("flex w-full cursor-pointer touch-none select-none flex-col items-center outline-none focus-visible:ring-2 focus-visible:ring-ring", fitHeight && "absolute inset-0 justify-center")}
      >
        <div className="flex flex-col items-center px-4 pt-2 text-center" style={{ maxWidth: maxTextWidth + 32, gap: 6 }}>
          <div
            className="line-clamp-3 font-semibold text-primary"
            style={{ fontSize: text.phrase, lineHeight: 1.35, overflowWrap: "anywhere" }}
          >
            {currentPhrase}
          </div>
          <bdi dir="ltr" className="font-bold tabular-nums text-foreground" style={{ fontSize: text.count, lineHeight: 1 }}>
            {count}
          </bdi>
          <bdi dir="ltr" className="font-medium tabular-nums text-muted-foreground" style={{ fontSize: text.progress }}>
            {progressText}
          </bdi>
        </div>

        <svg
          aria-hidden
          width={geo.width}
          height={geo.height}
          viewBox={`0 0 ${geo.width} ${geo.height}`}
          className="pointer-events-none block max-w-full shrink-0"
          style={{
            maskImage: "linear-gradient(to right, transparent 0, black 7%, black 93%, transparent 100%)",
            WebkitMaskImage: "linear-gradient(to right, transparent 0, black 7%, black 93%, transparent 100%)",
          }}
        >
          <defs>
            <radialGradient id={ref("body")} cx="50%" cy="50%" r="50%" fx="34%" fy="28%">
              <stop offset="0%" style={{ stopColor: mix(20, "white") }} />
              <stop offset="18%" style={{ stopColor: mix(55, "white") }} />
              <stop offset="52%" style={{ stopColor: primary }} />
              <stop offset="86%" style={{ stopColor: mix(55, shade) }} />
              <stop offset="100%" style={{ stopColor: mix(35, shade) }} />
            </radialGradient>
            <linearGradient id={ref("imamV")} x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" style={{ stopColor: mix(35, shade) }} />
              <stop offset="22%" style={{ stopColor: mix(30, "white") }} />
              <stop offset="45%" style={{ stopColor: primary }} />
              <stop offset="100%" style={{ stopColor: mix(30, shade) }} />
            </linearGradient>
            <linearGradient id={ref("imamH")} x1="0" y1="0" x2="1" y2="0">
              <stop offset="0%" style={{ stopColor: mix(35, shade) }} />
              <stop offset="28%" style={{ stopColor: mix(85, shade) }} />
              <stop offset="42%" style={{ stopColor: mix(30, "white") }} />
              <stop offset="58%" style={{ stopColor: primary }} />
              <stop offset="100%" style={{ stopColor: mix(35, shade) }} />
            </linearGradient>
            <linearGradient id={ref("sepG")} x1="0" y1="0" x2="1" y2="0">
              <stop offset="0%" style={{ stopColor: mix(30, shade) }} />
              <stop offset="45%" style={{ stopColor: mix(45, "white") }} />
              <stop offset="100%" style={{ stopColor: mix(30, shade) }} />
            </linearGradient>
            <filter id={ref("soft")} x="-50%" y="-50%" width="200%" height="200%">
              <feGaussianBlur stdDeviation="0.9" />
            </filter>
            <filter id={ref("drop")} x="-20%" y="-20%" width="140%" height="160%">
              <feDropShadow dx="0" dy={geo.d * 0.16} stdDeviation={geo.d * 0.12} floodColor="#000" style={{ floodOpacity: "var(--bead-shadow-opacity, 0.45)" }} />
            </filter>
            <g id={ref("bead")}>
              <circle r="11" fill={`url(#${ref("body")})`} />
              <path d="M -7.5 5.5 A 9 9 0 0 0 7.5 5.5" fill="none" style={{ stroke: mix(40, "white") }} strokeOpacity="0.35" strokeWidth="1.3" strokeLinecap="round" />
              <ellipse cx="-3.6" cy="-4.4" rx="3.8" ry="2.5" fill="#fff" opacity="0.85" filter={`url(#${ref("soft")})`} transform="rotate(-30 -3.6 -4.4)" />
              <circle cx="-1.2" cy="-6.6" r="0.9" fill="#fff" />
              <circle r="11" fill="none" style={{ stroke: shade }} strokeOpacity="0.35" strokeWidth="0.6" />
            </g>
            <g id={ref("sep")}>
              <ellipse rx="4" ry="10" fill={`url(#${ref("sepG")})`} />
              <ellipse cx="-1" cy="-4" rx="1" ry="3" fill="#fff" opacity="0.6" filter={`url(#${ref("soft")})`} />
            </g>
            <g id={ref("imam")}>
              <rect x="-17" y="-9" width="34" height="18" rx="9" fill={`url(#${ref("imamV")})`} />
              <ellipse cx="-4" cy="-4.5" rx="9" ry="1.6" fill="#fff" opacity="0.7" filter={`url(#${ref("soft")})`} />
            </g>
          </defs>

          <path d={stringPath} fill="none" style={{ stroke: mix(35, shade) }} strokeWidth={Math.max(2, geo.d * 0.07)} />
          <path d={stringPath} fill="none" style={{ stroke: mix(70, "white") }} strokeOpacity="0.45" strokeWidth={Math.max(0.6, geo.d * 0.025)} />
          <g filter={`url(#${ref("drop")})`}>
            {tassels.map((item) => (
              <g key={`t-${item.id}`} transform={item.transform}>
                <g transform="translate(0 22)">
                  {tassel.map((thread, i) => (
                    <path key={i} d={thread.d} style={{ stroke: thread.color }} strokeWidth="1.1" fill="none" strokeLinecap="round" />
                  ))}
                </g>
                <rect x="-7" y="8" width="14" height="16" rx="4" fill={`url(#${ref("imamH")})`} />
                <rect x="-9" y="15" width="18" height="4" rx="2" style={{ fill: mix(30, shade) }} />
              </g>
            ))}
            {beads.map((item) => (
              <use key={item.id} href={`#${ref(item.kind)}`} transform={item.transform} />
            ))}
          </g>
        </svg>
      </div>
    </div>
  );
}
