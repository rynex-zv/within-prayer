using System.Collections.Generic;
using System.Linq;
using Microsoft.Maui.ApplicationModel;
using Plugin.LocalNotification;
#if ANDROID
using Plugin.LocalNotification.AndroidOption;
using WithinPrayer.Platforms.Android;
#endif
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public sealed class LocalNotificationScheduler : ILocalNotificationScheduler {
    private const int ScheduleReconciliationVersion = 2;
    public const string PrayerNotificationChannelId = "prayer_notification_v4";
    public const string PrayerRuntimeMediaChannelId = "prayer_runtime_media_v4";
    public const string PrayerSilentChannelId = "prayer_silent_v4";

    private static readonly TimeSpan ScheduleReuseWindow = TimeSpan.FromSeconds(30);

    private readonly PrayerSchedulePlanner _planner;
    private readonly IAppLogger _logger;
    private readonly AndroidAlarmCapabilityService _alarmCapabilityService;
    private readonly IWindowsNotificationQueueService _windowsNotificationQueueService;
    private readonly SemaphoreSlim _scheduleGate = new(1, 1);
    private string _lastScheduleSignature = string.Empty;
    private DateTime _lastScheduleAppliedUtc = DateTime.MinValue;

    public LocalNotificationScheduler(
        PrayerSchedulePlanner planner,
        IAppLogger logger,
        AndroidAlarmCapabilityService alarmCapabilityService,
        IWindowsNotificationQueueService windowsNotificationQueueService) {
        _planner = planner;
        _logger = logger;
        _alarmCapabilityService = alarmCapabilityService;
        _windowsNotificationQueueService = windowsNotificationQueueService;
    }

    public async Task ScheduleAsync(IEnumerable<PrayerDay> days, AppSettings settings, CancellationToken cancellationToken, bool requestPermissions = true) {
        // Prayer times are location wall-clock times; the OS schedules in device time.
        var dayList = days?
            .Select(item => LocationClock.ToDeviceTime(item, TimeZoneInfo.Local))
            .OrderBy(item => item.Date)
            .ToList() ?? new List<PrayerDay>();
        var now = DateTime.Now;

        await _scheduleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try {
            var alarmDecision = await _alarmCapabilityService.GetCurrentDecisionAsync().ConfigureAwait(false);
            var scheduleSignature = BuildScheduleSignature(dayList, settings, requestPermissions, alarmDecision);
            if (string.Equals(_lastScheduleSignature, scheduleSignature, StringComparison.Ordinal) &&
                DateTime.UtcNow - _lastScheduleAppliedUtc < ScheduleReuseWindow) {
                _logger.LogEvent("NotificationScheduleSkipped", "signature_match");
                return;
            }

            _lastScheduleSignature = scheduleSignature;

            if (requestPermissions && !OperatingSystem.IsWindows()) {
                var permission = new NotificationPermission {
                    AskPermission = true
                };
#if ANDROID
                permission.Android = new AndroidNotificationPermission {
                    RequestPermissionToScheduleExactAlarm = true
                };
#endif
                await MainThread.InvokeOnMainThreadAsync(
                    () => LocalNotificationCenter.Current.RequestNotificationPermission(permission)
                ).ConfigureAwait(false);
            }

            await CancelAsyncCore().ConfigureAwait(false);

            _logger.LogEvent("AlarmFallbackDecision", $"source=schedule;{AndroidAlarmCapabilityService.BuildLogDetails(alarmDecision)}");

            var requests = new List<NotificationRequest>();
            var signatures = new HashSet<string>(StringComparer.Ordinal);

            foreach (var day in dayList) {
                cancellationToken.ThrowIfCancellationRequested();

                var schedule = _planner.BuildSchedule(day, settings.Notifications);
                foreach (var item in schedule) {
                    var prayerName = LocalizationManager.TranslatePrayer(item.Prayer);
                    var overrideSettings = FindOverride(settings.Notifications.PrayerOverrides, item.Prayer);
                    var effectiveSoundKey = AdhanSoundLibrary.ResolvePrayerEffectiveSoundKey(settings.Notifications, overrideSettings.AlertSoundKey());
                    var isSilent = AdhanSoundLibrary.IsSilent(effectiveSoundKey);
                    var notificationSound = ResolveSystemNotificationSound(settings.Notifications, effectiveSoundKey, isSilent);
                    var isCustomSound = AdhanSoundLibrary.IsCustomSound(settings.Notifications, effectiveSoundKey);
                    var useRuntimeAdhanPlayback = ShouldUseRuntimeAdhanPlayback();
                    var primaryType = NotificationPlatformPolicy.NormalizePrimaryAdhanType(
                        settings.Notifications.MobilePrimaryAdhanType,
                        OperatingSystem.IsAndroid() || OperatingSystem.IsIOS());
                    var wantsAlarmScreen = primaryType == MobilePrimaryAdhanType.Alarm;
                    if (wantsAlarmScreen && alarmDecision.SchedulingMode == AlarmSchedulingMode.Unsupported) {
                        continue;
                    }

                    var openAlarmScreen = wantsAlarmScreen && alarmDecision.SchedulingMode == AlarmSchedulingMode.ExactAlarm;
                    var playRuntimeAdhan = useRuntimeAdhanPlayback && !isSilent;
                    var vibrationOverride = overrideSettings.AlertVibration();
                    var showAdhanActions = !isSilent;
                    var notificationCategory = openAlarmScreen
                        ? NotificationCategoryType.Alarm
                        : showAdhanActions
                        ? NotificationCategoryType.Recommendation
                        : NotificationCategoryType.None;

                    if (ShouldSchedule(item.Time, now)) {
                        var notificationTitle = BuildPrayerNotificationTitle(prayerName);
                        var notificationBody = BuildPrayerNotificationBody(prayerName);
                        AddIfUnique(requests, signatures, new NotificationRequest {
                            NotificationId = BuildId(day.Date, item.Prayer),
                            CategoryType = notificationCategory,
                            Title = notificationTitle,
                            Description = notificationBody,
                            Silent = ResolveNotificationSilent(playRuntimeAdhan, isSilent),
                            Sound = playRuntimeAdhan ? string.Empty : notificationSound ?? string.Empty,
                            ReturningData = openAlarmScreen
                                ? AdhanAlarmPayload.Build(item.Prayer, effectiveSoundKey, item.Time, item.Time)
                                : playRuntimeAdhan
                                    ? AdhanNotificationPayload.BuildPlay(item.Prayer, effectiveSoundKey)
                                    : AdhanPlaybackService.ControlReturningData,
                            Schedule = new NotificationRequestSchedule {
                                NotifyTime = ToLocalKind(item.Time),
                                NotifyRepeatInterval = null
#if ANDROID
                                ,
                                Android = new AndroidScheduleOptions {
                                    AlarmType = AndroidAlarmType.RtcWakeup
                                }
#endif
                            },
#if ANDROID
                            Android = new AndroidOptions {
                                Priority = AndroidPriority.Max,
                                ChannelId = BuildAndroidChannelId(effectiveSoundKey, isSilent, playRuntimeAdhan, AdhanReminderAlertType.Adhan),
                                VibrationPattern = BuildVibration(settings.Notifications, vibrationOverride),
                                VisibilityType = openAlarmScreen ? AndroidVisibilityType.Public : AndroidVisibilityType.Private,
                                LaunchApp = openAlarmScreen ? new AndroidLaunch { InHighPriority = true } : null,
                                LaunchAppWhenTapped = openAlarmScreen || !playRuntimeAdhan
                            }
#endif
                        });
                    }

                    ScheduleMinutesBeforeReminder(day.Date, item, settings.Notifications, requests, signatures, now);
                }

                ScheduleFastingReminders(day, settings, requests, signatures, now);
                ScheduleQadaReminders(day, settings, requests, signatures, now);
                ScheduleOccasionAlerts(day, settings, requests, signatures, now);
                ScheduleAdhanReminders(day, settings, requests, signatures, now, alarmDecision.SchedulingMode);
            }

            ScheduleDeferredAdhanReminder(settings, requests, signatures, now, alarmDecision.SchedulingMode);

#if ANDROID
            var nativeAlarmRequests = ExtractAndroidAlarmRequests(requests);
            AndroidAdhanAlarmScheduler.ReplaceScheduledAlarms(nativeAlarmRequests);
#endif
            var (scheduledCount, next) = await EmitRequestsAsync(requests, settings).ConfigureAwait(false);
            _lastScheduleAppliedUtc = DateTime.UtcNow;
            try {
                var nextTime = ResolveNextScheduledTime(
                    next?.Schedule?.NotifyTime
#if ANDROID
                    , nativeAlarmRequests
#endif
                )?.ToString("O") ?? "none";
                var totalScheduledCount = scheduledCount
#if ANDROID
                    + nativeAlarmRequests.Count
#endif
                    ;
                _logger.LogEvent("NotificationScheduledCount", $"{totalScheduledCount}|next={nextTime}");
            } catch {
            }
        } finally {
            _scheduleGate.Release();
        }
    }

    public Task CancelAsync() {
        _lastScheduleSignature = string.Empty;
        _lastScheduleAppliedUtc = DateTime.MinValue;
        return CancelAsyncCore();
    }

    private Task CancelAsyncCore() {
        LocalNotificationCenter.Current.CancelAll();
        _windowsNotificationQueueService.Clear();
#if ANDROID
        AndroidAdhanAlarmScheduler.CancelAll();
#endif
        return Task.CompletedTask;
    }

    private static void AddIfUnique(ICollection<NotificationRequest> requests, ISet<string> signatures, NotificationRequest request) {
        if (request.Schedule?.NotifyTime == null) {
            return;
        }

        if (string.IsNullOrWhiteSpace(request.Title) || string.IsNullOrWhiteSpace(request.Description)) {
            return;
        }

        var when = request.Schedule.NotifyTime.Value.ToString("O");
        var signature = $"{request.NotificationId}|{when}|{request.ReturningData}|{request.Title}|{request.Description}";
        if (signatures.Contains(signature)) {
            return;
        }

        signatures.Add(signature);
        requests.Add(request);
    }

    private static int BuildId(DateOnly date, PrayerId prayer) {
        return int.Parse($"{date:yyMMdd}{(int)prayer + 1}");
    }

    private static int BuildReminderId(DateOnly date, int group, int index) {
        var year = date.Year % 100;
        var dayOfYear = date.DayOfYear;
        var safeGroup = Math.Clamp(group, 0, 99);
        var safeIndex = Math.Clamp(index, 0, 99);
        return (year * 10_000_000) + (dayOfYear * 10_000) + (safeGroup * 100) + safeIndex;
    }

    private static bool ShouldSchedule(DateTime time, DateTime now) => time > now;

    private static DateTime ToLocalKind(DateTime time) {
        return time.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(time, DateTimeKind.Local)
            : time;
    }

    private static long[] BuildVibration(NotificationSettings settings, bool? overrideEnabled = null) {
        var enabled = overrideEnabled ?? settings.EnableVibration;
        if (!enabled) {
            return Array.Empty<long>();
        }

        var strength = settings.VibrationStrength switch {
            VibrationStrength.Low => 200,
            VibrationStrength.Medium => 400,
            _ => 700
        };

        return settings.VibrationPattern switch {
            VibrationPattern.Long => new long[] { 0, strength * 2 },
            VibrationPattern.Pulse => new long[] { 0, strength, 200, strength, 200, strength },
            _ => new long[] { 0, strength, 200, strength }
        };
    }

    private static void ScheduleMinutesBeforeReminder(
        DateOnly date,
        PrayerNotification item,
        NotificationSettings notificationSettings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now) {
        if (notificationSettings.MinutesBefore <= 0) {
            return;
        }

        var prayerName = LocalizationManager.TranslatePrayer(item.Prayer);
        var leadMinutes = notificationSettings.MinutesBefore;
        var targetTime = item.Time.AddMinutes(-leadMinutes);
        var prayerDelta = item.Time - now;

        if (ShouldSchedule(targetTime, now)) {
            AddIfUnique(requests, signatures, new NotificationRequest {
                NotificationId = BuildReminderId(date, 60, (int)item.Prayer),
                Title = LocalizationManager.Translate("AdhanReminder"),
                Description = BuildMinutesBeforeDescription(prayerName, leadMinutes),
                Silent = false,
                ReturningData = string.Empty,
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = ToLocalKind(targetTime),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                },
#if ANDROID
                Android = new AndroidOptions {
                    Priority = AndroidPriority.Default,
                    ChannelId = PrayerNotificationChannelId,
                    VibrationPattern = BuildVibration(notificationSettings)
                }
#endif
            });
            return;
        }

        var leadWindowMissed = targetTime <= now && prayerDelta > TimeSpan.FromSeconds(59);
        if (!leadWindowMissed) {
            return;
        }

        var remainingMinutes = (int)Math.Floor(prayerDelta.TotalMinutes);
        AddIfUnique(requests, signatures, new NotificationRequest {
            NotificationId = BuildReminderId(date, 61, (int)item.Prayer),
            Title = LocalizationManager.Translate("AdhanReminder"),
            Description = BuildCatchUpDescription(prayerName, remainingMinutes),
            Silent = false,
            ReturningData = string.Empty,
            Schedule = new NotificationRequestSchedule {
                NotifyTime = ToLocalKind(now.AddSeconds(2)),
                NotifyRepeatInterval = null
#if ANDROID
                ,
                Android = new AndroidScheduleOptions {
                    AlarmType = AndroidAlarmType.RtcWakeup
                }
#endif
            },
#if ANDROID
            Android = new AndroidOptions {
                Priority = AndroidPriority.Default,
                ChannelId = PrayerNotificationChannelId,
                VibrationPattern = BuildVibration(notificationSettings)
            }
#endif
        });
    }

    private static string BuildMinutesBeforeDescription(string prayerName, int leadMinutes) {
        var unit = LocalizationManager.Translate("Minutes");
        return $"{prayerName} - {LocalizationManager.Translate("Before")} {leadMinutes} {unit}";
    }

    private static string BuildCatchUpDescription(string prayerName, int remainingMinutes) {
        var safeRemaining = Math.Max(1, remainingMinutes);
        var unit = LocalizationManager.Translate("Minutes");
        return $"{prayerName} - {LocalizationManager.Translate("Before")} {safeRemaining} {unit}";
    }

    private static string BuildPrayerNotificationTitle(string prayerName) {
        var template = LocalizationManager.Translate("Notification_PrayerTitle");
        return FormatTemplate(template, prayerName);
    }

    private static string BuildPrayerNotificationBody(string prayerName) {
        var template = LocalizationManager.Translate("Notification_PrayerBody");
        return FormatTemplate(template, prayerName);
    }

    private static string FormatTemplate(string template, string prayerName) {
        try {
            if (template.Contains("{0}", StringComparison.Ordinal)) {
                return string.Format(template, prayerName);
            }

            return $"{template} {prayerName}".Trim();
        } catch {
            return $"{template} {prayerName}".Trim();
        }
    }

    public const string QadaReminderChannelId = "qada_reminder_knock_v1";
    public const int QadaTestNotificationId = 54011;

    /// <summary>
    /// Settings → Notifications "Test qada reminder": the qada reminder exactly as it is scheduled (same channel,
    /// knock sound and wording), shown now. Windows mutes the toast and plays the knock itself, as for real reminders.
    /// </summary>
    public static async Task<bool> ShowQadaReminderTestAsync(IAppLogger logger) {
        try {
            var request = new NotificationRequest {
                NotificationId = QadaTestNotificationId,
                Title = LocalizationManager.Translate("qadaTitle"),
                Description = LocalizationManager.Translate("qadaReminderBody"),
                Sound = OperatingSystem.IsWindows() ? string.Empty : QadaService.ReminderSoundFile,
                Silent = OperatingSystem.IsWindows(),
                ReturningData = QadaService.ReminderReturningData
#if ANDROID
                ,
                Android = new AndroidOptions {
                    ChannelId = QadaReminderChannelId,
                    Priority = AndroidPriority.High,
                    AutoCancel = true,
                    VisibilityType = AndroidVisibilityType.Private
                }
#endif
            };
#if ANDROID
            EnsureAndroidChannels([request]);
#endif
            await LocalNotificationCenter.Current.Show(request).ConfigureAwait(false);
#if WINDOWS
            WindowsNotificationQueueService.PlayQadaKnock(logger);
#endif
            return true;
        } catch (Exception ex) {
            logger.LogException(ex, "LocalNotificationScheduler.ShowQadaReminderTestAsync");
            return false;
        }
    }

    public const int AdhanTestNotificationId = 54013;

    /// <summary>
    /// Settings → Notifications "Test notification": the prayer notification exactly as a real prayer time posts it
    /// (same channel, wording and payload), a few seconds from now, so it arrives the way a real one does. When it
    /// arrives the adhan plays with its Stop and Snooze buttons. Marked as a test, so it rings even while prayer
    /// alerts are switched off.
    /// </summary>
    public static async Task<bool> ShowAdhanNotificationTestAsync(AppSettings settings, string? soundKey, IAppLogger logger) {
        try {
            var effectiveSoundKey = AdhanSoundLibrary.ResolveEffectiveSoundKey(soundKey ?? settings.Notifications.SoundKey);
            var isSilent = AdhanSoundLibrary.IsSilent(effectiveSoundKey);
            var playAdhan = !isSilent;
            var prayerName = LocalizationManager.TranslatePrayer(PrayerId.Fajr);
            var request = new NotificationRequest {
                NotificationId = AdhanTestNotificationId,
                CategoryType = isSilent ? NotificationCategoryType.None : NotificationCategoryType.Recommendation,
                Title = BuildPrayerNotificationTitle(prayerName),
                Description = BuildPrayerNotificationBody(prayerName),
                Silent = ResolveNotificationSilent(useRuntimeAdhanPlayback: true, isSilent),
                Sound = string.Empty,
                ReturningData = playAdhan
                    ? AdhanNotificationPayload.BuildPlay(PrayerId.Fajr, effectiveSoundKey, isTest: true)
                    : AdhanPlaybackService.ControlReturningData,
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = DateTime.Now.AddSeconds(3),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                }
#if ANDROID
                ,
                Android = new AndroidOptions {
                    Priority = AndroidPriority.Max,
                    ChannelId = BuildAndroidChannelId(effectiveSoundKey, isSilent, useRuntimeAdhanPlayback: true, AdhanReminderAlertType.Adhan),
                    VibrationPattern = BuildVibration(settings.Notifications),
                    VisibilityType = AndroidVisibilityType.Private,
                    LaunchAppWhenTapped = false
                }
#endif
            };
#if ANDROID
            EnsureAndroidChannels([request]);
#endif
            await LocalNotificationCenter.Current.Show(request).ConfigureAwait(false);
            logger.LogEvent("AdhanNotificationTest", $"sound={effectiveSoundKey}");
            return true;
        } catch (Exception ex) {
            logger.LogException(ex, "LocalNotificationScheduler.ShowAdhanNotificationTestAsync");
            return false;
        }
    }

    /// <summary>Qada reminders (group 7) with the soft knock sound. Core decides which days get them and what they say.</summary>
    private static void ScheduleQadaReminders(
        PrayerDay day,
        AppSettings settings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now) {
        var today = DateOnly.FromDateTime(LocationClock.Now(settings, DateTime.UtcNow));
        foreach (var reminder in QadaService.ReminderAlerts(settings.Qada, day, today, LocalizationManager.CurrentLanguage)) {
            var time = reminder.Time; // the day is already on the device clock
            if (!ShouldSchedule(time, now)) {
                continue;
            }

            AddIfUnique(requests, signatures, new NotificationRequest {
                NotificationId = BuildReminderId(day.Date, 7, reminder.Index),
                Title = reminder.Title,
                Description = reminder.Body,
                // Android: res/raw (via the channel); iOS: the app bundle. Windows plays it itself (see WindowsNotificationQueueService).
                Sound = OperatingSystem.IsWindows() ? string.Empty : QadaService.ReminderSoundFile,
                Silent = false,
                ReturningData = QadaService.ReminderData(reminder.Prayer),
                // "After each prayer" reminders carry a "Prayed it" button (QadaReminderActions).
                CategoryType = reminder.Prayer is null ? NotificationCategoryType.None : NotificationCategoryType.Reminder,
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = ToLocalKind(time),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                }
#if ANDROID
                ,
                Android = new AndroidOptions {
                    ChannelId = QadaReminderChannelId,
                    Priority = AndroidPriority.High,
                    VisibilityType = AndroidVisibilityType.Private
                }
#endif
            });
        }
    }

    public const string OccasionSoundChannelId = "occasion_sound_v1";
    public const string OccasionVibrateChannelId = "occasion_vibrate_v1";
    public const string OccasionSilentChannelId = "occasion_silent_v1";
    /// <summary>ReturningData of an occasion notification with sound: Windows toasts are muted unless it asks for sound.</summary>
    public const string OccasionSoundData = "occasion:sound";

    /// <summary>Occasion notifications (group 10) on their day; Core decides which and when (IslamicOccasionCatalog.Alerts).</summary>
    private static void ScheduleOccasionAlerts(
        PrayerDay day,
        AppSettings settings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now) {
        foreach (var alert in new IslamicOccasionCatalog().Alerts(settings, day, LocalizationManager.CurrentLanguage)) {
            if (!ShouldSchedule(alert.Time, now)) {
                continue;
            }

            var sound = alert.Mode == OccasionAlertMode.Sound;
            AddIfUnique(requests, signatures, new NotificationRequest {
                NotificationId = BuildReminderId(day.Date, 10, alert.Index),
                Title = alert.Title,
                Description = alert.Body,
                // Android: the channel decides sound and vibration; the soft knock is the qada reminders' sound.
                Sound = sound && !OperatingSystem.IsWindows() ? QadaService.ReminderSoundFile : string.Empty,
                Silent = !sound,
                ReturningData = sound ? OccasionSoundData : string.Empty,
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = ToLocalKind(alert.Time),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                }
#if ANDROID
                ,
                Android = new AndroidOptions {
                    ChannelId = alert.Mode switch {
                        OccasionAlertMode.Sound => OccasionSoundChannelId,
                        OccasionAlertMode.Vibrate => OccasionVibrateChannelId,
                        _ => OccasionSilentChannelId
                    },
                    VibrationPattern = alert.Mode == OccasionAlertMode.Vibrate ? new long[] { 0, 300, 200, 300 } : null,
                    Priority = alert.Mode == OccasionAlertMode.Silent ? AndroidPriority.Default : AndroidPriority.High,
                    VisibilityType = AndroidVisibilityType.Public
                }
#endif
            });
        }
    }

    private static void ScheduleFastingReminders(
        PrayerDay day,
        AppSettings settings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now) {
        var baseImsak = day.Timings.Imsak.AddMinutes(-settings.FastingOffsets.ImsakAdvanceMinutes);
        var baseIftar = day.Timings.Maghrib.AddMinutes(settings.FastingOffsets.IftarDelayMinutes);

        var imsakReminders = settings.FastingReminders.ImsakRemindersMinutes.Distinct().OrderBy(item => item).ToList();
        for (var i = 0; i < imsakReminders.Count; i++) {
            var time = baseImsak.AddMinutes(imsakReminders[i]);
            if (!ShouldSchedule(time, now)) {
                continue;
            }

            AddIfUnique(requests, signatures, new NotificationRequest {
                NotificationId = BuildReminderId(day.Date, 8, i),
                Title = LocalizationManager.Translate("ImsakReminder"),
                Description = LocalizationManager.Translate("Imsak"),
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = ToLocalKind(time),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                }
            });
        }

        var iftarReminders = settings.FastingReminders.IftarRemindersMinutes.Distinct().OrderBy(item => item).ToList();
        for (var i = 0; i < iftarReminders.Count; i++) {
            var time = baseIftar.AddMinutes(iftarReminders[i]);
            if (!ShouldSchedule(time, now)) {
                continue;
            }

            AddIfUnique(requests, signatures, new NotificationRequest {
                NotificationId = BuildReminderId(day.Date, 9, i),
                Title = LocalizationManager.Translate("IftarReminder"),
                Description = LocalizationManager.Translate("Iftar"),
                Schedule = new NotificationRequestSchedule {
                    NotifyTime = ToLocalKind(time),
                    NotifyRepeatInterval = null
#if ANDROID
                    ,
                    Android = new AndroidScheduleOptions {
                        AlarmType = AndroidAlarmType.RtcWakeup
                    }
#endif
                }
            });
        }
    }

    private static void ScheduleAdhanReminders(
        PrayerDay day,
        AppSettings settings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now,
        AlarmSchedulingMode schedulingMode) {
        var notificationSettings = settings.Notifications;
        var reminderItems = AdhanReminderResolver.Resolve(notificationSettings);
        if (reminderItems.Count == 0) {
            return;
        }

        var prayers = notificationSettings.ReminderScope == AdhanReminderScope.SpecificPrayer
            ? new[] { notificationSettings.ReminderPrayer }
            : new[] { PrayerId.Fajr, PrayerId.Dhuhr, PrayerId.Asr, PrayerId.Maghrib, PrayerId.Isha };

        for (var p = 0; p < prayers.Length; p++) {
            var prayer = prayers[p];
            var overrideSettings = FindOverride(notificationSettings.PrayerOverrides, prayer);
            var effectiveSoundKey = AdhanSoundLibrary.ResolvePrayerEffectiveSoundKey(notificationSettings, overrideSettings.AlertSoundKey());
            var isCustomSound = AdhanSoundLibrary.IsCustomSound(notificationSettings, effectiveSoundKey);
            var baseTime = day.Timings.Get(prayer);

            for (var i = 0; i < reminderItems.Count; i++) {
                var reminder = reminderItems[i];
                var normalizedAlertType = NotificationPlatformPolicy.NormalizeReminderAlertType(
                    reminder.AlertType,
                    OperatingSystem.IsAndroid() || OperatingSystem.IsIOS());
                var notifyTime = baseTime.AddMinutes(reminder.OffsetMinutes);
                if (!ShouldSchedule(notifyTime, now) || !ReminderDispatchPolicy.ShouldEmitToast(normalizedAlertType)) {
                    continue;
                }

                var shouldPlayAdhan = ReminderDispatchPolicy.ShouldPlayAdhan(normalizedAlertType, notificationSettings.EnableAdhan);
                var shouldOpenAlarm = ReminderDispatchPolicy.ShouldOpenAlarmScreen(normalizedAlertType);
                if (shouldOpenAlarm && schedulingMode == AlarmSchedulingMode.Unsupported) {
                    continue;
                }

                var effectiveOpenAlarm = shouldOpenAlarm && schedulingMode == AlarmSchedulingMode.ExactAlarm;
                var isSilent = AdhanSoundLibrary.IsSilent(effectiveSoundKey);
                var notificationSound = normalizedAlertType == AdhanReminderAlertType.Notification
                    ? string.Empty
                    : ResolveSystemNotificationSound(notificationSettings, effectiveSoundKey, isSilent) ?? string.Empty;
                var useRuntimeAdhanPlayback = ShouldUseRuntimeAdhanPlayback();
                var playRuntimeAdhan = shouldPlayAdhan && useRuntimeAdhanPlayback && !isSilent;

                AddIfUnique(requests, signatures, new NotificationRequest {
                    NotificationId = BuildReminderId(day.Date, 20 + p, i),
                    CategoryType = effectiveOpenAlarm ? NotificationCategoryType.Alarm : NotificationCategoryType.None,
                    Title = LocalizationManager.Translate("AdhanReminder"),
                    Description = BuildAdhanReminderDescription(prayer, reminder.OffsetMinutes, normalizedAlertType),
                    Silent = ResolveNotificationSilent(playRuntimeAdhan, isSilent),
                    Sound = playRuntimeAdhan ? string.Empty : notificationSound,
                    ReturningData = effectiveOpenAlarm
                        ? AdhanAlarmPayload.Build(prayer, effectiveSoundKey, baseTime, notifyTime)
                        : playRuntimeAdhan
                            ? AdhanNotificationPayload.BuildPlay(prayer, effectiveSoundKey)
                            : string.Empty,
                    Schedule = new NotificationRequestSchedule {
                        NotifyTime = ToLocalKind(notifyTime),
                        NotifyRepeatInterval = null
#if ANDROID
                        ,
                        Android = new AndroidScheduleOptions {
                            AlarmType = AndroidAlarmType.RtcWakeup
                        }
#endif
                    },
#if ANDROID
                    Android = new AndroidOptions {
                        Priority = effectiveOpenAlarm ? AndroidPriority.Max : AndroidPriority.Default,
                        ChannelId = BuildAndroidChannelId(effectiveSoundKey, isSilent, playRuntimeAdhan, normalizedAlertType),
                        VibrationPattern = BuildVibration(notificationSettings, overrideSettings.AlertVibration()),
                        VisibilityType = effectiveOpenAlarm ? AndroidVisibilityType.Public : AndroidVisibilityType.Private,
                        LaunchApp = effectiveOpenAlarm ? new AndroidLaunch { InHighPriority = true } : null,
                        LaunchAppWhenTapped = effectiveOpenAlarm || !playRuntimeAdhan
                    }
#endif
                });
            }
        }
    }

    private static void ScheduleDeferredAdhanReminder(
        AppSettings settings,
        ICollection<NotificationRequest> requests,
        ISet<string> signatures,
        DateTime now,
        AlarmSchedulingMode schedulingMode) {
        var pending = settings.Notifications.PendingDeferredReminder;
        if (pending == null) {
            return;
        }

        if (!ShouldSchedule(pending.NotifyTime, now)) {
            return;
        }

        var effectiveSoundKey = AdhanSoundLibrary.ResolveEffectiveSoundKey(pending.SoundKey);
        var isSilent = AdhanSoundLibrary.IsSilent(effectiveSoundKey);
        if (isSilent && !pending.OpenAlarmScreen) {
            return;
        }

        if (pending.OpenAlarmScreen && schedulingMode == AlarmSchedulingMode.Unsupported) {
            return;
        }

        var effectiveOpenAlarm = pending.OpenAlarmScreen && schedulingMode == AlarmSchedulingMode.ExactAlarm;
        var useRuntimeAdhanPlayback = ShouldUseRuntimeAdhanPlayback();
        AddIfUnique(requests, signatures, new NotificationRequest {
            NotificationId = AdhanPlaybackService.DeferredAdhanNotificationId,
            CategoryType = effectiveOpenAlarm ? NotificationCategoryType.Alarm : NotificationCategoryType.None,
            Title = LocalizationManager.Translate("AdhanReminder"),
            Description = LocalizationManager.Translate("SnoozeReminderBody"),
            Silent = ResolveNotificationSilent(useRuntimeAdhanPlayback, isSilent),
            Sound = string.Empty,
            ReturningData = effectiveOpenAlarm
                ? AdhanAlarmPayload.Build(
                    pending.Prayer,
                    effectiveSoundKey,
                    pending.BasePrayerTime == default ? pending.NotifyTime : pending.BasePrayerTime,
                    pending.NotifyTime,
                    pending.IsTest)
                : isSilent
                    ? string.Empty
                    : AdhanNotificationPayload.BuildPlay(pending.Prayer, effectiveSoundKey, pending.IsTest),
            Schedule = new NotificationRequestSchedule {
                NotifyTime = ToLocalKind(pending.NotifyTime),
                NotifyRepeatInterval = null
#if ANDROID
                ,
                Android = new AndroidScheduleOptions {
                    AlarmType = AndroidAlarmType.RtcWakeup
                }
#endif
            },
#if ANDROID
            Android = new AndroidOptions {
                Priority = effectiveOpenAlarm ? AndroidPriority.Max : AndroidPriority.Default,
                ChannelId = BuildAndroidChannelId(
                    effectiveSoundKey,
                    isSilent,
                    useRuntimeAdhanPlayback && !isSilent,
                    effectiveOpenAlarm ? AdhanReminderAlertType.Alarm : AdhanReminderAlertType.Adhan),
                VibrationPattern = BuildVibration(settings.Notifications),
                VisibilityType = effectiveOpenAlarm ? AndroidVisibilityType.Public : AndroidVisibilityType.Private,
                LaunchApp = effectiveOpenAlarm ? new AndroidLaunch { InHighPriority = true } : null,
                LaunchAppWhenTapped = effectiveOpenAlarm
            }
#endif
        });
    }

    private async Task<(int scheduledCount, NotificationRequest? next)> EmitRequestsAsync(
        IReadOnlyList<NotificationRequest> requests,
        AppSettings settings) {
        if (requests.Count == 0) {
            return (0, null);
        }

        var ordered = requests
            .Where(item => item.Schedule?.NotifyTime != null)
            .OrderBy(item => item.Schedule!.NotifyTime)
            .ToList();

        if (ordered.Count == 0) {
            return (0, null);
        }

        if (OperatingSystem.IsWindows()) {
            var planned = ordered.Select(item => new PlannedNotification(
                item.NotificationId,
                item.Schedule!.NotifyTime!.Value,
                item.Title ?? string.Empty,
                item.Description ?? string.Empty,
                item.ReturningData ?? string.Empty,
                AdhanNotificationPayload.TryParse(item.ReturningData, out _))).ToList();

            var normalized = NotificationScheduleSelector.Normalize(planned, DateTime.Now);
            _windowsNotificationQueueService.ReplaceSchedule(normalized);
            var nextPlanned = normalized.FirstOrDefault();
            var nextRequest = nextPlanned == null
                ? null
                : ordered.FirstOrDefault(item => item.NotificationId == nextPlanned.NotificationId && item.Schedule?.NotifyTime == nextPlanned.NotifyTime);
            return (normalized.Count, nextRequest);
        }

#if ANDROID
        EnsureAndroidChannels(ordered);
#endif

        foreach (var request in ordered) {
#if ANDROID
            if (request.Android == null) {
                request.Android = new AndroidOptions {
                    Priority = AndroidPriority.Default,
                    ChannelId = "prayer_default",
                    VibrationPattern = BuildVibration(settings.Notifications)
                };
            }
#endif
            await LocalNotificationCenter.Current.Show(request);
        }

        return (ordered.Count, ordered.FirstOrDefault());
    }

    private static string BuildAdhanReminderDescription(PrayerId prayer, int offsetMinutes, AdhanReminderAlertType alertType) {
        var prayerName = LocalizationManager.TranslatePrayer(prayer);
        var directionKey = offsetMinutes < 0 ? "Before" : "After";
        var offset = Math.Abs(offsetMinutes);
        var unit = offset >= 60 && offset % 60 == 0
            ? $"{offset / 60} {LocalizationManager.Translate("Hours")}"
            : $"{offset} {LocalizationManager.Translate("Minutes")}";

        var typeLabel = alertType switch {
            AdhanReminderAlertType.Adhan => LocalizationManager.Translate("ReminderType_Adhan"),
            AdhanReminderAlertType.Notification => LocalizationManager.Translate("ReminderType_Notification"),
            AdhanReminderAlertType.Silent => LocalizationManager.Translate("ReminderType_Silent"),
            AdhanReminderAlertType.Alarm => LocalizationManager.Translate("ReminderType_Alarm"),
            _ => LocalizationManager.Translate("ReminderType_Adhan")
        };

        return $"{prayerName} - {LocalizationManager.Translate(directionKey)} {unit} - {typeLabel}";
    }

    private static string? ResolveSystemNotificationSound(NotificationSettings settings, string soundKey, bool isSilent) {
        if (isSilent) {
            return null;
        }

        var sound = AdhanSoundLibrary.ResolveNotificationSound(settings, soundKey);
        if (string.IsNullOrWhiteSpace(sound)) {
            return null;
        }

        if (sound.IndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) >= 0) {
            return AdhanSoundLibrary.ResolveNotificationSound(settings, AdhanSoundLibrary.DefaultBuiltinKey);
        }

        return sound;
    }

    private static string BuildAndroidChannelId(string soundKey, bool isSilent, bool useRuntimeAdhanPlayback, AdhanReminderAlertType alertType) {
        if (alertType == AdhanReminderAlertType.Notification) {
            return PrayerNotificationChannelId;
        }

        if (useRuntimeAdhanPlayback) {
            return PrayerRuntimeMediaChannelId;
        }

        if (isSilent) {
            return PrayerSilentChannelId;
        }

        return AdhanSoundLibrary.BuildChannelId(soundKey);
    }

    private static bool ShouldUseRuntimeAdhanPlayback() {
        return OperatingSystem.IsAndroid() || OperatingSystem.IsIOS() || OperatingSystem.IsMacCatalyst() || OperatingSystem.IsWindows();
    }

    private static bool ResolveNotificationSilent(bool useRuntimeAdhanPlayback, bool isSilent) {
#if ANDROID
        _ = useRuntimeAdhanPlayback;
        _ = isSilent;
        return false;
#else
        return useRuntimeAdhanPlayback || isSilent;
#endif
    }

#if ANDROID
    private static void EnsureAndroidChannels(IReadOnlyList<NotificationRequest> requests) {
        var channels = requests
            .Select(item => new {
                ChannelId = item.Android?.ChannelId,
                Sound = item.Sound,
                Vibration = item.Android?.VibrationPattern
            })
            .Where(item => !string.IsNullOrWhiteSpace(item.ChannelId))
            .GroupBy(item => item.ChannelId!, StringComparer.OrdinalIgnoreCase)
            .Select(group => {
                var sample = group.First();
                var vibrationPattern = group
                    .Select(item => item.Vibration ?? Array.Empty<long>())
                    .OrderByDescending(pattern => pattern.Length)
                    .FirstOrDefault() ?? Array.Empty<long>();
                var soundFile = ResolveAndroidChannelSound(sample.Sound);
                var isSilentChannel = IsAndroidSilentChannel(group.Key);
                var isQada = string.Equals(group.Key, QadaReminderChannelId, StringComparison.OrdinalIgnoreCase);
                var isOccasion = group.Key.StartsWith("occasion_", StringComparison.OrdinalIgnoreCase);
                return new NotificationChannelRequest {
                    Id = group.Key,
                    Name = LocalizationManager.Translate(isQada ? "qadaReminderChannel" : isOccasion ? "occasionAlertChannel" : "AdhanReminders"),
                    Description = LocalizationManager.Translate("ReminderType_Notification"),
                    Importance = AndroidImportance.High,
                    EnableVibration = vibrationPattern.Length > 0,
                    VibrationPattern = vibrationPattern,
                    LockScreenVisibility = AndroidVisibilityType.Public,
                    EnableSound = !isSilentChannel && !string.IsNullOrWhiteSpace(soundFile),
                    Sound = isSilentChannel ? string.Empty : soundFile ?? string.Empty
                };
            })
            .ToList();

        if (channels.Count == 0) {
            return;
        }

        LocalNotificationCenter.CreateNotificationChannels(channels);
    }

    private static string? ResolveAndroidChannelSound(string? sound) {
        if (string.IsNullOrWhiteSpace(sound)) {
            return null;
        }

        return Path.GetFileName(sound);
    }

    private static bool IsAndroidSilentChannel(string channelId) {
        return channelId.StartsWith("prayer_silent", StringComparison.OrdinalIgnoreCase)
            || string.Equals(channelId, OccasionSilentChannelId, StringComparison.OrdinalIgnoreCase)
            || string.Equals(channelId, OccasionVibrateChannelId, StringComparison.OrdinalIgnoreCase)
            || channelId.StartsWith("prayer_runtime_media", StringComparison.OrdinalIgnoreCase);
    }

    private static List<AndroidAdhanAlarmScheduler.ScheduledAlarm> ExtractAndroidAlarmRequests(IList<NotificationRequest> requests) {
        var alarms = new List<AndroidAdhanAlarmScheduler.ScheduledAlarm>();
        for (var i = requests.Count - 1; i >= 0; i--) {
            var request = requests[i];
            if (request.CategoryType != NotificationCategoryType.Alarm ||
                request.Schedule?.NotifyTime == null ||
                !AdhanAlarmPayload.TryParse(request.ReturningData, out var payload)) {
                continue;
            }

            alarms.Add(new AndroidAdhanAlarmScheduler.ScheduledAlarm(
                request.NotificationId,
                request.Schedule.NotifyTime.Value,
                AdhanAlarmPayload.Build(payload)));
            requests.RemoveAt(i);
        }

        alarms.Reverse();
        return alarms;
    }
#endif

    private static DateTime? ResolveNextScheduledTime(
        DateTime? nextNotificationTime
#if ANDROID
        , IReadOnlyList<AndroidAdhanAlarmScheduler.ScheduledAlarm> nativeAlarms
#endif
    ) {
#if ANDROID
        var nextNativeTime = nativeAlarms.Count == 0
            ? (DateTime?)null
            : nativeAlarms.Min(item => item.When);
#else
        DateTime? nextNativeTime = null;
#endif

        if (nextNotificationTime == null) {
            return nextNativeTime;
        }

        if (nextNativeTime == null) {
            return nextNotificationTime;
        }

        return nextNotificationTime <= nextNativeTime
            ? nextNotificationTime
            : nextNativeTime;
    }

    private static string BuildScheduleSignature(
        IReadOnlyList<PrayerDay> days,
        AppSettings settings,
        bool requestPermissions,
        AndroidAlarmCapabilityDecision alarmDecision) {
        var overrides = settings.Notifications.PrayerOverrides ?? [];
        var reminderItems = settings.Notifications.ReminderItems ?? [];
        var reminderOffsets = settings.Notifications.ReminderOffsetsMinutes ?? [];
        var imsakReminders = settings.FastingReminders.ImsakRemindersMinutes ?? [];
        var iftarReminders = settings.FastingReminders.IftarRemindersMinutes ?? [];
        var deferredReminder = settings.Notifications.PendingDeferredReminder;
        var customSounds = settings.Notifications.CustomSounds ?? [];

        var daysKey = string.Join(',', days.Select(item =>
            $"{item.Date:yyyyMMdd}:{item.Timings.Fajr:HHmm}:{item.Timings.Dhuhr:HHmm}:{item.Timings.Asr:HHmm}:{item.Timings.Maghrib:HHmm}:{item.Timings.Isha:HHmm}:{item.Timings.Imsak:HHmm}"));

        var overrideKey = string.Join(',', overrides
            .OrderBy(item => item.Prayer)
            .Select(item => $"{(int)item.Prayer}:{item.SoundKey ?? string.Empty}:{(item.EnableVibration.HasValue ? (item.EnableVibration.Value ? "1" : "0") : string.Empty)}:{(int)item.Mode}"));

        var reminderKey = string.Join(',', reminderItems
            .OrderBy(item => item.OffsetMinutes)
            .ThenBy(item => item.AlertType)
            .Select(item => $"{item.OffsetMinutes}:{(int)item.AlertType}"));

        var deferredKey = deferredReminder == null
            ? string.Empty
            : $"{deferredReminder.NotifyTime:O}:{deferredReminder.BasePrayerTime:O}:{(int)deferredReminder.Prayer}:{deferredReminder.SoundKey}:{deferredReminder.OpenAlarmScreen}";

        var customSoundKey = string.Join(',', customSounds
            .OrderBy(item => item.Key, StringComparer.Ordinal)
            .Select(item => $"{item.Key}:{item.FileName}"));

        return string.Join('|',
            $"reconciliation:{ScheduleReconciliationVersion}",
            $"qada:{QadaService.ReminderScheduleKey(settings, DateTime.UtcNow)}",
            $"occasions:{settings.Calendar.Alerts}:{string.Join(',', IslamicOccasionCatalog.TraditionsOf(settings))}",
            $"requestPermissions:{requestPermissions}",
            $"alarm:{alarmDecision.SchedulingMode}:{alarmDecision.PresentationMode}:{alarmDecision.SupportStatus}:{alarmDecision.Permissions.NotificationsGranted}:{alarmDecision.Permissions.ExactAlarmsGranted}:{alarmDecision.Permissions.FullScreenIntentsGranted}:{alarmDecision.Permissions.DisplayOverAppsGranted}:{alarmDecision.ScreenOnAndUnlocked}",
            settings.Location.Latitude.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
            settings.Location.Longitude.ToString("F4", System.Globalization.CultureInfo.InvariantCulture),
            settings.Location.TimeZoneId,
            settings.Method,
            settings.Madhhab,
            settings.HighLatitudeRule,
            settings.Notifications.EnableAdhan,
            settings.Notifications.MobilePrimaryAdhanType,
            settings.Notifications.MinutesBefore,
            settings.Notifications.SoundKey,
            customSoundKey,
            settings.Notifications.EnableVibration,
            settings.Notifications.VibrationStrength,
            settings.Notifications.VibrationPattern,
            settings.Notifications.ReminderScope,
            settings.Notifications.ReminderPrayer,
            string.Join(',', reminderOffsets.OrderBy(item => item)),
            reminderKey,
            string.Join(',', imsakReminders.OrderBy(item => item)),
            string.Join(',', iftarReminders.OrderBy(item => item)),
            settings.FastingOffsets.ImsakAdvanceMinutes,
            settings.FastingOffsets.IftarDelayMinutes,
            settings.Offsets.Fajr,
            settings.Offsets.Sunrise,
            settings.Offsets.Dhuhr,
            settings.Offsets.Asr,
            settings.Offsets.Maghrib,
            settings.Offsets.Isha,
            settings.Offsets.Imsak,
            overrideKey,
            deferredKey,
            daysKey);
    }

    private static AdhanPrayerOverride? FindOverride(IReadOnlyList<AdhanPrayerOverride> overrides, PrayerId prayer) {
        if (overrides == null || overrides.Count == 0) {
            return null;
        }

        for (var i = 0; i < overrides.Count; i++) {
            if (overrides[i].Prayer == prayer) {
                return overrides[i];
            }
        }

        return null;
    }
}
