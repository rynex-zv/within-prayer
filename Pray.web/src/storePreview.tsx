import { useState } from "react";
import type { LocationRewrite } from "@tanstack/react-router";
import { executeCommand, executeProjectionCommand, patchSettingsSection } from "@/client/applicationClient";
import { appClient } from "@/client/appClient";
import { MANUAL_LOCATION_EDIT } from "@/lib/locationEdit";
import { interfaceLanguages, setLanguage } from "@/state/appStore";
import { storePreviewBase, storePreviewFixedScene } from "@/storePreviewPath";
import { pathInSite, sitePath } from "@/siteBase";
import "./storePreview.css";

const languageKey = "pray.storePreview.language";
// The demo tasbih sits mid-round (31 of 33 on the first dhikr, 31 / 100 overall).
const DEMO_TASBIH_COUNT = 31;
/** Showcase names for app routes; every other app route is served under the showcase prefix as is. */
const aliases = {
  "/today": "/",
  "/widgets": "/settings/widgets",
} as const;
const base = storePreviewBase() ?? "/secret/preview";
// Page addresses may carry the site folder (GitHub Pages); router addresses never do.
const pagesInside = (pathname: string) => {
  const rest = pathInSite(pathname).slice(base.length).replace(/\/+$/, "");
  return rest === "" ? "/today" : rest;
};
const screens = ["today", "qibla", "calendar", "tasbih", "qada", "widgets"] as const;

function previewLanguage() {
  // ?lang=ar picks the language for an embed; the picker page keeps it for the tab.
  const requested = new URLSearchParams(window.location.search).get("lang");
  if (requested && interfaceLanguages.some(({ code }) => code === requested)) sessionStorage.setItem(languageKey, requested);
  const saved = sessionStorage.getItem(languageKey);
  return interfaceLanguages.find(({ code }) => code === saved)?.code ?? interfaceLanguages[0].code;
}

export const isPreviewSettings = () => pagesInside(window.location.pathname) === "/pick";
export const isLockWidgetsPreview = () => pagesInside(window.location.pathname) === "/lock-widgets";
export const isPreviewPage = () => storePreviewBase() !== undefined && !isPreviewSettings() && !isLockWidgetsPreview();

export const previewRewrite: LocationRewrite = {
  input: ({ url }) => {
    if (storePreviewBase(url.pathname) !== base) return url;
    const inside = pagesInside(url.pathname);
    if (inside === "/widgets" && !url.searchParams.has("step")) url.searchParams.set("step", "choose");
    url.pathname = aliases[inside as keyof typeof aliases] ?? inside;
    return url;
  },
  output: ({ url }) => {
    // Links stay inside the showcase, so a reload never drops the visitor into the real app.
    const alias = Object.entries(aliases).find(([, path]) => path === url.pathname)?.[0];
    url.pathname = `${base}${alias ?? url.pathname}`;
    return url;
  },
};

async function previewCommand<T = unknown>(name: string, payload?: unknown): Promise<T> {
  const result = await executeCommand<T>(name, payload);
  if (!result.ok) throw new Error(`${name}: ${result.error}`);
  return result.data;
}

function qadaPreviewBackup() {
  const today = new Intl.DateTimeFormat("sv-SE", { timeZone: "Europe/Amsterdam" }).format(new Date());
  const day = (ago: number) => new Date(Date.parse(`${today}T12:00:00Z`) - ago * 86_400_000).toISOString();
  // Totals by prayer match the reference, with entries across several weeks for the progress chart.
  const history = [
    [35, 1, 1, 0, 1, 0], [30, 0, 1, 1, 1, 1], [27, 1, 0, 0, 2, 0],
    [22, 0, 2, 1, 1, 0], [19, 1, 1, 1, 2, 1], [16, 1, 1, 1, 1, 1],
    [13, 1, 1, 1, 2, 1], [10, 0, 1, 1, 1, 1], [8, 1, 2, 1, 2, 1],
    [6, 0, 1, 1, 1, 1], [4, 1, 1, 1, 1, 1], [2, 1, 1, 1, 2, 1],
    [0, 1, 1, 1, 1, 1],
  ];
  const entries = history.map(([ago, fajr, dhuhr, asr, maghrib, isha], index) => ({
    id: String(index + 2), kind: "prayed", source: "tap",
    counts: { fajr, dhuhr, asr, maghrib, isha }, at: day(ago), day: day(ago).slice(0, 10),
  }));
  return JSON.stringify({
    format: "prayadfree.qada", version: 1, exportedAt: day(0), nextId: entries.length + 2,
    preferences: { preset: "none", includeWitr: false, quietMode: false, showAsDays: false },
    plan: { mode: "none", dailyCount: 1, finishBy: "", distribution: "balanced", restDays: [] },
    segments: [],
    entries: [{
      id: "1", kind: "owed", source: "manual", counts: { fajr: 31, dhuhr: 31, asr: 31, maghrib: 31, isha: 31 },
      at: day(36), day: day(36).slice(0, 10),
    }, ...entries],
  });
}

export async function prepareStorePreview() {
  const location = await patchSettingsSection("locations", {
    ...MANUAL_LOCATION_EDIT,
    city: "Amsterdam",
    country: "NL",
    countryName: "Netherlands",
    latitude: 52.3676,
    longitude: 4.9041,
    timeZoneId: "Europe/Amsterdam",
  });
  if (!location.ok) throw new Error(location.error);

  const commands = [
    ["app.setLanguage", { language: previewLanguage() }],
    ["app.setTheme", { theme: "dark" }],
    ["settings.update", { section: "theme", field: "accentColor", value: "teal" }],
    ["settings.update", { section: "theme", field: "textSize", value: 100 }],
    ["qibla.setDisplayMode", { mode: "compass" }],
    ["qibla.setVisualFilter", { mode: "night" }],
    ["qibla.setSkyGuides", { guides: ["sun", "moon", "shadow"] }],
    ["onboarding.complete", {}],
  ] as const;
  for (const [command, payload] of commands) {
    await previewCommand(command, payload);
  }

  const compass = await previewCommand<{ bearing: number; heading: number }>("qibla.setHeadingMode", { mode: "manual" });
  await previewCommand("qibla.adjustManualHeading", { delta: compass.bearing - compass.heading });

  const calendar = await patchSettingsSection("calendar", { main: "hijri", traditions: ["sunni"] });
  if (!calendar.ok) throw new Error(calendar.error);

  await previewCommand("qada.importBackup", { json: qadaPreviewBackup() });

  const tasbih = await appClient.query<{ count: number; selectedPresetId: string }>({
    name: "tasbih.getSnapshot", domain: "tasbih", projectionKey: "tasbih.snapshot",
  });
  if (!tasbih.ok) throw new Error(tasbih.error.message);
  if (tasbih.data.count !== DEMO_TASBIH_COUNT || tasbih.data.selectedPresetId !== "after-prayer") {
    await previewCommand("tasbih.reset");
    await previewCommand("tasbih.selectPreset", { id: "after-prayer" });
    for (let count = 0; count < DEMO_TASBIH_COUNT; count++) await previewCommand("tasbih.increment");
  }
}

export async function prepareStorePreviewCalendar() {
  // Only the store screenshots pin a month; the live showcase opens on today like the app.
  if (!storePreviewFixedScene) return;
  // Bootstrap resets the calendar cursor. Set it afterward for direct visits and preview navigation.
  const result = await executeProjectionCommand<{ hijriPeriod: { month: number } }>(
    "calendar.setMonth", "calendar.snapshot", { month: "2026-12-20" },
  );
  if (!result.ok) throw new Error(result.error);
  if (result.data.hijriPeriod.month !== 7) throw new Error("The preview calendar must open on Rajab.");
}

export function StorePreviewSettings() {
  const [language, setLanguage] = useState(previewLanguage);

  return (
    <main className="mx-auto min-h-screen max-w-lg space-y-6 p-6 text-foreground">
      <h1 className="text-2xl font-bold">Store preview settings</h1>
      <label className="flex flex-col gap-2">
        Screenshot language
        <select className="rounded-lg border border-border bg-card p-3" value={language} onChange={(event) => {
          sessionStorage.setItem(languageKey, event.target.value);
          setLanguage(event.target.value);
        }}>
          {interfaceLanguages.map(({ code, name }) => <option key={code} value={code}>{name}</option>)}
        </select>
      </label>
      <nav aria-label="Preview screens" className="grid gap-3">
        {screens.map((screen) => (
          <button type="button" className="rounded-lg border border-border bg-card p-3 text-start capitalize" key={screen} onClick={() => window.location.assign(sitePath(`${base}/${screen}`))}>
            {screen}
          </button>
        ))}
        <button type="button" className="rounded-lg border border-border bg-card p-3 text-start" onClick={() => window.location.assign(sitePath(`${base}/lock-widgets`))}>
          Lock screen widgets
        </button>
      </nav>
    </main>
  );
}

const lockWidgetsCopy = {
  ar: {
    title: "ودجت الصلاة على شاشة القفل",
    types: ["مواقيت الصلاة", "الصلاة القادمة", "القبلة", "التاريخ الهجري", "التسبيح", "الإمساك والإفطار", "قضاء الصلوات"],
    caption: "على أجهزة أندرويد المتوافقة",
  },
  en: {
    title: "Prayer widgets for your lock screen",
    types: ["Prayer times", "Next prayer", "Qibla", "Hijri date", "Tasbih", "Imsak and iftar", "Missed prayers"],
    caption: "On compatible Android devices",
  },
} as const;

export function StoreLockWidgetsPreview() {
  const language = previewLanguage() === "ar" ? "ar" : "en";
  const copy = lockWidgetsCopy[language];
  return (
    <main className="store-lock-widgets" lang={language} dir={language === "ar" ? "rtl" : "ltr"}>
      <h1>{copy.title}</h1>
      <figure>
        <img src={sitePath(`store-preview/lock-widgets-${language}.png`)} alt={copy.types.slice(0, 3).join(" · ")} width={594} height={487} />
      </figure>
      <ul>
        {copy.types.map((type) => <li key={type}>{type}</li>)}
      </ul>
      <p>{copy.caption}</p>
    </main>
  );
}

type EmbedRouter = {
  navigate: (options: { to: string; search?: Record<string, string>; replace?: boolean }) => Promise<void>;
  subscribe: (event: "onResolved", listener: (event: { toLocation: { pathname: string } }) => void) => () => void;
};
const screenPaths: Record<(typeof screens)[number], string> = {
  today: "/", qibla: "/qibla", calendar: "/calendar", tasbih: "/tasbih", qada: "/qada", widgets: "/settings/widgets",
};

/**
 * The page that embeds the showcase drives it without reloading the frame:
 *   frame.contentWindow.postMessage({ type: "within-prayer:show", screen: "qibla", lang: "ar" }, "https://pray.rynex.nl")
 * Both fields are optional. The showcase answers { type: "within-prayer:ready" } once, and
 * { type: "within-prayer:screen", screen, lang } whenever the screen or language changes (also by taps inside).
 * Any site may send it: it only moves around the demo data.
 */
export function connectEmbedder(router: EmbedRouter) {
  if (window.parent === window) return;
  let language = previewLanguage();
  // Router paths may come rewritten (/secret/preview/qibla) or internal (/qibla); both name the same screen.
  const screenOf = (pathname: string) => {
    const inside = storePreviewBase(pathname) ? pagesInside(pathname) : pathname;
    const path = aliases[inside as keyof typeof aliases] ?? inside;
    return screens.find((name) => screenPaths[name] === path) ?? path.replace(/^\//, "");
  };
  let screen = screenOf(window.location.pathname);
  const tell = () => window.parent.postMessage({ type: "within-prayer:screen", screen, lang: language }, "*");
  router.subscribe("onResolved", ({ toLocation }) => {
    screen = screenOf(toLocation.pathname);
    tell();
  });
  window.addEventListener("message", (event) => {
    const data = event.data as { type?: unknown; screen?: unknown; lang?: unknown } | null;
    if (!data || data.type !== "within-prayer:show") return;
    if (typeof data.lang === "string" && data.lang !== language && interfaceLanguages.some(({ code }) => code === data.lang)) {
      const next = data.lang;
      sessionStorage.setItem(languageKey, next);
      void setLanguage(next).then((ok) => { if (ok) { language = next; tell(); } });
    }
    if (typeof data.screen === "string" && Object.hasOwn(screenPaths, data.screen)) {
      const name = data.screen as (typeof screens)[number];
      void router.navigate({ to: screenPaths[name], search: name === "widgets" ? { step: "choose" } : undefined });
    }
  });
  window.parent.postMessage({ type: "within-prayer:ready", screen, lang: language }, "*");
}
