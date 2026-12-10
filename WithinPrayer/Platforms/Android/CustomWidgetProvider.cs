#if ANDROID
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.OS;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// "My widget": shows one of the widgets the user made in Settings → Widgets (a Home card with pieces switched off and
/// its own colors). Placing it opens <see cref="CustomWidgetConfigureActivity"/> to choose which one; "Add to home
/// screen" in the app places it directly (<see cref="CustomWidgetPinning"/>). Assignment: "android:custom:{id}".
/// </summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.CustomWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_custom_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.CustomWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_custom_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate, ActionPinned])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_custom_info")]
public sealed class CustomWidgetProvider : AppWidgetProvider {
    internal const string ActionPinned = "com.rynex.withinprayer.widget.CUSTOM_PINNED";
    internal const string ProfileExtra = "com.rynex.withinprayer.widget.PROFILE";

    internal static string InstanceId(int appWidgetId) => $"android:custom:{appWidgetId}";

    internal static bool Owns(AppWidgetManager manager, int appWidgetId) =>
        manager.GetAppWidgetInfo(appWidgetId)?.Provider?.ClassName?.EndsWith(nameof(CustomWidgetProvider), StringComparison.Ordinal) == true;

    public override void OnReceive(Context? context, Intent? intent) {
        if (context != null && intent?.Action == ActionPinned) {
            // The launcher placed a widget the app asked for: show the widget the user picked in the app.
            var appWidgetId = intent.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, AppWidgetManager.InvalidAppwidgetId);
            var profileId = intent.GetStringExtra(ProfileExtra);
            if (appWidgetId != AppWidgetManager.InvalidAppwidgetId && !string.IsNullOrEmpty(profileId)) {
                Assign(appWidgetId, profileId);
                WidgetUpdateCoordinator.RequestImmediateRefresh(context, "CustomWidgetPinned");
            }
            return;
        }
        base.OnReceive(context, intent);
    }

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, "CustomWidgetUpdate");
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, Bundle? newOptions) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, "CustomWidgetResize");
    }

    public override void OnDeleted(Context? context, int[]? appWidgetIds) {
        if (appWidgetIds == null) return;
        var profiles = AndroidWidgetEnvironment.CreateWidgetProfileService();
        foreach (var id in appWidgetIds) profiles.Unassign(InstanceId(id));
    }

    internal static void Assign(int appWidgetId, string profileId) {
        AndroidWidgetEnvironment.CreateWidgetProfileService().Assign(new WidgetInstanceAssignment {
            InstanceId = InstanceId(appWidgetId),
            ProfileId = profileId,
            Platform = WidgetPlatform.Android,
            Surface = WidgetSurface.Home,
            Family = WidgetFamily.Small
        });
    }

    /// <summary>Draws each placed "My widget" with the widget the user chose (the next-prayer card until one is chosen).</summary>
    internal static async Task UpdateWidgetsAsync(Context context, AppWidgetManager manager, int[] appWidgetIds, AndroidPrayerWidgetData? prayerData) {
        if (appWidgetIds.Length == 0) return;
        var document = AndroidWidgetEnvironment.CreateWidgetProfileService().Snapshot();
        var settings = AndroidWidgetEnvironment.LoadSettings();
        await AndroidWidgetEnvironment.InitializeLocalizationAsync(settings).ConfigureAwait(false);
        TasbihWidgetStateStore? tasbih = null;
        foreach (var appWidgetId in appWidgetIds) {
            var profileId = document.Assignments.FirstOrDefault(item => item.InstanceId == InstanceId(appWidgetId))?.ProfileId;
            var profile = document.Profiles.FirstOrDefault(item => item.Id == profileId && !item.IsBuiltIn);
            var kind = AndroidHomeWidgetRenderer.KindFor(profile?.Template ?? WidgetTemplateKind.NextPrayer);
            WidgetProjection projection;
            (projection, prayerData, tasbih) = await ProjectionAsync(context, kind, settings, appWidgetId, prayerData, tasbih).ConfigureAwait(false);
            AndroidHomeWidgetRenderer.Update(context, manager, appWidgetId, kind, projection, prayerData?.Settings ?? settings, profile);
        }
    }

    /// <summary>The data a widget of this kind shows (prayer data and the tasbih store are loaded once and passed on).</summary>
    internal static async Task<(WidgetProjection Projection, AndroidPrayerWidgetData? PrayerData, TasbihWidgetStateStore? Tasbih)> ProjectionAsync(
        Context context, HomeWidgetKind kind, AppSettings settings, int appWidgetId, AndroidPrayerWidgetData? prayerData, TasbihWidgetStateStore? tasbih) {
        WidgetProjection projection;
        switch (kind) {
            case HomeWidgetKind.Tasbih:
                projection = TasbihWidgetProvider.BuildProjection(tasbih ??= AndroidWidgetEnvironment.CreateTasbihStateStore(), settings, appWidgetId);
                break;
            case HomeWidgetKind.Qada:
                projection = QadaWidgetProvider.BuildProjection(settings);
                break;
            case var picture when AndroidHomeWidgetRenderer.IsPicture(picture): {
                // Qada tracker cards, calendar and moon need no prayer times; ruler and sun path do.
                var language = AppShellService.ResolveLanguage(settings.Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
                WidgetProjection basis;
                if (AndroidHomeWidgetRenderer.NeedsPrayerTimes(picture)) {
                    prayerData ??= await AndroidWidgetEnvironment.LoadPrayerDataAsync(context, DateTime.Now).ConfigureAwait(false);
                    basis = prayerData?.Projection ?? new WidgetProjection { Status = "error", Error = "Prayer data is unavailable.", Language = language, IsRtl = WebCatalog.IsRtl(language) };
                } else {
                    basis = new WidgetProjection { Language = language, IsRtl = WebCatalog.IsRtl(language) };
                }
                projection = WidgetCardData.Apply(basis, settings, LocationClock.Now(settings, DateTime.UtcNow), language);
                break;
            }
            default:
                prayerData ??= await AndroidWidgetEnvironment.LoadPrayerDataAsync(context, DateTime.Now).ConfigureAwait(false);
                projection = prayerData?.Projection ?? new WidgetProjection { Status = "error", Error = "Prayer data is unavailable." };
                break;
        }
        return (projection, prayerData, tasbih);
    }
}

/// <summary>Asks the launcher to place a "My widget" showing the given widget (Android 8+, if the launcher allows it).</summary>
internal static class CustomWidgetPinning {
    public static async Task<bool> RequestAsync(string profileId) {
        var context = global::Android.App.Application.Context;
        var manager = AppWidgetManager.GetInstance(context);
        if (string.IsNullOrEmpty(profileId) || manager == null || !OperatingSystem.IsAndroidVersionAtLeast(26)) return false;
        if (!manager.IsRequestPinAppWidgetSupported) {
            // Some launchers refuse while their home screen layout is locked; the app then shows the manual steps.
            global::Android.Util.Log.Info("PrayWidgets", "Pin request: the launcher does not accept pinned widgets.");
            return false;
        }
        var callback = new Intent(context, typeof(CustomWidgetProvider));
        callback.SetAction(CustomWidgetProvider.ActionPinned);
        callback.PutExtra(CustomWidgetProvider.ProfileExtra, profileId);
        // Mutable: the launcher adds the new widget's id to this intent.
        var flags = PendingIntentFlags.UpdateCurrent | (OperatingSystem.IsAndroidVersionAtLeast(31) ? PendingIntentFlags.Mutable : 0);
        var pending = PendingIntent.GetBroadcast(context, profileId.GetHashCode() & 0x7FFF, callback, flags);
        var extras = await PreviewAsync(context, profileId).ConfigureAwait(false);
        var requested = manager.RequestPinAppWidget(new ComponentName(context, Java.Lang.Class.FromType(typeof(CustomWidgetProvider))), extras, pending);
        global::Android.Util.Log.Info("PrayWidgets", $"Pin request for {profileId}: {(requested ? "shown" : "refused")}.");
        return requested;
    }

    /// <summary>
    /// The chosen widget drawn at the size it is placed at (2x2), so the launcher's "Add to Home screen?" prompt shows it
    /// instead of the generic picker sample. Null (the sample) if it cannot be drawn.
    /// </summary>
    private static async Task<Bundle?> PreviewAsync(Context context, string profileId) {
        try {
            var profile = AndroidWidgetEnvironment.CreateWidgetProfileService().Snapshot().Profiles.FirstOrDefault(item => item.Id == profileId && !item.IsBuiltIn);
            if (profile == null) return null;
            var settings = AndroidWidgetEnvironment.LoadSettings();
            await AndroidWidgetEnvironment.InitializeLocalizationAsync(settings).ConfigureAwait(false);
            var kind = AndroidHomeWidgetRenderer.KindFor(profile.Template);
            var (projection, prayerData, _) = await CustomWidgetProvider.ProjectionAsync(context, kind, settings, 0, null, null).ConfigureAwait(false);
            var extras = new Bundle();
            extras.PutParcelable(AppWidgetManager.ExtraAppwidgetPreview, AndroidHomeWidgetRenderer.Preview(context, kind, projection, prayerData?.Settings ?? settings, profile, 180, 180));
            return extras;
        } catch (Exception exception) when (exception is not System.OperationCanceledException) {
            global::Android.Util.Log.Warn("PrayWidgets", $"Pin preview for {profileId}: {exception.Message}");
            return null;
        }
    }
}

/// <summary>Opens when "My widget" is placed (or reconfigured): pick which of your widgets it shows.</summary>
[Activity(
    Name = "com.rynex.withinprayer.CustomWidgetConfigureActivity",
    Exported = true,
    ExcludeFromRecents = true,
    TaskAffinity = "",
    Theme = "@android:style/Theme.Translucent.NoTitleBar")]
[IntentFilter([AppWidgetManager.ActionAppwidgetConfigure])]
public sealed class CustomWidgetConfigureActivity : Activity {
    private int _appWidgetId = AppWidgetManager.InvalidAppwidgetId;

    protected override void OnCreate(Bundle? savedInstanceState) {
        base.OnCreate(savedInstanceState);
        _appWidgetId = Intent?.GetIntExtra(AppWidgetManager.ExtraAppwidgetId, AppWidgetManager.InvalidAppwidgetId) ?? AppWidgetManager.InvalidAppwidgetId;
        SetResult(Result.Canceled, ResultIntent());
        if (_appWidgetId == AppWidgetManager.InvalidAppwidgetId) { Finish(); return; }

        var settings = AndroidWidgetEnvironment.LoadSettings();
        LocalizationManager.EnsureInitialized(settings.Language);
        var mine = AndroidWidgetEnvironment.CreateWidgetProfileService().Snapshot().Profiles.Where(item => !item.IsBuiltIn).ToArray();

        var dialog = new AlertDialog.Builder(this, global::Android.Resource.Style.ThemeDeviceDefaultDialogAlert)
            .SetTitle(LocalizationManager.Translate("widgetsPickTitle"))!;
        if (mine.Length == 0) {
            dialog.SetMessage(LocalizationManager.Translate("widgetsPickNone"));
            dialog.SetPositiveButton(LocalizationManager.Translate("widgetsPickOpen"), (_, _) => OpenEditor());
        } else {
            dialog.SetItems(mine.Select(item => item.Name).ToArray(), (_, args) => Choose(mine[args.Which].Id));
        }
        dialog.SetOnDismissListener(new DismissListener(() => { if (!IsFinishing) Finish(); }));
        dialog.Show();
    }

    private void Choose(string profileId) {
        CustomWidgetProvider.Assign(_appWidgetId, profileId);
        var manager = AppWidgetManager.GetInstance(this);
        if (manager != null) {
            // Draw it before returning so the home screen never shows an empty widget.
            CustomWidgetProvider.UpdateWidgetsAsync(this, manager, [_appWidgetId], null).GetAwaiter().GetResult();
        }
        SetResult(Result.Ok, ResultIntent());
        Finish();
    }

    private void OpenEditor() {
        var intent = new Intent(this, typeof(MainActivity));
        intent.SetAction("com.rynex.withinprayer.widget.OPEN:/settings/widgets");
        intent.PutExtra(AndroidHomeWidgetRenderer.RouteExtra, "/settings/widgets");
        intent.AddFlags(ActivityFlags.NewTask);
        StartActivity(intent);
        Finish();
    }

    private Intent ResultIntent() {
        var result = new Intent();
        result.PutExtra(AppWidgetManager.ExtraAppwidgetId, _appWidgetId);
        return result;
    }

    private sealed class DismissListener(Action onDismiss) : Java.Lang.Object, IDialogInterfaceOnDismissListener {
        public void OnDismiss(IDialogInterface? dialog) => onDismiss();
    }
}
#endif
