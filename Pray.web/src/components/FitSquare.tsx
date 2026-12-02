import { useLayoutEffect, useRef, useState, type ReactNode } from "react";

/**
 * Measures the space a square visual can use (the smaller of the box's width and height, height ignored while the
 * box has none, e.g. in a phone's scrolling column) and renders the child for that size. Used instead of CSS scale
 * on a full-width wrapper, which also enlarged the wrapper's invisible box over neighbouring controls.
 */
export function FitSquare({ min = 200, max = 900, fallback, className, children }: {
  min?: number;
  max?: number;
  fallback: number;
  className?: string;
  children: (size: number) => ReactNode;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState(fallback);
  useLayoutEffect(() => {
    const element = ref.current;
    if (!element) return;
    const measure = () => {
      const rect = element.getBoundingClientRect();
      const available = rect.height > 120 ? Math.min(rect.width, rect.height) : rect.width;
      setSize(Math.round(Math.max(min, Math.min(max, available))));
    };
    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);
    return () => observer.disconnect();
  }, [min, max]);
  return (
    <div ref={ref} className={className ?? "flex h-full min-h-0 w-full min-w-0 items-center justify-center"}>
      {children(size)}
    </div>
  );
}

/** Scales a fixed-size drawing to `size` while keeping its layout box exactly `size` (no overlap, no overflow). */
export function ScaledSquare({ base, size, children }: { base: number; size: number; children: ReactNode }) {
  return (
    <div className="relative shrink-0" style={{ width: size, height: size }}>
      <div className="absolute left-0 top-0" style={{ width: base, height: base, transform: `scale(${size / base})`, transformOrigin: "0 0" }}>
        {children}
      </div>
    </div>
  );
}
