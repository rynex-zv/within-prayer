#if ANDROID
using System.Text.Json;
using Android.App;
using Android.Appwidget;
using Android.Content;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Home-screen qada widget: today's plan ("done / planned", ✓ when done) and "+1" for the next prayer in it.
/// The tap records through <see cref="QadaService"/> (<c>qada.pray</c>), so it shows in the tracker's history and can be
/// reverted there. Never shows what is owed in quiet mode.
/// </summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QadaWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_qada_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QadaWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_qada_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate, ActionPrayNext, ActionRecord])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_qada_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_qada_lock_info")]
public class QadaWidgetProvider : AppWidgetProvider {
    internal const string ActionPrayNext = "com.rynex.withinprayer.widget.QADA_PRAY_NEXT";
    /// <summary>A tap on the "record" card: +1 for one prayer, or a full day (<see cref="ExtraRecord"/> = prayer id or "fullDay").</summary>
    internal const string ActionRecord = "com.rynex.withinprayer.widget.QADA_RECORD";
    internal const string ExtraRecord = "com.rynex.withinprayer.widget.QADA_WHAT";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    private void RunInBackground(Func<Task> work) {
        var pending = GoAsync();
        _ = Task.Run(async () => {
            await Gate.WaitAsync().ConfigureAwait(false);
            try {
                await work().ConfigureAwait(false);
            } catch (Exception exception) {
                global::Android.Util.Log.Error("WithinPrayer.QadaWidget", exception.ToString());
            } finally {
                Gate.Release();
                pending?.Finish();
            }
        });
    }

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) {
        if (context == null || appWidgetManager == null || appWidgetIds == null) return;
        RunInBackground(() => UpdateWidgetsAsync(context, appWidgetManager, appWidgetIds));
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, global::Android.OS.Bundle? newOptions) {
        base.OnAppWidgetOptionsChanged(context, appWidgetManager, appWidgetId, newOptions);
        if (context == null || appWidgetManager == null) return;
        RunInBackground(() => UpdateWidgetsAsync(context, appWidgetManager, [appWidgetId]));
    }

    public override void OnDeleted(Context? context, int[]? appWidgetIds) {
        if (appWidgetIds == null) return;
        var profiles = AndroidWidgetEnvironment.CreateWidgetProfileService();
        foreach (var appWidgetId in appWidgetIds) profiles.Unassign($"android:qada:{appWidgetId}");
    }

    public override void OnReceive(Context? context, Intent? intent) {
        base.OnReceive(context, intent);
        if (context == null) return;
        if (intent?.Action == ActionPrayNext) RunInBackground(() => PrayNextAsync(context));
        else if (intent?.Action == ActionRecord && intent.GetStringExtra(ExtraRecord) is { Length: > 0 } what) RunInBackground(() => RecordAsync(context, what));
    }

    internal static async Task UpdateWidgetsAsync(Context context, AppWidgetManager manager, int[] appWidgetIds) {
        var settings = AndroidWidgetEnvironment.LoadSettings();
        await AndroidWidgetEnvironment.InitializeLocalizationAsync(settings).ConfigureAwait(false);
        var projection = BuildProjection(settings);
        foreach (var appWidgetId in appWidgetIds) {
            AndroidHomeWidgetRenderer.Update(context, manager, appWidgetId, HomeWidgetKind.Qada, projection, settings);
        }
    }

    /// <summary>The qada card's data (today's plan), shared by the qada widget and custom widgets built on it.</summary>
    internal static WidgetProjection BuildProjection(AppSettings settings) {
        var language = AppShellService.ResolveLanguage(settings.Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        var view = QadaService.Widget(settings.Qada, LocationClock.Now(settings, DateTime.UtcNow), language);
        return new WidgetProjection {
            GeneratedAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Language = language,
            IsRtl = WebCatalog.IsRtl(language),
            QadaToday = view.Today,
            QadaTodayLabel = view.TodayLabel,
            QadaRemaining = view.Remaining,
            QadaRows = view.Rows,
            QadaNextPrayerId = view.NextPrayerId,
            QadaNextPrayerName = view.NextPrayerName
        };
    }

    /// <summary>
    /// Records a tap on the "record" card through the tracker (so it shows in its history and can be undone there),
    /// with the running app's settings when it is alive, then redraws every widget.
    /// </summary>
    private static Task RecordAsync(Context context, string what) {
        if (what != "fullDay" && !what.All(char.IsAsciiLetterLower)) return Task.CompletedTask;
        var settings = IPlatformApplication.Current?.Services?.GetService(typeof(SettingsService)) as SettingsService
            ?? AndroidWidgetEnvironment.CreateSettingsService();
        var language = AppShellService.ResolveLanguage(settings.Load().Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        using var payload = JsonDocument.Parse(what == "fullDay" ? "{\"times\":1}" : $"{{\"counts\":{{\"{what}\":1}}}}");
        new QadaService(settings).Execute(what == "fullDay" ? "qada.prayFullDay" : "qada.pray", payload.RootElement.Clone(), language);
        WidgetUpdateCoordinator.RequestImmediateRefresh(context, "QadaRecord");
        return Task.CompletedTask;
    }

    /// <summary>Records one qada of the prayer the widget offers. Uses the running app's settings when it is alive.</summary>
    private static async Task PrayNextAsync(Context context) {
        var settings = AndroidWidgetEnvironment.LoadSettings();
        var language = AppShellService.ResolveLanguage(settings.Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        var prayer = QadaService.Widget(settings.Qada, LocationClock.Now(settings, DateTime.UtcNow), language).NextPrayerId;
        if (!string.IsNullOrEmpty(prayer)) {
            if (!await QadaReminderActions.RecordPrayedAsync(prayer, null).ConfigureAwait(false)) {
                // No app services in this process: write through a settings service over the same file.
                using var payload = JsonDocument.Parse($"{{\"counts\":{{\"{prayer}\":1}}}}");
                new QadaService(AndroidWidgetEnvironment.CreateSettingsService()).Execute("qada.pray", payload.RootElement.Clone(), language);
            }
        }
        var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) return;
        var ids = WidgetUpdateCoordinator.Ids(context, manager, typeof(QadaWidgetProvider), typeof(QadaHomeWidgetProvider));
        await UpdateWidgetsAsync(context, manager, ids).ConfigureAwait(false);
    }
}

/// <summary>Home-screen twin of <see cref="QadaWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QadaHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_qada_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QadaHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_qada_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_qada_home_info")]
public sealed class QadaHomeWidgetProvider : QadaWidgetProvider {}
#endif
