import { UpdateBadge } from "@/components/UpdateBadge";
import { createFileRoute, Outlet, useNavigate, useRouterState } from "@tanstack/react-router";
import { Card } from "@/components/Card";
import { LayoutGrid, MapPin, Palette, Volume2, Bell, ShieldCheck, AlarmClock, Circle, Info, ChevronRight, PanelsTopLeft } from "lucide-react";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useAppLabels } from "@/hooks/useAppLabels";
import { cn } from "@/lib/utils";
import { useAppStore } from "@/state/appStore";
import { useDeviceClass } from "@/domains/home/homeClient";

export const Route = createFileRoute("/settings")({
  head: () => ({
    meta: [],
  }),
  component: SettingsLayout,
});

function SettingsLayout() {
  const pathname = useRouterState({ select: (s) => s.location.pathname });
  const device = useDeviceClass();
  const t = useAppLabels();
  // Phone and tablet: the menu is its own page. Desktop and wide: the menu stays beside the open section; the
  // Home screen editor needs the whole width for its grid, so it opens without the menu.
  const twoPane = (device === "desktop" || device === "wide") && pathname !== "/settings/home";
  if (!twoPane) {
    const content = pathname === "/settings" ? <SettingsIndex /> : <Outlet />;
    return pathname === "/settings/home" ? content : <div className="mx-auto w-full max-w-3xl">{content}</div>;
  }
  return (
    <div className="mx-auto grid w-full max-w-[1500px] grid-cols-[340px_minmax(0,1fr)] items-start gap-6" data-selector-name="settings:two-pane">
      <div className="sticky top-0"><SettingsIndex activePath={pathname} /></div>
      <div className="min-w-0">
        {pathname === "/settings" ? (
          <div className="flex h-64 items-center justify-center rounded-3xl border border-dashed border-border text-muted-foreground">{t("settingsPickSection")}</div>
        ) : <Outlet />}
      </div>
    </div>
  );
}

const items = [
  { to: "/settings/home", icon: LayoutGrid, titleKey: "homeScreen", subtitleKey: "homeScreenSub" },
  { to: "/settings/locations", icon: MapPin, titleKey: "locations", subtitleKey: "locationAndGps" },
  { to: "/settings/theme", icon: Palette, titleKey: "themeDiagnostics", subtitleKey: "themeLanguageAccent" },
  { to: "/settings/adhan", icon: Volume2, titleKey: "adhan", subtitleKey: "soundAndCalculation" },
  { to: "/settings/notifications", icon: Bell, titleKey: "notifications", subtitleKey: "remindersAndVibration" },
  { to: "/settings/permissions", icon: ShieldCheck, titleKey: "permissions", subtitleKey: "systemPermissions" },
  { to: "/settings/alarms", icon: AlarmClock, titleKey: "alarmReminders", subtitleKey: "alarmScreenReminders" },
  { to: "/settings/tasbih", icon: Circle, titleKey: "tasbihSettings", subtitleKey: "tasbihPresets" },
  ...(WIDGET_EDITOR_ENABLED ? [{ to: "/settings/widgets" as const, icon: PanelsTopLeft, titleKey: "widgets", subtitleKey: "widgetsSubtitle" }] : []),
  { to: "/settings/about", icon: Info, titleKey: "about", subtitleKey: "appAndContactInfo" },
] as const;

const groups: string[][] = [
  ["homeScreen", "locations", "themeDiagnostics"],
  ["adhan", "notifications", "permissions", "alarmReminders"],
  ["tasbihSettings", "widgets", "about"],
];

function SettingsIndex({ activePath }: { activePath?: string } = {}) {
  usePageLog("settings");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const navigate = useNavigate();
  return (
    <div className="flex flex-col gap-3" data-selector-name="settings:index" dir={direction}>
      <div className="flex items-center justify-between gap-2">
        <h1 className="text-xl font-bold" data-selector-name="settings:index-title">{t("settings")}</h1>
        <PageLog page="settings" />
      </div>
      {groups.map((group, index) => (
        <Card key={index} className="divide-y divide-border p-0" data-selector-name={`settings:group:${index + 1}`}>
          {items.filter((item) => group.includes(item.titleKey)).map((it) => {
            const Icon = it.icon;
            return (
              <button
                key={it.to}
                type="button"
                onClick={() => {
                  void navigate({ to: it.to });
                }}
                data-selector-name={`settings:row:${it.titleKey}`}
                aria-current={activePath === it.to ? "page" : undefined}
                className={cn(
                  "flex w-full items-center gap-3 px-4 py-3 text-start transition-colors hover:bg-muted/60",
                  activePath === it.to && "bg-primary/10 text-primary",
                )}
              >
                <div className="relative flex h-9 w-9 items-center justify-center rounded-full bg-secondary text-secondary-foreground">
                  <Icon className="h-4 w-4" />
                  {it.titleKey === "about" ? <UpdateBadge /> : null}
                </div>
                <div className="flex-1">
                  <div className="text-sm font-semibold">{t(it.titleKey)}</div>
                  <div className="text-xs text-muted-foreground">{t(it.subtitleKey)}</div>
                </div>
                <ChevronRight className={cn("h-4 w-4 text-muted-foreground", direction === "rtl" && "rotate-180")} />
              </button>
            );
          })}
        </Card>
      ))}
    </div>
  );
}
