import { useEffect, type ReactNode } from "react";
import { ChevronLeft, ChevronRight, X } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";

/**
 * A sheet that settings open in, beside what they change: from the bottom on phones, as a panel on the side on wider
 * screens. Escape, the close button and a tap outside close it. With `steps` (the prayer sheet stepping through the
 * day's prayers) the title and its previous/next arrows form one bar pinned to the sheet's bottom: the sheet grows
 * upwards from the bottom of the screen, so the bar never moves between items and always shows which item is open;
 * the content above it scrolls when there is not enough room. A missing side shows no arrow.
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

  const titleBlock = (
    <>
      <h2 id={`${selectorName}-sheet-title`} className="text-lg font-bold">{title}</h2>
      {subtitle ? <div className="text-sm text-muted-foreground">{subtitle}</div> : null}
    </>
  );
  const close = (
    <button type="button" onClick={onClose} className="shrink-0 rounded-full p-2 hover:bg-muted" aria-label={t("close")} data-selector-name={`${selectorName}:close`}>
      <X className="h-5 w-5" />
    </button>
  );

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
        className="safe-bottom flex max-h-[88vh] w-full max-w-lg flex-col overflow-hidden rounded-t-3xl border border-border bg-card shadow-2xl md:h-full md:max-h-none md:w-[28rem] md:max-w-none md:rounded-none md:border-y-0 md:border-e-0"
        onClick={(event) => event.stopPropagation()}
      >
        {steps ? (
          <div className="flex justify-end px-2 pt-2">{close}</div>
        ) : (
          <div className="flex items-start justify-between gap-2 border-b border-border px-4 py-3">
            <div className="min-w-0">{titleBlock}</div>
            {close}
          </div>
        )}
        <div className={`min-h-0 flex-1 overflow-y-auto px-4 ${steps ? "pb-4" : "py-4"}`} data-selector-name={`${selectorName}:page`}>
          {children}
        </div>
        {steps ? (
          <div className="flex shrink-0 items-center gap-2 border-t border-border px-3 py-3" data-selector-name={`${selectorName}:steps`}>
            <StepButton onClick={steps.previous} label={steps.previousLabel} selectorName={`${selectorName}:previous`}>
              {direction === "rtl" ? <ChevronRight className="h-6 w-6" /> : <ChevronLeft className="h-6 w-6" />}
            </StepButton>
            <div className="min-w-0 flex-1 text-center">{titleBlock}</div>
            <StepButton onClick={steps.next} label={steps.nextLabel} selectorName={`${selectorName}:next`}>
              {direction === "rtl" ? <ChevronLeft className="h-6 w-6" /> : <ChevronRight className="h-6 w-6" />}
            </StepButton>
          </div>
        ) : null}
      </div>
    </div>
  );
}

function StepButton({ onClick, label, selectorName, children }: { onClick?: () => void; label: string; selectorName: string; children: ReactNode }) {
  // The first and last item keep the space empty, so the other arrow and the title stay where they are.
  if (!onClick) return <span className="h-11 w-11 shrink-0" aria-hidden="true" />;
  return (
    <button type="button" onClick={onClick} className="flex h-11 w-11 shrink-0 items-center justify-center rounded-full border border-border hover:bg-muted" aria-label={label} data-selector-name={selectorName}>
      {children}
    </button>
  );
}
