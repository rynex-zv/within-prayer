#if ANDROID
using Android.App;
using Android.Content;

namespace WithinPrayer.Platforms.Android;

// Always enabled: it also refreshes the lock-screen "next prayer" notification (PrayerStatusNotification).
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.WidgetRefreshReceiver", Enabled = true, Exported = false)]
public sealed class WidgetRefreshReceiver : BroadcastReceiver {
    public override void OnReceive(Context? context, Intent? intent) {
        if (context == null || !string.Equals(intent?.Action, WidgetUpdateCoordinator.RefreshAction, StringComparison.Ordinal)) {
            return;
        }

        WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, "Alarm");
    }
}
#endif
