using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using WithinPrayer.Core.Models;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

[Activity(Name = "crc6492f02da8c7ab2ff8.AlarmActivity", Theme = "@style/WithinPrayer.AlarmFullscreen",
    LaunchMode = LaunchMode.SingleTop,
    Exported = false,
    ExcludeFromRecents = true,
    NoHistory = true,
    ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public sealed class AlarmActivity : Activity {
    private const string LogTag = "WithinPrayer.Alarm";

    protected override void OnCreate(Bundle? savedInstanceState) {
        base.OnCreate(savedInstanceState);
        ConfigureForLockScreen();
        ForwardToReactHost(Intent, "OnCreate");
    }

    protected override void OnNewIntent(Intent? intent) {
        base.OnNewIntent(intent);
        if (intent != null) {
            Intent = intent;
        }

        ForwardToReactHost(intent, "OnNewIntent");
    }

    private void ConfigureForLockScreen() {
        if (OperatingSystem.IsAndroidVersionAtLeast(27)) {
            SetShowWhenLocked(true);
            SetTurnScreenOn(true);
        } else {
#pragma warning disable CS0618
            Window?.AddFlags(WindowManagerFlags.ShowWhenLocked | WindowManagerFlags.TurnScreenOn);
#pragma warning restore CS0618
        }

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn | WindowManagerFlags.DismissKeyguard);
    }

    private void ForwardToReactHost(Intent? source, string reason) {
        if (!TryGetAlarmPayload(source, out var payloadText)) {
            // No alarm in the intent: the system relaunched this activity on its own, for example
            // Samsung restarting the task's first activity after an app update. Just finishing would
            // close the whole app (the relaunch clears the task), so open the app normally instead.
            Log.Warn(LogTag, $"AlarmActivity payload missing reason={reason}; opening the app");
            OpenAppNormally();
            Finish();
            return;
        }

        AndroidAlarmFullscreenNotifier.Cancel(this);
        var target = new Intent(this, typeof(MainActivity));
        target.SetAction(AdhanPlaybackService.AndroidAlarmAction);
        target.PutExtra(AndroidAdhanAlarmScheduler.AlarmPayloadExtra, payloadText);
        target.AddFlags(ActivityFlags.NewTask | ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        StartActivity(target);
        Log.Info(LogTag, $"AlarmActivity forwarded to React host reason={reason}");
        Finish();
    }

    private void OpenAppNormally() {
        try {
            var target = new Intent(this, typeof(MainActivity));
            target.SetAction(Intent.ActionMain);
            target.AddCategory(Intent.CategoryLauncher);
            target.AddFlags(ActivityFlags.NewTask | ActivityFlags.ResetTaskIfNeeded);
            StartActivity(target);
        } catch (Exception ex) {
            Log.Warn(LogTag, $"AlarmActivity could not open the app: {ex.Message}");
        }
    }

    private static bool TryGetAlarmPayload(Intent? intent, out string payloadText) {
        payloadText = string.Empty;
        if (intent == null) {
            return false;
        }

        var directPayload = intent.GetStringExtra(AndroidAdhanAlarmScheduler.AlarmPayloadExtra);
        if (!string.IsNullOrWhiteSpace(directPayload) && AdhanAlarmPayload.TryParse(directPayload, out _)) {
            payloadText = directPayload;
            return true;
        }

        var keys = intent.Extras?.KeySet();
        if (keys == null) {
            return false;
        }

        foreach (var key in keys) {
            var text = intent.Extras?.Get(key)?.ToString();
            if (!string.IsNullOrWhiteSpace(text) && AdhanAlarmPayload.TryParse(text, out _)) {
                payloadText = text;
                return true;
            }
        }

        return false;
    }
}
