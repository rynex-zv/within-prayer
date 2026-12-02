/** Small marks for the Qibla sky guides, shared by the compass, the map and the legend. */

export function SunMark({ size = 22 }: { size?: number }) {
  const r = size / 2;
  const rays = Array.from({ length: 8 }, (_, i) => i * 45);
  return (
    <svg width={size} height={size} viewBox={`0 0 ${size} ${size}`} aria-hidden>
      {rays.map((a) => {
        const rad = (a * Math.PI) / 180;
        return (
          <line
            key={a}
            x1={r + Math.sin(rad) * r * 0.62}
            y1={r - Math.cos(rad) * r * 0.62}
            x2={r + Math.sin(rad) * r * 0.95}
            y2={r - Math.cos(rad) * r * 0.95}
            stroke="#f5b301"
            strokeWidth={size / 11}
            strokeLinecap="round"
          />
        );
      })}
      <circle cx={r} cy={r} r={r * 0.45} fill="#fcc419" stroke="#e08e00" strokeWidth={size / 22} />
    </svg>
  );
}

/**
 * The moon as it looks now: lit fraction and side. In the northern hemisphere a waxing moon is lit on the
 * right; south of the equator the sky is seen the other way round.
 */
export function MoonMark({ size = 22, illumination, waxing, southern = false, fill = false, label }: {
  size?: number; illumination: number; waxing: boolean; southern?: boolean;
  /** Fill the parent box instead of drawing at `size` px (widgets that scale). */
  fill?: boolean;
  label?: string;
}) {
  const r = size / 2 - 1;
  const c = size / 2;
  const k = Math.max(0, Math.min(1, illumination));
  const rx = Math.abs(1 - 2 * k) * r;
  // Lit limb on the right half (top → bottom, clockwise), terminator back to the top.
  const terminatorSweep = k < 0.5 ? 0 : 1;
  const d = `M ${c} ${c - r} A ${r} ${r} 0 0 1 ${c} ${c + r} A ${rx} ${r} 0 0 ${terminatorSweep} ${c} ${c - r} Z`;
  const litOnRight = waxing !== southern;
  return (
    <svg
      width={fill ? "100%" : size} height={fill ? "100%" : size} viewBox={`0 0 ${size} ${size}`}
      role={label ? "img" : undefined} aria-label={label} aria-hidden={label ? undefined : true}
    >
      <circle cx={c} cy={c} r={r} fill="#3b4a5a" stroke="#8fa3b8" strokeWidth={size / 22} />
      <path d={d} fill="#eef2f7" transform={litOnRight ? undefined : `translate(${size} 0) scale(-1 1)`} />
    </svg>
  );
}

/** An upright pole with its shadow, for the shadow guide. */
export function ShadowMark({ size = 22 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 22 22" aria-hidden>
      <circle cx="11" cy="11" r="10" fill="#26323d" stroke="#8fa3b8" strokeWidth="1" />
      <line x1="8" y1="15" x2="8" y2="5" stroke="#eef2f7" strokeWidth="2" strokeLinecap="round" />
      <line x1="8" y1="15" x2="17" y2="15" stroke="#8fa3b8" strokeWidth="3" strokeLinecap="round" strokeDasharray="2 2" />
    </svg>
  );
}
