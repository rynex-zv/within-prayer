import { createFileRoute } from "@tanstack/react-router";
import { AppLink } from "@/components/AppLink";
import { useEffect, useRef } from "react";
import { useTasbih } from "@/domains/tasbih/tasbihClient";
import { Card } from "@/components/Card";
import { Picker } from "@/components/Picker";
import { Pencil, RotateCcw } from "lucide-react";
import { cn } from "@/lib/utils";
import { TasbihStrand } from "@/components/tasbih/TasbihStrand";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useDeviceClass } from "@/domains/home/homeClient";

export const Route = createFileRoute("/tasbih")({
  head: () => ({
    meta: [],
  }),
  component: TasbihPage,
});

function TasbihPage() {
  usePageLog("tasbih");

  const t = useAppLabels();
  const { data, increment, reset, selectPreset } = useTasbih();
  const device = useDeviceClass();
  const large = device === "desktop" || device === "wide";

  // Keyboard counting on computers: Space counts unless the user is typing in a field.
  const incrementRef = useRef(increment);
  incrementRef.current = increment;
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => {
      if (event.code !== "Space" || event.repeat) return;
      const target = event.target instanceof HTMLElement ? event.target : null;
      if (target && (target.isContentEditable || ["INPUT", "TEXTAREA", "SELECT", "BUTTON"].includes(target.tagName) || target.getAttribute("role") === "button")) return;
      event.preventDefault();
      void incrementRef.current();
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  if (!data) {
    return <div className="h-80 animate-pulse rounded-xl bg-muted" />;
  }

  const selectedPreset = data.presets.find(
    (p) => p.id === data.selectedPresetId,
  );

  // Progress through the preset's phrases (same order and targets Core uses).
  let consumed = 0;
  const itemProgress = (selectedPreset?.items ?? []).map((item) => {
    const done = Math.max(0, Math.min(item.targetCount, data.count - consumed));
    const current = data.count >= consumed && data.count < consumed + item.targetCount;
    consumed += item.targetCount;
    return { done, current };
  });

  return (
    <div className="flex flex-col gap-3 lg:grid lg:min-h-[calc(100vh-5rem)] lg:grid-cols-[minmax(0,1fr)_380px] lg:gap-6" data-selector-name="tasbih:page">
      <div className="flex items-center justify-end lg:hidden">
        <PageLog page="tasbih" />
      </div>

      <Card className="flex flex-col items-center gap-4 overflow-hidden px-0 py-5 lg:min-h-0 lg:py-8">
        <TasbihStrand
          count={data.count}
          currentPhrase={data.currentPhrase}
          progressText={data.progressText}
          onIncrement={increment}
          fitHeight={large}
          className={large ? "flex-1" : undefined}
        />

        <div className="flex flex-wrap items-center justify-center gap-3 px-4">
        <button
          onClick={reset}
          data-selector-name="tasbih:reset"
          className="inline-flex items-center gap-2 rounded-full border border-border bg-card px-4 py-2 text-sm font-medium hover:bg-muted"
        >
          <RotateCcw className="h-4 w-4" />
          {t("reset")}
        </button>
        <span className="hidden text-base text-muted-foreground lg:inline">{t("tasbihSpaceHint")}</span>
        </div>
      </Card>

      <Card className="lg:self-start">
        <div className="mb-2 flex items-center justify-between gap-2">
          <span className="text-sm font-semibold">{t("presets")}</span>
          <AppLink to="/tasbih/edit" data-selector-name="tasbih:edit" className="inline-flex items-center gap-1.5 rounded-full border border-border px-3 py-1.5 text-xs font-medium hover:bg-muted">
            <Pencil className="h-3.5 w-3.5" aria-hidden="true" />
            {t("edit")}
          </AppLink>
        </div>

        <Picker
          value={data.selectedPresetId}
          onChange={selectPreset}
          ariaLabel={t("presets")}
          selectorName="tasbih:preset-picker"
        >
          {data.presets.map((p) => (
            <option
              key={p.id}
              value={p.id}
              disabled={
                !data.isPresetSelectionEnabled &&
                p.id !== data.selectedPresetId
              }
            >
              {p.name}
            </option>
          ))}
        </Picker>

        {!data.isPresetSelectionEnabled && (
          <p className="mt-2 text-xs text-muted-foreground">
            {t("resetToChangePreset")}
          </p>
        )}

        <ul className="mt-3 space-y-1.5">
          {selectedPreset?.items.map((it, i) => (
            <li
              key={i}
              className={cn("flex flex-col gap-1.5 rounded-md px-3 py-2 text-sm", itemProgress[i]?.current ? "bg-primary/15 text-primary" : "bg-muted/60")}
            >
              <span className="flex items-start justify-between gap-2">
                <span className="min-w-0 flex-1 [overflow-wrap:anywhere]">{it.text}</span>
                <span dir="ltr" className="shrink-0 pt-0.5 text-xs font-semibold tabular-nums text-muted-foreground">
                  {itemProgress[i]?.done ?? 0} / {it.targetCount}
                </span>
              </span>
              <span className="h-1 overflow-hidden rounded-full bg-background/60">
                <span className="block h-full rounded-full bg-primary" style={{ width: `${((itemProgress[i]?.done ?? 0) / Math.max(1, it.targetCount)) * 100}%` }} />
              </span>
            </li>
          ))}
        </ul>
      </Card>
    </div>
  );
}
