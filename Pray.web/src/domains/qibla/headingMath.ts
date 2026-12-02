// Pure compass math shared by every platform's heading source. No DOM access, so it is unit-tested in Node
// (scripts/test-qibla-heading.mjs). Conventions: degrees, clockwise, 0 = north; earth frame is
// east/north/up (W3C DeviceOrientation and Generic Sensor use the same frame).

export type HeadingAxis = "top" | "back";
export type HeadingReference = "magnetic" | "true";

/** A heading of the device frame: `top` = the device's natural top edge, `back` = out of the rear camera. */
export type DeviceHeading = { heading: number; axis: HeadingAxis };

export function normalizeDegrees(value: number): number {
  const result = value % 360;
  return result < 0 ? result + 360 : result;
}

/** Smallest signed angle from `from` to `to`, in (−180, 180]. */
export function signedDelta(from: number, to: number): number {
  const delta = ((to - from + 540) % 360) - 180;
  return delta <= -180 ? 180 : delta;
}

const DEG = Math.PI / 180;
// Below this horizontal component the axis points (almost) straight up/down and has no meaningful heading.
const MIN_HORIZONTAL = 0.1;

// The top edge is used until the phone is tilted past ~66° (horizontal share 0.4). Its heading does not depend on
// roll, so tilting never looks like turning. Switching at 45° (the old "whichever is more horizontal" rule) made a
// slightly rolled phone jump by tens of degrees mid-tilt.
const TOP_AXIS_MIN_HORIZONTAL = 0.4;

/** `screenUp` = the screen faces the sky (device +Z has a positive up component). */
function pickAxis(top: [number, number], back: [number, number], screenUp: boolean): DeviceHeading | null {
  const topLength = Math.hypot(top[0], top[1]);
  const backLength = Math.hypot(back[0], back[1]);
  const heading = (axis: [number, number], name: HeadingAxis): DeviceHeading =>
    ({ heading: normalizeDegrees(Math.atan2(axis[0], axis[1]) / DEG), axis: name });
  // Flat or tilted phone, screen up: the top edge. Upright or tilted past upright: the rear camera direction
  // (past upright the top edge points backwards, so it is never used with the screen facing down).
  if (screenUp && topLength >= TOP_AXIS_MIN_HORIZONTAL) return heading(top, "top");
  if (backLength >= MIN_HORIZONTAL && (!screenUp || backLength > topLength)) return heading(back, "back");
  if (topLength >= MIN_HORIZONTAL) return heading(top, "top");
  return null;
}

/**
 * Heading from W3C DeviceOrientation angles (intrinsic Z-X'-Y'', alpha/beta/gamma in degrees), with tilt
 * compensation: the device axes are rotated into the earth frame and projected on the horizontal plane.
 */
export function headingFromEuler(alpha: number, beta: number, gamma: number): DeviceHeading | null {
  if (![alpha, beta, gamma].every(Number.isFinite)) return null;
  const sa = Math.sin(alpha * DEG), ca = Math.cos(alpha * DEG);
  const sb = Math.sin(beta * DEG), cb = Math.cos(beta * DEG);
  const sg = Math.sin(gamma * DEG), cg = Math.cos(gamma * DEG);
  // R = Rz(alpha)·Rx(beta)·Ry(gamma); device +Y (top) and −Z (back) in earth (east, north).
  const top: [number, number] = [-sa * cb, ca * cb];
  const back: [number, number] = [-ca * sg - sa * sb * cg, -sa * sg + ca * sb * cg];
  return pickAxis(top, back, cb * cg >= 0);
}

/** Heading from a device→earth unit quaternion [x, y, z, w] (Generic Sensor AbsoluteOrientationSensor). */
export function headingFromQuaternion(quaternion: readonly number[]): DeviceHeading | null {
  if (quaternion.length < 4 || !quaternion.every(Number.isFinite)) return null;
  const [x, y, z, w] = quaternion;
  const top: [number, number] = [2 * (x * y - w * z), 1 - 2 * (x * x + z * z)];
  const back: [number, number] = [-2 * (x * z + w * y), -2 * (y * z - w * x)];
  return pickAxis(top, back, 1 - 2 * (x * x + y * y) >= 0);
}

/**
 * Heading of the top of the SCREEN. The top-axis heading follows the device's natural orientation, so the
 * screen rotation (screen.orientation.angle, counter-clockwise device rotation) is added. The rear-camera
 * direction does not depend on how the UI is rotated.
 */
export function toScreenHeading(sample: DeviceHeading, screenAngle: number): number {
  return sample.axis === "top" ? normalizeDegrees(sample.heading + (Number.isFinite(screenAngle) ? screenAngle : 0)) : normalizeDegrees(sample.heading);
}

/** Applies Core's WMM declination exactly once; sources that already report true north are left alone. */
export function toTrueHeading(heading: number, declination: number, reference: HeadingReference): number {
  return reference === "true" ? normalizeDegrees(heading) : normalizeDegrees(heading + declination);
}

export type SmootherOptions = { timeConstantMs: number; deadbandDegrees: number };

/**
 * Circular exponential smoothing with a deadband. Time based (not per sample), so a 20 Hz native compass
 * and a 60 Hz browser sensor converge identically for the same Core preference.
 */
export function createHeadingSmoother({ timeConstantMs, deadbandDegrees }: SmootherOptions) {
  let value: number | null = null;
  let lastTime: number | null = null;
  return {
    next(heading: number, timeMs: number): number {
      if (value === null || lastTime === null || !Number.isFinite(value)) {
        value = normalizeDegrees(heading);
        lastTime = timeMs;
        return value;
      }
      const dt = Math.max(0, timeMs - lastTime);
      lastTime = timeMs;
      const delta = signedDelta(value, heading);
      if (Math.abs(delta) < deadbandDegrees) return value;
      const factor = timeConstantMs <= 0 ? 1 : 1 - Math.exp(-dt / timeConstantMs);
      value = normalizeDegrees(value + delta * factor);
      return value;
    },
    reset() {
      value = null;
      lastTime = null;
    },
  };
}

/** Needle angle (Qibla relative to the screen top) and alignment with hysteresis (enter/exit thresholds). */
export function qiblaNeedle(bearing: number, heading: number): number {
  return normalizeDegrees(bearing - heading);
}

export function isAligned(previouslyAligned: boolean, needle: number, enterDegrees: number, exitDegrees: number): boolean {
  const offset = Math.abs(signedDelta(0, needle));
  return offset <= (previouslyAligned ? exitDegrees : enterDegrees);
}
