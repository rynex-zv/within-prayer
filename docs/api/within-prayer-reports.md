# Within Prayer — diagnostic reports API

The app sends anonymous crash and performance reports, **only when the person turned on
"Send diagnostic reports"** (Settings → Permissions, also in About), and only while the API
says it is ready (`/health`). Off is the default.

Base: `https://api-app.rynex.nl/api/within-prayer/reports`

| Endpoint | Method | Purpose |
| --- | --- | --- |
| `/health` | `GET` | Is the reporter accepting reports? The app's option stays off and greyed out unless this answers `ok`. |
| `/crashes` | `POST` | One crash or unhandled error. |
| `/mager-preformance-bugs` | `POST` | One major performance problem (slow bridge call, request storm, freeze, slow start). |

> The paths are spelled exactly as above (`mager-preformance-bugs`) because the app calls them
> that way. If you rename it on the server, change `PERFORMANCE_PATH` in
> `Pray.web/src/diagnostics/reporter.ts` in the same release.

## CORS

Reports are sent with `fetch` from the web page inside the app and from the web version, so the
API must answer CORS:

```
Access-Control-Allow-Origin: *
Access-Control-Allow-Methods: GET, POST, OPTIONS
Access-Control-Allow-Headers: Content-Type
Access-Control-Max-Age: 86400
```

No cookies or credentials are ever sent (`credentials: "omit"`), so `*` is safe. Origins you
will see: `https://app.prayadfree.local` (Windows and Android apps), the web version's own
host, and `null`/`file://` on older Android builds.

## `GET /health`

The app asks once at start (about 15 s after start, so the first screen is never slowed),
then remembers the answer for 6 h (`ok`) or 1 h (anything else). Timeout: 5 s.

**200** `application/json`:

```json
{
  "status": "ok",
  "accepts": ["crashes", "mager-preformance-bugs"],
  "maxBytes": 32768
}
```

- `status`: `"ok"` = accept reports. `"paused"` (or anything else) = the app keeps the option
  off and sends nothing. Use `paused` to stop all reports without an app update.
- `accepts`: which of the two POST endpoints are open. A missing name means that kind is not sent.
- `maxBytes` (optional): the largest body you accept. The app never sends more than 24 KB anyway.

A non-200 answer, a timeout, invalid JSON or no network all mean **unavailable**: the option
stays off and nothing is sent. Nothing in the app breaks.

## `POST /crashes` and `POST /mager-preformance-bugs`

`Content-Type: application/json`, body at most 24 KB, one report per request.

Answers the app understands:

| Status | Meaning for the app |
| --- | --- |
| `202` (or any `2xx`) | Stored. Body ignored. |
| `400`, `413`, `422` | Bad report. The app drops it and does not retry. |
| `429` | Too many. The app stops sending for this session and keeps the report (≤ 5 kept). Optional `Retry-After` header in seconds is respected (max 24 h). |
| `404`, `410` | Endpoint gone. The app treats the reporter as unavailable until the next `/health` check. |
| `5xx`, timeout, no network | Kept and tried again on a later start. |

### Shared envelope

```json
{
  "schema": 1,
  "reportId": "4f8a7c0e-0a51-4c1d-9a0e-2c1f6f0d9b77",
  "kind": "crash",
  "occurredAt": "2026-12-10T14:05:00Z",
  "fingerprint": "9c1e44a2",
  "occurrences": 3,
  "app": {
    "web": "0.0.3.913",
    "native": "1.0.11 (11)",
    "backend": "maui",
    "platform": "android"
  },
  "device": {
    "os": "Android 15",
    "formFactor": "phone",
    "ramGb": 8,
    "cores": 8,
    "arch": "arm64",
    "cpu": "Qualcomm SM8550",
    "language": "ar",
    "online": true
  },
  "route": "/qada",
  "trail": [
    { "t": -48200, "type": "route", "name": "/" },
    { "t": -31000, "type": "tap",   "name": "nav:qada" },
    { "t": -30950, "type": "route", "name": "/qada" },
    { "t": -2100,  "type": "tap",   "name": "qada:pray-full-day" },
    { "t": -2080,  "type": "call",  "name": "qada.prayFullDay", "ok": false, "ms": 41 },
    { "t": -1200,  "type": "app",   "name": "hidden" }
  ]
}
```

| Field | Notes |
| --- | --- |
| `schema` | Always `1` for this shape. Reject other values with `422` if you want. |
| `reportId` | Random per report. Use it to drop duplicates (the app may resend after a timeout). |
| `kind` | `"crash"` on `/crashes`, `"performance"` on `/mager-preformance-bugs`. |
| `occurredAt` | UTC, **rounded down to the minute**. |
| `fingerprint` | 8 hex chars. Same bug gives the same value on every device: group by it. |
| `occurrences` | How many times this fingerprint happened on this device since the last report of it (the app sends one per fingerprint per day). |
| `app.web` | Web bundle version. |
| `app.native` | Native app version and build, or `null` (web version, or an older app). |
| `app.backend` | `"maui"` (native app) or `"browser"` (web version / WASM). |
| `app.platform` | `"android"`, `"windows"`, `"ios"` or `"web"`. |
| `device.os` | OS name and version: `"Android 15"`, `"Windows 10.0.26100.0"` (build ≥ 22000 is Windows 11), `"iOS 18.1"`. The web version only knows `"Windows"`, `"macOS"` etc. |
| `device.ramGb` | Total memory rounded to a common size: 0.5, 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 64 or 96. `null` if unknown. The web version gets at most 8 (browser limit). |
| `device.cores` | CPU core count, or `null`. |
| `device.arch` | `"arm64"`, `"x64"`, `"x86"`, `"arm"`, or `null` (web version). |
| `device.cpu` | Processor name when the system gives it: Android 12+ the chip (`"Qualcomm SM8550"`), older Android the board family (`"qcom"`), Windows the CPU (`"AMD Ryzen 7 5800X 8-Core Processor"`). `null` on iPhone/iPad (Apple only names it through the model) and in the web version. |
| `device.formFactor` | `"phone"`, `"tablet"` or `"desktop"` (from the screen width, not the model). |
| `device.browser` | Web version only: browser name and major version, e.g. `"Chrome 131"`, `"Safari 18"`, `"Firefox 133"`. Absent in the apps. |
| `device.language` | Interface language of the app (`ar`, `en`, `es`, `fr`, `id`, `tr`). |
| `route` | Page path when it happened, e.g. `/settings/locations`. No query or ids. |
| `trail` | **Steps to reproduce**: the last ≤ 30 actions, oldest first. `t` = ms before `occurredAt`. |

Trail entry `type`s:

- `route`: page opened (`name` = path).
- `tap`: a control was pressed. `name` is the control's fixed selector name from the code
  (e.g. `permissions:request:location`), never text the person typed. Ids are replaced with `[id]`,
  and anything that is not a plain code name is replaced with `[text]`.
- `call`: a call to the app's program (`name` = method, e.g. `settings.update`), with `ok` and
  `ms`. Repeats of the same call in a row are merged, with `n` = count.
- `app`: `hidden`, `visible`, `online`, `offline`, `start`.

### Crash body (`/crashes`)

The envelope plus:

```json
"crash": {
  "source": "web",
  "fatal": true,
  "mechanism": "error-boundary",
  "type": "TypeError",
  "message": "Cannot read properties of undefined (reading 'days')",
  "stack": [
    "at QadaProgress (https://app.prayadfree.local/assets/chunk-main.js:1:482113)",
    "at renderWithHooks (https://app.prayadfree.local/assets/chunk-main.js:1:61022)"
  ]
}
```

| Field | Values |
| --- | --- |
| `source` | `"web"` (the page) or `"native"` (the C# app; sent on the next start, because the app was gone). |
| `fatal` | `true` when the person saw a crash: the error page, or the native app closing. `false` for an uncaught error the app survived. |
| `mechanism` | Web: `"error-boundary"`, `"onerror"`, `"unhandledrejection"`. Native: `"AppDomain.UnhandledException"`, `"TaskScheduler.UnobservedTaskException"`, `"Android.UnhandledException"`. |
| `type` | Error class name. |
| `message` | Cleaned (see Privacy), max 500 characters. |
| `stack` | Up to 30 frames, each max 300 characters, cleaned. Web frames point into minified bundles: keep the `app.web` version to map them. |

For a native crash the trail is the one saved by the page just before the app closed, so it still
shows what the person did.

### Performance body (`/mager-preformance-bugs`)

The envelope plus:

```json
"performance": {
  "issue": "call-storm",
  "subject": "settings.getSnapshot",
  "measuredMs": 10000,
  "thresholdMs": 10000,
  "count": 214,
  "limit": 60
}
```

| `issue` | When the app sends it | `subject` | Numbers |
| --- | --- | --- | --- |
| `slow-call` | A program call took ≥ 8 s (≥ 20 s for place catalogue calls). Calls that wait on the person (permission prompts, location, file pickers, test alarms, web updates) are never counted. | method | `measuredMs`, `thresholdMs` |
| `call-timeout` | A program call gave up waiting (bridge timeout). | method | `measuredMs` |
| `call-storm` | ≥ 60 calls of one method, or ≥ 300 calls in total, within 10 s: a loop. | method, or `"*"` | `count`, `limit`, `measuredMs` = window |
| `request-storm` | ≥ 30 network requests to the same address within 10 s. | `host/path`, no query | `count`, `limit`, `measuredMs` |
| `freeze` | The page was blocked for ≥ 5 s in one go (Chromium long task). | route | `measuredMs` |
| `slow-start` | ≥ 20 s from opening the app to the first screen. | `"startup"` | `measuredMs` |

Each issue + subject is sent at most once per session and once per day.

## Privacy: what is never sent

The person was told this option "never includes personal data". The app enforces it before
anything leaves the device:

- No location, coordinates, city or country, no prayer settings, qada records, tasbih names,
  notes or anything the person typed.
- No account, device, install or advertising id. `reportId` is new for every report.
- No IP-derived data from the app. (Your server sees the IP of the request: do not store it,
  or drop it after rate limiting.)
- No device model or manufacturer, no full user agent, no screen resolution (only phone / tablet / desktop).
  Hardware is coarse: RAM rounded to a common size, core count, architecture and the processor name, which
  millions of devices share.
- Program call payloads and results are never included, only method names and timings.
- Messages and stacks are cleaned: e-mail addresses → `[email]`, URL query strings and fragments
  removed, user folders (`C:\Users\name`, `/home/name`, `/Users/name`) → `[user]`,
  numbers with 3+ decimals (coordinates) → `[num]`, runs of 7+ digits → `[digits]`,
  IP addresses → `[ip]`, GUIDs → `[id]`.
- Time is rounded to the minute.

Suggested server rules: keep reports 90 days, store no request IP, reject bodies over 32 KB.

## How hard the app works at this (cost on the phone)

- Option off: nothing is installed. No listeners, no timers, no storage.
- Option on: counters are a few numbers per method, reset every 10 s, with no timers. The trail
  is 30 small entries, written to storage at most once every 5 s and when the app goes to the
  background. At most 5 reports wait to be sent (each ≤ 24 KB, so ≤ 120 KB in total).
  At most 5 reports per session and 20 per day.
- Native crash files: at most 3 are kept (each ≤ 32 KB), and they are removed once the page picks
  them up, whether or not they are sent.
- A failure anywhere in reporting is swallowed. Reporting never reports its own errors.

## Example server checks

```
POST /crashes
  body.schema == 1
  body.kind == "crash" and body.crash.source in ("web","native")
  len(raw body) <= 32768
  dedupe on body.reportId
  group on (body.kind, body.fingerprint, body.app.web)
```
