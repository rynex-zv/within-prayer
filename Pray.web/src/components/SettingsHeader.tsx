import { useCanGoBack, useNavigate, useRouter } from "@tanstack/react-router";
import { ChevronLeft, ChevronRight } from "lucide-react";
import type { ReactNode } from "react";
import { PageLog } from "@/components/PageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useAppStore } from "@/state/appStore";

/** Page header with a back button: to Settings, or to the page an editor belongs to (Tasbih, the adhan screen). */
export function SettingsHeader({ title, logPage, children, backTo = "/settings" }: { title: string; logPage?: string; children?: ReactNode; backTo?: "/" | "/settings" | "/tasbih" | "/alarm" | "/qada" }) {
  const navigate = useNavigate();
  const router = useRouter();
  // Back returns to the page this one was opened from (Today, a prayer sheet, Settings); backTo is for a page opened directly.
  const canGoBack = useCanGoBack();
  const direction = useAppStore((state) => state.direction);
  const t = useAppLabels();
  const BackIcon = direction === "rtl" ? ChevronRight : ChevronLeft;
  return (
    <div className="mb-3 flex items-center gap-2" dir={direction}>
      <button
        type="button"
        onClick={() => {
          if (canGoBack) router.history.back();
          else void navigate({ to: backTo });
        }}
        data-selector-name="settings:back"
        className="rounded-full p-2 hover:bg-muted"
        aria-label={t("back")}
      >
        <BackIcon className="h-5 w-5" />
      </button>
      <h1 className="flex-1 text-lg font-bold" data-selector-name="settings:title">{title}</h1>
      <PageLog page={logPage ?? `settings.${title.toLowerCase().replace(/[^a-z0-9]+/g, "-")}`} />
      {children}
    </div>
  );
}
