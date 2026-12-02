import { createFileRoute } from "@tanstack/react-router";
import { useProjection } from "@/hooks/useProjection";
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
import { useCallback, useMemo, useRef } from "react";
import { isAligned, normalizeDegrees, qiblaNeedle } from "@/domains/qibla/headingMath";
import { useLiveHeading, type QiblaSensorParams } from "@/domains/qibla/useLiveHeading";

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
  labels: Record<string, string>;
};

function QiblaPage() {
  usePageLog("qibla");
  // The wide screen shows the compass and the map side by side instead of switching between them.
  const wide = useDeviceClass() === "wide";
  const { data } = useProjection<Snapshot>("qibla.getSnapshot");
  const auto = Boolean(data && data.hasLocation && data.selectedHeadingMode === "auto" && data.displayMode === "Compass");
  const live = useLiveHeading(auto, data?.declination ?? 0, data?.sensor);
  const alignedRef = useRef(false);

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
  const L = data.labels;

  const statusMessage =
    view.state === "aligned" ? L.aligned
    : view.state === "calibrate" ? L.qiblaCalibrate
    : view.state === "unsupported" ? L.qiblaUnsupported
    : view.state === "searching" ? L.qiblaSearching
    : view.state === "permission" ? L.qiblaCompassPermission
    : data.statusMessage;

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
      }}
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
              {L.compass ?? "Compass"}: {view.heading === null ? "—" : `${Math.round(view.heading)}°`}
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
      </div>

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
        <Card className="flex flex-1 flex-col p-2">{mapView}</Card>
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
          <FitSquare fallback={280} max={820} className={fitClass}>{(size) => (
          <ScaledSquare base={300} size={Math.max(240, size - 32)}>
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
            onDrag={() => undefined}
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
        </Card>
        {wide ? <Card className="flex flex-1 flex-col p-2" data-selector-name="qibla:map-card">{mapView}</Card> : null}
        </>
      )}
      </section>
    </div>
  );
}
