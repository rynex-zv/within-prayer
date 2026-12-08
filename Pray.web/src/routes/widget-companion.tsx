import { createFileRoute, redirect } from "@tanstack/react-router";
import { useEffect, useState } from "react";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";
import { beginWidgetCompanionDrag, closeWidgetCompanion, getWidgetCompanionState } from "@/domains/widgets/widgetClient";
import type { WidgetCompanionState, WidgetProfileDocument } from "@/domains/widgets/types";
import { HOME_WIDGETS, HOME_WIDGET_FOR_TEMPLATE } from "@/components/home/HomeWidgets";
import { WidgetLookProvider } from "@/components/home/widgetLook";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";

export const Route = createFileRoute("/widget-companion")({
  beforeLoad: () => { if (!WIDGET_EDITOR_ENABLED) throw redirect({ to: "/" }); },
  component: WidgetCompanionPage,
});

function WidgetCompanionPage() {
  const L = useAppLabels();
  const profiles = useProjection<WidgetProfileDocument>("widgets.getProfiles", undefined, "widgets.profiles");
  const [state, setState] = useState<WidgetCompanionState | null>(null);
  const [size, setSize] = useState(() => ({ width: window.innerWidth, height: window.innerHeight }));

  useEffect(() => {
    void getWidgetCompanionState().then((result) => { if (result.ok) setState(result.data); });
  }, []);

  useEffect(() => {
    const onResize = () => setSize({ width: window.innerWidth, height: window.innerHeight });
    window.addEventListener("resize", onResize);
    return () => window.removeEventListener("resize", onResize);
  }, []);

  const profile = profiles.data?.profiles.find((item) => item.id === state?.settings.profileId) ?? profiles.data?.profiles[0];
  const Widget = HOME_WIDGETS[HOME_WIDGET_FOR_TEMPLATE[profile?.template ?? "NextPrayer"] ?? "nextPrayer"];

  return (
    <section className="group relative h-screen w-screen select-none overflow-hidden bg-background p-1" data-selector-name="widget-companion:page">
      {state && !state.supported ? (
        <div role="alert" className="grid h-full place-items-center rounded-3xl border border-border/70 bg-card p-4 text-center text-sm text-muted-foreground">{state.error}</div>
      ) : (
        // The desktop widget shows the chosen widget: a Home card, with a user-made widget's pieces and colors.
        <WidgetLookProvider look={{ hidden: profile?.hidden ?? [], style: profile && !profile.isBuiltIn ? profile.style : null }}>
          <Widget width={size.width} height={size.height} />
        </WidgetLookProvider>
      )}
      <div
        className="absolute inset-x-0 top-0 h-4 cursor-move"
        onPointerDown={(event) => { if (event.button === 0) void beginWidgetCompanionDrag(); }}
        data-selector-name="widget-companion:drag"
      />
      <button
        type="button"
        className="absolute end-2 top-2 grid h-7 w-7 place-items-center rounded-full border border-border bg-card text-base text-muted-foreground opacity-0 transition group-hover:opacity-100 focus:opacity-100"
        aria-label={L("close")}
        onClick={() => void closeWidgetCompanion()}
        data-selector-name="widget-companion:close"
      >×</button>
    </section>
  );
}
