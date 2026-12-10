#if ANDROID
using Android.App;
using Android.Appwidget;
using Android.Content;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Widgets fed by the day's prayer data (one shared projection, refreshed by <see cref="WidgetUpdateCoordinator"/> at
/// every prayer boundary). Class names of the older providers are kept so widgets already on a home screen survive.
/// </summary>
public abstract class PrayerDataWidgetProvider : AppWidgetProvider {
    internal abstract HomeWidgetKind Kind { get; }
    internal abstract string Key { get; }

    public override void OnUpdate(Context? context, AppWidgetManager? appWidgetManager, int[]? appWidgetIds) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, $"{Kind}WidgetUpdate");
    }

    public override void OnAppWidgetOptionsChanged(Context? context, AppWidgetManager? appWidgetManager, int appWidgetId, global::Android.OS.Bundle? newOptions) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, $"{Kind}WidgetResize");
    }

    public override void OnEnabled(Context? context) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, $"{Kind}WidgetEnabled");
    }

    public override void OnDisabled(Context? context) {
        if (context != null) WidgetUpdateCoordinator.RequestImmediateRefresh(this, context, $"{Kind}WidgetDisabled");
    }

    public override void OnDeleted(Context? context, int[]? appWidgetIds) {
        if (context == null || appWidgetIds == null) return;
        var profiles = AndroidWidgetEnvironment.CreateWidgetProfileService();
        foreach (var id in appWidgetIds) profiles.Unassign($"android:{Key}:{id}");
    }

    internal static void UpdateWidgets(Context context, AppWidgetManager manager, int[] ids, HomeWidgetKind kind, AndroidPrayerWidgetData? data) {
        var projection = data?.Projection ?? new WidgetProjection { Status = "error", Error = "Prayer data is unavailable.", GeneratedAtUnixMilliseconds = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
        var settings = data?.Settings ?? AndroidWidgetEnvironment.LoadSettings();
        foreach (var id in ids) AndroidHomeWidgetRenderer.Update(context, manager, id, kind, projection, settings);
    }
}

/// <summary>Today's prayer times.</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.PrayerTimesWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_times_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.PrayerTimesWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_times_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_times_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_times_lock_info")]
public sealed class PrayerTimesWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Times;
    internal override string Key => "prayer";
}

/// <summary>Imsak and Iftar.</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.FastingWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_fasting_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.FastingWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_fasting_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_fasting_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_fasting_lock_info")]
public sealed class FastingWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Fasting;
    internal override string Key => "fasting";
}

/// <summary>Next prayer.</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.NextPrayerWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_next_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.NextPrayerWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_next_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_next_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_next_lock_info")]
public sealed class NextPrayerWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.NextPrayer;
    internal override string Key => "next";
}

/// <summary>Hijri date.</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.HijriDateWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_date_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.HijriDateWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_date_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_date_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_date_lock_info")]
public sealed class HijriDateWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.HijriDate;
    internal override string Key => "date";
}

/// <summary>Qibla.</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QiblaWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_qibla_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QiblaWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_qibla_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_qibla_info")]
[MetaData("samsung.appwidget.monotone.info", Resource = "@xml/hw_qibla_lock_info")]
public sealed class QiblaWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Qibla;
    internal override string Key => "qibla";
}

/// <summary>Home-screen twin of <see cref="PrayerTimesWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.PrayerTimesHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_times_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.PrayerTimesHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_times_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_times_home_info")]
public sealed class PrayerTimesHomeWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Times;
    internal override string Key => "prayer";
}

/// <summary>Home-screen twin of <see cref="FastingWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.FastingHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_fasting_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.FastingHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_fasting_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_fasting_home_info")]
public sealed class FastingHomeWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Fasting;
    internal override string Key => "fasting";
}

/// <summary>Home-screen twin of <see cref="NextPrayerWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.NextPrayerHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_next_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.NextPrayerHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_next_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_next_home_info")]
public sealed class NextPrayerHomeWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.NextPrayer;
    internal override string Key => "next";
}

/// <summary>Home-screen twin of <see cref="HijriDateWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.HijriDateHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_date_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.HijriDateHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_date_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_date_home_info")]
public sealed class HijriDateHomeWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.HijriDate;
    internal override string Key => "date";
}

/// <summary>Home-screen twin of <see cref="QiblaWidgetProvider"/> (that one carries Samsung's lock-screen metadata).</summary>
#if PRAY_WIDGETS
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QiblaHomeWidgetProvider", Enabled = true, Exported = true, Label = "@string/hw_qibla_label")]
#else
[BroadcastReceiver(Name = "crc6492f02da8c7ab2ff8.QiblaHomeWidgetProvider", Enabled = false, Exported = false, Label = "@string/hw_qibla_label")]
#endif
[IntentFilterAttribute([AppWidgetManager.ActionAppwidgetUpdate])]
[MetaData("android.appwidget.provider", Resource = "@xml/hw_qibla_home_info")]
public sealed class QiblaHomeWidgetProvider : PrayerDataWidgetProvider {
    internal override HomeWidgetKind Kind => HomeWidgetKind.Qibla;
    internal override string Key => "qibla";
}
#endif
