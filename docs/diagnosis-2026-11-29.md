# Runtime Diagnosis — 2026-11-29

Branch: `diagnose/app-health-2026-11-29` (from `main`, with the uncommitted working tree carried over).

Scope: how the app *runs* — boot sequence, backend selection, RPC, state/revision handling, refresh loops — on Web (React + .NET WASM Core), Android and Windows (MAUI WebView host). iOS was only read, not run.

---

## TL;DR — the root causes

1. **There are two backends, not one.** Web runs `WithinPrayer.Core/Services/WebCoreRpcDispatcher.cs` (1,275 lines) via WASM. Android/Windows run `WithinPrayer/Services/WebAppRpcHandler.cs` (2,640 lines) + `TodayWebRpcHandler` + `TodayApplicationService` etc. Same method names, different code, different behavior. `docs/ARCHITECTURE.md` says "Core is the source of truth"; at runtime it is not. **This is the main cause of "not consistent".**
2. **The client and server use two unrelated revision counters, and the client mixes them.** That drops real server updates and makes "not modified" responses wrong. **Second cause of "not consistent"** and a cause of stale screens.
3. **Time-based data is cached as if it only changed when something is saved**, so after each prayer time passes, the Today screen enters a **refresh loop that runs every second**. On native, each pass recalculates the month and reschedules every notification.
4. **Every call is slow by design:** web sends the *whole app state* through WASM and back on every call (then writes all of it to IndexedDB). Native sends each call through a one-at-a-time lock and the UI thread, and every call creates 3–5 extra trace messages back to native.
5. **Web shows nothing until the 15 MB .NET runtime has loaded**, after a version check that also has to finish first.

---

## 1. Two backends → web and native disagree

| | Web | Android / Windows |
|---|---|---|
| Entry | `WebRpcBridge.CallWithState` → `WebCoreExecutionEngine` → `WebCoreRpcDispatcher` | `MauiWebberPage` → `WebAppRpcHandler.HandleAsync` |
| Prayer times | `WebPrayerMonthFactory.BuildDay` (Batoulapps.Adhan, local) | `TodayApplicationService.RefreshAsync` → `PrayerDataService.GetMonthAsync` |
| `today.refresh` | returns a **new** snapshot | returns the **old** snapshot right away, then sends the new one later as an event from a `Task.Run` (`WebAppRpcHandler.cs:278`) |
| Bootstrap | rebuilt on every call | **cached for the life of the process** (`GetBootstrapTask`, `WebAppRpcHandler.cs:119`) |
| Tasbih/settings/qibla | Core methods | separate code in the host (`PatchTasbihAndSnapshot`, `SetSettingsFieldAsync`, …) |

Any fix or rule change has to be made twice, and nothing checks that both give the same answer. The widget files currently modified (`WidgetProfileService`, `WebCoreRpcDispatcher`, `WebAppRpcHandler`) show this happening right now.

**Fix direction:** make the native host call the same `WebCoreRpcDispatcher` (or a shared `ICoreBackend`) for all logic that doesn't depend on the platform. Keep only the platform-specific parts (permissions, GPS, sound, alarms, notifications) in the host. Add a test that runs every RPC against both and compares the results.

## 2. Revision / cache bugs in the client (`Pray.web/src/client`)

- **`installConfirmed` makes up its own revisions** (`clientStore.ts:33`): `revision = state.revisions.global + 1`, written to `domains[domain]`. This runs after **every** query and command (and twice per `useProjection` refresh, see below), so the client's numbers quickly get bigger than the server's.
- **Real server events are then thrown away** (`clientStore.ts:53`): `if (event.revision < currentDomainRevision) return false;`. Server revisions come from `AppRevisionCoordinator` and are small numbers that go up by one, so events like `projection.updated` get dropped.
  - Concrete case, Android/Windows: location changes → `today.refresh` → host returns the old snapshot (client bumps `today` to e.g. 57) → host later sends the new snapshot with revision e.g. 4 → **dropped**. Today keeps showing the old city or old times.
- **`ifRevision` sends the client's made-up number to the server** (`appClient.ts:44`), and the server compares it with its own (`WebCoreRpcDispatcher.cs:51`, `WebAppRpcHandler.cs:128`). When the two happen to be equal you get `notModified` for data that **did** change. When they don't, the cache never helps. Either way the result is wrong.
- **`notModified` only looks at the domain and ignores the payload.** `settings.getSnapshot {section}` and `calendar.getSnapshot {month}` can get "not modified" for a different section or month.
- **`useProjection` holds on to an old local copy** (`hooks/useProjection.ts:11`): `data = localData ?? confirmed`. After `setData` is called once, later store updates (events, other screens, bootstrap) are **ignored** on that screen. Its key also ignores `payload`. It also calls `installConfirmed` again after `executeQuery` already did, which causes two revision bumps and two store notifications.
- **Native bootstrap never resets** (`WebAppRpcHandler.cs:121`): `_bootstrapTask ??= …`. When the WebView reloads (remote web update, Android recreating the activity while the process lives on), it gets the bootstrap from process start: old language, old date, old Today. If the first bootstrap **failed**, "Retry" (`retryBootstrapAppState`) gets the same failed task back until the app is killed.

**Fix direction:** the server owns revisions, and the client only stores the numbers it receives in responses and events. Do not increase revisions on the client. Include the payload in the `notModified` key, or turn that cache off for queries that take parameters. Remove `localData` from `useProjection`. Reset `_bootstrapTask` on WebView reload and when it fails.

## 3. Time-based data + revision caching → refresh storm

`routes/index.tsx:62`:
```ts
if (nextPrayerAt - now.getTime() <= 0) void refresh();
```
This runs **every second** (`setNow` interval). `refresh` = `today.refresh` command (`todayClient.ts:31`); commands are not deduplicated.

- Native: `today.refresh` returns the **old** snapshot (whose next prayer is already in the past), and the corrected event is dropped (§2). So the check stays true and fires **once per second, indefinitely**. Each call goes through `RefreshAndCacheAsync(force: true)` → `GetMonthAsync` → `ScheduleNotificationsAsync` (reschedules every notification for the month), and starts another `Task.Run` that does it again.
- Server revisions only change when something is saved, but Today/Calendar/Qibla/Alarm data changes over time (date, countdown, next prayer). Revision-based "not modified" is the wrong model for these.

**Fix direction:** set one timer for the next boundary (next prayer time or midnight) instead of checking every second, and ignore the trigger while a refresh is already running. Never send `ifRevision` for time-based data. Add day rollover to the server-side snapshot key.

## 4. Per-call cost

### Web (WASM)
- `executeWasmCore(stateJson, …)` (`wasmCoreClient.ts:31`): **the whole state is serialized, sent to WASM, read back in, the dispatcher rebuilt, the whole state serialized again** (`WebCoreExecutionEngine.Execute`), on **every** call, reads included.
- After any command, the whole state is written to IndexedDB, and **a new IDB connection is opened and closed for every read and write** (`browserAppBackend.ts:184`).
- `WebRpcBridge` serializes the response with **reflection** (`JsonSerializerIsReflectionEnabledByDefault=true`, anonymous types). That is slow on WASM, even though Core has a source-generated `CoreJsonContext`.
- Qibla on web: compass heading → `qibla.updateHeading` command up to 10×/s (`qibla.tsx`). Each one does the full state round-trip **plus an IndexedDB write**.
- Multiple tabs: each tab keeps its own `volatileState` and never reads IndexedDB again, so tab B overwrites tab A's changes (lost updates). It also re-queries with its own stale state after a BroadcastChannel invalidation.

### Native (Android / Windows)
- Every response goes through `ResolveAsync` (`MauiWebberPage.cs:989`): **one global `_scriptGate`**, then a jump to the **UI thread**, then on Android `EvaluateJavaScriptAsync("window.mauiWebber.__resolve(…json…)")`. All responses queue one at a time behind each other and behind UI work.
- **Trace amplification:** for each real RPC, `logBridge` runs `console.info` twice (the console wrapper in the phone bootstrap sends each one to native as a `mauiWebber.trace`), plus `mauiTrace("bridge.success")`, plus `traceBridgeResolve`. That is **3–5 extra bridge messages per call**, all written to the event log, in release builds too.
- Native Qibla polls `qibla.getSnapshot` **every 250 ms** as a *command* (`qibla.tsx:79`). That is 4 RPCs/s plus about 16 trace messages/s, each one hitting the client store 3 times (`setRequest` pending → success, `installConfirmed`).
- Blocking sync-over-async: `AdjustQiblaManualHeading` (`WebAppRpcHandler.cs:636`), `AdhanPlaybackService.cs:827`, `LocalizationFileSync.cs:134` (startup), `AlarmReminderCatalogService.cs:71`, and `TasbihWidgetProvider.cs:91/122` (Android broadcast receiver on the main thread, which risks an ANR).
- `AppLogger` writes to **the user's Desktop** on Windows (`AppLogger.cs:23`) and flushes every 100 ms, always on.

## 5. Startup

### Web
`loader.ts` → `await initializeRemoteWebUpdate()` (network fetch of `version.web.json`) → `import("./main")` → `await preloadBrowserBackend()` (downloads and starts .NET: `dotnet.native.wasm` 2.9 MB, CoreLib 1.6 MB, ICU 0.5–1.1 MB, System.Text.Json, Core …, then IndexedDB migration, then `app.bootstrap` through WASM) → **only then** `createRoot().render()`.
- Nothing can be drawn until all of that finishes. On a cold cache or slow network that is many seconds of boot screen.
- The version check and the main bundle are loaded one after the other instead of at the same time.
- `chunk-main.js` is 685 KB in one chunk (`autoCodeSplitting: false`), and every Inter/Amiri subset is bundled.

### Native
`App` ctor runs `LocalizationBootstrapper.EnsureInitialized` (blocking file read) and `AdhanPlaybackService.Initialize()` on the UI thread. `OnStart` then starts notification scheduling, widget refresh, alarm UI processing and the widget companion, all **at the same time as** the WebView booting. After navigation, `WaitForReactRootAsync` checks the DOM up to 12 × 250 ms.

## 6. Build/dev setup that causes inconsistency

- **`npm run dev` loads an old Core.** The Vite dev server serves `Pray.web/wasm/` (`WithinPrayer.Core.4bebxws2yf.wasm`, Jul 9, 126 KB). The production build uses `WithinPrayer.WebBridge/bin/Release/.../publish` (`9cd6m32ypp`, Aug 28, 950 KB). Neither matches the current Core source (modified today). So dev web ≠ prod web ≠ native.
- Old hashed files pile up in `wasm/_framework` (546 files, several generations).
- Two React apps: root `src/` (5,244 lines, older Lovable copy) and `Pray.web/src/` (the real one). `lovable.toml` points at `Pray.web/src`, so root `src/` is dead and misleading.
- `Pray.web/dist/downloads` is **1.7 GB** of APK/EXE inside the web output folder.
- The phone build replaces the bundle with its own inlined `phoneBridgeBootstrap`, and `MauiWebberPage` adds a second bridge script (`MauiWebberPage.cs:765+`). Two bridge copies have to stay in sync.

---

## Priority fix list

| # | Fix | Effect |
|---|---|---|
| 1 | Server-owned revisions only; drop client `+1`; key `notModified` by payload; remove `useProjection.localData` | Stale/inconsistent screens |
| 2 | Today: one timer for the next boundary + skip while a refresh runs; no `ifRevision` on time-based data | Removes the 1 Hz refresh/reschedule loop |
| 3 | Reset native `_bootstrapTask` on reload and on failure | Stale data after WebView reload; broken Retry |
| 4 | Turn off bridge tracing (`console` wrapper, `mauiTrace`, `traceBridgeResolve`) unless a debug flag is set | ~4× fewer native bridge messages |
| 5 | Qibla: push heading from native (event) instead of 250 ms polling; on web keep heading in UI state, don't persist | CPU/battery, less lag |
| 6 | Web: render the shell first, load WASM in parallel; load the version check and main bundle together | Faster first paint |
| 7 | WASM: keep a long-lived dispatcher in memory, persist with debounce; reuse one IDB connection; source-generated JSON for the envelope | Per-call latency |
| 8 | One backend: route native logic through Core's dispatcher; parity test | Consistency for good |
| 9 | Dev wasm: build/copy current WebBridge publish into `Pray.web/wasm` on `dev`; clean old hashes | Dev = prod |
| 10 | Remove sync-over-async on UI/receiver threads; move logs off Desktop; turn off verbose logging in Release | Avoids ANRs and stutter |

## Not verified

- Nothing was run on device or emulator; findings come from reading the code.
- Tests and typecheck were not run.
- iOS (`native-widgets/ios`) was not reviewed.
