import assert from "node:assert/strict";
import { fingerprintOf, formFactorOf, minuteIso, osOf, scrubName, scrubStack, scrubText } from "../src/diagnostics/scrub.ts";
import { BurstCounter, checkCallTiming, requestAddress, slowCallThreshold } from "../src/diagnostics/watchdogRules.ts";

// Personal data never leaves the device.
const dirty = "Failed for ahmad@example.com at C:\\Users\\Rynex\\AppData\\x.json and /home/rynex/a /Users/sara/b lat 52.370216, -4.895168 ip 192.168.1.20 phone 0612345678 id 4f8a7c0e-0a51-4c1d-9a0e-2c1f6f0d9b77 url https://api.example.com/geo?q=Amsterdam&lat=52.37#x";
const clean = scrubText(dirty);
for (const leak of ["ahmad@example.com", "Rynex", "rynex", "sara", "52.370216", "4.895168", "192.168.1.20", "0612345678", "4f8a7c0e", "Amsterdam", "lat=52"]) {
  assert.ok(!clean.includes(leak), `leaked ${leak}: ${clean}`);
}
assert.ok(clean.includes("https://api.example.com/geo"), clean);
assert.ok(scrubText("x".repeat(5000)).length <= 500);
console.log("PASS scrub: e-mail, user folders, coordinates, ip, long numbers, ids and URL queries are removed");

const stack = scrubStack(`TypeError: boom\n    at a (https://app.prayadfree.local/assets/chunk-main.js?v=913:1:200)\n${"    at b (x.js:1:1)\n".repeat(60)}`);
assert.equal(stack.length, 30);
assert.ok(!stack.some((line) => line.includes("?v=")));
console.log("PASS stack: at most 30 cleaned frames");

assert.equal(scrubName("permissions:request:location"), "permissions:request:location");
assert.equal(scrubName("tasbih:item:4f8a7c0e-0a51-4c1d-9a0e-2c1f6f0d9b77"), "tasbih:item:[id]");
assert.equal(scrubName("tasbih:preset:سبحان الله"), "tasbih:preset:[text]");
assert.equal(scrubName("/settings/about"), "/settings/about");
console.log("PASS names: code names kept, ids and typed text replaced");

assert.equal(fingerprintOf("web", "TypeError", "x is 12", "at a (f.js:1:200)"), fingerprintOf("web", "TypeError", "x is 99", "at a (f.js:3:7)"));
assert.notEqual(fingerprintOf("web", "TypeError", "a"), fingerprintOf("web", "RangeError", "a"));
assert.equal(minuteIso(Date.UTC(2026, 11, 10, 14, 5, 59, 999)), "2026-12-10T14:05:00Z");
assert.equal(osOf("Mozilla/5.0 (Linux; Android 15; SM-S918B Build/AP3A) AppleWebKit"), "Android 15");
assert.equal(osOf("Mozilla/5.0 (Windows NT 10.0; Win64; x64)"), "Windows");
assert.equal(formFactorOf(412), "phone");
assert.equal(formFactorOf(800), "tablet");
assert.equal(formFactorOf(1080), "desktop");
console.log("PASS envelope: stable fingerprints, minute time, OS without model, form factor only");

// Watchdog rules.
assert.equal(slowCallThreshold("permissions.request"), undefined);
assert.equal(slowCallThreshold("location.refresh"), undefined);
assert.equal(slowCallThreshold("mauiWebber.pullRemote"), undefined);
assert.equal(checkCallTiming("settings.getSnapshot", 500), undefined);
assert.equal(checkCallTiming("settings.getSnapshot", 9000)?.issue, "slow-call");
assert.equal(checkCallTiming("geo.search", 9000), undefined);
assert.equal(checkCallTiming("geo.search", 21000)?.issue, "slow-call");
assert.equal(checkCallTiming("today.getSnapshot", 15000, "timeout")?.issue, "call-timeout");
assert.equal(checkCallTiming("alarm.test", 60000, "timeout"), undefined);
console.log("PASS slow calls: only calls that do not wait on the person count");

const counter = new BurstCounter(60, 300);
let fired = [];
for (let index = 0; index < 200; index += 1) {
  const hit = counter.hit("settings.getSnapshot", 1000 + index);
  if (hit) fired.push(hit);
}
assert.equal(fired.length, 1, "fires once per window");
assert.equal(fired[0].key, "settings.getSnapshot");
assert.equal(counter.hit("settings.getSnapshot", 1000 + 10_001), undefined, "new window starts over");
fired = [];
const total = new BurstCounter(1000, 300);
for (let index = 0; index < 400; index += 1) {
  const hit = total.hit(`m${index % 200}`, 5000);
  if (hit) fired.push(hit);
}
assert.deepEqual(fired.map((hit) => hit.key), ["*"]);
console.log("PASS storms: one report per window, per method or in total, with bounded keys");

assert.equal(requestAddress("https://api-app.rynex.nl/geo/search?q=Mecca"), "api-app.rynex.nl/geo/search");
assert.equal(requestAddress("data:image/png;base64,AAA"), undefined);
console.log("PASS requests: address without query");

const { hardwareProfile, ramBucketGb } = await import("../src/diagnostics/scrub.ts");
assert.equal(ramBucketGb(7.6), 8);
assert.equal(ramBucketGb(5.7), 6);
assert.equal(ramBucketGb(15.8), 16);
assert.equal(ramBucketGb(undefined), null);
const windows = hardwareProfile({ ramGb: 31.7, cores: 16, arch: "X64", cpu: "AMD Ryzen 7 5800X 8-Core Processor   ", osVersion: "10.0.26100.0" });
assert.deepEqual(windows, { ramGb: 32, cores: 16, arch: "X64", cpu: "AMD Ryzen 7 5800X 8-Core Processor", osVersion: "10.0.26100.0" });
assert.equal(hardwareProfile({ cpu: "Intel(R) Core(TM) i7-1165G7 @ 2.80GHz" }).cpu, "Intel Core i7-1165G7 @ 2.80GHz");
assert.equal(hardwareProfile({ cpu: "<script>x</script>" }).cpu, "scriptx/script");
assert.equal(hardwareProfile({ cores: -1 }).cores, null);
console.log("PASS hardware: RAM as a common size, cores, architecture, plain processor name, OS version");

const { browserOf } = await import("../src/diagnostics/scrub.ts");
assert.equal(browserOf("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0"), "Edge 131");
assert.equal(browserOf("Mozilla/5.0 (Linux; Android 15) AppleWebKit/537.36 Chrome/131.0.6778.39 Mobile Safari/537.36"), "Chrome 131");
assert.equal(browserOf("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 Version/18.1 Mobile/15E148 Safari/604.1"), "Safari 18");
assert.equal(browserOf("Mozilla/5.0 (X11; Linux x86_64; rv:133.0) Gecko/20100101 Firefox/133.0"), "Firefox 133");
console.log("PASS web version: browser name and major version only");
