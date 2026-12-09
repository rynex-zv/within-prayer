import { useEffect, type ReactNode } from "react";
import { ChevronLeft, ChevronRight, X } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";

/**
 * A sheet that settings open in, beside what they change: from the bottom on phones, as a panel on the side on wider
 * screens. Escape, the close button and a tap outside close it. With `steps`, arrows on the window's two sides go to
 * the previous and next item (the prayer sheet steps through the day's prayers); a missing side shows no arrow. The
 * arrows are fixed to the middle of the screen (of the panel on wide screens), so they stay under the finger whatever
 * height each item gives the sheet; the sheet's content keeps clear of them.
 */
export type SheetSteps = { previous?: () => void; next?: () => void; previousLabel: string; nextLabel: string };

export function Sheet({ title, subtitle, onClose, selectorName, steps, children }: {
  title: ReactNode; subtitle?: ReactNode; onClose: () => void; selectorName: string; steps?: SheetSteps; children: ReactNode;
}) {
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  useEffect(() => {
    const onKey = (event: KeyboardEvent) => { if (event.key === "Escape") onClose(); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  return (
    <div
      className="fixed inset-0 z-40 flex items-end justify-center bg-background/60 backdrop-blur-sm md:items-stretch md:justify-end"
      onClick={onClose}
      data-selector-name={`${selectorName}:sheet`}
      dir={direction}
    >
      <div
        role="dialog"
        aria-modal="true"
        aria-labelledby={`${selectorName}-sheet-title`}
        className="safe-bottom relative flex max-h-[88vh] w-full max-w-lg flex-col overflow-hidden rounded-t-3xl border border-border bg-card shadow-2xl md:h-full md:max-h-none md:w-[28rem] md:max-w-none md:rounded-none md:border-y-0 md:border-e-0"
        onClick={(event) => event.stopPropagation()}
      >
        <div className="flex items-start justify-between gap-2 border-b border-border px-4 py-3">
          <div className="min-w-0">
            <h2 id={`${selectorName}-sheet-title`} className="text-lg font-bold">{title}</h2>
            {subtitle ? <div className="text-sm text-muted-foreground">{subtitle}</div> : null}
          </div>
          <button type="button" onClick={onClose} className="shrink-0 rounded-full p-2 hover:bg-muted" aria-label={t("close")} data-selector-name={`${selectorName}:close`}>
            <X className="h-5 w-5" />
          </button>
        </div>
        <div className={`min-h-0 flex-1 overflow-y-auto py-4 ${steps ? "px-12" : "px-4"}`} data-selector-name={`${selectorName}:page`}>
          {children}
        </div>
        {steps?.previous ? (
          <StepButton onClick={steps.previous} label={steps.previousLabel} selectorName={`${selectorName}:previous`} side="start">
            {direction === "rtl" ? <ChevronRight className="h-6 w-6" /> : <ChevronLeft className="h-6 w-6" />}
          </StepButton>
        ) : null}
        {steps?.next ? (
          <StepButton onClick={steps.next} label={steps.nextLabel} selectorName={`${selectorName}:next`} side="end">
            {direction === "rtl" ? <ChevronLeft className="h-6 w-6" /> : <ChevronRight className="h-6 w-6" />}
          </StepButton>
        ) : null}
      </div>
    </div>
  );
}

function StepButton({ onClick, label, selectorName, side, children }: { onClick: () => void; label: string; selectorName: string; side: "start" | "end"; children: ReactNode }) {
  // Phones: fixed to the middle of the screen at its edge. Wide screens: the middle of the side panel at its edge.
  return (
    <button
      type="button"
      onClick={onClick}
      className={`fixed top-1/2 z-50 flex h-10 w-10 -translate-y-1/2 items-center justify-center rounded-full border border-border bg-card/95 shadow-lg hover:bg-muted md:absolute ${side === "start" ? "start-1" : "end-1"}`}
      aria-label={label}
      data-selector-name={selectorName}
    >
      {children}
    </button>
  );
}
