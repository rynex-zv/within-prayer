import { createFileRoute, redirect, useNavigate } from "@tanstack/react-router";
import { ChevronLeft, ChevronRight, Plus } from "lucide-react";
import { useEffect, useMemo, useState, type ReactNode } from "react";
import { Card } from "@/components/Card";
import { Field } from "@/components/Field";
import { Picker } from "@/components/Picker";
import { SegmentedControl } from "@/components/SegmentedControl";
import { SettingsHeader } from "@/components/SettingsHeader";
import { Toggle } from "@/components/Toggle";
import { HOME_WIDGETS, HOME_WIDGET_FOR_TEMPLATE } from "@/components/home/HomeWidgets";
import { WidgetLookProvider, argbToRgb, rgbToArgb } from "@/components/home/widgetLook";
import { useAppLabels } from "@/hooks/useAppLabels";
import { useProjection } from "@/hooks/useProjection";
import { WIDGET_EDITOR_ENABLED } from "@/domains/widgets/feature";
import {
  closeWidgetCompanion, createCustomWidget, deleteWidgetProfile, getWidgetCompanionState, openWidgetCompanion,
  pinWidget, updateCustomWidget, updateWidgetCompanionSettings,
} from "@/domains/widgets/widgetClient";
import type { WidgetCompanionState, WidgetProfile, WidgetProfileDocument, WidgetStyle, WidgetTemplate } from "@/domains/widgets/types";
import { useAppStore } from "@/state/appStore";
import { cn } from "@/lib/utils";

type Search = { step?: "choose" | "edit"; id?: string; base?: WidgetTemplate };

const TEMPLATES: WidgetTemplate[] = [
  "NextPrayer", "DailyPrayer", "Ruler", "SunPath", "DateAndPrayer", "CalendarMonth", "Occasions", "MoonPhase", "Fasting", "Tasbih", "QiblaBearing",
  "Qada", "QadaTap", "QadaRemaining", "QadaByPrayer", "QadaPlan", "QadaActivity",
];

export const Route = createFileRoute("/settings/widgets")({
  beforeLoad: () => { if (!WIDGET_EDITOR_ENABLED) throw redirect({ to: "/settings" }); },
  validateSearch: (search: Record<string, unknown>): Search => ({
    step: search.step === "choose" || search.step === "edit" ? search.step : undefined,
    id: typeof search.id === "string" ? search.id : undefined,
    base: TEMPLATES.includes(search.base as WidgetTemplate) ? (search.base as WidgetTemplate) : undefined,
  }),
  component: WidgetsPage,
});

/** What each Home card lets you switch off (Core: WidgetPieces). */
const PIECES: Record<WidgetTemplate, string[]> = {
  NextPrayer: ["label", "countdown", "time", "progress"],
  DailyPrayer: ["sunrise", "highlight"],
  DateAndPrayer: ["gregorian", "location"],
  Fasting: ["imsak", "iftar"],
  Tasbih: ["phrase", "progress"],
  Qada: ["label", "caption", "button"],
  QiblaBearing: ["dial", "degrees", "direction", "sun", "moon", "shadow"],
  QadaTap: ["header", "counts", "fullDay"],
  QadaRemaining: ["label", "summary"],
  QadaByPrayer: ["label", "bars"],
  QadaPlan: ["label", "total"],
  QadaActivity: ["label", "week"],
  Ruler: ["prayer", "countdown"],
  SunPath: ["next", "countdown"],
  CalendarMonth: ["hijri", "other", "weekdays"],
  MoonPhase: ["illumination", "upcoming"],
  Occasions: ["other", "when"],
};

/** Home grid size (columns × rows) each widget is previewed at; the rest are 2 × 2. */
const PREVIEW_SIZE: Partial<Record<WidgetTemplate, [number, number]>> = {
  NextPrayer: [4, 2], DailyPrayer: [1, 1], Ruler: [4, 2], SunPath: [4, 2], QadaTap: [4, 2], QadaActivity: [4, 2],
};
/** Widgets twice as wide as tall: they span both columns of the lists. */
const WIDE = new Set<WidgetTemplate>(["NextPrayer", "Ruler", "SunPath", "QadaTap", "QadaActivity"]);
/** Cards that would be empty with all of these off. */
const KEEP_ONE: Partial<Record<WidgetTemplate, string[]>> = {
  Fasting: ["imsak", "iftar"],
  QiblaBearing: ["dial", "degrees", "direction"],
};

const DEFAULT_STYLE: WidgetStyle = {
  textScale: "Auto",
  primaryTextColor: "#FFF4F2EA",
  secondaryTextColor: "#FF91A2A7",
  backgroundColor: "#FF062128",
  accentColor: "#FF27B892",
  backgroundOpacity: 100,
  followAppTheme: true,
};

type Device = "android" | "ios" | "windows" | "other";

function detectDevice(companion: WidgetCompanionState | null): Device {
  if (companion?.supported) return "windows";
  if (!(window as { mauiWebber?: unknown }).mauiWebber) return "other";
  const agent = navigator.userAgent;
  if (/Android/i.test(agent)) return "android";
  if (/iPhone|iPad|iPod/i.test(agent)) return "ios";
  if (/Windows/i.test(agent)) return "windows";
  return "other";
}

/** A widget exactly as it will look: the Home card with its pieces and colors, at its home-screen size. */
function WidgetPreview({ template, hidden, style, className }: { template: WidgetTemplate; hidden: readonly string[]; style: WidgetStyle | null; className?: string }) {
  const Widget = HOME_WIDGETS[HOME_WIDGET_FOR_TEMPLATE[template]];
  const wide = WIDE.has(template);
  const [width, height] = PREVIEW_SIZE[template] ?? [2, 2];
  return (
    <div className={cn("pointer-events-none", wide ? "aspect-[2/1] w-full" : "aspect-square w-full", className)} aria-hidden="true" inert>
      <WidgetLookProvider look={{ hidden, style }}>
        {/* Home grid units. Today's times without the "in 2h" lines, like the phone widget. */}
        <Widget width={width} height={height} />
      </WidgetLookProvider>
    </div>
  );
}

/**
 * A widget preview with its name, opened by a tap. The preview stays outside the button: some cards are buttons
 * themselves (the tasbih counter), and a button inside a button is not allowed.
 */
function PickCard({ preview, title, subtitle, wide, onPick, selector }: { preview: ReactNode; title: string; subtitle: string; wide: boolean; onPick: () => void; selector: string }) {
  return (
    <div className={cn("relative space-y-1.5 text-start", wide && "col-span-2")}>
      {preview}
      <div className="min-w-0 px-1">
        <div className="break-words text-sm font-semibold leading-tight">{title}</div>
        <div className="break-words text-xs leading-tight text-muted-foreground">{subtitle}</div>
      </div>
      <button type="button" onClick={onPick} aria-label={title} className="absolute inset-0 rounded-3xl" data-selector-name={selector} />
    </div>
  );
}

function WidgetsPage() {
  const search = Route.useSearch();
  const profiles = useProjection<WidgetProfileDocument>("widgets.getProfiles", undefined, "widgets.profiles");
  const [companion, setCompanion] = useState<WidgetCompanionState | null>(null);
  useEffect(() => { void getWidgetCompanionState().then((result) => { if (result.ok) setCompanion(result.data); }); }, []);
  const device = detectDevice(companion);
  const document = profiles.data;

  if (search.step === "choose") return <ChooseBase />;
  if (search.step === "edit" && document) {
    const existing = search.id ? document.profiles.find((item) => item.id === search.id && !item.isBuiltIn) : undefined;
    const base = existing?.template ?? search.base;
    if (base) return <Editor key={existing?.id ?? base} template={base} existing={existing} device={device} />;
  }
  return <MyWidgets document={document} device={device} companion={companion} setCompanion={setCompanion} />;
}

function SubHeader({ title }: { title: string }) {
  const t = useAppLabels();
  const direction = useAppStore((state) => state.direction);
  const BackIcon = direction === "rtl" ? ChevronRight : ChevronLeft;
  return (
    <div className="mb-3 flex items-center gap-2" dir={direction}>
      <button type="button" onClick={() => window.history.back()} className="rounded-full p-2 hover:bg-muted" aria-label={t("back")} data-selector-name="widgets:back">
        <BackIcon className="h-5 w-5" />
      </button>
      <h1 className="flex-1 text-lg font-bold">{title}</h1>
    </div>
  );
}

function MyWidgets({ document, device, companion, setCompanion }: {
  document: WidgetProfileDocument | null | undefined; device: Device; companion: WidgetCompanionState | null; setCompanion: (value: WidgetCompanionState) => void;
}) {
  const L = useAppLabels();
  const navigate = useNavigate();
  const mine = document?.profiles.filter((profile) => !profile.isBuiltIn) ?? [];
  const newWidget = () => void navigate({ to: "/settings/widgets", search: { step: "choose" } });

  return (
    <div className="space-y-4" data-selector-name="widgets:page">
      <SettingsHeader title={L("widgets")} />
      <p className="text-sm text-muted-foreground">{L("widgetsIntro")}</p>

      <section className="space-y-2">
        <h2 className="px-1 text-sm font-semibold">{L("widgetsMine")}</h2>
        <div className="grid grid-cols-2 gap-3" data-selector-name="widgets:mine">
          {mine.map((profile) => (
            <PickCard
              key={profile.id}
              preview={<WidgetPreview template={profile.template} hidden={profile.hidden ?? []} style={profile.style} />}
              title={profile.name}
              subtitle={L("widgetsTapToEdit")}
              wide={WIDE.has(profile.template)}
              onPick={() => void navigate({ to: "/settings/widgets", search: { step: "edit", id: profile.id } })}
              selector={`widgets:mine:${profile.id}`}
            />
          ))}
          <button
            type="button"
            onClick={newWidget}
            className={cn("flex flex-col items-center justify-center gap-2 rounded-3xl border-2 border-dashed border-border p-6 text-sm font-semibold text-primary", mine.length === 0 ? "col-span-2 py-10" : "aspect-square")}
            data-selector-name="widgets:new"
          >
            <Plus className="h-8 w-8" />
            {L("widgetsNew")}
            {mine.length === 0 ? <span className="max-w-64 text-center text-xs font-normal text-muted-foreground">{L("widgetsEmpty")}</span> : null}
          </button>
        </div>
      </section>

      <Card className="space-y-1" data-selector-name="widgets:how-to">
        <div className="text-sm font-semibold">{L("widgetsHowToTitle")}</div>
        <p className="text-sm text-muted-foreground">
          {L(device === "android" ? "widgetsHowToAndroid" : device === "ios" ? "widgetsHowToIos" : device === "windows" ? "widgetsHowToWindows" : "widgetsHowToOther")}
        </p>
      </Card>

      {device === "windows" && companion?.supported && document ? <DesktopWidget document={document} companion={companion} setCompanion={setCompanion} /> : null}
    </div>
  );
}

function ChooseBase() {
  const L = useAppLabels();
  const navigate = useNavigate();
  return (
    <div className="space-y-4" data-selector-name="widgets:choose">
      <SubHeader title={L("widgetsNew")} />
      <p className="text-sm text-muted-foreground">{L("widgetsChooseBase")}</p>
      <div className="grid grid-cols-2 gap-3">
        {TEMPLATES.map((template) => (
          <PickCard
            key={template}
            preview={<WidgetPreview template={template} hidden={[]} style={null} />}
            title={L(`homeWidget_${HOME_WIDGET_FOR_TEMPLATE[template]}`)}
            subtitle={L(`homeWidgetDescription_${HOME_WIDGET_FOR_TEMPLATE[template]}`)}
            wide={WIDE.has(template)}
            onPick={() => void navigate({ to: "/settings/widgets", search: { step: "edit", base: template }, replace: true })}
            selector={`widgets:base:${template}`}
          />
        ))}
      </div>
    </div>
  );
}

function contrast(a: string, b: string) {
  const lum = (argb: string) => {
    const hex = argb.replace("#", "").slice(-6);
    const [r, g, bl] = [0, 2, 4].map((i) => {
      const c = parseInt(hex.slice(i, i + 2), 16) / 255;
      return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
    });
    return 0.2126 * r + 0.7152 * g + 0.0722 * bl;
  };
  const [x, y] = [lum(a), lum(b)].sort((m, n) => n - m);
  return (x + 0.05) / (y + 0.05);
}

function Editor({ template, existing, device }: { template: WidgetTemplate; existing?: WidgetProfile; device: Device }) {
  const L = useAppLabels();
  const navigate = useNavigate();
  const baseName = L(`homeWidget_${HOME_WIDGET_FOR_TEMPLATE[template]}`);
  const [name, setName] = useState(existing?.name ?? baseName);
  const [hidden, setHidden] = useState<string[]>(existing?.hidden ?? []);
  const [style, setStyle] = useState<WidgetStyle>(existing?.style ?? DEFAULT_STYLE);
  const [saved, setSaved] = useState<WidgetProfile | null>(existing ?? null);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [confirmDelete, setConfirmDelete] = useState(false);

  const keepOne = KEEP_ONE[template] ?? [];
  const readable = style.followAppTheme || contrast(style.primaryTextColor, style.backgroundColor) >= 4.5;
  const changed = useMemo(() => !saved
    || saved.name !== name.trim()
    || JSON.stringify([...(saved.hidden ?? [])].sort()) !== JSON.stringify([...hidden].sort())
    || JSON.stringify(saved.style) !== JSON.stringify(style), [saved, name, hidden, style]);

  const toggle = (piece: string, on: boolean) => {
    const next = on ? hidden.filter((item) => item !== piece) : [...hidden, piece];
    if (keepOne.length > 0 && keepOne.every((item) => next.includes(item))) { setMessage(L("widgetsKeepOne")); return; }
    setMessage("");
    setHidden(next);
  };

  const save = async () => {
    if (!name.trim() || !readable) return;
    setBusy(true);
    setMessage("");
    try {
      let profile = saved;
      if (!profile) {
        const created = await createCustomWidget(template, name.trim());
        if (!created.ok) { setMessage(created.error.message); return; }
        profile = created.data.profile;
      }
      const updated = await updateCustomWidget(profile.id, { name: name.trim(), hidden, style, expectedRevision: profile.revision });
      if (!updated.ok) { setMessage(updated.error.message); return; }
      setSaved(updated.data.profile);
      if (!existing) void navigate({ to: "/settings/widgets", search: { step: "edit", id: updated.data.profile.id }, replace: true });
      setMessage(L("widgetsSaved"));
    } finally {
      setBusy(false);
    }
  };

  const remove = async () => {
    if (!saved) return;
    if (!confirmDelete) { setConfirmDelete(true); return; }
    const result = await deleteWidgetProfile(saved.id);
    if (!result.ok) { setMessage(L("widgetsDeleteInUse")); setConfirmDelete(false); return; }
    window.history.back();
  };

  const pin = async () => {
    if (!saved) return;
    const result = await pinWidget(saved.id);
    setMessage(result.ok && result.data.requested ? L("widgetsPinAsked") : L("widgetsHowToAndroid"));
  };

  return (
    <div className="space-y-4" data-selector-name="widgets:editor">
      <SubHeader title={existing ? existing.name : L("widgetsNew")} />

      <div className={cn("mx-auto", WIDE.has(template) ? "w-full" : "w-1/2 min-w-40")} data-selector-name="widgets:preview">
        <WidgetPreview template={template} hidden={hidden} style={style} />
      </div>

      <Field label={L("widgetsName")}>
        <input
          value={name}
          maxLength={80}
          onChange={(event) => setName(event.target.value)}
          className="w-full rounded-md border border-border bg-card px-3 py-2 text-sm"
          data-selector-name="widgets:name"
        />
      </Field>

      <Card className="space-y-3" data-selector-name="widgets:pieces">
        <div className="text-sm font-semibold">{L("widgetsShow")}</div>
        {PIECES[template].map((piece) => (
          <Toggle
            key={piece}
            checked={!hidden.includes(piece)}
            onChange={(on) => toggle(piece, on)}
            label={L(`widgetPiece_${template}_${piece}`)}
            className="w-full justify-between flex-row-reverse"
            selectorName={`widgets:piece:${piece}`}
          />
        ))}
      </Card>

      <Card className="space-y-3" data-selector-name="widgets:look">
        <div className="text-sm font-semibold">{L("widgetsLook")}</div>
        <SegmentedControl
          value={style.followAppTheme ? "app" : "custom"}
          onChange={(value) => setStyle({ ...style, followAppTheme: value === "app" })}
          options={[{ id: "app", label: L("widgetsColorsApp") }, { id: "custom", label: L("widgetsColorsCustom") }]}
          selectorPrefix="widgets:colors"
        />
        {!style.followAppTheme ? (
          <div className="grid grid-cols-3 gap-3">
            {([["backgroundColor", "widgetsBackground"], ["primaryTextColor", "widgetsText"], ["accentColor", "widgetsAccent"]] as const).map(([key, label]) => (
              <label key={key} className="flex flex-col items-center gap-1 text-xs text-muted-foreground">
                <input
                  type="color"
                  value={argbToRgb(style[key])}
                  onChange={(event) => setStyle({ ...style, [key]: rgbToArgb(event.target.value) })}
                  className="h-11 w-full cursor-pointer rounded-md border border-border bg-transparent"
                  data-selector-name={`widgets:color:${key}`}
                />
                {L(label)}
              </label>
            ))}
          </div>
        ) : null}
        <label className="block text-sm">
          <span className="mb-1 flex justify-between text-xs text-muted-foreground">
            <span>{L("widgetsSolid")}</span>
            <span dir="ltr">{style.backgroundOpacity}%</span>
          </span>
          <input
            type="range"
            min={0}
            max={100}
            step={5}
            value={style.backgroundOpacity}
            onChange={(event) => setStyle({ ...style, backgroundOpacity: Number(event.target.value) })}
            className="w-full accent-[var(--primary)]"
            data-selector-name="widgets:opacity"
          />
        </label>
        {!readable ? <p role="alert" className="text-xs text-destructive">{L("widgetsContrast")}</p> : null}
      </Card>

      {message ? <p role="status" className="text-center text-sm text-muted-foreground" data-selector-name="widgets:message">{message}</p> : null}

      <div className="flex flex-col gap-2">
        <button
          type="button"
          disabled={busy || !changed || !name.trim() || !readable}
          onClick={() => void save()}
          className="rounded-full bg-primary px-4 py-2.5 text-sm font-semibold text-primary-foreground disabled:opacity-50"
          data-selector-name="widgets:save"
        >
          {L("save")}
        </button>
        {saved && device === "android" ? (
          <button type="button" onClick={() => void pin()} className="rounded-full border border-border px-4 py-2.5 text-sm font-semibold" data-selector-name="widgets:pin">
            {L("widgetsPin")}
          </button>
        ) : null}
        {saved ? (
          <button type="button" onClick={() => void remove()} className="rounded-full px-4 py-2.5 text-sm font-semibold text-destructive" data-selector-name="widgets:delete">
            {L(confirmDelete ? "widgetsDeleteConfirm" : "widgetsDelete")}
          </button>
        ) : null}
      </div>
    </div>
  );
}

/** Windows: one floating desktop widget showing any Home card or one of your widgets. */
function DesktopWidget({ document, companion, setCompanion }: { document: WidgetProfileDocument; companion: WidgetCompanionState; setCompanion: (value: WidgetCompanionState) => void }) {
  const L = useAppLabels();
  const [error, setError] = useState("");
  const choices = [
    ...TEMPLATES.map((template) => document.profiles.find((item) => item.isBuiltIn && item.template === template)).filter((item): item is WidgetProfile => !!item)
      .map((profile) => ({ id: profile.id, label: L(`homeWidget_${HOME_WIDGET_FOR_TEMPLATE[profile.template]}`) })),
    ...document.profiles.filter((item) => !item.isBuiltIn).map((profile) => ({ id: profile.id, label: profile.name })),
  ];

  const run = async (work: Promise<{ ok: true; data: { state: WidgetCompanionState } } | { ok: false; error: { message: string } }>) => {
    const result = await work;
    if (!result.ok) { setError(result.error.message); return; }
    setCompanion(result.data.state);
  };
  const toggle = async () => {
    const result = companion.isOpen ? await closeWidgetCompanion() : await openWidgetCompanion();
    if (!result.ok) { setError(result.error.message); return; }
    setCompanion(result.data);
  };

  return (
    <Card className="space-y-3" data-selector-name="widgets:desktop">
      <div className="text-sm font-semibold">{L("widgetsDesktopTitle")}</div>
      <Field label={L("widgetsDesktopShows")}>
        <Picker value={companion.settings.profileId} onChange={(value) => void run(updateWidgetCompanionSettings({ profileId: value, expectedRevision: document.revision }))} selectorName="widgets:desktop-widget">
          {choices.map((choice) => <option key={choice.id} value={choice.id}>{choice.label}</option>)}
        </Picker>
      </Field>
      <Toggle
        checked={companion.settings.startWithWindows}
        onChange={(value) => void run(updateWidgetCompanionSettings({ startWithWindows: value, expectedRevision: document.revision }))}
        label={L("widgetStartWithWindows")}
        selectorName="widgets:desktop-startup"
      />
      <button type="button" onClick={() => void toggle()} className="rounded-full bg-primary px-4 py-2 text-sm font-semibold text-primary-foreground" data-selector-name="widgets:desktop-toggle">
        {companion.isOpen ? L("widgetCloseCompanion") : L("widgetOpenCompanion")}
      </button>
      {error ? <p role="alert" className="text-xs text-destructive">{error}</p> : null}
    </Card>
  );
}
