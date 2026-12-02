// Unit tests for the shared Qibla heading pipeline (src/domains/qibla/headingMath.ts).
// Run: node --experimental-strip-types scripts/test-qibla-heading.mjs
import assert from "node:assert/strict";
import {
  createHeadingSmoother,
  headingFromEuler,
  headingFromQuaternion,
  isAligned,
  normalizeDegrees,
  qiblaNeedle,
  signedDelta,
  toScreenHeading,
  toTrueHeading,
} from "../src/domains/qibla/headingMath.ts";

const close = (actual, expected, tolerance, message) =>
  assert.ok(Math.abs(signedDelta(expected, actual)) <= tolerance, `${message}: expected ${expected}, got ${actual}`);

// --- W3C Euler angles: flat phone, heading = 360 − alpha -------------------------------------------
for (const alpha of [0, 30, 90, 179, 270, 359]) {
  const sample = headingFromEuler(alpha, 0, 0);
  assert.equal(sample.axis, "top");
  close(sample.heading, normalizeDegrees(360 - alpha), 1e-9, `flat alpha=${alpha}`);
}

// Tilting the phone forward/backward (beta) or sideways (gamma) does not change the top-edge heading.
for (const [beta, gamma] of [[30, 0], [-40, 0], [0, 45], [25, -35], [40, 20]]) {
  const sample = headingFromEuler(40, beta, gamma);
  assert.equal(sample.axis, "top", `tilt beta=${beta} gamma=${gamma} keeps the top edge`);
  close(sample.heading, 320, 1e-9, `tilt beta=${beta} gamma=${gamma}`);
}
// Past ~45° forward tilt the rear-camera direction takes over; without roll both axes agree, so the
// needle does not jump when the phone is raised.
for (const beta of [44, 46, 60, 80]) {
  close(headingFromEuler(40, beta, 0).heading, 320, 1e-9, `raising the phone (beta=${beta}) keeps the heading`);
}

// Phone held upright (camera forward): the rear-camera direction is used instead of the vertical top edge.
{
  const sample = headingFromEuler(90, 90, 0);
  assert.equal(sample.axis, "back");
  close(sample.heading, 270, 1e-9, "upright phone facing west");
}

// --- Quaternions agree with the Euler path for arbitrary orientations ------------------------------
function quaternionFromEuler(alpha, beta, gamma) {
  const r = Math.PI / 180;
  const qz = [0, 0, Math.sin((alpha * r) / 2), Math.cos((alpha * r) / 2)];
  const qx = [Math.sin((beta * r) / 2), 0, 0, Math.cos((beta * r) / 2)];
  const qy = [0, Math.sin((gamma * r) / 2), 0, Math.cos((gamma * r) / 2)];
  const mul = ([ax, ay, az, aw], [bx, by, bz, bw]) => [
    aw * bx + ax * bw + ay * bz - az * by,
    aw * by - ax * bz + ay * bw + az * bx,
    aw * bz + ax * by - ay * bx + az * bw,
    aw * bw - ax * bx - ay * by - az * bz,
  ];
  return mul(mul(qz, qx), qy);
}
for (const [alpha, beta, gamma] of [[10, 5, -3], [200, 35, 20], [300, -20, 50], [75, 85, 10], [120, 95, -15]]) {
  const fromEuler = headingFromEuler(alpha, beta, gamma);
  const fromQuaternion = headingFromQuaternion(quaternionFromEuler(alpha, beta, gamma));
  assert.equal(fromQuaternion.axis, fromEuler.axis, `axis for ${alpha}/${beta}/${gamma}`);
  close(fromQuaternion.heading, fromEuler.heading, 1e-6, `quaternion vs euler ${alpha}/${beta}/${gamma}`);
}

// --- Tilting is not turning (Android native sends this quaternion) ---------------------------------
// Bug report: tilting the phone forward/back moved the compass as if it were rotated. Facing 60°, every pitch
// from flat to upright (and a moderate roll) must keep the heading at 60°, across the top-edge → camera switch.
for (let beta = 0; beta <= 120; beta += 5) {
  for (const gamma of [-30, 0, 30]) {
    if (beta >= 70 && gamma !== 0) continue; // upright + rolled: the camera axis legitimately swings with roll
    const sample = headingFromQuaternion(quaternionFromEuler(300, beta, gamma));
    assert.ok(sample, `heading exists at pitch ${beta} roll ${gamma}`);
    close(sample.heading, 60, 1.5, `pitch ${beta}° roll ${gamma}° keeps heading (axis ${sample.axis})`);
  }
}

// --- Screen rotation and true north ------------------------------------------------------------------
close(toScreenHeading({ heading: 10, axis: "top" }, 90), 100, 1e-9, "landscape adds the screen angle");
close(toScreenHeading({ heading: 10, axis: "back" }, 90), 10, 1e-9, "camera direction ignores UI rotation");
close(toTrueHeading(350, 12.5, "magnetic"), 2.5, 1e-9, "declination east wraps past north");
close(toTrueHeading(10, -4, "magnetic"), 6, 1e-9, "declination west");
close(toTrueHeading(10, 12.5, "true"), 10, 1e-9, "true-north sources are not corrected twice");

// --- Smoothing is time based: 20 Hz and 60 Hz sources converge identically ------------------------
function run(hz, target, durationMs, options) {
  const smoother = createHeadingSmoother(options);
  smoother.next(0, 0);
  let value = 0;
  const steps = Math.round((durationMs * hz) / 1000);
  for (let i = 1; i <= steps; i += 1) value = smoother.next(target, (i * 1000) / hz);
  return value;
}
{
  const options = { timeConstantMs: 200, deadbandDegrees: 0 };
  const at20 = run(20, 90, 400, options);
  const at60 = run(60, 90, 400, options);
  close(at20, at60, 0.5, "20 Hz vs 60 Hz after 400 ms");
  close(at60, 90 * (1 - Math.exp(-2)), 0.5, "first-order response after two time constants");
}
// Raw = no smoothing.
close(run(30, 123, 50, { timeConstantMs: 0, deadbandDegrees: 0 }), 123, 1e-9, "raw follows immediately");
// Shortest way round: 350° → 10° passes through north, never through 180°.
{
  const smoother = createHeadingSmoother({ timeConstantMs: 100, deadbandDegrees: 0 });
  smoother.next(350, 0);
  const mid = smoother.next(10, 50);
  assert.ok(mid > 350 || mid < 10, `wrap smoothing stays near north, got ${mid}`);
}
// Deadband ignores jitter below the threshold.
{
  const smoother = createHeadingSmoother({ timeConstantMs: 0, deadbandDegrees: 1 });
  smoother.next(100, 0);
  assert.equal(smoother.next(100.6, 50), 100);
  assert.equal(smoother.next(102, 100), 102);
}

// --- Needle and alignment hysteresis ------------------------------------------------------------------
close(qiblaNeedle(125, 120), 5, 1e-9, "needle is bearing minus heading");
close(qiblaNeedle(10, 350), 20, 1e-9, "needle wraps");
assert.equal(isAligned(false, 2.9, 3, 5), true, "enters within 3°");
assert.equal(isAligned(false, 4, 3, 5), false, "does not enter at 4°");
assert.equal(isAligned(true, 4, 3, 5), true, "stays aligned until 5°");
assert.equal(isAligned(true, 355.5, 3, 5), true, "negative side");
assert.equal(isAligned(true, 6, 3, 5), false, "leaves beyond 5°");

console.log("qibla heading math tests passed");
