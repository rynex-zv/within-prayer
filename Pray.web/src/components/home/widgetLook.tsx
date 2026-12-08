import { createContext, useContext, type CSSProperties, type ReactNode } from "react";
import type { WidgetStyle } from "@/domains/widgets/types";

/**
 * How a user-made widget changes its Home card: pieces left out and, optionally, its own colors and transparency.
 * Home itself renders the cards without a provider, so nothing changes there.
 */
export type WidgetLook = { hidden: readonly string[]; style?: WidgetStyle | null };

const WidgetLookContext = createContext<WidgetLook>({ hidden: [] });

export function WidgetLookProvider({ look, children }: { look: WidgetLook; children: ReactNode }) {
  return <WidgetLookContext.Provider value={look}>{children}</WidgetLookContext.Provider>;
}

/** `show("countdown")` is false when the widget leaves that piece out. */
export function useShow() {
  const { hidden } = useContext(WidgetLookContext);
  return (piece: string) => !hidden.includes(piece);
}

/** "#AARRGGBB" (the Core format) as a CSS color, optionally at an extra opacity (0-100). */
export function argbToCss(value: string, opacity = 100) {
  const hex = value.replace("#", "");
  const [a, r, g, b] = hex.length === 8
    ? [parseInt(hex.slice(0, 2), 16) / 255, parseInt(hex.slice(2, 4), 16), parseInt(hex.slice(4, 6), 16), parseInt(hex.slice(6, 8), 16)]
    : [1, parseInt(hex.slice(0, 2), 16), parseInt(hex.slice(2, 4), 16), parseInt(hex.slice(4, 6), 16)];
  return `rgb(${r} ${g} ${b} / ${Math.round(a * opacity) / 100})`;
}

/** "#RRGGBB" from an input[type=color] as "#FFRRGGBB". */
export function rgbToArgb(value: string) {
  return `#FF${value.replace("#", "").toUpperCase()}`;
}

export function argbToRgb(value: string) {
  return `#${value.replace("#", "").slice(-6)}`;
}

function isLight(argb: string) {
  const hex = argb.replace("#", "").slice(-6);
  const [r, g, b] = [0, 2, 4].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255);
  return 0.2126 * r + 0.7152 * g + 0.0722 * b > 0.55;
}

/** Inline style for the card frame: the widget's colors as the theme variables the card's classes read. */
export function useLookStyle(): CSSProperties | undefined {
  const { style } = useContext(WidgetLookContext);
  if (!style) return undefined;
  const opacity = Math.min(100, Math.max(0, style.backgroundOpacity));
  if (style.followAppTheme) {
    return opacity >= 100 ? undefined : { backgroundColor: `color-mix(in oklab, var(--card) ${opacity}%, transparent)` };
  }
  return {
    "--card": argbToCss(style.backgroundColor),
    "--card-foreground": argbToCss(style.primaryTextColor),
    "--foreground": argbToCss(style.primaryTextColor),
    "--muted-foreground": argbToCss(style.primaryTextColor, 65),
    "--muted": argbToCss(style.primaryTextColor, 15),
    "--border": argbToCss(style.primaryTextColor, 15),
    "--primary": argbToCss(style.accentColor),
    "--primary-foreground": isLight(style.accentColor) ? "#081E24" : "#FFFFFF",
    backgroundColor: argbToCss(style.backgroundColor, opacity),
  } as CSSProperties;
}
