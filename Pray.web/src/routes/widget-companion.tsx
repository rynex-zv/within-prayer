import { createFileRoute, redirect } from "@tanstack/react-router";
import { useEffect, useMemo, useState } from "react";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";
import { beginWidgetCompanionDrag, closeWidgetCompanion, getWidgetCompanionState, getWidgetPreview } from "@/domains/widgets/widgetClient";
import type { WidgetCompanionState, WidgetHostCapabilities, WidgetPreview, WidgetProfileDocument } from "@/domains/widgets/types";
import { useProjection } from "@/hooks/useProjection";
import { useAppStore } from "@/state/appStore";

export const Route = createFileRoute("/widget-companion")({
  beforeLoad: () => { if (!WIDGET_EDITOR_ENABLED) throw redirect({ to: "/" }); },
  component: WidgetCompanionPage,
});

function WidgetCompanionPage() {
  const language = useAppStore((state) => state.languageObject.code === "ar" ? "ar" : "en");
  const profiles = useProjection<WidgetProfileDocument>("widgets.getProfiles", undefined, "widgets.profiles");
  const [state, setState] = useState<WidgetCompanionState | null>(null);
  const [preview, setPreview] = useState<WidgetPreview | null>(null);
  const [now, setNow] = useState(Date.now());

  useEffect(() => {
    void getWidgetCompanionState().then((result) => { if (result.ok) setState(result.data); });
  }, []);

  const profile = profiles.data?.profiles.find((item) => item.id === state?.settings.profileId) ?? profiles.data?.profiles[0];
  const family = state?.settings.family ?? "Medium";
  const capabilities = useMemo<WidgetHostCapabilities>(() => ({
    platform: "WindowsCompanion",
    surface: "Desktop",
    family,
    widthDp: family === "Large" || family === "Schedule" ? 460 : family === "Medium" ? 400 : 340,
    heightDp: family === "Large" ? 460 : family === "Schedule" ? 560 : family === "Medium" ? 280 : 160,
    maxTextItems: family === "Large" || family === "Schedule" ? 12 : family === "Medium" ? 7 : 4,
    maxActions: 2,
    supportsBackgroundColor: true,
    supportsBackgroundOpacity: true,
    supportsFullColor: true,
    supportsLiveCountdown: true,
    isAuthenticated: true,
  }), [family]);

  useEffect(() => {
    if (!profile) return;
    void getWidgetPreview(profile, capabilities, language).then((result) => { if (result.ok) setPreview(result.data); });
  }, [profile?.id, profile?.revision, capabilities, language]);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const tree = preview?.renderTree;
  const countdown = tree?.countdownTargetUnixMilliseconds ? formatCountdown(tree.countdownTargetUnixMilliseconds - now) : null;
  const style = tree?.style;
  const background = style ? rgba(style.backgroundColor, style.backgroundOpacity) : "rgba(6,37,43,.92)";
  const primary = style ? rgb(style.primaryTextColor) : "#fff";
  const secondary = style ? rgb(style.secondaryTextColor) : "#cbd5e1";
  const accent = style ? rgb(style.accentColor) : "#2ec4a6";

  return (
    <section
      className="flex h-screen w-screen select-none flex-col overflow-hidden p-3"
      dir={tree?.isRtl ? "rtl" : "ltr"}
      style={{ backgroundColor: background, color: primary }}
      data-selector-name="widget-companion:page"
    >
      <header
        className="flex cursor-move items-center justify-between gap-3 border-b border-white/10 pb-2"
        onPointerDown={(event) => { if (event.button === 0 && event.target === event.currentTarget) void beginWidgetCompanionDrag(); }}
        data-selector-name="widget-companion:drag"
      >
        <span className="text-xs font-semibold" style={{ color: secondary }}>{profile?.name ?? "Pray Ad Free"}</span>
        <button type="button" className="grid h-8 w-8 place-items-center rounded-full border border-white/15 text-lg" aria-label={language === "ar" ? "إغلاق الودجت" : "Close widget"} onClick={() => void closeWidgetCompanion()} data-selector-name="widget-companion:close">×</button>
      </header>
      {!state?.supported ? <div role="alert" className="m-auto text-center text-sm">{state?.error ?? (language === "ar" ? "الودجت المكتبي غير متاح" : "Desktop widget unavailable")}</div>
      : tree?.status === "error" ? <div role="alert" className="m-auto text-center text-sm">{tree.error}</div>
      : <div className="flex min-h-0 flex-1 flex-col justify-center gap-2 py-3">
          {tree?.texts.map((item) => <div key={item.key} aria-label={item.accessibilityLabel} className={item.role === "title" || item.role === "time" || item.role === "bearing" ? "text-2xl font-bold" : "text-sm"} style={{ color: item.required ? primary : secondary }}>{item.key === "countdown" && countdown ? countdown : item.text}</div>)}
          {countdown && !tree?.texts.some((item) => item.key === "countdown") ? <div className="font-mono text-xl" aria-label={language === "ar" ? "الوقت المتبقي" : "Time remaining"}>{countdown}</div> : null}
          <div className="grid gap-1">{tree?.rows.map((row) => <div key={row.key} className="flex justify-between gap-4 text-sm" aria-label={row.accessibilityLabel}><span style={{ color: secondary }}>{row.label}</span><span dir="ltr" style={{ color: row.highlighted ? accent : primary }}>{row.value}</span></div>)}</div>
          {tree?.progress !== undefined ? <progress value={tree.progress} max={1} className="w-full accent-current" aria-label={language === "ar" ? "التقدم" : "Progress"} /> : null}
          <div className="flex gap-2">{tree?.actions.map((action) => <a key={action.id} href={action.deepLink} aria-label={action.accessibilityLabel} className="rounded-lg px-3 py-2 text-xs font-semibold" style={{ backgroundColor: accent, color: "#061a1d" }}>{action.label}</a>)}</div>
        </div>}
    </section>
  );
}

function rgb(argb: string): string { return `#${argb.slice(-6)}`; }
function rgba(argb: string, opacity: number): string {
  const hex = argb.slice(-6);
  const red = Number.parseInt(hex.slice(0, 2), 16);
  const green = Number.parseInt(hex.slice(2, 4), 16);
  const blue = Number.parseInt(hex.slice(4, 6), 16);
  return `rgba(${red},${green},${blue},${Math.max(0, Math.min(100, opacity)) / 100})`;
}
function formatCountdown(milliseconds: number): string {
  const total = Math.max(0, Math.floor(milliseconds / 1000));
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;
  return [hours, minutes, seconds].map((value) => String(value).padStart(2, "0")).join(":");
}
