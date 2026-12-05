#if ANDROID
using Android.App;
using Android.Content;

namespace Pray_Ad_Free.Platforms.Android;

// Always enabled: it also refreshes the lock-screen "next prayer" notification (PrayerStatusNotification).
[BroadcastReceiver(Enabled = true, Exported = false)]
public sealed class WidgetRefreshReceiver : BroadcastReceiver {
    public override void OnReceive(Context? context, Intent? intent) {
        if (context == null || !string.Equals(intent?.Action, WidgetUpdateCoordinator.RefreshAction, StringComparison.Ordinal)) {
            return;
        }

        WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, "Alarm");
    }
}
#endif
