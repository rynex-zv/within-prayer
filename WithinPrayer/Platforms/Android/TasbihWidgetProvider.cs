#if ANDROID
using Android.Appwidget;
using Android.App;
using Android.Content;
using Android.Widget;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.TasbihWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_tasbih_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.TasbihWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_tasbih_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate, ActionIncrement, ActionReset, ActionPresetPrevious, ActionPresetNext])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_tasbih_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_tasbih_lock_info")]
public class TasbihWidgetProvider : AppWidgetProvider {
    internal const string ActionIncrement = "com.rynex.withinprayer.widget.TASBIH_INCREMENT";
    internal const string ActionReset = "com.rynex.withinprayer.widget.TASBIH_RESET";
    internal const string ActionPresetPrevious = "com.rynex.withinprayer.widget.TASBIH_PRESET_PREVIOUS";
    internal const string ActionPresetNext = "com.rynex.withinprayer.widget.TASBIH_PRESET_NEXT";
    private const string ExtraAppWidgetId = "appWidgetId";
    private static readonly TasbihProgressCalculator ProgressCalculator = new();
    // Taps arrive as separate broadcasts; one at a time so two fast taps cannot both read the same count.
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// Broadcast receivers run on the main thread. Work (settings/localization file reads, state writes) runs in the
    /// background while <see cref="BroadcastReceiver.GoAsync"/> keeps the receiver alive, instead of blocking the
    /// main thread on async code (ANR risk).
    /// </summary>
    private void RunInBackground(Func<Task> work) {
        var pending = GoAsync();
        _ = Task.Run(async () => {
            await Gate.WaitAsync().ConfigureAwait(false);
            try {
                await work().ConfigureAwait(false);
            } catch (Exception exception) {
                global::Android.Util.Log.Error("WithinPrayer.TasbihWidget", exception.ToString());
            } finally {
                Gate.Release();
                pending?.Finish();
            }
        });
    }

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) {
        if (context == null || appWidgetManager == null || appWidgetIds == null) {
            return;
        }

        RunInBackground(() => UpdateWidgetsAsync(context, appWidgetManager, appWidgetIds));
    }

    public override void OnEnabled(Context? context) {
        if (context == null) {
            return;
        }

        var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) {
            return;
        }

        var ids = WidgetUpdateCoordinator.Ids(context, manager, typeof(TasbihWidgetProvider), typeof(TasbihHomeWidgetProvider));
        RunInBackground(() => UpdateWidgetsAsync(context, manager, ids));
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, global::Android.OS.Bundle? newOptions) {
        base.OnAppWidgetOptionsChanged(context, appWidgetManager, appWidgetId, newOptions);
        if (context == null || appWidgetManager == null) {
            return;
        }

        RunInBackground(() => UpdateWidgetsAsync(context, appWidgetManager, [appWidgetId]));
    }

    public override void OnDeleted(Context? context, int[]? appWidgetIds) {
        if (context == null || appWidgetIds == null) {
            return;
        }

        var store = AndroidWidgetEnvironment.CreateTasbihStateStore();
        var profiles = AndroidWidgetEnvironment.CreateWidgetProfileService();
        foreach (var appWidgetId in appWidgetIds) {
            store.Remove(appWidgetId);
            profiles.Unassign($"android:tasbih:{appWidgetId}");
        }
    }

    public override void OnReceive(Context? context, Intent? intent) {
        base.OnReceive(context, intent);
        if (context == null || intent == null) {
            return;
        }

        if (intent.Action is not (ActionIncrement or ActionReset or ActionPresetPrevious or ActionPresetNext)) {
            return;
        }

        var appWidgetId = intent.GetIntExtra(ExtraAppWidgetId, AppWidgetManager.InvalidAppwidgetId);
        if (appWidgetId == AppWidgetManager.InvalidAppwidgetId) {
            return;
        }

        var action = intent.Action!;
        RunInBackground(() => HandleActionAsync(context, appWidgetId, action));
    }

    internal static async Task UpdateWidgetsAsync(Context context, AppWidgetManager manager, int[] appWidgetIds) {
        var settings = AndroidWidgetEnvironment.LoadSettings();
        await AndroidWidgetEnvironment.InitializeLocalizationAsync(settings).ConfigureAwait(false);
        var store = AndroidWidgetEnvironment.CreateTasbihStateStore();

        foreach (var appWidgetId in appWidgetIds) {
            AndroidHomeWidgetRenderer.Update(context, manager, appWidgetId, HomeWidgetKind.Tasbih, BuildProjection(store, settings, appWidgetId), settings);
        }
    }

    /// <summary>The tasbih card's data for one placed widget (each widget keeps its own count).</summary>
    internal static WidgetProjection BuildProjection(TasbihWidgetStateStore store, AppSettings settings, int appWidgetId) {
            var state = EnsureState(store, settings, appWidgetId);
            var preset = ResolvePreset(settings, state.PresetIndex);
            var snapshot = ProgressCalculator.BuildSnapshot(preset, state.Count);
            var language = AppShellService.ResolveLanguage(settings.Language, System.Globalization.CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
            var projection = new WidgetProjection {
                GeneratedAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Language = language,
                IsRtl = WebCatalog.IsRtl(language),
                Status = snapshot.IsEmpty ? "error" : "ready",
                Error = snapshot.IsEmpty ? LocalizationManager.Translate("Tasbih_Empty") : "",
                TasbihPresetName = TasbihTextResolver.Translate(preset?.Name ?? ""),
                TasbihText = snapshot.IsEmpty ? "" : TasbihTextResolver.Translate(snapshot.CurrentText),
                TasbihCount = state.Count,
                TasbihTarget = snapshot.TotalTarget
            };
            return projection;
    }

    private static async Task HandleActionAsync(Context context, int appWidgetId, string action) {
        var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) {
            return;
        }

        var settings = AndroidWidgetEnvironment.LoadSettings();
        await AndroidWidgetEnvironment.InitializeLocalizationAsync(settings).ConfigureAwait(false);
        var store = AndroidWidgetEnvironment.CreateTasbihStateStore();
        var state = EnsureState(store, settings, appWidgetId);
        var preset = ResolvePreset(settings, state.PresetIndex);

        state = action switch {
            ActionIncrement when preset != null => new TasbihWidgetState {
                AppWidgetId = state.AppWidgetId,
                PresetIndex = state.PresetIndex,
                Count = ProgressCalculator.GetNextCount(preset, state.Count),
                LastUpdatedUtc = DateTime.UtcNow
            },
            ActionReset => new TasbihWidgetState {
                AppWidgetId = state.AppWidgetId,
                PresetIndex = state.PresetIndex,
                Count = 0,
                LastUpdatedUtc = DateTime.UtcNow
            },
            ActionPresetPrevious when state.Count == 0 => new TasbihWidgetState {
                AppWidgetId = state.AppWidgetId,
                PresetIndex = ShiftPresetIndex(settings, state.PresetIndex, -1),
                Count = 0,
                LastUpdatedUtc = DateTime.UtcNow
            },
            ActionPresetNext when state.Count == 0 => new TasbihWidgetState {
                AppWidgetId = state.AppWidgetId,
                PresetIndex = ShiftPresetIndex(settings, state.PresetIndex, 1),
                Count = 0,
                LastUpdatedUtc = DateTime.UtcNow
            },
            _ => state
        };

        store.Save(state);
        if (CustomWidgetProvider.Owns(manager, appWidgetId)) await CustomWidgetProvider.UpdateWidgetsAsync(context, manager, [appWidgetId], null).ConfigureAwait(false);
        else await UpdateWidgetsAsync(context, manager, [appWidgetId]).ConfigureAwait(false);
    }

    private static TasbihWidgetState EnsureState(TasbihWidgetStateStore store, AppSettings settings, int appWidgetId) {
        return store.GetOrCreate(appWidgetId, () => new TasbihWidgetState {
            AppWidgetId = appWidgetId,
            PresetIndex = Math.Clamp(settings.Tasbih.SelectedPresetIndex, 0, Math.Max(0, settings.Tasbih.Presets.Count - 1)),
            Count = 0,
            LastUpdatedUtc = DateTime.UtcNow
        });
    }

    private static TasbihPresetSettings? ResolvePreset(AppSettings settings, int presetIndex) {
        if (settings.Tasbih.Presets.Count == 0) {
            return null;
        }

        var index = Math.Clamp(presetIndex, 0, settings.Tasbih.Presets.Count - 1);
        return settings.Tasbih.Presets[index];
    }

    private static int ShiftPresetIndex(AppSettings settings, int currentIndex, int delta) {
        if (settings.Tasbih.Presets.Count == 0) {
            return 0;
        }

        var normalized = Math.Clamp(currentIndex, 0, settings.Tasbih.Presets.Count - 1);
        var next = normalized + delta;
        if (next < 0) {
            return settings.Tasbih.Presets.Count - 1;
        }

        if (next >= settings.Tasbih.Presets.Count) {
            return 0;
        }

        return next;
    }

    private static PendingIntent BuildActionPendingIntent(Context context, int appWidgetId, string action) {
        var intent = new Intent(context, typeof(TasbihWidgetProvider));
        intent.SetAction(action);
        intent.PutExtra(ExtraAppWidgetId, appWidgetId);
        var flags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) {
            flags |= PendingIntentFlags.Immutable;
        }

        var requestCode = action switch {
            ActionIncrement => (appWidgetId * 10) + 1,
            ActionReset => (appWidgetId * 10) + 2,
            ActionPresetPrevious => (appWidgetId * 10) + 3,
            ActionPresetNext => (appWidgetId * 10) + 4,
            _ => (appWidgetId * 10) + 9
        };
        return PendingIntent.GetBroadcast(context, requestCode, intent, flags)!;
    }
}

/// <summary>Home-screen twin of <see cref="TasbihWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.TasbihHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_tasbih_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.TasbihHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_tasbih_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_tasbih_home_info")]
public sealed class TasbihHomeWidgetProvider : TasbihWidgetProvider {}
#endif
