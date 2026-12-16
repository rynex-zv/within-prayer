using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using AndroidX.Activity;
using MauiWebber;
using Microsoft.Maui.Controls;
using Plugin.LocalNotification;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Platforms.Android;
using WithinPrayer.Services;
using AndroidColor = Android.Graphics.Color;

namespace WithinPrayer;

[Activity(Name = "crc641e120a183c1ca61e.MainActivity", Theme = "@style/WithinPrayer.StartTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density | ConfigChanges.Locale | ConfigChanges.LayoutDirection)]
public class MainActivity : MauiAppCompatActivity {
    private const string BackLogTag = "WithinPrayer.Back";
    private const string WindowLogTag = "WithinPrayer.Window";
    private const string AlarmLogTag = "WithinPrayer.Alarm";
    private static readonly object AlarmIntentLock = new();
    private static string? _lastAlarmPayload;
    private static DateTime _lastAlarmPayloadUtc;
    private bool _handlingBack;
    private bool _alarmFullscreenEnabled;

    protected override void OnCreate(Bundle? savedInstanceState) {
        StartupTiming.Mark("Activity create");
        // Edge-to-edge on every Android version, as Android 15+ already does for this target: the bars are see-through
        // and the page pads itself (env(safe-area-inset-*)). EnsureOpaqueWindow then picks the icon colour.
        EdgeToEdge.Enable(this);
        base.OnCreate(savedInstanceState);
        StartupTiming.Mark("Activity created");
        ScheduleOpaqueWindowCheck("OnCreate");
        OnBackPressedDispatcher.AddCallback(this, new ShellBackPressedCallback(this));
        NotifyNotificationIntent(Intent);
        HandleAlarmPresentationIntent(Intent);
        HandleAdhanControlIntent(Intent);
        HandleWidgetRouteIntent(Intent);
        ApplyAppLocale();
        LocalizationManager.LanguageChanged -= OnAppLanguageChanged;
        LocalizationManager.LanguageChanged += OnAppLanguageChanged;
    }

    private void OnAppLanguageChanged(object? sender, EventArgs e) => RunOnUiThread(ApplyAppLocale);

    /// <summary>
    /// Tells Android the app's own language (Android 13+ per-app language), so what the system draws from the app's
    /// resources — widget names and previews in the widget pickers, the lock-screen editor — uses the language chosen
    /// in the app rather than the phone's. "Automatic" clears it and follows the phone.
    /// </summary>
    private void ApplyAppLocale() {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || GetSystemService(LocaleService) is not global::Android.App.LocaleManager locales) return;
        try {
            var language = AndroidWidgetEnvironment.LoadSettings().Language;
            var wanted = string.IsNullOrWhiteSpace(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase)
                ? global::Android.OS.LocaleList.EmptyLocaleList
                : global::Android.OS.LocaleList.ForLanguageTags(language);
            if (!Equals(locales.ApplicationLocales, wanted)) locales.ApplicationLocales = wanted;
        } catch (Exception exception) {
            global::Android.Util.Log.Warn("WithinPrayer.Locale", exception.ToString());
        }
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig) {
        base.OnConfigurationChanged(newConfig);
        // Light/dark switches without recreating the activity (ConfigChanges.UiMode): match the status bar icons.
        ScheduleOpaqueWindowCheck("OnConfigurationChanged");
    }

    protected override void OnResume() {
        base.OnResume();
        ScheduleOpaqueWindowCheck("OnResume");
    }

    public override void OnWindowFocusChanged(bool hasFocus) {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) {
            ScheduleOpaqueWindowCheck("OnWindowFocusChanged");
        }
    }

    protected override void OnNewIntent(Intent? intent) {
        base.OnNewIntent(intent);
        if (intent != null) {
            Intent = intent;
        }
        NotifyNotificationIntent(intent);
        HandleAlarmPresentationIntent(intent);
        HandleAdhanControlIntent(intent);
        HandleWidgetRouteIntent(intent);
    }

    /// <summary>A home-screen widget tap: open the app on that widget's page (Home, Qibla, Qada, a qada session).</summary>
    private static void HandleWidgetRouteIntent(Intent? intent) {
        var route = intent?.GetStringExtra(AndroidHomeWidgetRenderer.RouteExtra);
        if (string.IsNullOrEmpty(route) || !route.StartsWith('/')) return;
        intent!.RemoveExtra(AndroidHomeWidgetRenderer.RouteExtra);
        _ = Task.Run(async () => {
            try {
                var page = await WithinPrayer.Services.AdhanPlaybackService.WaitForMauiWebberPageAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false);
                if (page != null) await page.NavigateToRouteAsync(route, TimeSpan.FromSeconds(12)).ConfigureAwait(false);
            } catch (Exception exception) {
                global::Android.Util.Log.Warn("WithinPrayer.Widget", $"Open {route}: {exception.Message}");
            }
        });
    }

    private void ScheduleOpaqueWindowCheck(string reason) {
        EnsureOpaqueWindow(reason);

        _ = Task.Run(async () => {
            await Task.Delay(250).ConfigureAwait(false);
            RunOnUiThread(() => EnsureOpaqueWindow($"{reason}:250ms"));
            await Task.Delay(750).ConfigureAwait(false);
            RunOnUiThread(() => EnsureOpaqueWindow($"{reason}:1000ms"));
        });
    }

    /// <summary>The app theme changed: the status bar icons follow it (see EnsureOpaqueWindow).</summary>
    public void OnAppThemeApplied() => RunOnUiThread(() => EnsureOpaqueWindow("theme"));

    /// <summary>Light or dark as the user chose in the app; "follow the phone" falls back to the phone setting.</summary>
    private bool AppIsDark() => Microsoft.Maui.Controls.Application.Current?.UserAppTheme switch {
        AppTheme.Dark => true,
        AppTheme.Light => false,
        _ => (Resources?.Configuration?.UiMode & global::Android.Content.Res.UiMode.NightMask) == global::Android.Content.Res.UiMode.NightYes
    };

    /// <summary>The app background (light or dark, as the user chose: see ThemeManager.ApplyAndroidNightMode).</summary>
    private AndroidColor StartBackground() {
        var dark = AppIsDark();
        return dark ? AndroidColor.Rgb(0x01, 0x15, 0x1B) : AndroidColor.Rgb(0xFD, 0xFA, 0xF1);
    }

    private void EnsureOpaqueWindow(string reason) {
        try {
            var window = Window;
            if (window == null) {
                return;
            }

            var background = StartBackground();
            window.SetBackgroundDrawable(new ColorDrawable(background));

            var attributes = window.Attributes;
            if (attributes != null && Math.Abs(attributes.Alpha - 1f) > 0.001f) {
                attributes.Alpha = 1f;
                window.Attributes = attributes;
            }

            if (window.DecorView != null) {
                window.DecorView.Alpha = 1f;
                window.DecorView.SetBackgroundColor(background);
                // The page shows through the see-through status bar: dark icons
                // on a light page, light icons on a dark one. Android allows only those two icon colours.
                // The app theme decides, not the phone: a light app on a phone in dark mode needs dark icons.
                var dark = AppIsDark();
                var insets = AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView);
                if (insets != null && insets.AppearanceLightStatusBars == dark) insets.AppearanceLightStatusBars = !dark;
            }

            Log.Debug(WindowLogTag, $"EnsureOpaqueWindow reason={reason};alpha={window.Attributes?.Alpha}");
        } catch (Exception ex) {
            Log.Warn(WindowLogTag, $"EnsureOpaqueWindow failed reason={reason}: {ex}");
        }
    }

    private async Task HandleBackPressedAsync() {
        if (_handlingBack) {
            Log.Debug(BackLogTag, "Ignoring re-entrant back press.");
            return;
        }

        _handlingBack = true;
        try {
            var handled = await TryHandleShellBackAsync().ConfigureAwait(true);
            Log.Debug(BackLogTag, $"TryHandleShellBackAsync handled={handled}");
            if (!handled) {
                MoveTaskToBack(true);
            }
        } catch (Exception ex) {
            Log.Warn(BackLogTag, $"Back handling failed: {ex}");
            MoveTaskToBack(true);
        } finally {
            _handlingBack = false;
        }
    }

    private static void NotifyNotificationIntent(Intent? intent) {
        if (intent == null || IsAlarmIntent(intent)) {
            return;
        }

        try {
            LocalNotificationCenter.NotifyNotificationTapped(intent);
        } catch {
        }
    }

    private void HandleAlarmPresentationIntent(Intent? intent) {
        var action = intent?.Action ?? "<null>";
        var directPayload = intent?.GetStringExtra(AndroidAdhanAlarmScheduler.AlarmPayloadExtra);
        var parsed = TryGetAlarmPayload(intent, out var payloadText, out _);
        Log.Info(
            AlarmLogTag,
            $"MainActivity.Intent receivedAtUtc={DateTime.UtcNow:O} action={action} directPayloadLength={directPayload?.Length ?? 0} parsed={parsed}");
        if (!parsed) {
            return;
        }

        Log.Info(AlarmLogTag, $"MainActivity.Intent dispatch payloadLength={payloadText.Length}");
        AndroidAlarmFullscreenNotifier.Cancel(this);
        TryEnableAlarmFullscreenPresentation();
        DispatchAlarmIntent(payloadText);
    }

    private static bool IsAlarmIntent(Intent intent) {
        if (string.Equals(intent.Action, AdhanPlaybackService.AndroidAlarmAction, StringComparison.Ordinal)) {
            return true;
        }

        var directPayload = intent.GetStringExtra(AndroidAdhanAlarmScheduler.AlarmPayloadExtra);
        if (!string.IsNullOrWhiteSpace(directPayload) && AdhanAlarmPayload.TryParse(directPayload, out _)) {
            return true;
        }

        var extras = intent.Extras;
        if (extras == null) {
            return false;
        }

        var keys = extras.KeySet();
        if (keys == null) {
            return false;
        }

        foreach (var key in keys) {
            if (string.IsNullOrWhiteSpace(key)) {
                continue;
            }

            var value = extras.Get(key);
            var text = value?.ToString();
            if (!string.IsNullOrWhiteSpace(text) && AdhanAlarmPayload.TryParse(text, out _)) {
                return true;
            }
        }

        return false;
    }

    private static bool TryGetAlarmPayload(Intent? intent, out string payloadText, out AdhanAlarmPayload payload) {
        payloadText = string.Empty;
        payload = default;
        if (intent == null || !IsAlarmIntent(intent)) {
            return false;
        }

        var directPayload = intent.GetStringExtra(AndroidAdhanAlarmScheduler.AlarmPayloadExtra);
        if (!string.IsNullOrWhiteSpace(directPayload) && AdhanAlarmPayload.TryParse(directPayload, out payload)) {
            payloadText = directPayload;
            return true;
        }

        var extras = intent.Extras;
        if (extras == null) {
            return false;
        }

        var keys = extras.KeySet();
        if (keys == null) {
            return false;
        }

        foreach (var key in keys) {
            if (string.IsNullOrWhiteSpace(key)) {
                continue;
            }

            var text = extras.Get(key)?.ToString();
            if (!string.IsNullOrWhiteSpace(text) && AdhanAlarmPayload.TryParse(text, out payload)) {
                payloadText = text;
                return true;
            }
        }

        return false;
    }

    private static void DispatchAlarmIntent(string payloadText) {
        if (string.IsNullOrWhiteSpace(payloadText)) {
            Log.Warn(AlarmLogTag, "MainActivity.Dispatch rejected empty payload");
            return;
        }

        if (!ShouldDispatchAlarmPayload(payloadText)) {
            Log.Info(AlarmLogTag, "MainActivity.Dispatch ignored duplicate payload");
            return;
        }

        Log.Info(AlarmLogTag, "MainActivity.Dispatch enqueue");
        AndroidAlarmLaunchCoordinator.Enqueue(payloadText);
        AndroidAlarmLaunchCoordinator.TryDispatchPending("MainActivity");
    }

    private static bool ShouldDispatchAlarmPayload(string payloadText) {
        lock (AlarmIntentLock) {
            var now = DateTime.UtcNow;
            if (string.Equals(_lastAlarmPayload, payloadText, StringComparison.Ordinal) &&
                now - _lastAlarmPayloadUtc < TimeSpan.FromSeconds(5)) {
                return false;
            }

            _lastAlarmPayload = payloadText;
            _lastAlarmPayloadUtc = now;
            return true;
        }
    }

    private void TryEnableAlarmFullscreenPresentation() {
        try {
            _alarmFullscreenEnabled = true;
            TryWakeScreenForAlarm();

            if (OperatingSystem.IsAndroidVersionAtLeast(27)) {
                SetShowWhenLocked(true);
                SetTurnScreenOn(true);
            } else {
#pragma warning disable CS0618
                Window?.AddFlags(
                    WindowManagerFlags.ShowWhenLocked |
                    WindowManagerFlags.TurnScreenOn);
#pragma warning restore CS0618
            }

            Window?.AddFlags(
                WindowManagerFlags.KeepScreenOn |
                WindowManagerFlags.DismissKeyguard);

            // Full screen for the alarm: hide both bars (a swipe brings them back for a moment), on every Android version.
            if (Window is { } window && window.DecorView is { } decor &&
                AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor) is { } bars) {
                bars.Hide(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
                bars.SystemBarsBehavior = AndroidX.Core.View.WindowInsetsControllerCompat.BehaviorShowTransientBarsBySwipe;
            }
        } catch {
        }
    }

    internal bool DismissAlarmScreen() {
        var movedToBack = MoveTaskToBack(true);

        if (!_alarmFullscreenEnabled) {
            return movedToBack;
        }

        _alarmFullscreenEnabled = false;
        if (OperatingSystem.IsAndroidVersionAtLeast(27)) {
            SetShowWhenLocked(false);
            SetTurnScreenOn(false);
        } else {
#pragma warning disable CS0618
            Window?.ClearFlags(WindowManagerFlags.ShowWhenLocked | WindowManagerFlags.TurnScreenOn);
#pragma warning restore CS0618
        }

        if (Window is { } window) {
            window.ClearFlags(WindowManagerFlags.KeepScreenOn | WindowManagerFlags.DismissKeyguard);
            if (window.DecorView is { } decor) {
                AndroidX.Core.View.WindowCompat.GetInsetsController(window, decor)
                    ?.Show(AndroidX.Core.View.WindowInsetsCompat.Type.SystemBars());
            }
        }
        return movedToBack;
    }

    private void TryWakeScreenForAlarm() {
        try {
            if (GetSystemService(PowerService) is not PowerManager powerManager) {
                return;
            }

#pragma warning disable CS0618
            using var wakeLock = powerManager.NewWakeLock(
                WakeLockFlags.ScreenBright | WakeLockFlags.AcquireCausesWakeup,
                "WithinPrayer:AlarmWake");
#pragma warning restore CS0618
            wakeLock?.Acquire(15_000);
        } catch {
        }
    }

    private static void HandleAdhanControlIntent(Intent? intent) {
        if (intent == null || !string.Equals(intent.Action, AdhanPlaybackService.AndroidControlAction, StringComparison.Ordinal)) {
            return;
        }

        var actionId = intent.GetIntExtra(AdhanPlaybackService.AndroidControlActionIdExtra, int.MinValue);
        if (actionId == int.MinValue) {
            return;
        }

        _ = Task.Run(async () => {
            try {
                if (App.Services?.GetService(typeof(IAdhanPlaybackService)) is not IAdhanPlaybackService playbackService) {
                    return;
                }

                if (playbackService is AdhanPlaybackService concrete) {
                    await concrete.HandleControlActionAsync(actionId).ConfigureAwait(false);
                    return;
                }

                if (actionId == AdhanPlaybackService.StopActionId ||
                    actionId == AdhanPlaybackService.AndroidDismissControlActionId) {
                    await playbackService.StopAsync().ConfigureAwait(false);
                }
            } catch {
            }
        });
    }

    private static async Task<bool> TryHandleShellBackAsync() {
        var shell = Shell.Current;
        if (shell == null) {
            Log.Debug(BackLogTag, "Shell.Current is null.");
            return false;
        }

        var currentSection = shell.CurrentItem?.CurrentItem;
        var sectionContentRoute = currentSection?.CurrentItem?.Route ?? string.Empty;
        var sectionStackCount = currentSection?.Navigation?.NavigationStack.Count ?? 0;
        var modalStackCount = currentSection?.Navigation?.ModalStack.Count ?? shell.Navigation.ModalStack.Count;
        var currentLocation = shell.CurrentState?.Location?.OriginalString ?? string.Empty;

        Log.Debug(
            BackLogTag,
            $"route={sectionContentRoute};location={currentLocation};sectionStack={sectionStackCount};modals={modalStackCount}");

        if (TryGetCurrentMauiWebberPage(shell, currentSection) is { } webPage &&
            await webPage.TryHandleBackNavigationAsync().ConfigureAwait(true)) {
            Log.Debug(BackLogTag, "Handled by MauiWebber navigation.");
            return true;
        }

        if (modalStackCount > 0) {
            Log.Debug(BackLogTag, "Popping modal page.");
            await shell.Navigation.PopModalAsync(true);
            return true;
        }

        if (sectionStackCount > 1) {
            Log.Debug(BackLogTag, "Popping section navigation page.");
            await currentSection!.Navigation.PopAsync(true);
            return true;
        }

        var activeTabRoute = sectionContentRoute;
        if (!string.Equals(activeTabRoute, "today", StringComparison.OrdinalIgnoreCase)) {
            Log.Debug(BackLogTag, $"Switching tab to today from {activeTabRoute}.");
            await shell.GoToAsync("//today");
            return true;
        }

        Log.Debug(BackLogTag, "No shell back action available.");
        return false;
    }

    private static MauiWebberPage? TryGetCurrentMauiWebberPage(Shell shell, ShellSection? currentSection) {
        var sectionStack = currentSection?.Navigation?.NavigationStack;
        if (sectionStack?.Count > 0 && sectionStack[^1] is MauiWebberPage sectionWebPage) {
            return sectionWebPage;
        }

        var shellStack = shell.Navigation?.NavigationStack;
        if (shellStack?.Count > 0 && shellStack[^1] is MauiWebberPage shellWebPage) {
            return shellWebPage;
        }

        return shell.CurrentPage as MauiWebberPage;
    }

    private sealed class ShellBackPressedCallback : OnBackPressedCallback {
        private readonly MainActivity _activity;

        public ShellBackPressedCallback(MainActivity activity) : base(true) {
            _activity = activity;
        }

        public override void HandleOnBackPressed() {
            _ = _activity.HandleBackPressedAsync();
        }
    }
}
