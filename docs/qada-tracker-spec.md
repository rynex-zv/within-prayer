# Qada Tracker & Helper — صلوات القضاء

Status: draft spec · 2026-12-02 · branch `feature/qada-tracker`

## 1. Purpose and principles

A private, gentle helper for people making up missed obligatory prayers. It helps a person **estimate** what they owe, **plan** a pace that fits their life, and **record** what they pray. It is a religious utility, not a game and not a mufti.

Principles (every screen and every string must respect them):

1. **Helper, not controller.** The app suggests; the person decides. No value is locked, no rule is enforced, nothing is blocked.
2. **Estimates, not verdicts.** Every total is an approximation. Copy says so plainly: the intention is what counts and Allah knows best. People make mistakes, so do calculations.
3. **Free to do more or less.** A person can add a personal safety margin (احتياط), keep praying after reaching zero, or lower a total they think is too high — all equally easy, none treated as an error.
4. **Madhhab rules are presets, not law.** Presets fill in suggested values; each value is an independent toggle or field the person can change.
5. **No guilt mechanics.** No leaderboards, scores, punitive streaks, "you are behind" numbers, red alarm colours or shaming notifications. Missed plan days never pile up.
6. **Private by default.** Data stays on the device. Backups are files the person holds.
7. **Accident-free and saved automatically.** Every change persists immediately and can be undone (see §8 — final shape decided after v1).

## 2. Concepts

| Term | Meaning |
| --- | --- |
| **Bucket** | One per prayer: Fajr, Dhuhr, Asr, Maghrib, Isha, and optional Witr. Jumu'ah is not a bucket (a missed Jumu'ah is made up as Dhuhr). |
| **Owed** | Sum of all debt entries for a bucket. |
| **Prayed** | Sum of all paid entries for a bucket. |
| **Remaining** | `max(owed − prayed, 0)`. |
| **Extra** | `max(prayed − owed, 0)` — prayers beyond the estimate, shown kindly as "extra, to be safe" (احتياطاً). |
| **Segment** | A date range of life with a registration method (full or estimate). Segments never overlap. |
| **Entry** | One immutable ledger row (debt, paid, adjustment). Totals are always derived from entries. |
| **Plan** | The person's chosen pace. Produces a daily suggestion; never accumulates arrears. |

## 3. Registration — how missed prayers are added

All three methods can be combined. Results are previewed before being added, and every number in the preview is editable.

### 3.1 Period-based — حسب الفترة

Input: a start and end date (Gregorian or Hijri picker), **or** a duration in years / months / days.

Optional helpers (each skippable, each pre-filled by the preset, each editable):

- **Starting point helper** — date of birth + age of obligation (default 15 Hijri years; can be changed or replaced with an exact date). Only used to suggest a start date.
- **Days not owed** — for women: average days of menstruation per month and number/length of postpartum periods (نفاس). Shown as "days to subtract", never as a required step.
- **Travel days** — number of days travelling; affects only the guided session's suggested rak'at (2 instead of 4), not counts.
- **Include Witr** — toggle.

Calculation (Core): `days = span − subtracted days`, each enabled bucket owes `days`. Durations entered in years use the calendar the person chose (Hijri year ≈ 354 days, Gregorian ≈ 365); the preview shows which.

### 3.2 Estimated — الحساب التقريبي

For irregular periods. Input: a date range (or duration) and, **per prayer**, a frequency choice:

| Choice | Fraction missed |
| --- | --- |
| Always missed — دائماً | 100% |
| Usually — غالباً | 75% |
| Sometimes — أحياناً | 50% |
| Rarely — نادراً | 25% |
| Never — أبداً | 0% |
| Custom — مخصّص | any % |

`owed = ceil(days × fraction)`. The preview shows each bucket's number and lets the person nudge it.

### 3.3 Manual — إضافة يدوية

- Add N to any bucket (stepper and number field).
- **Import a balance** from a notebook or another app: "I owe X" per bucket, plus optionally "I have already made up Y".
- Single missed prayer from today (see §7.1).

### 3.4 Segments and overlap

Period and estimate registrations create a **segment** on a timeline. When a new segment overlaps an existing one, the app shows both and offers: trim the new one, replace the old one, or keep both anyway ("I know, add it"). Keeping both is allowed — principle 1 — but the person sees it first. Manual entries are not segments and never conflict.

Editing a segment later (e.g. "I actually started praying in 2016") regenerates only that segment's debt entries; paid entries are never touched.

### 3.5 Personal safety margin — احتياط

After any registration, and anytime from the dashboard: add a margin per bucket or globally, as a percentage (+5%, +10%, custom) or a fixed number. Stored as its own adjustment entry so it is visible and removable.

## 4. Settings — "Qada preferences"

One card, all optional, all editable. A preset chooser at the top fills suggestions:

| Field | Hanafi | Shafi'i | Maliki | Hanbali | Custom |
| --- | --- | --- | --- | --- | --- |
| Include Witr | on | off | off | off | person's choice |
| Age of obligation default | 15 H | 15 H | 15 H | 15 H | any |
| Note about disliked times | sunrise · zenith · sunset | off | soft note | soft note | toggle |
| Intention wording in guided session | "first/last [prayer] I owe" | same | same | same | editable / hidden |

Changing a preset never rewrites existing entries silently; it asks "apply to existing totals?" with a preview.

A one-line note lives at the top of the card: *These are suggestions to help you organise. Ask a scholar you trust if you need guidance.*

## 5. Dashboard — `/qada`

Top to bottom (phone); on wide screens the same cards flow into a full-window grid (no phone frame — see the Home widgets direction).

1. **Summary card** — remaining shown as **days of prayer** by default (`remaining days = max bucket remaining`), with a toggle to show prayer counts. In quiet mode: replaced by "prayed this week / total prayed".
2. **Today card** — today's plan suggestion and a 1-tap **+1** per bucket, plus **"Full day"** (all enabled buckets +1). Each tap shows an undo toast.
3. **Buckets** — one bar per prayer: prayed vs owed; extra shown as a soft extension beyond the bar.
4. **Pace & forecast** — "At your recent pace (last 30 days) you'd finish around …", shown as a range, hidden until 14 days of activity exist. Never shows a "behind" figure.
5. **Start session** button → guided session.
6. **History** link → ledger (§8).
7. **Edit / add** → registration screens.

First visit with no data shows a calm empty state with the three registration options, not a form.

## 6. Planner — خطة القضاء

The person picks one mode; the plan only produces **today's suggestion**:

| Mode | Daily suggestion |
| --- | --- |
| **With each fard** — مع كل فرض | 1 per enabled bucket (5–6/day) |
| **Daily number** | N per day, distributed across buckets |
| **Finish by date** (Gregorian or Hijri, e.g. "before Ramadan 1449") | `ceil(total remaining / days left)`, distributed |
| **No plan** | nothing suggested; just track |

Distribution option: **balanced** (proportional to remaining) or **largest first** (lean on the biggest bucket, usually Fajr).

Rules:

- Recomputed every day from current remaining; yesterday's shortfall is **never** carried forward.
- Days off: the person can mark rest days (e.g. weekends, Ramadan) — no suggestion those days.
- After remaining reaches zero, the plan says so gently and offers: stop, or keep going as extra.

## 7. Guided session — جلسة قضاء

A focused full-screen flow for praying several qada prayers in a row.

- Person picks: number of prayers, or "follow today's plan", or specific buckets.
- Each step shows prayer name, suggested rak'at (with 2 for travel-period prayers if travel days were set), optional intention wording, then **Done / Skip / End**.
- Optional soft note if the current time is in a disliked window per preferences (dismissible, never blocking).
- Completed steps are recorded as they happen (ending early keeps them).
- Ends with a short summary and a gentle line (ayah/hadith on mercy and repentance), no score.

### 7.1 Link to today's prayers (later)

There is no daily "prayed" check-in in the app today. If one is added, marking today's prayer as missed can offer "add to qada?" (opt-in, off by default).

## 8. Saving, undo and history

v1 behaviour (to be revisited after real use — the person asked to decide the final shape later):

- **Every change saves immediately.** No save button.
- **Undo toast** for ~5 s after every +1/−1, full day, session step, margin or edit.
- **Confirm only big changes**: editing a total directly, deleting a segment, applying a preset to existing data, import/restore.
- **History screen**: chronological ledger ("+1 Fajr · 20:14", "Segment 2010–2014 edited: Fajr 1460 → 1100"). Any entry can be reverted, which writes a compensating entry (history is never rewritten).
- Taps use the same optimistic pattern as tasbih: Core returns the "after one more tap" view so the UI updates in the same frame.

## 9. Additional features (later phases)

| Feature | Notes |
| --- | --- |
| **Qada widget** | Native home-screen widget + Home page widget: remaining (or prayed in quiet mode) and +1 / full-day buttons. Fits the customizable Home widgets work. |
| **Quiet mode** — الوضع الهادئ | Hides every remaining/owed number app-wide (dashboard, widget, notifications); shows only what was prayed. |
| **Heatmap** | Daily prayed counts over months; soft single-hue scale, empty days neutral (never red). |
| **Smart reminders** | At times the person picks, or "after [prayer] + N minutes". Copy: "Your plan today: 5 · whenever you're ready". Never mentions what was missed. |
| **Quick registration** | Multi-select buckets + count, applied at once. |
| **Backup & restore** | Export the full ledger + segments + preferences as a JSON file (optional passphrase encryption). Restore previews before replacing. |
| **Progress forecasting** | §5.4, refined with weekday patterns. |
| **Milestones** | Gentle markers: first full day, each 30 days, each year made up. No badges, no streaks. |

## 10. Data model (Core)

Qada math lives in `WithinPrayer.Core` (Core is the source of truth; React only presents). Follow the `TasbihService` pattern: a `QadaService` with `Execute(method, payload, language)`, persisted through the settings service, exposed via `WebCoreRpcDispatcher` and the generated contract.

```csharp
enum QadaPrayer { Fajr, Dhuhr, Asr, Maghrib, Isha, Witr }
enum QadaEntryKind { Debt, Paid, Adjustment }      // Adjustment covers margins, manual edits, reverts
enum QadaSource { Period, Estimate, Manual, Import, Margin, Session, QuickTap, Revert, TodayMissed }

record QadaEntry(
    string Id, QadaEntryKind Kind, QadaPrayer Prayer, int Count,   // Count may be negative for Adjustment
    QadaSource Source, string? SegmentId, string? RevertsEntryId,
    DateTimeOffset CreatedAt, string? Note);

record QadaSegment(
    string Id, DateOnly From, DateOnly To, QadaSegmentMethod Method,   // Full | Estimate
    Dictionary<QadaPrayer, double> MissedFraction,                     // 1.0 for Full
    int SubtractedDays, int TravelDays, string CalendarUsed);          // "gregorian" | "hijri"

record QadaPreferences(
    string Preset, bool IncludeWitr, int ObligationAgeHijri,
    bool DislikedTimesNote, bool ShowIntention, bool QuietMode, bool ShowAsDays);

record QadaPlan(
    QadaPlanMode Mode, int? DailyCount, DateOnly? FinishBy,
    QadaDistribution Distribution, DayOfWeek[] RestDays, DateOnly[] RestDates);
```

Snapshot projection `qada.snapshot` (derived, never stored): per-bucket owed/prayed/remaining/extra, remaining days, today's suggestion and prayed-today, forecast range (nullable), quiet-mode-aware labels, and `next` views for +1 per bucket and full day (optimistic UI).

### RPC methods (initial)

`qada.getSnapshot`, `qada.previewPeriod`, `qada.previewEstimate`, `qada.addSegment`, `qada.updateSegment`, `qada.removeSegment`, `qada.addManual`, `qada.importBalance`, `qada.setMargin`, `qada.pray` (bucket, count), `qada.prayFullDay`, `qada.undo` (entryId), `qada.revert` (entryId), `qada.getHistory` (paged), `qada.setPreferences`, `qada.setPlan`, `qada.export`, `qada.importBackup`.

Storage note: ledger rows grow over years (≈ thousands of entries). Quick taps within the same minute and bucket may be coalesced into one entry to keep it small; history displays them merged.

## 11. Copy (Arabic / English)

| Key | العربية | English |
| --- | --- | --- |
| Screen title | صلوات القضاء | Qada prayers |
| Estimate note | هذا تقدير لمساعدتك على التنظيم، والنية هي الأساس، والله أعلم. | This is an estimate to help you organise. Your intention is what counts, and Allah knows best. |
| Preferences note | هذه اقتراحات للتنظيم فقط، ويمكنك سؤال من تثق بعلمه. | These are suggestions to help you organise. Ask a scholar you trust if you need guidance. |
| Period | حسب الفترة | By period |
| Estimate | الحساب التقريبي | Estimate |
| Manual | إضافة يدوية | Add manually |
| Margin | إضافة احتياطية | Safety margin |
| Remaining (days) | متبقٍ تقريباً: {n} يوم صلاة | About {n} days of prayer left |
| Extra | {n} صلاة إضافية احتياطاً | {n} extra, to be safe |
| Today | خطة اليوم: {n} · متى ما تيسّر | Today's plan: {n} · whenever you're ready |
| Full day | يوم كامل | Full day |
| Undo | تراجع | Undo |
| Overlap | هذه الفترة تتداخل مع فترة سابقة. | This period overlaps one you added before. |
| Finished | أتممت ما قدّرته، تقبّل الله. يمكنك الاستمرار احتياطاً إن شئت. | You've completed your estimate — may Allah accept it. You can keep going to be safe if you wish. |
| Reminder | خطة اليوم جاهزة متى ما تيسّر لك | Your plan for today is ready whenever you are |
| Quiet mode | الوضع الهادئ | Quiet mode |

All UI must follow the existing checks: Latin numbers/dates inside Arabic text isolated (`<bdi>` / `dir="auto"`), no overflow at any width, one layout per page family.

## 12. Phases

**v1 — core tracking**
Preferences + presets, ledger and segments, period / estimate / manual / import registration with preview and overlap handling, safety margin, dashboard (summary, today +1 / full day, buckets), undo toast, history with revert, quiet mode, Arabic + English copy, Core tests for all math.

**v2 — guidance**
Planner, guided session (rak'at, intention, disliked-time note), Home page widget + native widget, smart reminders.

**v3 — insight & safety**
Heatmap, forecasting, milestones, backup & restore, today-missed link (if a daily check-in exists).

## 13. Acceptance for v1

- Period of 1 Gregorian year, Witr off → each of 5 buckets owes 365; with 7 days/month subtracted → 281.
- Estimate of 100 days, Fajr "usually" → Fajr owes 75; "never" → 0.
- Overlapping segment shows the three choices; "keep both" is allowed.
- Editing a segment changes owed only; prayed counts unchanged.
- +1 then undo leaves totals and history exactly as before; Revert from History instead adds a visible compensating entry.
- A date range reaching into the future stops at yesterday (only passed days can be missed).
- Prayed beyond owed shows "extra", never a negative or an error.
- Quiet mode hides every remaining/owed figure on every surface.
- Data survives app restart and update on Android, Windows and web; nothing is sent over the network.
- RTL/LTR isolation and no overflow at 320 px → full desktop width.

## 14. v1 as built (2026-12-02)

- Core: `QadaService` + `QadaSettings` (in `AppSettings.Qada`), wired into the browser (`WebCoreRpcDispatcher`) and native (`WebAppRpcHandler`) dispatchers and the generated contract. Tests: `WithinPrayer.Tests/Web/QadaTests.cs`.
- Web: `Pray.web/src/domains/qada/qadaClient.ts` and the `/qada` route, added as a navigation tab between Tasbih and Settings.
- Taps of one local day are merged into one ledger entry; undo subtracts exactly the tapped counts.
- Owed figures are withheld from the projection itself in quiet mode.
- Durations ("1 year", "3 months") have no dates: each one simply adds, so a second year or an extra month never counts as an overlap. Only date ranges can overlap; future days are clamped to yesterday.
- A total never goes below zero: lowering by more than is there lowers it to zero.
- Fast taps are queued and sent in order, never dropped; full-day presses batch into one call (`times`). Every one-shot button (save, confirm, revert, remove, undo) ignores repeat clicks while it runs. While the undo toast is up, further taps join it, so Undo takes back the whole burst. When the page is hidden or closed, waiting taps are sent at once.
- Bad input never saves anything and comes back as one short message in the person's language (`qadaError*` keys). Notes are capped at 200 characters and shown as plain text.
- Browser storage: every write is compare-and-swap; on a conflict (another tab) all unsaved operations are replayed on the latest state. Each tab keeps its own crash journal, applied on the next start only if that tab is gone.
- Not in v1 (as planned): planner, guided session, widgets, reminders, heatmap, forecast, backup.

## 14a. After v1 (2026-12-02, not yet committed)

- Android `versionCode`/`ApplicationVersion` raised to 11 (the phone had 10).
- **Planner** (`qada.setPlan`): none / one with each fard / N per day / finish by a date; balanced or largest-first; rest days (Sun=0 … Sat=6). Today's suggestion is worked out from what remained when the day began, so it stays fixed while you pray. Shows "done / planned" and ✓, never a shortfall.
- **Guided session** (`/qada/session`): from today's plan, a number of full days, or one prayer; in rounds; optional intention line; rak'at shown (Witr 3 only with the Hanafi preset). Done records once even on a double tap; Skip, End and "Undo last". Ends with a short summary and Az-Zumar 39:53.
- **Forecast**: after 14 days of history, a finish range (month to month) from the 14- and 30-day pace. Hidden in quiet mode, when nothing is left, with no recent pace, or beyond 100 years.
- **Heatmap**: the last 26 weeks of prayers made up per day. Shades only show what was done; empty days are neutral.
- **Backup & restore** (`qada.export`, `qada.previewBackup`, `qada.importBackup`): a strict versioned JSON file (`prayadfree.qada` v1), saved as a file or copied as text. Restore always previews first (backup vs now), replaces everything, and can be undone right after. Any damage gives one clear error and changes nothing. Reminders are an optional field, so older backups still restore.
- **Reminders** (`qada.setReminders`): up to 3, each at a fixed time or 0–240 minutes after a prayer. They use a soft, padded double-knock sound (`WithinPrayer/Resources/Raw/NotifySounds/qada_soft_knock.wav`, never the adhan or music), and work even with adhan off. Android plays it through its own channel `qada_reminder_knock_v1` (res/raw), iOS from the app bundle, Windows plays it itself next to a muted toast, and the browser fetches `sounds/qada_soft_knock.wav`. Core (`QadaService.ReminderAlerts`) skips rest days, skips today once the plan is done, and stops once everything is made up. The text never mentions counts. Native: `LocalNotificationScheduler` group 7; rescheduling follows `QadaService.ReminderScheduleKey`, which changes only when reminders, rest days, "today's plan is done" or "all made up" change (part of `AppSettingsFingerprint.PrayerSchedule`). Browser: `alerts.getUpcoming` includes them (`soundId adhan_silent`) and they fire only while the app is open. A fixed time follows the device clock on native and the location clock in the browser; these differ only for a manual city in another time zone.
- Save errors also show inside the Plan and Reminders cards, next to the button.
- Settings → Notifications has a "Test qada reminder" button (`notification.testQada`): the real reminder (channel, knock, wording) shown now.
- Native rescheduling has two gates (`AppSettingsFingerprint.PrayerSchedule` and `TodayApplicationService.ShouldScheduleNotifications`); both include `QadaService.ReminderScheduleKey`, otherwise reminder changes waited for the next app start.
- Home widget `qada` (1×1, 2×1): today's plan "done / planned" (✓ when done) or made up today; never what is owed. Tap opens the tracker; the wide size also links to a session. Not in any default layout.
- iOS: same Core and web UI as the other apps; the iOS target compiles, but it has not been run on an iPhone yet (needs a Mac). iOS keeps only the 64 soonest pending notifications, so qada reminders shorten how many days ahead prayer alerts are kept when the app isn't opened.
- **After each prayer** (`qada.setReminders` `eachPrayer`, `eachPrayerMinutes` 0–240, default 15): after each of the five prayers, a reminder for that prayer's own qada ("Qada · Fajr" after Fajr). Only prayers with something left; with a plan, today only the prayers in today's suggestion that aren't done yet (later days: all with something left). Separate from the three fixed reminders and in backups (optional fields). The notification's returning data names the prayer (`qada.reminder:fajr`), and it carries a **"Prayed it"** button that records one qada of that prayer through `qada.pray` (so it is in history and can be reverted): Android/iOS through a Plugin.LocalNotification category (`NotificationCategoryType.Reminder`, handler `QadaReminderActions`, subscribed in `MauiProgram` so it works when Android starts the process only for the button), Windows through a toast button handled in `Platforms/Windows/App.xaml.cs`, the browser through a notification action (with no tab open it opens `/qada` instead).
- **Milestones** (`milestone` in the snapshot): the first full day made up, then every 30 days, and each year (365). A day counts once each of the five prayers has one more made up; undo counts back. Shown as one soft line in the summary for two weeks after it is reached. No badge, no streak.
- **Home widgets from the tracker's cards**: `qadaTap` (+1 per prayer and a full day, with its own Undo for the burst just tapped), `qadaRemaining`, `qadaByPrayer`, `qadaPlan`, `qadaActivity` (the most recent 13 or 26 weeks), next to the compact `qada`. All read the same snapshot, so quiet mode hides owed numbers there too.
- **Widget library examples**: each library entry shows a live, scaled-down example at the size pointed at (`inert`, so it can't be tapped). While the tracker is empty, qada examples show sample numbers (never saved).
- **OS home-screen widget** (Android, like the other native widgets; on in every build since 2026-12-04, `-p:WidgetDevelopment=false` leaves them out): template `Qada` in the widget engine (`WidgetProfileService`, `WidgetLayoutResolver`, fields `qadaToday`, `qadaRemaining`, `qadaPlanRows`, `qadaPrayNext`, `openQada`), data from `QadaService.Widget`; "+1 Fajr" records the next prayer in today's plan. Stored widget profiles from before gain the Qada built-in automatically.
- Not done: weekday patterns in the forecast, backup encryption and the link to today's prayers (§15, still open questions).

## 15. Open questions

- Final save/undo shape after using v1 (§8).
- Should remaining-as-days use the largest bucket (current) or the average?
- Is a daily "prayed today" check-in wanted elsewhere in the app (enables §7.1)?
- Backup file encryption: optional passphrase, or plain JSON only?
