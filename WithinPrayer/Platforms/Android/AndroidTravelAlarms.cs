#if ANDROID
using Android.App;
using Android.Content;
using Android.Util;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// The Android side of <see cref="TravelAlarmRules"/>: remembers when the app last ran (to know what began while the
/// phone was off), limits how often a fresh position is asked for, and shows the silent "began N min ago" notice.
/// </summary>
internal static class AndroidTravelAlarms {
    private const string LogTag = "PrayTravel";
    private const string Store = "travel_alarms";
    private const string LastAliveKey = "last_alive_utc_ms";
    private const string LastFreshKey = "last_fresh_fix_utc_ms";
    private const string LastNoticeKey = "last_missed_notice";
    private const string ChannelId = "prayer_missed_v1";
    private const int NotificationId = 7_342;
    private static readonly TimeSpan FreshFixEvery = TimeSpan.FromMinutes(20);

    private static readonly string[] BootActions = [
        Intent.ActionBootCompleted, Intent.ActionLockedBootCompleted,
        "android.intent.action.QUICKBOOT_POWERON", "com.htc.intent.action.QUICKBOOT_POWERON"
    ];

    public static bool IsBoot(string reason) => BootActions.Any(action => reason.EndsWith(action, StringComparison.Ordinal));

    /// <summary>A fresh position after a boot or a clock change, and otherwise at most every 20 minutes.</summary>
    public static bool WantsFreshFix(Context context, string reason) {
        var force = IsBoot(reason) || reason.EndsWith(Intent.ActionTimezoneChanged, StringComparison.Ordinal);
        var last = Read(context, LastFreshKey);
        if (!force && last is { } at && DateTime.UtcNow - at < FreshFixEvery) return false;
        Write(context, LastFreshKey, DateTime.UtcNow);
        return true;
    }

    public static DateTime? LastAliveUtc(Context context) => Read(context, LastAliveKey);
    public static void MarkAlive(Context context) => Write(context, LastAliveKey, DateTime.UtcNow);

    public static DateTime? NextCheckUtc(AppSettings settings) {
        try {
            return TravelAlarmRules.NextCheckUtc(settings, DateTime.UtcNow, new WebPrayerMonthFactory().BuildDay);
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            return null; // no usable location yet
        }
    }

    /// <summary>Shows the notice when a prayer began without its alarm (once per prayer).</summary>
    public static void NotifyIfMissed(Context context, AppSettings current, AppSettings? previous, DateTime? offSinceUtc) {
        try {
            var missed = TravelAlarmRules.Missed(current, previous, DateTime.UtcNow, offSinceUtc, new WebPrayerMonthFactory().BuildDay);
            if (missed is null) return;
            var key = $"{missed.Prayer}:{missed.StartUtc:O}";
            if (string.Equals(Prefs(context)?.GetString(LastNoticeKey, null), key, StringComparison.Ordinal)) return;
            Prefs(context)?.Edit()?.PutString(LastNoticeKey, key)?.Apply();
            Show(context, current, missed);
        } catch (Exception exception) {
            Log.Warn(LogTag, $"Missed-prayer check skipped: {exception.Message}");
        }
    }

    private static void Show(Context context, AppSettings settings, TravelAlarmRules.PrayerWindow missed) {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
        LocalizationBootstrapper.EnsureInitialized(settings.Language);
        if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(ChannelId) == null) {
            var channel = new NotificationChannel(ChannelId, LocalizationManager.Translate("travelMissedChannel"), NotificationImportance.Low);
            channel.EnableVibration(false);
            channel.SetSound(null, null);
            manager.CreateNotificationChannel(channel);
        }

        var minutes = Math.Max(1, (int)(DateTime.UtcNow - missed.StartUtc).TotalMinutes);
        var prayer = LocalizationManager.TranslatePrayer(missed.Prayer);
        var time = missed.StartLocal.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var city = settings.Location.City?.Trim();
        var title = string.Format(LocalizationManager.Translate("travelMissedTitle"), prayer, minutes);
        var body = string.IsNullOrEmpty(city)
            ? string.Format(LocalizationManager.Translate("travelMissedBodyNoCity"), time)
            : string.Format(LocalizationManager.Translate("travelMissedBody"), time, city);

        var open = new Intent(context, typeof(MainActivity));
        open.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        var tap = PendingIntent.GetActivity(context, 73_420, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        var builder = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(context, ChannelId) : new Notification.Builder(context);
        builder.SetSmallIcon(context.ApplicationInfo?.Icon ?? global::Android.Resource.Drawable.IcDialogInfo)
            .SetContentTitle(title)
            .SetContentText(body)
            .SetAutoCancel(true)
            .SetOnlyAlertOnce(true)
            .SetWhen(new DateTimeOffset(DateTime.SpecifyKind(missed.StartUtc, DateTimeKind.Utc)).ToUnixTimeMilliseconds())
            .SetShowWhen(true)
            .SetCategory(Notification.CategoryReminder)
            .SetContentIntent(tap)
            // Gone when the prayer's time is over.
            .SetTimeoutAfter((long)Math.Max(60_000, (missed.EndUtc - DateTime.UtcNow).TotalMilliseconds));
        manager.Notify(NotificationId, builder.Build());
        Log.Info(LogTag, $"Missed prayer notice: {missed.Prayer} began {minutes} min ago");
    }

    private static ISharedPreferences? Prefs(Context context) {
        try {
            return context.GetSharedPreferences(Store, FileCreationMode.Private);
        } catch (Exception) {
            return null; // locked after boot: credential storage not open yet
        }
    }

    private static DateTime? Read(Context context, string key) {
        var value = Prefs(context)?.GetLong(key, 0) ?? 0;
        return value > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(value).UtcDateTime : null;
    }

    private static void Write(Context context, string key, DateTime utc) =>
        Prefs(context)?.Edit()?.PutLong(key, new DateTimeOffset(utc).ToUnixTimeMilliseconds())?.Apply();
}
#endif
