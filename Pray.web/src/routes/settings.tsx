import { UpdateBadge } from "@/components/UpdateBadge";
import { createFileRoute, Outlet, useNavigate, useRouterState } from "@tanstack/react-router";
import { Card } from "@/components/Card";
import { Palette, Bell, Info, ChevronRight, PanelsTopLeft, Music, ShieldCheck, BookOpen, Smartphone } from "lucide-react";
import { useWallpaperSupported } from "@/components/alerts/LiveWallpaperSection";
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
  // Phone and tablet: the menu is its own page. Desktop and wide: every section, the Home screen editor included,
  // opens beside the menu (one settings layout everywhere).
  const twoPane = device === "desktop" || device === "wide";
  if (!twoPane) {
    const content = pathname === "/settings" ? <SettingsIndex /> : <Outlet />;
    return pathname === "/settings/home" ? content : <div className="mx-auto w-full max-w-3xl">{content}</div>;
  }
  return (
    <div className="mx-auto grid w-full max-w-[110rem] grid-cols-[21rem_minmax(0,1fr)] items-start gap-6" data-selector-name="settings:two-pane">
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
  { to: "/settings/theme", icon: Palette, titleKey: "themeDiagnostics", subtitleKey: "themeLanguageAccent" },
  { to: "/settings/alerts", icon: Bell, titleKey: "alertsAndSystem", subtitleKey: "alertsAndSystemSub" },
  { to: "/settings/adhan", icon: Music, titleKey: "adhanSounds", subtitleKey: "adhanSoundsSub" },
  { to: "/settings/adhkar", icon: BookOpen, titleKey: "alarmReminders", subtitleKey: "alarmRemindersSub" },
  { to: "/settings/permissions", icon: ShieldCheck, titleKey: "permissions", subtitleKey: "permissionsSub" },
  ...(WIDGET_EDITOR_ENABLED ? [{ to: "/settings/widgets" as const, icon: PanelsTopLeft, titleKey: "widgets", subtitleKey: "widgetsSubtitle" }] : []),
  { to: "/settings/wallpaper", icon: Smartphone, titleKey: "liveWallpaperTitle", subtitleKey: "liveWallpaperSub" },
  { to: "/settings/about", icon: Info, titleKey: "about", subtitleKey: "appAndContactInfo" },
] as const;

const groups: string[][] = [
  ["themeDiagnostics"],
  ["alertsAndSystem", "adhanSounds", "alarmReminders", "permissions"],
  ["widgets", "liveWallpaperTitle", "about"],
];

function SettingsIndex({ activePath }: { activePath?: string } = {}) {
  usePageLog("settings");
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const navigate = useNavigate();
  // The lock screen wallpaper exists only in the Android app.
  const wallpaper = useWallpaperSupported();
  const shown = items.filter((item) => item.titleKey !== "liveWallpaperTitle" || wallpaper);
  return (
    <div className="flex flex-col gap-3" data-selector-name="settings:index" dir={direction}>
      <div className="flex items-center justify-between gap-2">
        <h1 className="text-xl font-bold" data-selector-name="settings:index-title">{t("settings")}</h1>
        <PageLog page="settings" />
      </div>
      {groups.map((group, index) => (
        <Card key={index} className="divide-y divide-border p-0" data-selector-name={`settings:group:${index + 1}`}>
          {shown.filter((item) => group.includes(item.titleKey)).map((it) => {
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
