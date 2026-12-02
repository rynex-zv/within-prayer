# Linkin History

> Historical verification log. For current instructions and architecture, read `../README.md` and `current-architecture.md`. Phase 8 was reverified on 2026-07-12 with fresh-origin onboarding, Today, Calendar, Qibla, About, authoritative settings mutation, and zero browser console warnings/errors. Live loaded `index-C8OgqFz1.js`; Windows loaded embedded version 207 (`index-DhAOFjqM.js`), selected MAUI, rendered Today, and produced a zero-byte exception log. Older page-level details remain historical.

Do not delete this file. Update it while checking each page.

Overview status values: `BROKEN`, `PARTIAL`, `WORKING`, `NOT VERIFIED`.
Per-check status values: `WORKING GOOD`, `BROKEN`, `STATUS SAVED BROKEN`, `VALUE NOT CHANGING`, `NOT-CHECKED`.

## Overview

| Page | Route | Status | Current blocker | Evidence |
|---|---|---|---|---|
| Today | `/` | WORKING | None. | Windows WebView console rendered Arabic labels and Arabic date text: `السبت, 04 يوليو 2026`, `19 محرم 1448`; console errors `0`. |
| Calendar | `/calendar` | WORKING | None for rendering/language. | Windows WebView console rendered Arabic month/day/prayer labels and Hijri month `محرم`; console errors `0`. |
| Qibla | `/qibla` | WORKING | None. | Windows WebView console rendered `جنوب شرق`, localized mode/filter/cardinal labels, selectors present, console errors `0`. |
| Tasbih | `/tasbih` | WORKING | None. | Windows WebView console rendered localized `المجموعات`; increment/reset RPC checked with console errors `0`. |
| Settings index | `/settings` | WORKING | None. | Rows render as buttons with localized labels, no anchor hover file URL/status text. |
| Settings locations | `/settings/locations` | WORKING | None. | Snapshot values render, labels localized, selectors `locations:*` present, console errors `0`. |
| Settings theme | `/settings/theme` | WORKING | None. | Labels `النظام/فاتح/داكن`, `لون التمييز`, `الجسر جاهز` render from backend labels; console errors `0`. |
| Settings adhan | `/settings/adhan` | WORKING | None. | Full adhan settings render from backend snapshot, including `الإمساك`; selectors `adhan:*`; console errors `0`. |
| Settings notifications | `/settings/notifications` | WORKING | None. | Full notification settings render from backend snapshot; selectors `notifications:*`; console errors `0`. |
| Settings permissions | `/settings/permissions` | WORKING | OS permission dialogs not opened in console pass. | Permission titles/descriptions/status/action render localized from backend snapshot; console errors `0`. |
| Settings alarm reminders | `/settings/alarms` | WORKING | None. | Built-in and user reminders render from backend snapshot; localized built-in reminder text; console errors `0`. |
| Settings tasbih | `/settings/tasbih` | WORKING | None. | Presets/items/repeat modes render from backend tasbih snapshot; selectors `settings-tasbih:*`; console errors `0`. |
| Settings about | `/settings/about` | WORKING | Native external actions are stubbed by `settings.invoke` on Windows console pass. | About text/buttons localized; `settings.invoke` actions returned without console errors. |
| Onboarding | `/onboarding` | WORKING | Completion flow not executed to avoid changing onboarding state. | Steps/language/options/back/next localized from backend labels; next button advanced to permissions step; console errors `0`. |

## Stateful Frontend Verification

| Area | Status | Evidence |
|---|---|---|
| Store bootstrap | WORKING | React starts from bundled English labels and memory-only defaults, then atomically installs `app.bootstrap`; durable domain state is not loaded from React localStorage. |
| Language proxy | WORKING | `languageProxy` is created once and reads through a mutable `languageTarget`; `setLanguageObject` repoints the target without recreating the proxy. |
| Field sync contract | WORKING | Frontend sends the intent-named `settings.update` command and installs its authoritative result; the retired field multiplexer is absent. |
| Backend RPCs | WORKING | Native and browser contracts expose `settings.update` plus intent-named permission/location/adhan/notification/alarm/external/tasbih commands. |
| Windows launch | WORKING | Windows app launched after build; WebView navigated successfully and logs show no frontend `window.error`/`unhandledrejection`. |
| Known native data issue | PARTIAL | Native log still reports missing/invalid location in `HomeViewModel.RefreshAsync`; this is backend/location state, not a frontend blank-screen crash. |

## Today `/`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | `window.prayerCompanion.navigate("/")` | Today renders without blank screen. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend snapshot + labels | No frontend-filled text; Arabic dates and Hijri month localized by backend. | WORKING GOOD | Text includes `السبت, 04 يوليو 2026` and `19 محرم 1448`. |
| Buttons | Bottom tabs | Navigation is not stuck and no anchor status URL. | WORKING GOOD | Bottom tab selectors render as buttons. |
| Inputs | n/a | n/a | WORKING GOOD | No inputs on page. |
| Status saved | n/a | n/a | WORKING GOOD | No settings state on page. |

## Calendar `/calendar`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | `window.prayerCompanion.navigate("/calendar")` | Calendar renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend month/day rows | Gregorian and Hijri date strings localized by backend. | WORKING GOOD | Text includes `يوليو 2026`, `01 يوليو`, `16 محرم 1448`. |
| Buttons | Previous/next/today | Buttons are present and invoke calendar RPC. | WORKING GOOD | Calendar RPC calls returned without console errors. |
| Inputs | n/a | n/a | WORKING GOOD | No inputs on page. |
| Status saved | Calendar month state | Month state is backend-owned. | WORKING GOOD | Month snapshot reloads without pending callbacks. |

## Qibla `/qibla`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | `window.prayerCompanion.navigate("/qibla")` | Qibla renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | `data.labels`, backend direction label | No raw `South-East` or fixed `N/E/S/W`. | WORKING GOOD | Text includes `جنوب شرق`, `شمال`, `شـرق`, `جنوب`, `غرب`. |
| Buttons | Heading/display/filter controls | UI controls render from backend options. | WORKING GOOD | `تلقائي/يدوي`, `بوصلة/خريطة`, `بدون/ليلي/عالي التباين` present. |
| Inputs | Manual compass movement | Frontend drag remains local; backend only receives commit. | WORKING GOOD | Compass uses pointer drag state locally and `qibla.commitManualHeading` on drag end. |
| Status saved | Qibla mode/filter | Backend snapshot owns selected modes. | WORKING GOOD | Route reload returns selected modes without pending callbacks. |

## Tasbih `/tasbih`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | `window.prayerCompanion.navigate("/tasbih")` | Tasbih renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend labels | No raw `Presets`. | WORKING GOOD | Text includes `المجموعات`. |
| Buttons | Increment/reset | Counter RPC works. | WORKING GOOD | `tasbih.increment` and `tasbih.reset` invoked with console errors `0`. |
| Inputs | Preset select | Preset list renders. | WORKING GOOD | Preset names/items render from backend snapshot. |
| Status saved | Counter/preset state | Backend owns counter/preset state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Index `/settings`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | `window.prayerCompanion.navigate("/settings")` | Settings index renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | `settings:row:*` | Rows show localized backend labels. | WORKING GOOD | Text includes `المواقع`, `المظهر`, `تخصيصات الأذان`. |
| Buttons | `settings:row:*` | Rows navigate without WebView URL hover/status. | WORKING GOOD | Rows are `<button>` elements, not anchors. |
| Inputs | n/a | n/a | WORKING GOOD | No inputs on settings index. |
| Status saved | n/a | n/a | WORKING GOOD | No state to save. |

## Settings Locations `/settings/locations`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Location settings render with backend values. | WORKING GOOD | Selectors `locations:*` present; console errors `0`. |
| Language | Backend labels | No frontend-filled labels. | WORKING GOOD | Text includes `استخدام GPS`, `هولندا`, `أمستردام`. |
| Buttons | GPS toggle, refresh GPS, country/city buttons | Controls render and are selectable. | WORKING GOOD | Buttons expose checked state/selectors. |
| Inputs | Latitude/longitude editables | Values are visible and editable. | WORKING GOOD | Selectors `locations:latitude`, `locations:longitude` expose values. |
| Status saved | `settings.patch.locations` | Backend owns saved state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Theme `/settings/theme`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Theme settings render. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend labels | No raw `AccentColor`, `BridgeReady`, `System`, `Light`, `Dark`. | WORKING GOOD | Text includes `لون التمييز`, `الجسر جاهز`, `النظام`, `فاتح`, `داكن`. |
| Buttons | Theme/accent/text size controls | Controls render. | WORKING GOOD | Theme segments and text size buttons visible. |
| Inputs | Language picker | Language choices come from backend. | WORKING GOOD | Picker lists backend `languages`. |
| Status saved | `settings.patch.theme` | Backend owns theme/language state. | WORKING GOOD | Language changed to Arabic and shell labels refreshed. |

## Settings Adhan `/settings/adhan`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Full adhan settings render. | WORKING GOOD | Selectors `adhan:*`; console errors `0`. |
| Language | Backend labels/options | No raw `prayer_Imsak`. | WORKING GOOD | Text includes `الإمساك`, `رابطة العالم الإسلامي`, `قاعدة خطوط العرض العالية`. |
| Buttons | Sound/method/madhhab/high latitude/clock format | Option buttons expose checked state. | WORKING GOOD | Selectors include `adhan:method:*`, `adhan:madhhab:*`, `adhan:clock-format:*`. |
| Inputs | Volume/angles/offsets/fasting | Values render and are editable. | WORKING GOOD | Selectors include `adhan:volume`, `adhan:fajr-angle`, `adhan:offset:imsak`. |
| Status saved | `settings.patch.adhan` | Backend owns saved state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Notifications `/settings/notifications`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Full notification settings render. | WORKING GOOD | Selectors `notifications:*`; console errors `0`. |
| Language | Backend labels/options | No frontend-filled labels. | WORKING GOOD | Text includes `تفعيل الأذان`, `قوة الاهتزاز`, `نمط الاهتزاز`. |
| Buttons | Toggles/type/vibration/test buttons | Controls render and expose checked state. | WORKING GOOD | Selectors include `notifications:enable-adhan`, `notifications:vibration-strength:*`. |
| Inputs | Minutes before | Value visible/editable. | WORKING GOOD | Selector `notifications:minutes-before` exposes value. |
| Status saved | `settings.patch.notifications` | Backend owns saved state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Permissions `/settings/permissions`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Permissions render. | WORKING GOOD | Selectors `permissions:*`; console errors `0`. |
| Language | Backend permission snapshot | No raw enum names. | WORKING GOOD | Text includes localized permission title/description/status/fallback. |
| Buttons | Request/open settings | Buttons render. | WORKING GOOD | Selector `permissions:request:Location` present. |
| Inputs | n/a | n/a | WORKING GOOD | No inputs expected. |
| Status saved | Permission snapshot | Backend owns permission state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Alarm Reminders `/settings/alarms`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Alarm reminders render. | WORKING GOOD | Selectors `alarms:*`; console errors `0`. |
| Language | Backend labels/reminder text | Built-in reminder text localized by backend. | WORKING GOOD | Text includes `توضأ قبل الصلاة`, `اتجه نحو القبلة`. |
| Buttons | Built-in/user toggles/add | Controls render and expose checked state. | WORKING GOOD | Selectors include `alarms:built-in:wudu`, `alarms:add-reminder`. |
| Inputs | User reminder text | Value visible/editable. | WORKING GOOD | Selector `alarms:reminder-text:*` exposes value. |
| Status saved | `settings.patch.alarmReminders` | Backend owns saved state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings Tasbih `/settings/tasbih`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Tasbih settings render. | WORKING GOOD | Selectors `settings-tasbih:*`; console errors `0`. |
| Language | Backend labels/repeat options | No raw repeat keys. | WORKING GOOD | Text includes `وضع التكرار`, `تكرار من الحالية`, `بدون تكرار`. |
| Buttons | Repeat/remove/add controls | Controls render and expose checked state. | WORKING GOOD | Selectors include `settings-tasbih:repeat:*`, `settings-tasbih:add-item:*`. |
| Inputs | Preset/item text/count | Values visible/editable. | WORKING GOOD | Selectors include `settings-tasbih:item-text:*`, `settings-tasbih:item-count:*`. |
| Status saved | `settings.invoke` tasbih actions | Backend owns saved state. | WORKING GOOD | Snapshot reloads without pending callbacks. |

## Settings About `/settings/about`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | About renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend labels | Text/buttons localized. | WORKING GOOD | Text includes Arabic tagline/privacy/contact labels. |
| Buttons | Email/call/website/report | Invoke actions return. | WORKING GOOD | `settings.invoke` actions returned without console errors. |
| Inputs | n/a | n/a | WORKING GOOD | No inputs expected. |
| Status saved | n/a | n/a | WORKING GOOD | No state to save. |

## Onboarding `/onboarding`

| Check | Selector/API | Expected | Status | Evidence |
|---|---|---|---|---|
| Page opens | Route helper | Onboarding renders. | WORKING GOOD | Body text rendered; console errors `0`. |
| Language | Backend labels/languages/steps | No frontend-filled language list or button labels. | WORKING GOOD | Text includes `الخطوة 1 من 3`, `رجوع`, `التالي`. |
| Buttons | Back/next | Step navigation works. | WORKING GOOD | Console click advanced to permissions step. |
| Inputs | Language picker | Values come from backend `languages`. | WORKING GOOD | Picker lists backend languages. |
| Status saved | `onboarding.complete` | Completion not forced during check. | NOT-CHECKED | Avoided changing onboarding completion state. |

## 2026-12-01 — Optional geo catalogue and credits

- Preserved the original six canonical places, native remembered places, current saved location, GPS and coordinate-entry flow. Added a 57,748-byte embedded starter (252 source countries, 997 major places).
- PASS: 506 Core tests; TypeScript check; client architecture check; catalogue failure/size/identity/ETag/checksum/multi-chunk/resume/quota tests; runtime-defect and location-resume checks.
- PASS: fresh browser onboarding, automatic country-chunk load after selection, same-name villages by ID/region, alias search, selected ID/coordinates/timezone and country cache after reload with API 503, About → Credits, Arabic credits after reload.
- PASS: Windows automation executable rebuilt after syncing current phone assets; native geo HTTP returned real 503 while bundled choices remained usable; About → Credits worked. The unrelated native-download manifest was stubbed to avoid its existing CORS failure.
- PASS: web and phone builds, Windows build, Android build. Android/iOS physical-device runtime is NOT VERIFIED. No production deployment was performed.
- Live read-only check: pray.rynex.nl returned 200 and still served /assets/index-B-8veaLi.js. Geo health returned 200 with datasetVersion null; successful country-pack transfers use fixtures until activation.
- Current screenshots/results: artifacts/geo-verification/browser and artifacts/geo-verification/windows. Existing older evidence above remains historical.
- Browser loaded web version 624: http://127.0.0.1:4381/assets/main-BXWdswvA.js SHA-256 a6d1a352d83af497aeb2895bb19882c178e1eba60995fde20b3349ca4fe462bc
- Windows loaded web version 625: https://app.prayadfree.local/assets/chunk-main.js SHA-256 f7a1418817bf054b0fbeff6d2cc53b1f32301e95823079cbc47797c9a79bd7e7

## 2026-12-01 — Remove location-picker explanatory copy

- Removed the permanent starter/offline coverage paragraphs, API availability paragraph and refresh-places button from the shared picker (Settings and onboarding). Idle state now shows only country, search, city and coordinate fields.
- Kept short loading/search/no-result messages only while relevant; updated all five languages. No catalogue or saved-location behaviour changed.
- TypeScript check and web/phone builds passed. Browser screenshots confirm the paragraphs/button are absent. All UI functional checks completed (selection, chunks, aliases, outage reload, credits, Arabic reload); the strict console gate failed on existing settings.getSnapshot budget diagnostics of 310.6 and 390.0 ms against its 300 ms limit. No performance threshold was relaxed.

## 2026-12-01 — Explicit prayer-country registry and source review

- Added an embedded registry for all 252 bundled country/territory codes. MethodResolver now uses it, preserving the 23 inherited mappings without marking them verified. The other 229 entries require explicit configuration; no worldwide/neighbouring-country default was added.
- Syria's Ministry announcement names MWL, but official Aleppo reference dates differ from the unadjusted library by up to three minutes at the GeoNames city centre. Syria remains inactive for Auto; exact national/annual equivalence has NOT been verified. Primary sources and sample numbers are linked in docs/prayer-country-methods.ar.md and the country registry/test fixture.
- Corrected JAKIM Fajr from 20 to 18 degrees in both shared engine and display preset, based on the Malaysian national 2019 decision documented by the official Mufti source. This is a parameter correction, not certification of every Malaysian timetable.
- PASS: 513 Core tests, typecheck, architecture check, web/phone/Windows builds. Dedicated browser and isolated Windows runtime checks passed: short Arabic method-required message (no raw argument exception), reachable method selector, explicit method persistence and calculations after reload.
- No production deployment. Official timetable validation for the remaining countries is incomplete; multiple-authority preference has been requested from the user. No new UI explanatory paragraphs were added.


## 2026-12-01 — Complete automatic country conventions

- Supersedes the previous pending-country behavior: all 252 bundled country/territory codes now have enabled explicit automatic methods. 26 country-specific selections and 226 explicit worldwide MWL selections. Unknown country codes still reject; no neighbouring-country inference or runtime API dependency.
- Added source scope and retained honest timetable-validation status in country-methods.json and the complete Arabic country/source table. National adoption and global-reference selection are distinct. Syria's ministry-named MWL convention now calculates; the known Aleppo differences remain documented and tested rather than hidden by invented national offsets.
- Added FCNA Canada 13/13 as a separate method, preserving explicit ISNA 15/15. Added Singapore and Tehran mappings. Updated derived calculation version to invalidate old prayer caches. Legacy Aladhan adapter sends Canada as custom 13/0/13 rather than a colliding remote method ID.
- PASS: 517 Core tests, including 997 bundled places across four seasons (explicit polar unavailability permitted), all-country resolution, Canadian numerical parameters, and offline Today rendering. A first concurrent run exceeded the existing widget preview performance ceiling; isolated and final full runs passed without changing the ceiling.
- PASS: TypeScript, client architecture, web/phone builds and Windows build. Fresh browser and Windows runtime checks: Syria Auto after reload, AU/BR/ZA/SG/IR/CA Auto, manual override persistence. Page errors: zero. Native console diagnostics: zero. Browser diagnostics include intentional geo-503 and existing RPC timing-budget overruns (316–337 ms); do not report the browser console as clean.
- Browser script: index-Bp_NM1L1.js SHA-256 f8168785eef0a07e9f54db98cb5e5b0277d19ec5de40b6bb50b9e29d7b22f22e. Synced native web version 634, chunk-main.js SHA-256 09a220f6a0f01b34ecefb645d04218468d717fac8fb49ca48bbb6e4405c52c56.
- Evidence: artifacts/prayer-country-audit/{browser,windows}, tests-global.log and build-global-*.log. Native screenshot visually inspected: Today renders Damascus Auto → MWL, with timings and no blocking method error.
- Functional coverage is not official timetable certification. Known city differences and polar limits remain; no assertion of universal religious agreement or minute-perfect national calendars. No production deployment or physical-phone runtime verification performed.

- Live verification: https://pray.rynex.nl/ returned 200 and already served index-Bp_NM1L1.js. Fresh isolated browser context on the live origin passed the same Auto/reload/country/manual-selection checks; no explicit deployment command was run. Evidence: artifacts/prayer-country-audit/live/results.json and runtime-global-production.log.

- PASS: final Android Debug build completed with 0 errors and 4 pre-existing MauiWebber API-level warnings (7m58s, all configured architectures). Physical Android/iOS execution remains unverified.


## 2026-12-01 — Full release 0.0.2.636 and independent update prompt

- Fixed Today hiding its update control on prayer errors. The new loader-owned DOM dialog survives route errors, a destroyed React root and Core bootstrap failure. It provides retry feedback and keyboard focus handling.
- Restored full/subversion behavior: release.web.json persists cacheEpoch=2. Same-epoch subversions finish downloading before showing an optional independent prompt. A higher full epoch finishes downloading, automatically activates and reloads clients. Minimum supported version defaults to the full epoch floor 0.0.2.0. Cache cleanup happens after successful boot; authoritative user settings remain.
- Native SDK now consumes background update results: independent native prompt for subversions and automatic reload for full releases. HTTPS default and download timeout corrected. These native-host changes require a newly built native binary; web-shell updates do not replace the installed native Core.
- PASS: 521 Core/SDK tests, including production updater full/sub classification, legacy missing-epoch upgrade and corrupt-bundle rejection. TypeScript and architecture checks passed.
- PASS: actual service-worker subversion/full-release upgrade checks. The prompt remained usable above a failed page after removing the React root; full release activated automatically. Both retained the saved GeoNames ID and exact coordinates across reload.
- PASS: web and phone builds, fresh Windows build and runtime country regression; Android Compile target with zero errors. No new APK/ZIP installer publication or physical-phone runtime claim.
- PUBLISHED AND VERIFIED: https://pray.rynex.nl/ serves 0.0.2.636, epoch 2, minimum 0.0.2.0. Its remote manifest matches the local release and all 107 remote asset SHA-256 hashes match. Installer downloads remain independent of full web versions.
- Evidence: artifacts/update-release-2026-12-01/{test-update.log,update-over-failed-page.png,tests.log,live-metadata.json,live-integrity.json,build-*.log,runtime-windows.log}.
- Loaded web scripts: /assets/index-BVvk7lo-.js. Native embedded version: 0.0.2.636. Native chunk SHA-256 e6f8e612eb12d9ec83c5088a1954c973a93cb59322dee4c348d597d56b907e6b.

- 2026-12-01 follow-up: forced every geo API request to 503 and asserted that the failure was actually exercised. Both real service-worker update tests passed: independent subversion prompt above a failed page, and automatic full-epoch upgrade; saved location ID/coordinates survived. Evidence: artifacts/update-release-2026-12-01/test-update-geo503.log. No application or release-version change was needed.


## 2026-12-01 — Geo startup isolation and unobtrusive subversion updates (0.0.3.641)

- Removed geo.initialize from application bootstrap. Optional countries/starter refresh now starts only when PlacePicker mounts in Settings or manual-location onboarding. Startup, ordinary refresh, resume and update do not initialize the catalogue.
- Removed the update popup entirely, including the native-host optional-update alert. Optional updates are applied from Settings → About. Added a 14px red RefreshCw badge on the Settings tab icon and About row only while an update is ready/applying; badges clear after activation. Native host readiness is published as a transient snapshot/event so its Settings/About indicators use the same presentation.
- Preserved full-release automatic activation after complete download. The user corrected an earlier unsolicited full-epoch increment: epoch 3 was already public at 3.637; subsequent work changed only the subversion, ending at 0.0.3.641. Do not increment the full epoch unless explicitly requested.
- PASS: TypeScript and architecture checks; web/phone builds; Windows Debug build and runtime country regression; Android Compile target. Native optional-update event path compiled; no physical-phone acceptance claim.
- PASS: actual service-worker upgrade tests assert zero geo requests on cold startup and no additional requests on reload/update. They separately force geo 503, verify both Settings/About red badges, apply the subversion via About with zero popups, check badges clear and saved ID/coordinates survive. Full-epoch automatic upgrade remains passing.
- PASS: picker browser checks (sub638) including onboarding, all country chunks, aliases, duplicate IDs, outage/reload persistence and credits. The preceding concurrent sub637 run hit the pre-existing alerts.getUpcoming performance ceiling at 304.9ms; the final isolated sub638 run passed without changing the ceiling.
- PASS: live sub638 isolation check recorded zero geo requests on startup/reload, one request only after opening the picker, saved ID 2745912 and no page errors. The same isolation assertions also pass against the final sub641 bundle in the service-worker suite.
- PUBLISHED AND VERIFIED: https://pray.rynex.nl/ serves 0.0.3.641, full epoch unchanged at 3; manifest matches locally and all 107 remote asset hashes match. No native APK/ZIP installers were published.
- Evidence: artifacts/geo-startup-isolation/sub638/{live-runtime.json,test-picker.log}, sub641/{test-update.log,build-*.log,runtime-windows.log,live-integrity.json}, and artifacts/update-release-2026-12-01/{update-badges.png,update-in-about.png}. Badge screenshot visually inspected.
- Native embedded chunk-main.js SHA-256: 0fb1c3b74e6c3460a48f7dfc59ce0f392bf249e2e90a723f7691b323cfc47212.


## 2026-12-02 — Native Windows and Android release 0.0.507

- Published and downloaded both native installers through the public website; both remote SHA-256 hashes match the local release files. Both embed interface 0.0.3.642, with web epoch unchanged.
- Windows Release was launched and its prayer UI visually checked. Android versionCode increased to 9 and its verified certificate matches the previous direct-download APK. The retained Android Debug certificate is not a Play production signature; no phone was connected for installation acceptance.
- PASS: 521 Core/SDK tests, TypeScript, architecture checks, ZIP content checks and public APK/ZIP MIME types. Packaging excludes the browser profile and validates Windows native/web versions.
- Details, sizes, hashes, commands and limits: `agents/mds/native-release-2026-12-02.md`. Evidence: `artifacts/native-release-2026-12-01/`.

## 2026-12-01 — Clean update/recovery URLs, subversion 0.0.3.642

- Removed generation of pray-version and pray-restart address-bar parameters. Update application keeps commit/resume state in sessionStorage, replaces the URL with its clean route/query/hash, then explicitly reloads. Bounded runtime retries use sessionStorage and clean reloads without URL nonces.
- Clean legacy shared/bookmarked links synchronously in the HTML bootstrap before loading app code. Fixed the old successful-boot cleanup, which tested the return value of URLSearchParams.delete (undefined) and never called history.replaceState. Cleanup now also works when the main bundle fails to start.
- PASS: TypeScript, architecture, web/phone builds, freshly rebuilt Windows runtime country regression. No new Core calculation or storage schema changes.
- PASS: actual service-worker subversion activation through About, red badge clearing, full-epoch automatic update, saved location preservation, geo-503 isolation. Update reload preserves a legitimate query parameter and hash while adding no update markers.
- PASS: old-link cleanup with deliberate main-bundle failure and healthy startup/reload; contaminated WASM runtime recovery by document reload, with every navigation free of version/restart markers.
- PASS live: the user's exact old 3.638/restart URL cleans on a cold context and with an active current service worker. Existing-user flow ends at https://pray.rynex.nl/; a fresh user correctly proceeds to /onboarding. No page errors.
- PUBLISHED AND VERIFIED: subversion 0.0.3.642, full epoch unchanged at 3. Remote manifest matches locally and all 107 remote asset hashes match. No installer publication or physical-phone runtime claim.
- Evidence: artifacts/url-cleanup-sub642/{test-urls.log,live-runtime.json,live-integrity.json,build-*.log,runtime-windows.log}.
- Native embedded chunk-main.js SHA-256 0fb1c3b74e6c3460a48f7dfc59ce0f392bf249e2e90a723f7691b323cfc47212.

## 2026-12-02 — Publish desktop layouts + customizable Home (0.0.3.645)
- PUBLISHED AND VERIFIED: https://pray.rynex.nl/ serves 0.0.3.645 (subversion, epoch unchanged at 3). 188 of 192 dist files match the live SHA-256; the 4 differences are web.config files and the .build-complete marker, which IIS does not serve. Live cold context loads main-BwXxbvEQ.js and starts onboarding. Includes commits 72e9044, 548c18c, f767e21. No installer publication; no IIS configuration touched.
