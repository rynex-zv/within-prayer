using Microsoft.Maui.ApplicationModel;
using Plugin.LocalNotification;
#if WINDOWS
using Microsoft.Windows.AppNotifications;
#endif
#if ANDROID
using Android.App;
using Android.Content;
using Android.Provider;
#endif

namespace WithinPrayer.Services;

public enum AppPermissionKind {
    Notifications,
    FullScreenIntents,
    DisplayOverApps,
    ExactAlarms,
    Location,
    /// <summary>Android "Allow all the time": widgets follow the user's GPS location while the app is closed.</summary>
    BackgroundLocation
}

public readonly record struct AppPermissionSnapshot(
    AppPermissionKind Kind,
    bool IsGranted,
    bool UsesSettingsFlow,
    bool IsCritical,
    bool IsSupported);

public sealed class AppPermissionCenterService : IAppPermissionCenterService {
    // No cache: the user can change any permission in system settings at any moment, and every check is a cheap
    // local OS query. A 30-second cache showed "not granted" after returning from settings (and vice versa).
    public async Task<IReadOnlyList<AppPermissionSnapshot>> GetSnapshotsAsync() {
        var items = new List<AppPermissionSnapshot> {
            new(AppPermissionKind.Notifications, await IsNotificationsGrantedAsync().ConfigureAwait(false), UsesSettingsFlow: false, IsCritical: true, IsSupported: IsNotificationsSupported()),
            new(AppPermissionKind.FullScreenIntents, await IsFullScreenIntentsGrantedAsync().ConfigureAwait(false), UsesSettingsFlow: true, IsCritical: false, IsSupported: IsFullScreenIntentsSupported()),
            new(AppPermissionKind.DisplayOverApps, await IsDisplayOverAppsGrantedAsync().ConfigureAwait(false), UsesSettingsFlow: true, IsCritical: false, IsSupported: IsDisplayOverAppsSupported()),
            new(AppPermissionKind.ExactAlarms, await IsExactAlarmsGrantedAsync().ConfigureAwait(false), UsesSettingsFlow: true, IsCritical: true, IsSupported: IsExactAlarmsSupported()),
            new(AppPermissionKind.Location, await IsLocationFullyGrantedAsync().ConfigureAwait(false), UsesSettingsFlow: false, IsCritical: false, IsSupported: IsLocationSupported()),
            new(AppPermissionKind.BackgroundLocation, IsBackgroundLocationGranted(), UsesSettingsFlow: true, IsCritical: false, IsSupported: IsBackgroundLocationSupported())
        };
        return items.Where(item => item.IsSupported).ToArray();
    }

    public async Task<AlarmPermissionState> GetAlarmPermissionStateAsync() {
        return new AlarmPermissionState(
            NotificationsGranted: await IsNotificationsGrantedAsync().ConfigureAwait(false),
            ExactAlarmsGranted: await IsExactAlarmsGrantedAsync().ConfigureAwait(false),
            FullScreenIntentsGranted: await IsFullScreenIntentsGrantedAsync().ConfigureAwait(false),
            DisplayOverAppsGranted: await IsDisplayOverAppsGrantedAsync().ConfigureAwait(false));
    }

    public async Task ResolveAsync(AppPermissionKind kind) {
        switch (kind) {
            case AppPermissionKind.Notifications:
                await ResolveNotificationsAsync().ConfigureAwait(false);
                return;
            case AppPermissionKind.FullScreenIntents:
                await OpenFullScreenIntentSettingsAsync().ConfigureAwait(false);
                return;
            case AppPermissionKind.DisplayOverApps:
                await OpenDisplayOverAppsSettingsAsync().ConfigureAwait(false);
                return;
            case AppPermissionKind.ExactAlarms:
                await OpenExactAlarmSettingsAsync().ConfigureAwait(false);
                return;
            case AppPermissionKind.Location:
                await ResolveLocationAsync().ConfigureAwait(false);
                return;
            case AppPermissionKind.BackgroundLocation:
                await ResolveBackgroundLocationAsync().ConfigureAwait(false);
                return;
        }
    }

    private static async Task<bool> IsNotificationsGrantedAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) {
            var status = await Permissions.CheckStatusAsync<Permissions.PostNotifications>().ConfigureAwait(false);
            return status == PermissionStatus.Granted;
        }
#endif
#if WINDOWS
        // Windows Settings > System > Notifications (all apps, or this app). Prayer toasts are silent when off.
        try {
            return AppNotificationManager.Default.Setting == AppNotificationSetting.Enabled;
        } catch {
            return false;
        }
#else
        return true;
#endif
    }

    private static bool IsNotificationsSupported() {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(33);
#else
        return true; // Windows: notification toggle in Windows Settings; iOS: notification authorization
#endif
    }

    // Never asks: on Windows the MAUI check itself shows the location prompt (see LocationPermissionStatus).
    private static async Task<bool> IsLocationGrantedAsync() =>
        await LocationPermissionStatus.CheckAsync().ConfigureAwait(false) == PermissionStatus.Granted;

    private static bool IsLocationSupported() => true;

    // The list shows location as done only with precise access on Android; approximate alone keeps the button, which
    // asks Android for the upgrade to precise.
    private static async Task<bool> IsLocationFullyGrantedAsync() {
#if ANDROID
        return AppLocationPermission.IsPreciseGranted();
#else
        return await IsLocationGrantedAsync().ConfigureAwait(false);
#endif
    }

    private static bool IsBackgroundLocationSupported() {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(29);
#else
        return false;
#endif
    }

    private static bool IsBackgroundLocationGranted() {
#if ANDROID
        var context = global::Android.App.Application.Context;
        return context != null && WithinPrayer.Platforms.Android.AndroidBackgroundLocation.HasPermission(context);
#else
        return true;
#endif
    }

    private static async Task ResolveBackgroundLocationAsync() {
#if ANDROID
        // Android asks for location while in use first; "Allow all the time" is a second step (on Android 11+ the
        // system opens its own location page for it).
        if (!await IsLocationGrantedAsync().ConfigureAwait(false)) {
            await RequestOrOpenSettingsAsync<AppLocationPermission>(global::Android.Manifest.Permission.AccessCoarseLocation).ConfigureAwait(false);
            return;
        }
        if (IsBackgroundLocationSupported() && !IsBackgroundLocationGranted()) {
            await RequestOrOpenSettingsAsync<BackgroundLocationPermission>(global::Android.Manifest.Permission.AccessBackgroundLocation).ConfigureAwait(false);
        }
#else
        await Task.CompletedTask.ConfigureAwait(false);
#endif
    }

#if ANDROID
    /// <summary>
    /// Shows Android's own prompt. After the person refused for good, Android shows nothing and answers at once, so
    /// the tap would do nothing; only then this tap (the person asked) opens the app's settings page. A refusal in
    /// the prompt itself is respected: nothing more opens.
    /// </summary>
    private static async Task RequestOrOpenSettingsAsync<TPermission>(string androidPermission)
        where TPermission : Permissions.BasePermission, new() {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var status = await MainThread.InvokeOnMainThreadAsync(Permissions.RequestAsync<TPermission>).ConfigureAwait(false);
        if (status == PermissionStatus.Granted) return;
        var answeredWithoutPrompt = clock.ElapsedMilliseconds < NoPromptThresholdMs;
        var canStillAsk = await MainThread.InvokeOnMainThreadAsync(() =>
            Platform.CurrentActivity?.ShouldShowRequestPermissionRationale(androidPermission) ?? false).ConfigureAwait(false);
        if (answeredWithoutPrompt && !canStillAsk) {
            await OpenAppSettingsAsync().ConfigureAwait(false);
        }
    }

    // No person answers a system prompt this fast; Android's immediate refusal takes a few dozen milliseconds.
    private const int NoPromptThresholdMs = 700;

    private sealed class BackgroundLocationPermission : Permissions.BasePlatformPermission {
        public BackgroundLocationPermission() { }

        public override (string androidPermission, bool isRuntime)[] RequiredPermissions =>
            [(global::Android.Manifest.Permission.AccessBackgroundLocation, true)];
    }
#endif

    private static Task<bool> IsExactAlarmsGrantedAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
            var context = global::Android.App.Application.Context;
            var manager = context?.GetSystemService(Context.AlarmService) as AlarmManager;
            return Task.FromResult(manager?.CanScheduleExactAlarms() ?? false);
        }
#endif
        return Task.FromResult(true);
    }

    private static bool IsExactAlarmsSupported() {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(31);
#else
        return false;
#endif
    }

    private static Task<bool> IsFullScreenIntentsGrantedAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) {
            var context = global::Android.App.Application.Context;
            var manager = context?.GetSystemService(Context.NotificationService) as NotificationManager;
            try {
                return Task.FromResult(manager?.CanUseFullScreenIntent() ?? false);
            } catch {
                return Task.FromResult(false);
            }
        }
#endif
        return Task.FromResult(true);
    }

    private static bool IsFullScreenIntentsSupported() {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(34);
#else
        return false;
#endif
    }

    private static Task<bool> IsDisplayOverAppsGrantedAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) {
            var context = global::Android.App.Application.Context;
            return Task.FromResult(context != null && Settings.CanDrawOverlays(context));
        }
#endif
        return Task.FromResult(true);
    }

    private static bool IsDisplayOverAppsSupported() {
#if ANDROID
        return OperatingSystem.IsAndroidVersionAtLeast(23);
#else
        return false;
#endif
    }

    private static async Task ResolveNotificationsAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(33)) {
            await RequestOrOpenSettingsAsync<Permissions.PostNotifications>(global::Android.Manifest.Permission.PostNotifications).ConfigureAwait(false);
            return;
        }
#endif
#if WINDOWS
        // Windows has no runtime prompt: open the notification settings page.
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
        return;
#else
        await MainThread.InvokeOnMainThreadAsync(() => LocalNotificationCenter.Current.RequestNotificationPermission())
            .ConfigureAwait(false);
#endif
    }

    private static async Task ResolveLocationAsync() {
#if ANDROID
        await RequestOrOpenSettingsAsync<AppLocationPermission>(global::Android.Manifest.Permission.AccessFineLocation).ConfigureAwait(false);
#else
        var status = await MainThread.InvokeOnMainThreadAsync(
            Permissions.RequestAsync<AppLocationPermission>).ConfigureAwait(false);
        if (status == PermissionStatus.Granted) {
            return;
        }

#if WINDOWS
        // Location is a Windows privacy switch, not an app prompt.
        await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-location"));
#else
        await OpenAppSettingsAsync().ConfigureAwait(false);
#endif
#endif
    }

    private static Task OpenAppSettingsAsync() {
        return MainThread.InvokeOnMainThreadAsync(() => {
            AppInfo.Current.ShowSettingsUI();
            return Task.CompletedTask;
        });
    }

    private static Task OpenExactAlarmSettingsAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
            return MainThread.InvokeOnMainThreadAsync(() => {
                var context = global::Android.App.Application.Context;
                if (context == null) {
                    AppInfo.Current.ShowSettingsUI();
                    return Task.CompletedTask;
                }

#pragma warning disable CA1416
                var intent = new Intent(Settings.ActionRequestScheduleExactAlarm);
#pragma warning restore CA1416
                intent.SetData(global::Android.Net.Uri.Parse($"package:{context.PackageName}"));
                intent.AddFlags(ActivityFlags.NewTask);
                context.StartActivity(intent);
                return Task.CompletedTask;
            });
        }
#endif
        return OpenAppSettingsAsync();
    }

    private static Task OpenFullScreenIntentSettingsAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(34)) {
            return MainThread.InvokeOnMainThreadAsync(() => {
                var context = global::Android.App.Application.Context;
                if (context == null) {
                    AppInfo.Current.ShowSettingsUI();
                    return Task.CompletedTask;
                }

                try {
#pragma warning disable CA1416
                    var intent = new Intent(Settings.ActionManageAppUseFullScreenIntent);
#pragma warning restore CA1416
                    intent.SetData(global::Android.Net.Uri.Parse($"package:{context.PackageName}"));
                    intent.AddFlags(ActivityFlags.NewTask);
                    context.StartActivity(intent);
                } catch {
                    AppInfo.Current.ShowSettingsUI();
                }

                return Task.CompletedTask;
            });
        }
#endif
        return OpenAppSettingsAsync();
    }

    private static Task OpenDisplayOverAppsSettingsAsync() {
#if ANDROID
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) {
            return MainThread.InvokeOnMainThreadAsync(() => {
                var context = global::Android.App.Application.Context;
                if (context == null) {
                    AppInfo.Current.ShowSettingsUI();
                    return Task.CompletedTask;
                }

                try {
#pragma warning disable CA1416
                    var intent = new Intent(Settings.ActionManageOverlayPermission);
#pragma warning restore CA1416
                    intent.SetData(global::Android.Net.Uri.Parse($"package:{context.PackageName}"));
                    intent.AddFlags(ActivityFlags.NewTask);
                    context.StartActivity(intent);
                } catch {
                    AppInfo.Current.ShowSettingsUI();
                }

                return Task.CompletedTask;
            });
        }
#endif
        return OpenAppSettingsAsync();
    }
}
