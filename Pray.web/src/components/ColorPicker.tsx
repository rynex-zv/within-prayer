import { useEffect, useState } from "react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { cn } from "@/lib/utils";

type Hsl = { h: number; s: number; l: number };

function hexToHsl(hex: string): Hsl {
  const match = /^#?([0-9a-f]{6})$/i.exec(hex.trim());
  const value = match ? Number.parseInt(match[1], 16) : 0xffffff;
  const r = ((value >> 16) & 255) / 255;
  const g = ((value >> 8) & 255) / 255;
  const b = (value & 255) / 255;
  const max = Math.max(r, g, b);
  const min = Math.min(r, g, b);
  const l = (max + min) / 2;
  let h = 0;
  let s = 0;
  if (max !== min) {
    const d = max - min;
    s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
    h = max === r ? (g - b) / d + (g < b ? 6 : 0) : max === g ? (b - r) / d + 2 : (r - g) / d + 4;
    h *= 60;
  }
  return { h: Math.round(h), s: Math.round(s * 100), l: Math.round(l * 100) };
}

function hslToHex({ h, s, l }: Hsl): string {
  const sat = s / 100;
  const light = l / 100;
  const k = (n: number) => (n + h / 30) % 12;
  const a = sat * Math.min(light, 1 - light);
  const f = (n: number) => light - a * Math.max(-1, Math.min(k(n) - 3, Math.min(9 - k(n), 1)));
  const hex = (x: number) => Math.round(x * 255).toString(16).padStart(2, "0");
  return `#${hex(f(0))}${hex(f(8))}${hex(f(4))}`.toUpperCase();
}

const thumb =
  "h-4 w-full cursor-pointer appearance-none rounded-full border border-border " +
  "[&::-webkit-slider-thumb]:h-6 [&::-webkit-slider-thumb]:w-6 [&::-webkit-slider-thumb]:appearance-none [&::-webkit-slider-thumb]:rounded-full " +
  "[&::-webkit-slider-thumb]:border-2 [&::-webkit-slider-thumb]:border-white [&::-webkit-slider-thumb]:bg-transparent [&::-webkit-slider-thumb]:shadow-[0_0_0_1px_rgba(0,0,0,0.5),0_1px_3px_rgba(0,0,0,0.5)] " +
  "[&::-moz-range-thumb]:h-6 [&::-moz-range-thumb]:w-6 [&::-moz-range-thumb]:rounded-full [&::-moz-range-thumb]:border-2 [&::-moz-range-thumb]:border-white [&::-moz-range-thumb]:bg-transparent";

/**
 * The app's own colour picker: preset swatches, and hue / saturation / lightness sliders with a hex field.
 * The browser's built-in picker (input type=color) draws its gradients in the direction of the language the app
 * started in, not the page's, so in Arabic its colours and its values ran opposite ways. Here every track is drawn
 * left to right in every language (a colour scale, like the digits of a hex value), so a slider and its colours
 * always agree.
 */
export function ColorPicker({ value, onChange, presets = [], selectorName }: {
  value: string;
  onChange: (hex: string) => void;
  presets?: readonly string[];
  selectorName: string;
}) {
  const t = useAppLabels();
  const current = value.toUpperCase();
  const [open, setOpen] = useState(false);
  const [hsl, setHsl] = useState<Hsl>(() => hexToHsl(current));
  const [text, setText] = useState(current);
  const [typing, setTyping] = useState(false);

  // A value from outside (a preset, reset, another device) moves the sliders; our own changes keep the hue even on greys.
  useEffect(() => {
    setHsl((previous) => (hslToHex(previous) === current ? previous : hexToHsl(current)));
  }, [current]);

  const pick = (next: Hsl) => {
    setHsl(next);
    onChange(hslToHex(next));
  };

  const { h, s, l } = hsl;
  // The saturation track at full white or black would be one flat colour; show it at a readable lightness.
  const shade = Math.min(75, Math.max(25, l));
  const tracks: { key: "h" | "s" | "l"; label: string; max: number; background: string }[] = [
    { key: "h", label: t("colorHue"), max: 360, background: `linear-gradient(to right, ${[0, 60, 120, 180, 240, 300, 360].map((x) => `hsl(${x} 100% 50%)`).join(", ")})` },
    { key: "s", label: t("colorSaturation"), max: 100, background: `linear-gradient(to right, hsl(${h} 0% ${shade}%), hsl(${h} 100% ${shade}%))` },
    { key: "l", label: t("colorLightness"), max: 100, background: `linear-gradient(to right, hsl(${h} ${s}% 0%), hsl(${h} ${s}% 50%), hsl(${h} ${s}% 100%))` },
  ];

  return (
    <div className="flex flex-col gap-2" data-selector-name={selectorName}>
      <div className="flex flex-wrap items-center gap-2">
        {presets.map((color) => (
          <button
            key={color}
            type="button"
            aria-label={color}
            onClick={() => onChange(color.toUpperCase())}
            data-selector-name={`${selectorName}:${color.slice(1)}`}
            className={cn("h-9 w-9 rounded-full border-2", current === color.toUpperCase() ? "border-primary" : "border-border")}
            style={{ backgroundColor: color }}
          />
        ))}
        <button
          type="button"
          onClick={() => setOpen(!open)}
          aria-expanded={open}
          aria-label={t("colorCustom")}
          title={t("colorCustom")}
          data-selector-name={`${selectorName}:custom`}
          className={cn("h-9 w-9 rounded-full border-2 p-[3px]", open || !presets.some((color) => color.toUpperCase() === current) ? "border-primary" : "border-border")}
          style={{ background: "conic-gradient(red, yellow, lime, cyan, blue, magenta, red)" }}
        >
          {!presets.some((color) => color.toUpperCase() === current) ? <span className="block h-full w-full rounded-full border border-black/30" style={{ backgroundColor: current }} /> : null}
        </button>
      </div>
      {open ? (
        <div className="flex flex-col gap-3 rounded-xl border border-border bg-card/60 p-3" data-selector-name={`${selectorName}:panel`}>
          {tracks.map((track) => (
            <label key={track.key} className="flex flex-col gap-1 text-xs text-muted-foreground">
              <span className="flex justify-between">
                <span>{track.label}</span>
                <span dir="ltr">{hsl[track.key]}</span>
              </span>
              <div dir="ltr">
                <input
                  type="range"
                  min={0}
                  max={track.max}
                  value={hsl[track.key]}
                  onChange={(event) => pick({ ...hsl, [track.key]: Number(event.target.value) })}
                  className={thumb}
                  // Vertical swipes scroll the page; only a sideways drag moves the slider.
                  style={{ background: track.background, touchAction: "pan-y" }}
                  data-selector-name={`${selectorName}:${track.key}`}
                />
              </div>
            </label>
          ))}
          <label className="flex flex-col gap-1 text-xs text-muted-foreground">
            {t("colorCode")}
          <input
            dir="ltr"
            value={typing ? text : current}
            onFocus={() => { setText(current); setTyping(true); }}
            onBlur={() => setTyping(false)}
            maxLength={7}
            onChange={(event) => {
              const next = event.target.value.trim();
              setText(next);
              if (/^#[0-9a-f]{6}$/i.test(next)) onChange(next.toUpperCase());
            }}
            className="h-9 rounded-md border border-border bg-background px-2 font-mono text-sm"
            data-selector-name={`${selectorName}:hex`}
          />
          </label>
        </div>
      ) : null}
    </div>
  );
}
