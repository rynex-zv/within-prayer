import { createFileRoute } from "@tanstack/react-router";
import { useProjection } from "@/hooks/useProjection";
import { useAppStore } from "@/state/appStore";
import { useDeviceClass } from "@/domains/home/homeClient";
import { executeProjectionCommand, platformIntents } from "@/client/applicationClient";
import { Card, CardTitle } from "@/components/Card";
import { SegmentedControl } from "@/components/SegmentedControl";
import { QiblaCompass } from "@/components/QiblaCompass";
import { FitSquare, ScaledSquare } from "@/components/FitSquare";
import { QiblaMap } from "@/components/QiblaMap";
import { cn } from "@/lib/utils";
import { MapPin } from "lucide-react";
import { PageLog } from "@/components/PageLog";
import { usePageLog } from "@/hooks/usePageLog";
import { useCallback, useMemo, useRef, useState } from "react";
import { isAligned, normalizeDegrees, qiblaNeedle } from "@/domains/qibla/headingMath";
import { useLiveHeading, type QiblaSensorParams } from "@/domains/qibla/useLiveHeading";
import { useSkyGuides, type SkyGuide } from "@/domains/qibla/useSkyGuides";
import { MoonMark, ShadowMark, SunMark } from "@/components/SkyGuideIcons";

export const Route = createFileRoute("/qibla")({
  head: () => ({
    meta: [],
  }),
  component: QiblaPage,
});

type Option = { id: string; label: string };
type Snapshot = {
  hasLocation: boolean;
  bearing: number;
  heading: number | null;
  headingReference: "true";
  declination: number;
  declinationModel: string;
  declinationWithinModelValidity: boolean;
  latitude: number; longitude: number;
  needleRotation: number; compassRotation: number;
  directionLabel: string; locationTitle: string; statusMessage: string;
  selectedHeadingMode: string; selectedReadingMode: string; selectedFilterMode: string;
  displayMode: "Compass" | "Map"; visualFilter: "None" | "Night" | "Contrast";
  state: "noLocation" | "sensor" | "manual" | "aligned" | "map";
  isAligned?: boolean;
  sensor: QiblaSensorParams;
  headingModes: Option[]; readingModes: Option[]; filterModes: Option[];
  /** Missing on native hosts built before sky guides existed. */
  selectedSkyGuides?: string[]; skyGuideOptions?: Option[];
};

const NO_GUIDES: string[] = [];

function QiblaPage() {
  usePageLog("qibla");
  // The wide screen shows the compass and the map side by side instead of switching between them.
  const wide = useDeviceClass() === "wide";
  const { data } = useProjection<Snapshot>("qibla.getSnapshot");
  // Texts come from the interface's own language file, never from the program.
  const L = useAppStore((state) => state.languageObject.labels);
  // Wide screens show the compass next to the map in both display modes, so it needs the live heading in both;
  // without it Core's "map" state left a needle at 0° that looked like a real direction.
  const auto = Boolean(data && data.hasLocation && data.selectedHeadingMode === "auto" && (data.displayMode === "Compass" || wide));
  const live = useLiveHeading(auto, data?.declination ?? 0, data?.sensor);
  const alignedRef = useRef(false);
  // Manual drag in progress (degrees); the saved heading changes only on release, the readout follows live.
  const [dragDelta, setDragDelta] = useState(0);
  // An older native host (web bundle updated, app not yet) has no sky-guide setting: show none rather than fail.
  const skySupported = Array.isArray(data?.skyGuideOptions) && Array.isArray(data?.selectedSkyGuides);
  const sky = useSkyGuides(Boolean(data?.hasLocation) && skySupported, data?.latitude ?? 0, data?.longitude ?? 0, data?.bearing ?? 0, data?.selectedSkyGuides ?? NO_GUIDES);

  const applyQibla = useCallback(async (method: string, payload?: unknown) => {
    // executeProjectionCommand installs the returned snapshot in the shared store.
    await executeProjectionCommand<Snapshot>(method, "qibla.snapshot", payload);
  }, []);

  // Compass state for the live (auto) mode, derived from the stream with Core's thresholds.
  const view = useMemo(() => {
    if (!data) return null;
    if (!auto) {
      alignedRef.current = false;
      return { state: data.state as string, needle: data.needleRotation, compass: data.compassRotation, heading: data.heading, aligned: Boolean(data.isAligned) };
    }
    if (live.heading === null || live.status === "unsupported" || live.status === "permission" || live.status === "searching") {
      alignedRef.current = false;
      return { state: live.status, needle: 0, compass: 0, heading: null, aligned: false };
    }
    const needle = qiblaNeedle(data.bearing, live.heading);
    const aligned = live.status === "live" && isAligned(alignedRef.current, needle, data.sensor.alignedEnterDegrees, data.sensor.alignedExitDegrees);
    alignedRef.current = aligned;
    const state = live.status === "calibrate" ? "calibrate" : aligned ? "aligned" : "sensor";
    return { state, needle, compass: normalizeDegrees(-live.heading), heading: live.heading, aligned };
  }, [auto, data, live.heading, live.status]);

  if (!data || !view) return <div className="h-80 animate-pulse rounded-xl bg-muted" />;

  const statusMessage =
    view.state === "aligned" ? L.aligned
    : view.state === "calibrate" ? L.qiblaCalibrate
    : view.state === "unsupported" ? L.qiblaUnsupported
    : view.state === "searching" ? L.qiblaSearching
    : view.state === "permission" ? L.qiblaCompassPermission
    : data.statusMessage;

  // Wide screens keep the notes in the side panel; on a phone they sit right under the dial or map they explain.
  const skyNotes = data.hasLocation && (sky.guides.length > 0 || sky.kaabaTransit) ? (
    <SkyGuideNotes
      guides={sky.guides}
      kaabaTransit={sky.kaabaTransit}
      southern={sky.southern}
      manual={data.selectedHeadingMode === "manual"}
      labels={L}
    />
  ) : null;

  const fitClass = "flex min-h-0 w-full flex-1 items-center justify-center";
  const mapView = (
    <FitSquare fallback={320} max={1100} className={fitClass}>{(size) => (
    <QiblaMap
      size={size}
      latitude={data.latitude}
      longitude={data.longitude}
      bearing={data.bearing}
      locationTitle={data.locationTitle}
      labels={{
        zoomIn: L.qiblaMapZoomIn,
        zoomOut: L.qiblaMapZoomOut,
        attribution: L.qiblaMapAttribution,
        rotate: L.qiblaMapRotate,
        resetNorth: L.qiblaMapResetNorth,
      }}
      sky={sky.guides}
      southern={sky.southern}
    />
    )}</FitSquare>
  );

  return (
    <div className="flex flex-col gap-3 lg:grid lg:min-h-[calc(100vh-5rem)] lg:grid-cols-[minmax(0,1fr)_380px] lg:items-stretch lg:gap-6" data-selector-name="qibla:page">
      <aside className="order-1 flex flex-col gap-3 lg:order-2">
      <div className="flex items-center justify-end">
        <PageLog page="qibla" />
      </div>
      <Card>
        <CardTitle>{L.qiblaDirection}</CardTitle>
        {data.hasLocation ? (
          <>
            <div className="mt-1 flex items-baseline justify-between">
              <div className="text-4xl font-bold tabular-nums lg:text-6xl" dir="ltr">{Math.round(data.bearing)}°</div>
              <div className="text-sm font-medium text-primary">{data.directionLabel}</div>
            </div>
            <div data-selector-name="qibla:device-heading" className="mt-1 text-xs text-muted-foreground" dir="ltr">
              {L.compass ?? "Compass"}: {view.heading === null ? "—" : `${Math.round(normalizeDegrees(view.heading + dragDelta))}°`}
              {auto && <span className="ms-2 opacity-70">· {L.qiblaTrueNorthNote}</span>}
            </div>
            <div className="mt-1 flex items-center gap-1 text-xs text-muted-foreground">
              <MapPin className="h-3 w-3" />{data.locationTitle}
            </div>
          </>
        ) : null}
        {statusMessage && (
          <div data-selector-name="qibla:status" className={cn("mt-2 text-xs", view.aligned ? "text-success" : "text-muted-foreground")}>
            {statusMessage}
          </div>
        )}
        {auto && view.heading !== null && (
          <div className="mt-2 space-y-1 text-sm text-muted-foreground" data-selector-name="qibla:calibration-tips">
            <p>{L.qiblaCalibrationTips}</p>
            {live.chargerConnected && <p>{L.qiblaDisconnectCharger}</p>}
          </div>
        )}
      </Card>

      <div className="flex flex-wrap gap-2 lg:flex-col lg:items-stretch">
        <SegmentedControl
          selectorPrefix="qibla:heading"
          value={data.selectedHeadingMode}
          onChange={(id) => applyQibla("qibla.setHeadingMode", { mode: id })}
          options={data.headingModes}
        />
        <SegmentedControl
          selectorPrefix="qibla:reading"
          value={data.selectedReadingMode}
          onChange={(id) => applyQibla("qibla.setDisplayMode", { mode: id })}
          options={data.readingModes}
        />
        <SegmentedControl
          selectorPrefix="qibla:filter"
          value={data.selectedFilterMode}
          onChange={(id) => applyQibla("qibla.setVisualFilter", { mode: id })}
          options={data.filterModes}
        />
        {data.hasLocation && skySupported && (
          <SkyGuideChips
            label={L.qiblaSkyGuides}
            options={data.skyGuideOptions ?? []}
            selected={data.selectedSkyGuides ?? []}
            onChange={(guides) => applyQibla("qibla.setSkyGuides", { guides })}
          />
        )}
      </div>

      {wide && skyNotes}

      </aside>

      <section className="order-2 flex min-w-0 flex-col gap-4 lg:order-1 lg:flex-row" aria-label={L.qiblaDirection}>
      {!data.hasLocation ? (
        <Card className="flex-1 text-center lg:flex lg:flex-col lg:items-center lg:justify-center">
          <div className="font-semibold">{L.qiblaNoLocation}</div>
          <button
            onClick={() => platformIntents.requestPermission("location")}
            className="mt-2 rounded-full bg-primary px-4 py-2 text-sm font-medium text-primary-foreground"
          >
            {L.grantPermission}
          </button>
        </Card>
      ) : data.displayMode === "Map" && !wide ? (
        <Card className="flex flex-1 flex-col gap-2 p-2">{mapView}{skyNotes}</Card>
      ) : (
        <>
        <Card className="flex flex-1 flex-col items-center py-6 lg:py-8" data-selector-name="qibla:compass-card">
          {view.state === "permission" && (
            <div className="mb-4 text-center">
              <button
                onClick={() => { void live.requestPermission(); }}
                data-selector-name="qibla:enable-compass"
                className="rounded-full bg-primary px-4 py-2 text-sm font-medium text-primary-foreground"
              >
                {L.grantPermission}
              </button>
            </div>
          )}
          <FitSquare
            fallback={280}
            min={160}
            max={820}
            className={wide ? fitClass : "flex aspect-square w-full max-w-[37svh] flex-none items-center justify-center min-[700px]:max-w-[58svh]"}
          >{(size) => (
          <ScaledSquare base={300} size={size - 32}>
          <div className="p-[10px]">
          <QiblaCompass
            bearing={data.bearing}
            needleRotation={view.needle}
            compassRotation={view.compass}
            state={view.state}
            visualFilter={data.visualFilter}
            cardinalLabels={{
              north: L.cardinalNorth,
              east: L.cardinalEast,
              south: L.cardinalSouth,
              west: L.cardinalWest,
            }}
            manual={data.selectedHeadingMode === "manual"}
            sky={sky.guides}
            southern={sky.southern}
            onDrag={setDragDelta}
            onDragEnd={async (delta) => {
              if (delta !== 0) {
                await applyQibla("qibla.adjustManualHeading", { delta });
              }
              await applyQibla("qibla.commitManualHeading");
            }}
          />
          </div>
          </ScaledSquare>
          )}</FitSquare>
          {!wide && skyNotes ? <div className="mt-4 w-full">{skyNotes}</div> : null}
        </Card>
        {wide ? <Card className="flex flex-1 flex-col p-2" data-selector-name="qibla:map-card">{mapView}</Card> : null}
        </>
      )}
      </section>
    </div>
  );
}

/** Multi-select chips: the user picks which sky guides to show, so the dial never gets more than they want. */
function SkyGuideChips({ label, options, selected, onChange }: {
  label: string; options: Option[]; selected: string[]; onChange: (guides: string[]) => void;
}) {
  return (
    <div className="flex flex-wrap items-center gap-2" role="group" aria-label={label} data-selector-name="qibla:sky">
      <span className="text-xs text-muted-foreground">{label}</span>
      {options.map((option) => {
        const on = selected.includes(option.id);
        return (
          <button
            key={option.id}
            type="button"
            aria-pressed={on}
            data-selector-name={`qibla:sky:${option.id}`}
            onClick={() => onChange(on ? selected.filter((id) => id !== option.id) : [...selected, option.id])}
            className={cn(
              "inline-flex items-center gap-1.5 rounded-full px-3 py-1.5 text-sm font-medium transition-colors",
              on ? "bg-card text-foreground shadow-sm ring-1 ring-primary/60" : "bg-muted text-muted-foreground hover:text-foreground",
            )}
          >
            {option.id === "sun" ? <SunMark size={16} /> : option.id === "moon" ? <MoonMark size={16} illumination={0.6} waxing /> : <ShadowMark size={16} />}
            {option.label}
          </button>
        );
      })}
    </div>
  );
}

function fill(template: string | undefined, values: Record<string, string>) {
  return (template ?? "").replace(/\{(\w+)\}/g, (_, key: string) => values[key] ?? "");
}

/** One line per chosen guide (where it is and how the Qibla relates to it), the how-to hint and the Kaaba-transit day. */
function SkyGuideNotes({ guides, kaabaTransit, southern, manual, labels: L }: {
  guides: SkyGuide[]; kaabaTransit: Date | null; southern: boolean; manual: boolean; labels: Record<string, string>;
}) {
  const names: Record<string, string> = { sun: L.qiblaSkySun, moon: L.qiblaSkyMoon, shadow: L.qiblaSkyShadow };
  const anyVisible = guides.some((guide) => guide.state.kind === "visible");
  const time = kaabaTransit
    ? new Intl.DateTimeFormat(document.documentElement.lang || undefined, { hour: "2-digit", minute: "2-digit" }).format(kaabaTransit)
    : "";
  return (
    <div className="flex flex-col gap-1.5 rounded-xl bg-muted/50 px-3 py-2 text-xs text-muted-foreground" data-selector-name="qibla:sky-notes">
      {guides.map((guide) => {
        let text: string;
        if (guide.state.kind === "overhead") text = L.qiblaSkySunOverhead;
        else if (guide.state.kind === "below") text = guide.id === "moon" ? L.qiblaSkyMoonHidden : L.qiblaSkySunBelow;
        else {
          const offset = guide.offset ?? 0;
          const deg = String(Math.round(Math.abs(offset)));
          const key = Math.abs(offset) < 1 ? "qiblaSkyAhead" : offset > 0 ? "qiblaSkyRightOf" : "qiblaSkyLeftOf";
          text = fill(L[key], { body: names[guide.id], deg });
        }
        return (
          <div key={guide.id} className="flex items-center gap-2" data-sky-note={guide.id}>
            <span className="shrink-0">
              {guide.id === "sun" ? <SunMark size={16} />
                : guide.id === "moon" ? <MoonMark size={16} illumination={guide.illumination ?? 1} waxing={guide.waxing ?? true} southern={southern} />
                : <ShadowMark size={16} />}
            </span>
            <span className={cn(guide.state.kind === "visible" && "text-foreground")}>{text}</span>
            {guide.state.kind === "visible" && (
              <bdi dir="ltr" className="ms-auto shrink-0 tabular-nums">{Math.round(guide.state.azimuth)}°</bdi>
            )}
          </div>
        );
      })}
      {anyVisible && <div className="leading-relaxed">{manual ? L.qiblaSkyHintManual : L.qiblaSkyHintAuto}</div>}
      {kaabaTransit && (
        <div className="rounded-lg bg-primary/10 px-2 py-1.5 leading-relaxed text-foreground" data-selector-name="qibla:kaaba-transit">
          {fill(L.qiblaRasdToday, { time })}
        </div>
      )}
    </div>
  );
}
