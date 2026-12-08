import { UpdateBadge } from "./UpdateBadge";
import { useNavigate, useRouterState } from "@tanstack/react-router";
import { Sun, Calendar, Compass, Circle, ListChecks, Settings as SettingsIcon } from "lucide-react";
import { cn } from "@/lib/utils";
import { useAppStore } from "@/state/appStore";
import { useDeviceClass, useHome } from "@/domains/home/homeClient";

const tabs = [
  { to: "/", icon: Sun, key: "today" },
  { to: "/calendar", icon: Calendar, key: "calendar" },
  { to: "/qibla", icon: Compass, key: "qibla" },
  { to: "/tasbih", icon: Circle, key: "tasbih" },
  { to: "/qada", icon: ListChecks, key: "qada" },
  { to: "/settings", icon: SettingsIcon, key: "settings" },
] as const;

export function BottomTabs({ labels }: { labels: Record<string, string> }) {
  const pathname = useRouterState({ select: (s) => s.location.pathname });
  const navigate = useNavigate();
  const direction = useAppStore((state) => state.direction);
  // dir={direction} already mirrors the row; reversing the array as well put Today on the wrong edge in RTL.
  const orderedTabs = tabs;
  const device = useDeviceClass();
  const customHome = useHome().data?.devices[device]?.mode === "custom";

  return (
    <nav
      className="safe-bottom fixed inset-x-0 bottom-0 z-30 border-t border-border bg-card/90 backdrop-blur-md md:hidden"
      data-selector-name="bottom-tabs"
      dir={direction}
    >
      <ul className="mx-auto flex max-w-md items-stretch justify-between px-2 pt-1.5">
        {orderedTabs.map((t) => {
          const active = t.to === "/" ? pathname === "/" : pathname.startsWith(t.to);
          const Icon = t.icon;
          return (
            <li key={t.key} className="flex-1">
              <button
                type="button"
                onClick={() => {
                  void navigate({ to: t.to });
                }}
                data-selector-name={`tab:${t.key}`}
                className={cn(
                  "relative flex w-full flex-col items-center gap-0.5 rounded-xl px-2 py-1.5 text-[0.6875rem] font-medium transition-all duration-200 active:scale-95",
                  active ? "text-primary" : "text-muted-foreground hover:text-foreground",
                )}
              >
                {active && (
                  <span className="pointer-events-none absolute inset-x-3 top-0 h-0.5 rounded-full bg-primary" />
                )}
                <span className="relative inline-flex">
                  <Icon className={cn("h-5 w-5 transition-transform", active && "scale-110 stroke-[2.5]")} />
                  {t.key === "settings" ? <UpdateBadge /> : null}
                </span>
                <span>{t.key === "today" && customHome ? labels.homeTab ?? labels[t.key] : labels[t.key] ?? t.key}</span>
              </button>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}

/**
 * Tablet and larger: the app fills the window and navigation moves to the reading-start edge. A compact rail on
 * tablets (icons over labels), a labelled sidebar from desktop width.
 */
export function SideNav({ labels }: { labels: Record<string, string> }) {
  const pathname = useRouterState({ select: (s) => s.location.pathname });
  const navigate = useNavigate();
  const device = useDeviceClass();
  const customHome = useHome().data?.devices[device]?.mode === "custom";
  return (
    <nav
      aria-label={labels.navigation ?? "Navigation"}
      className="hidden h-full shrink-0 flex-col gap-1 border-e border-border bg-card/60 px-2 py-6 md:flex md:w-24 xl:w-60 xl:px-4"
      data-selector-name="side-nav"
    >
      <div className="mb-6 flex items-center justify-center gap-2 xl:justify-start xl:px-3">
        <svg width="28" height="28" viewBox="0 0 24 24" fill="none" className="stroke-primary" strokeWidth="1.4" aria-hidden="true">
          <rect x="6" y="6" width="12" height="12" /><rect x="6" y="6" width="12" height="12" transform="rotate(45 12 12)" />
        </svg>
        <span className="hidden text-base font-bold xl:inline" dir="auto">{labels.appShortTitle ?? "Within Prayer"}</span>
      </div>
      {tabs.map((t) => {
        const active = t.to === "/" ? pathname === "/" : pathname.startsWith(t.to);
        const Icon = t.icon;
        const label = t.key === "today" && customHome ? labels.homeTab ?? labels[t.key] : labels[t.key] ?? t.key;
        return (
          <button
            key={t.key}
            type="button"
            onClick={() => { void navigate({ to: t.to }); }}
            aria-current={active ? "page" : undefined}
            data-selector-name={`side-tab:${t.key}`}
            className={cn(
              "relative flex flex-col items-center gap-1 rounded-2xl px-2 py-2.5 text-[0.6875rem] font-medium transition xl:flex-row xl:gap-3 xl:px-3 xl:text-sm",
              active ? "bg-primary/15 font-semibold text-primary" : "text-muted-foreground hover:bg-muted/60 hover:text-foreground",
            )}
          >
            <span className="relative inline-flex">
              <Icon className="h-5 w-5" />
              {t.key === "settings" ? <UpdateBadge /> : null}
            </span>
            <span>{label}</span>
          </button>
        );
      })}
    </nav>
  );
}
