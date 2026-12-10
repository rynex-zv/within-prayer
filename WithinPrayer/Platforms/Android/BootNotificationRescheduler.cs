#if ANDROID
using Android.Content;
using Android.Util;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

internal static class BootNotificationRescheduler {
    private const string LogTag = "WithinPrayer.Boot";

    public static async Task RescheduleAsync(Context context) {
        try {
            var settings = LoadSettings();
            if (!ShouldSchedule(settings)) {
                Log.Info(LogTag, "Skipping boot reschedule because notifications are disabled.");
                return;
            }

            if (!HasValidCoordinates(settings.Location.Latitude, settings.Location.Longitude)) {
                Log.Warn(LogTag, "Skipping boot reschedule because location coordinates are invalid.");
                return;
            }

            LocalizationBootstrapper.EnsureInitialized(settings.Language);

            var prayerTimesService = CreatePrayerTimesService(context);
            var days = await NotificationScheduleWindow.BuildAsync(prayerTimesService, settings, DateTime.Today, CancellationToken.None).ConfigureAwait(false);
            if (days.Count == 0) {
                Log.Warn(LogTag, "No upcoming days found while rescheduling after boot.");
                return;
            }

            var scheduler = new LocalNotificationScheduler(
                new PrayerSchedulePlanner(),
                new AppLogger(),
                new AndroidAlarmCapabilityService(new AppPermissionCenterService()),
                new NullWindowsNotificationQueueService());
            await scheduler.ScheduleAsync(days, settings, CancellationToken.None, requestPermissions: false).ConfigureAwait(false);
            Log.Info(LogTag, $"Rescheduled {days.Count} day(s) of notifications after boot.");
        } catch (Exception ex) {
            Log.Error(LogTag, $"Boot reschedule failed: {ex}");
        }
    }

    private static AppSettings LoadSettings() {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PrayAdFree",
            "app_settings.json");
        var store = new FileSettingsStore(path);
        var service = new SettingsService(store);
        return service.Load();
    }

    private static PrayerTimesService CreatePrayerTimesService(Context context) {
        var cacheDirectory = context.FilesDir?.AbsolutePath;
        if (string.IsNullOrWhiteSpace(cacheDirectory)) {
            cacheDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        // The same offline engine the app uses (MauiProgram registers SharedCorePrayerTimesClient). The online
        // Aladhan client gave different minutes, failed without network right after boot, and wrote its months
        // into the cache under the shared engine's key, so the app then showed and scheduled those times too.
        var client = new SharedCorePrayerTimesClient(new WebPrayerMonthFactory());
        var cache = new PrayerTimesCache(cacheDirectory!);
        return new PrayerTimesService(client, cache);
    }

    private static bool ShouldSchedule(AppSettings settings) {
        var hasFastingReminders = settings.FastingReminders.ImsakRemindersMinutes.Count > 0
            || settings.FastingReminders.IftarRemindersMinutes.Count > 0;
        var hasAdhanReminders = settings.Notifications.ReminderItems.Count > 0 || settings.Notifications.ReminderOffsetsMinutes.Count > 0;
        var hasDeferredReminder = settings.Notifications.PendingDeferredReminder?.NotifyTime > DateTime.Now;
        return settings.Notifications.EnableAdhan || hasFastingReminders || hasAdhanReminders || hasDeferredReminder == true;
    }

    private static bool HasValidCoordinates(double latitude, double longitude) {
        return latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180 &&
               !(Math.Abs(latitude) < 0.0001 && Math.Abs(longitude) < 0.0001);
    }
}
#endif

