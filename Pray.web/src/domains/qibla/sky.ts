/**
 * Sun and moon positions for the Qibla sky guides.
 *
 * Low-precision formulas from Meeus, "Astronomical Algorithms" (the same set the public-domain SunCalc
 * approach uses): the sun is good to about 0.1° and the moon to about 0.3°, well below what anyone can
 * line up by eye. Azimuths are degrees clockwise from TRUE north, the convention of the whole Qibla screen.
 * These change every second, so they are computed in the UI from the confirmed location and the clock
 * instead of going through Core on every frame (like the live heading).
 */

const RAD = Math.PI / 180;
const DAY_MS = 86_400_000;
const J1970 = 2440588;
const J2000 = 2451545;
const OBLIQUITY = RAD * 23.4397;

/** The sun counts as up from its upper edge on the horizon (refraction and radius, the usual −0.833°). */
export const SUN_UP_ALTITUDE = -0.833;
/** Near the zenith the azimuth swings wildly and points nowhere useful. */
export const OVERHEAD_ALTITUDE = 80;
/** A thinner crescent than this is lost in the sun's glare. */
export const MOON_MIN_ILLUMINATION = 0.05;

export type BodyPosition = { azimuth: number; altitude: number };
export type MoonPosition = BodyPosition & {
  /** Lit fraction of the disc, 0 (new) to 1 (full). */
  illumination: number;
  /** True while the lit part grows (new to full). */
  waxing: boolean;
};

export type SkyGuideState =
  | { kind: "visible"; azimuth: number; altitude: number }
  | { kind: "below" }
  | { kind: "overhead" };

const toDays = (date: Date) => date.valueOf() / DAY_MS - 0.5 + J1970 - J2000;
const normalize = (deg: number) => ((deg % 360) + 360) % 360;

function rightAscension(l: number, b: number) {
  return Math.atan2(Math.sin(l) * Math.cos(OBLIQUITY) - Math.tan(b) * Math.sin(OBLIQUITY), Math.cos(l));
}

function declination(l: number, b: number) {
  return Math.asin(Math.sin(b) * Math.cos(OBLIQUITY) + Math.cos(b) * Math.sin(OBLIQUITY) * Math.sin(l));
}

/** Returns the azimuth from true north, clockwise, in degrees. */
function azimuthDeg(H: number, phi: number, dec: number) {
  const fromSouth = Math.atan2(Math.sin(H), Math.cos(H) * Math.sin(phi) - Math.tan(dec) * Math.cos(phi));
  return normalize(fromSouth / RAD + 180);
}

function altitude(H: number, phi: number, dec: number) {
  return Math.asin(Math.sin(phi) * Math.sin(dec) + Math.cos(phi) * Math.cos(dec) * Math.cos(H));
}

const siderealTime = (d: number, lw: number) => RAD * (280.16 + 360.9856235 * d) - lw;

function sunCoords(d: number) {
  const M = RAD * (357.5291 + 0.98560028 * d);
  const C = RAD * (1.9148 * Math.sin(M) + 0.02 * Math.sin(2 * M) + 0.0003 * Math.sin(3 * M));
  const L = M + C + RAD * 102.9372 + Math.PI;
  return { dec: declination(L, 0), ra: rightAscension(L, 0) };
}

function moonCoords(d: number) {
  const L = RAD * (218.316 + 13.176396 * d);
  const M = RAD * (134.963 + 13.064993 * d);
  const F = RAD * (93.272 + 13.22935 * d);
  const l = L + RAD * 6.289 * Math.sin(M);
  const b = RAD * 5.128 * Math.sin(F);
  const dist = 385001 - 20905 * Math.cos(M);
  return { ra: rightAscension(l, b), dec: declination(l, b), dist };
}

function refraction(h: number) {
  const value = h < 0 ? 0 : h;
  return 0.0002967 / Math.tan(value + 0.00312536 / (value + 0.08901179));
}

export function sunPosition(date: Date, latitude: number, longitude: number): BodyPosition {
  const lw = RAD * -longitude;
  const phi = RAD * latitude;
  const d = toDays(date);
  const c = sunCoords(d);
  const H = siderealTime(d, lw) - c.ra;
  return { azimuth: azimuthDeg(H, phi, c.dec), altitude: altitude(H, phi, c.dec) / RAD };
}

export function moonPosition(date: Date, latitude: number, longitude: number): MoonPosition {
  const lw = RAD * -longitude;
  const phi = RAD * latitude;
  const d = toDays(date);
  const c = moonCoords(d);
  const H = siderealTime(d, lw) - c.ra;
  let h = altitude(H, phi, c.dec);
  // Parallax in altitude, then refraction, so "above the horizon" means what the eye sees.
  h -=Math.asin(6378.14 / c.dist) * Math.cos(h);
  h += refraction(h);

  const s = sunCoords(d);
  const sunDist = 149598000;
  const elongation = Math.acos(
    Math.sin(s.dec) * Math.sin(c.dec) + Math.cos(s.dec) * Math.cos(c.dec) * Math.cos(s.ra - c.ra),
  );
  const inc = Math.atan2(sunDist * Math.sin(elongation), c.dist - sunDist * Math.cos(elongation));
  const angle = Math.atan2(
    Math.cos(s.dec) * Math.sin(s.ra - c.ra),
    Math.sin(s.dec) * Math.cos(c.dec) - Math.cos(s.dec) * Math.sin(c.dec) * Math.cos(s.ra - c.ra),
  );
  const phase = moonPhaseFromAngles(inc, angle);
  return {
    azimuth: azimuthDeg(H, phi, c.dec),
    altitude: h / RAD,
    illumination: (1 + Math.cos(inc)) / 2,
    waxing: phase < 0.5,
  };
}

function moonPhaseFromAngles(inc: number, angle: number) {
  return 0.5 + (0.5 * inc * (angle < 0 ? -1 : 1)) / Math.PI;
}

/** Moon phase as a fraction of the cycle: 0 new, 0.25 first quarter, 0.5 full, 0.75 last quarter. Same everywhere on Earth. */
export function moonPhase(date: Date): { phase: number; illumination: number } {
  const d = toDays(date);
  const s = sunCoords(d);
  const c = moonCoords(d);
  const sunDist = 149598000;
  const elongation = Math.acos(
    Math.sin(s.dec) * Math.sin(c.dec) + Math.cos(s.dec) * Math.cos(c.dec) * Math.cos(s.ra - c.ra),
  );
  const inc = Math.atan2(sunDist * Math.sin(elongation), c.dist - sunDist * Math.cos(elongation));
  const angle = Math.atan2(
    Math.cos(s.dec) * Math.sin(s.ra - c.ra),
    Math.sin(s.dec) * Math.cos(c.dec) - Math.cos(s.dec) * Math.sin(c.dec) * Math.cos(s.ra - c.ra),
  );
  return { phase: moonPhaseFromAngles(inc, angle), illumination: (1 + Math.cos(inc)) / 2 };
}

export type MoonPhaseName =
  | "new" | "waxingCrescent" | "firstQuarter" | "waxingGibbous" | "full" | "waningGibbous" | "lastQuarter" | "waningCrescent";

/** The four main phases are named only within about a day of the exact moment; the rest of the cycle is in between. */
export function moonPhaseName(phase: number): MoonPhaseName {
  const day = 1 / 29.530588;
  const near = (target: number) => Math.abs(((phase - target + 1.5) % 1) - 0.5) < day;
  if (near(0)) return "new";
  if (near(0.25)) return "firstQuarter";
  if (near(0.5)) return "full";
  if (near(0.75)) return "lastQuarter";
  if (phase < 0.25) return "waxingCrescent";
  if (phase < 0.5) return "waxingGibbous";
  if (phase < 0.75) return "waningGibbous";
  return "waningCrescent";
}

export type MoonEvent = { name: "new" | "firstQuarter" | "full" | "lastQuarter"; at: Date };

/** The next main phases after `from`, in time order (searched hourly over 32 days, then refined to the minute). */
export function upcomingMoonPhases(from: Date, count = 4): MoonEvent[] {
  const targets: [MoonEvent["name"], number][] = [["new", 0], ["firstQuarter", 0.25], ["full", 0.5], ["lastQuarter", 0.75]];
  // Signed distance of the phase past a target, in (−0.5, 0.5]; it crosses zero upwards at the event.
  const past = (t: number, target: number) => ((moonPhase(new Date(t)).phase - target + 1.5) % 1) - 0.5;
  const events: MoonEvent[] = [];
  const hour = 3_600_000;
  for (const [name, target] of targets) {
    let a = from.valueOf();
    for (let step = 0; step < 32 * 24; step++) {
      const b = a + hour;
      const pa = past(a, target);
      const pb = past(b, target);
      if (pa < 0 && pb >= 0 && pb - pa < 0.25) {
        let lo = a, hi = b;
        while (hi - lo > 60_000) {
          const mid = (lo + hi) / 2;
          if (past(mid, target) < 0) lo = mid; else hi = mid;
        }
        events.push({ name, at: new Date(hi) });
        break;
      }
      a = b;
    }
  }
  return events.sort((x, y) => x.at.valueOf() - y.at.valueOf()).slice(0, count);
}

export function sunGuide(position: BodyPosition): SkyGuideState {
  if (position.altitude < SUN_UP_ALTITUDE) return { kind: "below" };
  if (position.altitude > OVERHEAD_ALTITUDE) return { kind: "overhead" };
  return { kind: "visible", azimuth: position.azimuth, altitude: position.altitude };
}

/** The moon is also often up in daylight, so this never looks at the sun beyond the crescent's glare. */
export function moonGuide(position: MoonPosition): SkyGuideState {
  if (position.altitude < 0 || position.illumination < MOON_MIN_ILLUMINATION) return { kind: "below" };
  if (position.altitude > OVERHEAD_ALTITUDE) return { kind: "overhead" };
  return { kind: "visible", azimuth: position.azimuth, altitude: position.altitude };
}

/** A vertical pole's shadow points directly away from the sun. Too low a sun gives an endless, useless shadow. */
export function shadowGuide(sun: BodyPosition): SkyGuideState {
  const state = sunGuide(sun);
  if (state.kind !== "visible") return state;
  if (sun.altitude < 2) return { kind: "below" };
  return { kind: "visible", azimuth: normalize(sun.azimuth + 180), altitude: sun.altitude };
}

/** Shadow length of a pole of height 1, used to draw the shadow line in proportion (clamped). */
export function shadowLength(sunAltitude: number) {
  return Math.min(4, 1 / Math.tan(Math.max(1, sunAltitude) * RAD));
}

/** Signed angle from the body to the Qibla, in (−180, 180]; positive = Qibla is to the right (clockwise). */
export function qiblaOffset(bodyAzimuth: number, qiblaBearing: number) {
  const delta = ((qiblaBearing - bodyAzimuth + 540) % 360) - 180;
  return delta <= -180 ? 180 : delta;
}

const KAABA_LAT = 21.4225241;
const KAABA_LON = 39.8261818;

/**
 * Twice a year ("rasd al-qibla", around 27–28 May and 15–16 July) the sun passes straight over the Kaaba.
 * Returns that moment when it falls on the given local day, or null.
 */
export function kaabaTransitOn(day: Date): Date | null {
  const today = kaabaNoon(day.getFullYear(), day.getMonth(), day.getDate(), 0);
  if (today.altitude < 89) return null;
  // The day of the event is the one whose noon sun at the Kaaba is highest, compared with the days around it.
  const before = kaabaNoon(day.getFullYear(), day.getMonth(), day.getDate(), -1);
  const after = kaabaNoon(day.getFullYear(), day.getMonth(), day.getDate(), 1);
  return today.altitude >= before.altitude && today.altitude > after.altitude ? new Date(today.at) : null;
}

/** Highest sun at the Kaaba on a day: solar noon there is about 09:20 UTC, searched 08:00–11:00 minute by minute. */
function kaabaNoon(year: number, month: number, date: number, dayOffset: number) {
  const start = Date.UTC(year, month, date + dayOffset, 8, 0, 0);
  let best = { at: start, altitude: -90 };
  for (let minute = 0; minute <= 180; minute++) {
    const at = start + minute * 60_000;
    const altitudeAtKaaba = sunPosition(new Date(at), KAABA_LAT, KAABA_LON).altitude;
    if (altitudeAtKaaba > best.altitude) best = { at, altitude: altitudeAtKaaba };
  }
  return best;
}
