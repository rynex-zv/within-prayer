#if ANDROID
using Android.App;
using Android.Content;
using Android.OS;
using WithinPrayer.Core.Models;
using WithinPrayer.Services;

[assembly: UsesPermission("android.permission.POST_PROMOTED_NOTIFICATIONS")]

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// "Next prayer on the lock screen": a silent, always-on notification with the next prayer, its time and a live
/// countdown. Unlike lock-screen widgets (which each phone maker allows or not), a notification shows on the lock
/// screen of every Android phone. On Android 16+ it asks to be a Live Update (status-bar chip, Samsung Now Bar).
/// Refreshed by <see cref="WidgetUpdateCoordinator"/> at every prayer boundary, on boot, and when settings change.
/// </summary>
internal static class PrayerStatusNotification {
    private const string ChannelId = "prayer_status_v1";
    private const int NotificationId = 7_341;

    public static bool IsEnabled(AppSettings settings) => settings.Notifications.NextPrayerOnLockScreen;

    public static void Update(Context context, AppSettings settings, WidgetProjection? projection) {
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager) return;
        if (!IsEnabled(settings) || projection is not { Status: "ready" } || string.IsNullOrEmpty(projection.NextPrayerName)) {
            manager.Cancel(NotificationId);
            return;
        }

        try {
            if (OperatingSystem.IsAndroidVersionAtLeast(26) && manager.GetNotificationChannel(ChannelId) == null) {
                var channel = new NotificationChannel(ChannelId, LocalizationManager.Translate("lockScreenStatusChannel"), NotificationImportance.Low) {
                    LockscreenVisibility = NotificationVisibility.Public
                };
                channel.SetShowBadge(false);
                channel.EnableVibration(false);
                channel.SetSound(null, null);
                manager.CreateNotificationChannel(channel);
            }

            var open = new Intent(context, typeof(MainActivity));
            open.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
            var tap = PendingIntent.GetActivity(context, 73_410, open, PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

            var builder = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(context, ChannelId) : new Notification.Builder(context);
            builder.SetSmallIcon(context.ApplicationInfo?.Icon ?? global::Android.Resource.Drawable.IcDialogInfo)
                .SetContentTitle($"{projection.NextPrayerName}  {projection.NextPrayerTime}")
                .SetContentText(string.IsNullOrEmpty(projection.HijriDate) ? LocalizationManager.Translate("nextPrayer") : projection.HijriDate)
                .SetOngoing(true)
                .SetOnlyAlertOnce(true)
                .SetShowWhen(true)
                .SetVisibility(NotificationVisibility.Public)
                .SetCategory(Notification.CategoryStatus)
                .SetContentIntent(tap);

            var nextAt = projection.NextPrayerAtUnixMilliseconds;
            if (nextAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) {
                builder.SetWhen(nextAt).SetUsesChronometer(true);
                if (OperatingSystem.IsAndroidVersionAtLeast(24)) builder.SetChronometerCountDown(true);
            }

            // Android 16 Live Update request (Notification.EXTRA_REQUEST_PROMOTED_ONGOING) and its status-bar chip text.
            var extras = new Bundle();
            extras.PutBoolean("android.requestPromotedOngoing", true);
            extras.PutString("android.shortCriticalText", projection.NextPrayerTime);
            builder.AddExtras(extras);

            manager.Notify(NotificationId, builder.Build());
        } catch (Exception exception) {
            global::Android.Util.Log.Error("WithinPrayer.Status", exception.ToString());
        }
    }
}
#endif
