#if ANDROID
using Android.App;
using Android.Appwidget;
using Android.Content;

namespace WithinPrayer.Platforms.Android;

internal static class WidgetUpdateCoordinator {
    internal const string RefreshAction = "com.rynex.withinprayer.widget.REFRESH";
    private const int RefreshRequestCode = 40401;

    public static void RequestImmediateRefresh(string reason) {
        var context = global::Android.App.Application.Context;
        if (context != null) {
            RequestImmediateRefresh(context, reason);
        }
    }

    public static void RequestImmediateRefresh(Context context, string reason) {
        var appContext = context.ApplicationContext ?? context;
        _ = Task.Run(async () => await UpdateAllAsync(appContext, reason).ConfigureAwait(false));
    }

    /// <summary>
    /// From a broadcast (the refresh alarm, a widget callback): keeps the receiver alive until the widgets are drawn.
    /// Without it Android may freeze or kill a closed app the moment OnReceive returns, and the widgets stay stale
    /// until the app is opened.
    /// </summary>
    public static void RequestImmediateRefresh(BroadcastReceiver receiver, Context context, string reason) {
        var appContext = context.ApplicationContext ?? context;
        var pending = receiver.GoAsync();
        _ = Task.Run(async () => {
            try {
                await UpdateAllAsync(appContext, reason).WaitAsync(TimeSpan.FromSeconds(25)).ConfigureAwait(false);
            } catch (Exception exception) {
                global::Android.Util.Log.Error("PrayWidgets", $"Refresh ({reason}) failed: {exception}");
            } finally {
                pending?.Finish();
            }
        });
    }

    private static readonly SemaphoreSlim UpdateGate = new(1, 1);

    /// <summary>Placed widget ids of these providers (a built-in's lock-screen class and its home-screen twin).</summary>
    internal static int[] Ids(Context context, AppWidgetManager manager, params Type[] providers) =>
        [.. providers.SelectMany(provider => manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(provider))) ?? [])];

    public static async Task UpdateAllAsync(Context context, string reason) {
        var manager = AppWidgetManager.GetInstance(context);
        if (manager == null) {
            return;
        }

        await UpdateGate.WaitAsync().ConfigureAwait(false);
        try {
            await UpdateAllLockedAsync(context, manager, reason).ConfigureAwait(false);
        } finally {
            UpdateGate.Release();
        }
    }

    private static async Task UpdateAllLockedAsync(Context context, AppWidgetManager manager, string reason) {
        // After a boot: the last moment the app ran, to tell which prayer began while the phone was off.
        var offSince = AndroidTravelAlarms.IsBoot(reason) ? AndroidTravelAlarms.LastAliveUtc(context) : null;
        // Follow the user while the app is closed (GPS mode): widgets and adhan times use the new place.
        await AndroidBackgroundLocation.RefreshAsync(context, reason).ConfigureAwait(false);
        if (offSince != null) AndroidTravelAlarms.NotifyIfMissed(context, AndroidWidgetEnvironment.LoadSettings(), null, offSince);

        var tasbihIds = Ids(context, manager, typeof(TasbihWidgetProvider), typeof(TasbihHomeWidgetProvider));
        if (tasbihIds.Length > 0) {
            await TasbihWidgetProvider.UpdateWidgetsAsync(context, manager, tasbihIds).ConfigureAwait(false);
        }

        var qadaIds = Ids(context, manager, typeof(QadaWidgetProvider), typeof(QadaHomeWidgetProvider));
        if (qadaIds.Length > 0) {
            await QadaWidgetProvider.UpdateWidgetsAsync(context, manager, qadaIds).ConfigureAwait(false);
        }

        var prayerWidgets = new (Type Lock, Type Home, HomeWidgetKind Kind)[] {
            (typeof(NextPrayerWidgetProvider), typeof(NextPrayerHomeWidgetProvider), HomeWidgetKind.NextPrayer),
            (typeof(PrayerTimesWidgetProvider), typeof(PrayerTimesHomeWidgetProvider), HomeWidgetKind.Times),
            (typeof(HijriDateWidgetProvider), typeof(HijriDateHomeWidgetProvider), HomeWidgetKind.HijriDate),
            (typeof(FastingWidgetProvider), typeof(FastingHomeWidgetProvider), HomeWidgetKind.Fasting),
            (typeof(QiblaWidgetProvider), typeof(QiblaHomeWidgetProvider), HomeWidgetKind.Qibla)
        }.Select(item => (item.Kind, Ids: Ids(context, manager, item.Lock, item.Home)))
            .Where(item => item.Ids.Length > 0)
            .ToList();

        var statusEnabled = PrayerStatusNotification.IsEnabled(AndroidWidgetEnvironment.LoadSettings());
        var customIds = manager.GetAppWidgetIds(new ComponentName(context, Java.Lang.Class.FromType(typeof(CustomWidgetProvider)))) ?? [];
        AndroidPrayerWidgetData? prayerData = null;
        if (prayerWidgets.Count > 0 || statusEnabled || customIds.Length > 0) {
            prayerData = await AndroidWidgetEnvironment.LoadPrayerDataAsync(context, DateTime.Now).ConfigureAwait(false);
        }
        await CustomWidgetProvider.UpdateWidgetsAsync(context, manager, customIds, prayerData).ConfigureAwait(false);
        PrayerStatusNotification.Update(context, prayerData?.Settings ?? AndroidWidgetEnvironment.LoadSettings(), prayerData?.Projection);

        foreach (var (kind, ids) in prayerWidgets) {
            PrayerDataWidgetProvider.UpdateWidgets(context, manager, ids, kind, prayerData);
        }

        var nextBoundary = prayerData?.Projection is { Status: "ready" } projection
            ? new[] { projection.NextPrayerAtUnixMilliseconds, projection.FastingTargetAtUnixMilliseconds }
                .Where(value => value > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
                .DefaultIfEmpty(new DateTimeOffset(DateTime.Today.AddDays(1)).ToUnixTimeMilliseconds())
                .Min()
            : (long?)null;
        // The sun and moon on a Qibla dial move about 4° in a quarter hour: redraw that often while one is placed.
        if (nextBoundary.HasValue && HasCompass(prayerWidgets.Any(item => item.Kind == HomeWidgetKind.Qibla), customIds)) {
            nextBoundary = Math.Min(nextBoundary.Value, DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeMilliseconds());
        }
        var widgetTarget = prayerWidgets.Count > 0 || statusEnabled || customIds.Length > 0 ? nextBoundary : null;
        // Travel: look at the location 45 min before every alerted prayer and just after it, widgets or not.
        long? travelTarget = AndroidTravelAlarms.NextCheckUtc(prayerData?.Settings ?? AndroidWidgetEnvironment.LoadSettings()) is { } check
            ? new DateTimeOffset(DateTime.SpecifyKind(check, DateTimeKind.Utc)).ToUnixTimeMilliseconds()
            : null;
        nextBoundary = widgetTarget is { } w && travelTarget is { } t ? Math.Min(w, t) : widgetTarget ?? travelTarget;
        ScheduleNextRefresh(context, nextBoundary);
        var sky = prayerData?.Projection?.Sky;
        global::Android.Util.Log.Info("PrayWidgets", $"Refreshed ({reason}): {prayerWidgets.Sum(item => item.Ids.Length)} built-in, {customIds.Length} custom, {qadaIds.Length} qada, {tasbihIds.Length} tasbih; sun {sky?.SunAzimuth:F1}, next refresh {(nextBoundary is { } at ? DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime().ToString("HH:mm") : "none")}");
        AndroidTravelAlarms.MarkAlive(context);
    }

    private static bool HasCompass(bool builtIn, int[] customIds) {
        if (builtIn) return true;
        if (customIds.Length == 0) return false;
        var document = AndroidWidgetEnvironment.CreateWidgetProfileService().Snapshot();
        var placed = customIds.Select(CustomWidgetProvider.InstanceId).ToHashSet();
        return document.Assignments.Where(item => placed.Contains(item.InstanceId))
            .Join(document.Profiles, item => item.ProfileId, profile => profile.Id, (_, profile) => profile)
            .Any(profile => profile.Template == WithinPrayer.Core.Models.WidgetTemplateKind.QiblaBearing);
    }

    public static void ScheduleNextRefresh(Context context, long? targetUnixMilliseconds) {
        var appContext = context.ApplicationContext ?? context;
        if (appContext.GetSystemService(Context.AlarmService) is not AlarmManager alarmManager) {
            return;
        }

        var pendingIntent = BuildRefreshPendingIntent(appContext);
        alarmManager.Cancel(pendingIntent);

        if (!targetUnixMilliseconds.HasValue) {
            pendingIntent.Cancel();
            return;
        }

        // RemoteViews Chronometer owns the live countdown. Wake native code only
        // after the next prayer/fasting boundary so the projection can advance.
        var triggerAt = Math.Max(
            DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds(),
            targetUnixMilliseconds.Value + 2_000);

        try {
            if (OperatingSystem.IsAndroidVersionAtLeast(23)) {
                alarmManager.SetExactAndAllowWhileIdle(AlarmType.RtcWakeup, triggerAt, pendingIntent);
            } else {
                alarmManager.SetExact(AlarmType.RtcWakeup, triggerAt, pendingIntent);
            }
        } catch (Java.Lang.SecurityException) {
            // No exact alarms allowed: a plain alarm may come up to three quarters of the wait late (an hour-long wait
            // could pass the prayer the check is for); a window keeps it within 10 minutes (Android's smallest).
            alarmManager.SetWindow(AlarmType.RtcWakeup, triggerAt, (long)TimeSpan.FromMinutes(10).TotalMilliseconds, pendingIntent);
        }
    }

    private static PendingIntent BuildRefreshPendingIntent(Context context) {
        var intent = new Intent(context, typeof(WidgetRefreshReceiver));
        intent.SetAction(RefreshAction);
        var flags = PendingIntentFlags.UpdateCurrent;
        if (OperatingSystem.IsAndroidVersionAtLeast(23)) {
            flags |= PendingIntentFlags.Immutable;
        }

        return PendingIntent.GetBroadcast(context, RefreshRequestCode, intent, flags)!;
    }
}
#endif
