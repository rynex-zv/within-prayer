import { useEffect, type ReactNode } from "react";
import { ChevronLeft, ChevronRight, X } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";

/**
 * A sheet that settings open in, beside what they change: from the bottom on phones, as a panel on the side on wider
 * screens. Escape, the close button and a tap outside close it. With `steps`, arrows on both sides of the title go to
 * the previous and next item (the prayer sheet steps through the day's prayers); a missing side shows no arrow. Such a
 * sheet keeps one height, so the arrows stay under the finger whatever each item shows.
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
        className={`safe-bottom flex max-h-[88vh] w-full max-w-lg flex-col ${steps ? "h-[88vh]" : ""} overflow-hidden rounded-t-3xl border border-border bg-card shadow-2xl md:h-full md:max-h-none md:w-[28rem] md:max-w-none md:rounded-none md:border-y-0 md:border-e-0`}
        onClick={(event) => event.stopPropagation()}
      >
        <div className={`flex justify-between gap-2 border-b border-border px-4 py-3 ${steps ? "items-center" : "items-start"}`}>
          {steps ? (
            <>
              {/* Same width as the close button, so the prayer and its arrows sit in the middle of the sheet. */}
              <span className="w-9 shrink-0" aria-hidden="true" />
              <div className="flex min-w-0 flex-1 items-center justify-center gap-3">
                <StepButton onClick={steps.previous} label={steps.previousLabel} selectorName={`${selectorName}:previous`}>
                  {direction === "rtl" ? <ChevronRight className="h-6 w-6" /> : <ChevronLeft className="h-6 w-6" />}
                </StepButton>
                <div className="w-32 shrink-0 truncate text-center">
                  <h2 id={`${selectorName}-sheet-title`} className="text-lg font-bold">{title}</h2>
                  {subtitle ? <div className="text-sm text-muted-foreground">{subtitle}</div> : null}
                </div>
                <StepButton onClick={steps.next} label={steps.nextLabel} selectorName={`${selectorName}:next`}>
                  {direction === "rtl" ? <ChevronLeft className="h-6 w-6" /> : <ChevronRight className="h-6 w-6" />}
                </StepButton>
              </div>
            </>
          ) : (
            <div className="min-w-0">
              <h2 id={`${selectorName}-sheet-title`} className="text-lg font-bold">{title}</h2>
              {subtitle ? <div className="text-sm text-muted-foreground">{subtitle}</div> : null}
            </div>
          )}
          <button type="button" onClick={onClose} className="shrink-0 rounded-full p-2 hover:bg-muted" aria-label={t("close")} data-selector-name={`${selectorName}:close`}>
            <X className="h-5 w-5" />
          </button>
        </div>
        <div className="min-h-0 flex-1 overflow-y-auto p-4" data-selector-name={`${selectorName}:page`}>
          {children}
        </div>
      </div>
    </div>
  );
}

function StepButton({ onClick, label, selectorName, children }: { onClick?: () => void; label: string; selectorName: string; children: ReactNode }) {
  // The first and last item keep the space empty, so the title stays centred.
  if (!onClick) return <span className="h-10 w-10 shrink-0" aria-hidden="true" />;
  return (
    <button type="button" onClick={onClick} className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full border border-border hover:bg-muted" aria-label={label} data-selector-name={selectorName}>
      {children}
    </button>
  );
}
