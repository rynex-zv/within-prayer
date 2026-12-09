import { useCallback, useEffect, useRef, useState } from "react";
import { executeCommand, nativeBackendReady } from "@/client/applicationClient";
import {
  createHeadingSmoother,
  headingFromEuler,
  headingFromQuaternion,
  toScreenHeading,
  toTrueHeading,
  type DeviceHeading,
  type HeadingReference,
} from "./headingMath";

export type QiblaSensorParams = {
  timeConstantMs: number;
  deadbandDegrees: number;
  alignedEnterDegrees: number;
  alignedExitDegrees: number;
  calibrateAboveDegrees: number;
  unavailableAfterMs: number;
};

export type LiveHeadingStatus = "searching" | "live" | "calibrate" | "unsupported" | "permission";
export type LiveHeading = {
  heading: number | null;
  status: LiveHeadingStatus;
  chargerConnected: boolean;
  requestPermission: () => Promise<void>;
};

type Sample = DeviceHeading & { reference: HeadingReference; accuracy: number | null };
type SensorEventDetail =
  | { type: "qibla.heading"; heading: number; quaternion?: number[]; reference?: HeadingReference; frame?: "device"; accuracy?: number | null }
  | { type: "qibla.sensor"; status: "unsupported" };

type IosOrientationEvent = DeviceOrientationEvent & { webkitCompassHeading?: number; webkitCompassAccuracy?: number };
type IosOrientationConstructor = typeof DeviceOrientationEvent & { requestPermission?: () => Promise<"granted" | "denied"> };
type OrientationSensor = EventTarget & { quaternion?: readonly number[]; start(): void; stop(): void };
type OrientationSensorConstructor = new (options: { frequency: number; referenceFrame: "device" }) => OrientationSensor;

/**
 * One live-heading pipeline for every platform. Each source only produces a magnetic (or true) heading of a
 * device axis; everything after that — screen rotation, Core's WMM declination, Core's smoothing, status —
 * is the same code on Web, Android, Windows and iOS. The value is TRUE heading of the screen's top edge.
 */
export function useLiveHeading(enabled: boolean, declination: number, params: QiblaSensorParams | undefined): LiveHeading {
  const [heading, setHeading] = useState<number | null>(null);
  const [status, setStatus] = useState<LiveHeadingStatus>("searching");
  const [chargerConnected, setChargerConnected] = useState(false);
  const [permissionNonce, setPermissionNonce] = useState(0);
  const declinationRef = useRef(declination);
  declinationRef.current = declination;
  const timeConstantMs = params?.timeConstantMs ?? 200;
  const deadbandDegrees = params?.deadbandDegrees ?? 1;
  const calibrateAbove = params?.calibrateAboveDegrees ?? 20;
  const unavailableAfterMs = params?.unavailableAfterMs ?? 3000;

  const requestPermission = useCallback(async () => {
    const ctor = globalThis.DeviceOrientationEvent as IosOrientationConstructor | undefined;
    if (typeof ctor?.requestPermission !== "function") return;
    try {
      const result = await ctor.requestPermission();
      if (result === "granted") setPermissionNonce((value) => value + 1);
    } catch {
      // Stays in the "permission" state; the user can try again.
    }
  }, []);

  useEffect(() => {
    if (!enabled) {
      setHeading(null);
      setStatus("searching");
      setChargerConnected(false);
      return;
    }

    let disposed = false;
    let frame = 0;
    let latest: number | null = null;
    let drawn: number | null = null;
    let lastSampleAt = 0;
    const smoother = createHeadingSmoother({ timeConstantMs, deadbandDegrees });
    const cleanups: Array<() => void> = [];
    setStatus("searching");
    setHeading(null);

    const accept = (sample: Sample) => {
      if (disposed) return;
      const screenAngle = globalThis.screen?.orientation?.angle ?? 0;
      const trueHeading = toTrueHeading(toScreenHeading(sample, screenAngle), declinationRef.current, sample.reference);
      latest = smoother.next(trueHeading, performance.now());
      lastSampleAt = performance.now();
      const poorAccuracy = sample.accuracy !== null && (sample.accuracy < 0 || sample.accuracy > calibrateAbove);
      setStatus(poorAccuracy ? "calibrate" : "live");
      if (!frame) frame = requestAnimationFrame(draw);
    };

    const draw = () => {
      frame = 0;
      if (disposed || latest === null) return;
      if (drawn === null || Math.abs(latest - drawn) > 0.05) {
        drawn = latest;
        setHeading(latest);
      }
    };

    // iOS Safari only delivers orientation events after an explicit, user-initiated permission request.
    const iosCtor = globalThis.DeviceOrientationEvent as IosOrientationConstructor | undefined;
    const permissionMayHelp = !nativeBackendReady() && typeof iosCtor?.requestPermission === "function" && permissionNonce === 0;
    const watchdog = window.setInterval(() => {
      if (!disposed && performance.now() - lastSampleAt > unavailableAfterMs) {
        setStatus(permissionMayHelp ? "permission" : "unsupported");
        latest = null;
        drawn = null;
        setHeading(null); // never keep drawing a stale heading
      }
    }, 500);
    cleanups.push(() => window.clearInterval(watchdog));
    lastSampleAt = performance.now();

    const onPowerSourceChanged = (event: Event) => {
      const detail = (event as CustomEvent<{ type: string; payload?: { chargerConnected?: boolean } }>).detail;
      if (detail?.type === "qibla.power") setChargerConnected(detail.payload?.chargerConnected === true);
    };
    window.addEventListener("mauiwebber:app-event", onPowerSourceChanged);
    cleanups.push(() => window.removeEventListener("mauiwebber:app-event", onPowerSourceChanged));

    if (nativeBackendReady()) {
      const onSensor = (event: Event) => {
        const detail = (event as CustomEvent<SensorEventDetail>).detail;
        if (!detail) return;
        if (detail.type === "qibla.sensor" && detail.status === "unsupported") {
          setStatus("unsupported");
          return;
        }
        if (detail.type !== "qibla.heading") return;
        const reference = detail.reference ?? "magnetic";
        const accuracy = detail.accuracy ?? null;
        // Android sends its rotation vector: same tilt-compensated math as the browser sensor (top edge when
        // flat or tilted, rear camera when upright). Windows/iOS send an OS tilt-compensated top-edge heading.
        if (detail.quaternion) {
          const sample = headingFromQuaternion(detail.quaternion);
          if (sample) accept({ ...sample, reference, accuracy });
        } else if (Number.isFinite(detail.heading)) {
          accept({ heading: detail.heading, axis: "top", reference, accuracy });
        }
      };
      window.addEventListener("mauiwebber:sensor", onSensor);
      void executeCommand("qibla.startSensor");
      // The compass runs only while the page can be seen: left on in the background it kept sending samples the
      // paused page could not take (and used battery). Back in view it starts again; the watchdog gets a fresh start.
      const onVisibility = () => {
        if (document.visibilityState === "hidden") {
          void executeCommand("qibla.stopSensor");
        } else {
          lastSampleAt = performance.now();
          void executeCommand("qibla.startSensor");
        }
      };
      document.addEventListener("visibilitychange", onVisibility);
      cleanups.push(() => {
        document.removeEventListener("visibilitychange", onVisibility);
        window.removeEventListener("mauiwebber:sensor", onSensor);
        void executeCommand("qibla.stopSensor");
      });
    } else {
      attachBrowserSources(accept, cleanups);
    }

    return () => {
      disposed = true;
      if (frame) cancelAnimationFrame(frame);
      cleanups.forEach((cleanup) => cleanup());
    };
  }, [enabled, timeConstantMs, deadbandDegrees, calibrateAbove, unavailableAfterMs, permissionNonce]);

  return { heading, status, chargerConnected, requestPermission };
}

function attachBrowserSources(accept: (sample: Sample) => void, cleanups: Array<() => void>): void {
  let usingSensor = false;
  const onOrientation = (event: DeviceOrientationEvent) => {
    if (usingSensor) return;
    const ios = event as IosOrientationEvent;
    if (typeof ios.webkitCompassHeading === "number" && Number.isFinite(ios.webkitCompassHeading)) {
      // iOS Safari: magnetic, tilt-compensated heading of the device top.
      const accuracy = typeof ios.webkitCompassAccuracy === "number" ? ios.webkitCompassAccuracy : null;
      accept({ heading: ios.webkitCompassHeading, axis: "top", reference: "magnetic", accuracy });
      return;
    }
    // A relative alpha starts at an arbitrary zero and is not a compass: only absolute events are used.
    const absolute = event.type === "deviceorientationabsolute" || event.absolute === true;
    if (!absolute || event.alpha === null || event.beta === null || event.gamma === null) return;
    const sample = headingFromEuler(event.alpha, event.beta, event.gamma);
    if (sample) accept({ ...sample, reference: "magnetic", accuracy: null });
  };
  window.addEventListener("deviceorientationabsolute", onOrientation);
  window.addEventListener("deviceorientation", onOrientation);
  cleanups.push(() => {
    window.removeEventListener("deviceorientationabsolute", onOrientation);
    window.removeEventListener("deviceorientation", onOrientation);
  });

  const SensorConstructor = (globalThis as typeof globalThis & { AbsoluteOrientationSensor?: OrientationSensorConstructor }).AbsoluteOrientationSensor;
  if (!SensorConstructor) return;
  try {
    const sensor = new SensorConstructor({ frequency: 30, referenceFrame: "device" });
    sensor.addEventListener("reading", () => {
      const sample = sensor.quaternion ? headingFromQuaternion(sensor.quaternion) : null;
      if (!sample) return;
      usingSensor = true;
      accept({ ...sample, reference: "magnetic", accuracy: null });
    });
    sensor.addEventListener("error", () => { usingSensor = false; });
    sensor.start();
    cleanups.push(() => sensor.stop());
  } catch {
    // Permission policy or unsupported: the DeviceOrientation listeners above remain active.
  }
}
