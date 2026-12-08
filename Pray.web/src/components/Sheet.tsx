import { useEffect, type ReactNode } from "react";
import { X } from "lucide-react";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";

/**
 * A sheet that settings open in, beside what they change: from the bottom on phones, as a panel on the side on wider
 * screens. Escape, the close button and a tap outside close it.
 */
export function Sheet({ title, subtitle, onClose, selectorName, children }: {
  title: ReactNode; subtitle?: ReactNode; onClose: () => void; selectorName: string; children: ReactNode;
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
        className="safe-bottom flex max-h-[88vh] w-full max-w-lg flex-col overflow-hidden rounded-t-3xl border border-border bg-card shadow-2xl md:h-full md:max-h-none md:w-[28rem] md:max-w-none md:rounded-none md:border-y-0 md:border-e-0"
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
        <div className="min-h-0 flex-1 overflow-y-auto p-4" data-selector-name={`${selectorName}:page`}>
          {children}
        </div>
      </div>
    </div>
  );
}
