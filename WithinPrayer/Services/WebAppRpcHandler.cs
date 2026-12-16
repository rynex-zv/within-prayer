using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MauiWebber;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Devices.Sensors;
#if ANDROID
using WithinPrayer.Platforms.Android;
#endif

namespace WithinPrayer.Services;

public sealed class NativeAppBackend {
    private readonly TodayWebRpcHandler _today;
    private readonly ISettingsRepository _settingsService;
    private readonly PrayerDataService _dataService;
    private readonly IAppPermissionCenterService _permissionCenter;
    private readonly IGeoLookupService _geoLookupService;
    private readonly IIpLocationService _ipLocationService;
    private readonly IAdhanPlaybackService _adhanPlaybackService;
    private readonly INotificationBootstrapper _notificationBootstrapper;
    private readonly AndroidAlarmCapabilityService _alarmCapability;
    private readonly MauiWebberUpdater _webUpdater;
    private readonly IAppLogger _logger;
    private readonly AppRevisionCoordinator _revisions = new();
    private readonly ApplicationCoordinator _application;
    private readonly ApplicationOperationCoalescer _operations;
    private readonly WidgetProfileService _widgets;
    private readonly TasbihService _tasbihService;
    private readonly HomeLayoutService _homeService;
    private readonly QadaService _qadaService;
    private readonly AppShellService _shell;
    private readonly LocationService _location;
    private readonly PrayerAlertSettingsService _alerts;
    private readonly PrayerScheduleService _schedule;
    private readonly WidgetRpcService _widgetRpc;
    private readonly IWindowsWidgetProjectionPublisher _windowsWidgetPublisher;
    private readonly IWindowsWidgetCompanionService _windowsWidgetCompanion;
    private readonly IWindowsWidgetStartupRegistration _windowsWidgetStartup;
    private readonly object _bootstrapSync = new();
    private Task<object>? _bootstrapTask;
    private DateTime _bootstrapCreatedUtc;
    private static readonly TimeSpan PreloadedBootstrapMaxAge = TimeSpan.FromSeconds(30);
    private DateTime? _calendarMonth;
    private bool _qiblaCompassSubscribed;
    private bool _qiblaBatterySubscribed;
#if ANDROID
    // Tilt-correct rotation-vector source; MAUI Compass is only the fallback (see AndroidOrientationSource).
    private readonly Lazy<AndroidOrientationSource> _androidOrientation = new(() => new AndroidOrientationSource());
#endif

    public NativeAppBackend(
        TodayWebRpcHandler today,
        ISettingsRepository settingsService,
        PrayerDataService dataService,
        IAppPermissionCenterService permissionCenter,
        IGeoLookupService geoLookupService,
        IIpLocationService ipLocationService,
        IAdhanPlaybackService adhanPlaybackService,
        INotificationBootstrapper notificationBootstrapper,
        AndroidAlarmCapabilityService alarmCapability,
        MauiWebberUpdater webUpdater,
        IApplicationTransactionFactory transactionFactory,
        ApplicationOperationCoalescer operations,
        WidgetProfileService widgets,
        IWindowsWidgetProjectionPublisher windowsWidgetPublisher,
        IWindowsWidgetCompanionService windowsWidgetCompanion,
        IWindowsWidgetStartupRegistration windowsWidgetStartup,
        IAppLogger logger) {
        _today = today;
        _settingsService = settingsService;
        _tasbihService = new TasbihService(settingsService);
        _homeService = new HomeLayoutService(settingsService);
        _qadaService = new QadaService(settingsService);
        // "auto" language follows the operating system UI language, like the browser follows navigator.language.
        _shell = new AppShellService(settingsService, () => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        // Places this device resolved before (geocoding cache) are offered next to the shared catalog.
        _schedule = new PrayerScheduleService(settingsService, () => _shell.Language(), () => DateTime.UtcNow,
            () => _calendarMonth, month => _calendarMonth = month);
        _alerts = new PrayerAlertSettingsService(settingsService, new PrayerAlertPlatform(
            NativePlatformName(), AdhanSoundLibrary.BuiltinCatalog, AdhanSoundLibrary.IsPlayableCustomSound, AdhanSoundLibrary.IsBuiltinOnDevice));
        _location = new LocationService(settingsService, () => geoLookupService.GetKnownPlaces()
            .Select(place => new WebPlaceOption(place.Country, place.CountryCode, place.City, place.Latitude, place.Longitude)));
        _dataService = dataService;
        _permissionCenter = permissionCenter;
        _geoLookupService = geoLookupService;
        _ipLocationService = ipLocationService;
        _adhanPlaybackService = adhanPlaybackService;
        _notificationBootstrapper = notificationBootstrapper;
        _alarmCapability = alarmCapability;
        _webUpdater = webUpdater;
        _logger = logger;
        _operations = operations;
        _widgets = widgets;
        _widgetRpc = new WidgetRpcService(widgets, settingsService, () => _shell.Language(), _schedule, QueueWindowsWidgetRefresh);
        _windowsWidgetPublisher = windowsWidgetPublisher;
        _windowsWidgetCompanion = windowsWidgetCompanion;
        _windowsWidgetStartup = windowsWidgetStartup;
        _application = new ApplicationCoordinator(
            transactionFactory,
            _revisions,
            (appEvent, _) => {
                MauiWebberEventHub.Publish(appEvent);
                return Task.CompletedTask;
            });
        App.AppResumed += OnAppResumed;
    }

    private void OnAppResumed(object? sender, EventArgs args) {
        MauiWebberEventHub.Publish(_revisions.Changed("app", null, "backend.resumed", invalidationKey: "app.*"));
        MauiWebberEventHub.Publish(_revisions.Changed("today", null, "domain.invalidated", invalidationKey: "today.snapshot"));
        _ = PublishPermissionsAsync("resume");
    }

    /// <summary>
    /// Permissions change outside the app (system settings, the OS revoking unused permissions). On every resume the
    /// current OS state is pushed to the page, so the Permissions and onboarding screens never show a stale state.
    /// </summary>
    private async Task PublishPermissionsAsync(string reason) {
        try {
            var permissions = await BuildPermissionsSettingsAsync().ConfigureAwait(false);
            MauiWebberEventHub.Publish(_revisions.Changed("settings", null, "domain.changed",
                payload: new { projectionKey = "settings.permissions", data = permissions }));
            MauiWebberEventHub.Publish(_revisions.Changed("onboarding", null, "domain.invalidated", invalidationKey: "onboarding.snapshot"));
        } catch (Exception exception) {
            _logger.LogException(exception, $"NativeAppBackend.PublishPermissions.{reason}");
        }
    }

    public Task PreloadAsync() {
        var bootstrap = GetBootstrapTask();
        _ = WarmPlatformSnapshotsAsync();
        return bootstrap;
    }

    private async Task WarmPlatformSnapshotsAsync() {
        try {
            await _permissionCenter.GetSnapshotsAsync().ConfigureAwait(false);
        } catch (Exception exception) {
            _logger.LogException(exception, "NativeAppBackend.PlatformWarmup");
        }
    }

    private Task<object> GetBootstrapTask() {
        lock (_bootstrapSync) {
            if (_bootstrapTask is null) {
                _bootstrapTask = BuildBootstrapAsync(CancellationToken.None);
                _bootstrapCreatedUtc = DateTime.UtcNow;
            }
            return _bootstrapTask;
        }
    }

    /// <summary>
    /// A preloaded bootstrap is handed to the first app.bootstrap request (and any concurrent ones) and
    /// then discarded. Later requests — WebView reloads, remote web updates, Android activity recreation,
    /// retries after a failure — always get a freshly built bootstrap, exactly like the browser backend.
    /// </summary>
    private async Task<object> ConsumeBootstrapAsync() {
        Task<object> task;
        lock (_bootstrapSync) {
            var stale = _bootstrapTask is { IsCompleted: true } &&
                (_bootstrapTask.IsFaulted || _bootstrapTask.IsCanceled || DateTime.UtcNow - _bootstrapCreatedUtc > PreloadedBootstrapMaxAge);
            if (stale) _bootstrapTask = null;
            task = GetBootstrapTask();
        }
        try {
            return await task.ConfigureAwait(false);
        } finally {
            lock (_bootstrapSync) {
                if (ReferenceEquals(_bootstrapTask, task)) _bootstrapTask = null;
            }
        }
    }

    public async Task<object?> HandleAsync(NativeAppOperation operation, JsonElement payload, CancellationToken cancellationToken) {
            if (operation.Method == "geo.transport") return await GeoCatalogueTransport.ExecuteAsync(payload, cancellationToken).ConfigureAwait(false);
            var method = operation.Method;
            var currentRevision = _revisions.Snapshot();
            if (method != "app.bootstrap" && operation.Kind == WithinPrayer.Core.Contracts.RpcOperationKind.Query && operation.IfRevision > 0 &&
                currentRevision.Domains.TryGetValue(operation.Domain, out var domainRevision) && domainRevision == operation.IfRevision) {
                return new { notModified = true, revision = domainRevision };
            }
            var execute = new Func<Task<object?>>(async () => method switch {
            "app.bootstrap" => await ConsumeBootstrapAsync().ConfigureAwait(false),
            // Same Core schedule service as the browser backend.
            "today.getSnapshot" => _schedule.Today(),
            "today.refresh" => RefreshToday(),
            "mauiWebber.trace" => new { ok = true },
            // Same Core service as the browser backend; the host only applies its platform side effects.
            "app.getShellSnapshot" => _shell.Shell(),
            "app.close" => new { closed = await CloseAppAsync().ConfigureAwait(false) },
            "app.getLocalization" => WebCatalog.Labels(_shell.Language()),
            "app.getLanguageObject" => _shell.LanguageObject(ReadString(payload, "language")),
            "app.setLanguage" => ApplyShellSideEffects(_shell.SetLanguage(ReadString(payload, "language"))),
            "app.setLabels" => ApplyInterfaceLabels(payload),
            "app.setTheme" => ApplyShellSideEffects(_shell.SetTheme(ReadString(payload, "theme") ?? ReadString(payload, "themeMode"))),
            "calendar.getSnapshot" or "calendar.setMonth" or "calendar.today" or "calendar.nextMonth" or "calendar.previousMonth" =>
                _schedule.Execute(method, ReadString(payload, "month")),
            "qibla.getSnapshot" => await GetQiblaAsync().ConfigureAwait(false),
            "qibla.startSensor" => await StartQiblaSensorAsync().ConfigureAwait(false),
            "qibla.stopSensor" => await StopQiblaSensorAsync().ConfigureAwait(false),
            "qibla.setHeadingMode" => await SetQiblaHeadingModeAsync(payload).ConfigureAwait(false),
            "qibla.updateHeading" => await UpdateQiblaHeadingAsync(payload).ConfigureAwait(false),
            "qibla.adjustManualHeading" => AdjustQiblaManualHeading(payload),
            "qibla.commitManualHeading" => await CommitQiblaManualHeadingAsync().ConfigureAwait(false),
            "qibla.setDisplayMode" => await SetQiblaDisplayModeAsync(payload).ConfigureAwait(false),
            "qibla.setVisualFilter" => await SetQiblaVisualFilterAsync(payload).ConfigureAwait(false),
            "qibla.setSkyGuides" => UpdateQibla(current => current.With(
                skyGuides: QiblaProjection.StoreSkyGuides(QiblaProjection.ReadSkyGuidesPayload(payload)))),
            // Same Core domain service as the browser backend.
            "tasbih.getSnapshot" or "tasbih.increment" or "tasbih.reset" or "tasbih.selectPreset" or
            "tasbih.addPreset" or "tasbih.updatePreset" or "tasbih.removePreset" or "tasbih.addItem" or
            "tasbih.updateItem" or "tasbih.moveItem" or "tasbih.removeItem" =>
                _tasbihService.Execute(method, payload, ResolveLanguage(_settingsService.Load().Language)),
            "qada.getSnapshot" or "qada.getHistory" or "qada.preview" or "qada.addSegment" or "qada.updateSegment" or
            "qada.removeSegment" or "qada.addManual" or "qada.importBalance" or "qada.setMargin" or "qada.setOwed" or
            "qada.pray" or "qada.prayFullDay" or "qada.undo" or "qada.revert" or "qada.setPreferences" or "qada.setPlan" or "qada.export" or "qada.previewBackup" or "qada.importBackup" or "qada.setReminders" =>
                _qadaService.Execute(method, payload, _shell.Language()),
            "home.getSnapshot" or "home.export" or "home.import" or "home.setMode" or "home.addWidget" or "home.moveWidget" or
            "home.swapWidgets" or "home.resizeWidget" or "home.removeWidget" or "home.copyLayout" or "home.reset" =>
                _homeService.Execute(method, payload, _shell.Language()),
            "alarm.getSnapshot" => await GetAlarmSnapshotAsync().ConfigureAwait(false),
            "alerts.getUpcoming" => PrayerAlertPlan.Upcoming(_settingsService.Load(), DateTime.UtcNow, _shell.Language(), new WebPrayerMonthFactory()),
            "alarm.snooze" => await SnoozeAlarmAsync(payload).ConfigureAwait(false),
            "alarm.stop" => await StopAlarmAsync(payload).ConfigureAwait(false),
            "alarm.test" => QueuePlatformOperation(method, "alarm", payload, () => TestAdhanAlarmAsync(payload)),
            "notification.test" => QueuePlatformOperation(method, "notification", payload, () => TestAdhanNotificationAsync(payload)),
            "notification.testQada" => QueuePlatformOperation(method, "notification", payload, TestQadaNotificationAsync),
            "permissions.request" => QueuePlatformOperation(method, "permissions", payload, () => RequestPermissionAsync(payload)),
            "permissions.requestAll" => QueuePlatformOperation(method, "permissions", payload, RequestAllPermissionsAsync),
            "location.refresh" => QueuePlatformOperation(method, "location", payload, () => RefreshLocationAsync(payload)),
            "location.reverseGeocode" => QueuePlatformOperation(method, "location", payload, () => ReverseGeocodeLocationAsync(payload)),
            "adhan.sound.preview" => QueuePlatformOperation(method, "adhan", payload, () => PreviewAdhanSoundAsync(payload)),
            "adhan.sound.stopPreview" => QueuePlatformOperation(method, "adhan", payload, StopAdhanSoundPreviewAsync),
            "adhan.sound.addCustom" => QueuePlatformOperation(method, "adhan", payload, ImportCustomAdhanSoundAsync),
            "adhan.sound.removeCustom" => await RemoveCustomAdhanSoundAsync(payload).ConfigureAwait(false),
            "adhan.sound.download" => QueuePlatformOperation(method, "adhan", payload, () => DownloadAdhanSoundAsync(payload)),
            "adhan.sound.removeDownload" => await RemoveDownloadedAdhanSoundAsync(payload).ConfigureAwait(false),
            "external.openEmail" => QueuePlatformOperation(method, "external", payload, () => OpenEmailAsync(payload)),
            "external.call" => QueuePlatformOperation(method, "external", payload, () => OpenPhoneAsync(payload)),
            "external.openUrl" => QueuePlatformOperation(method, "external", payload, () => OpenUrlAsync(payload)),
            "external.reportIssue" => QueuePlatformOperation(method, "external", payload, OpenIssueReportAsync),
            "wallpaper.getState" => WallpaperState(),
            "wallpaper.apply" => QueuePlatformOperation(method, "wallpaper", payload, ApplyWallpaperAsync),
            "wallpaper.pickImage" => QueuePlatformOperation(method, "wallpaper", payload, PickWallpaperImageAsync),
            "wallpaper.clearImage" => ClearWallpaperImage(),
            "wallpaper.setOptions" => SetWallpaperOptions(payload),
            "wallpaper.getPreview" => await WallpaperPreviewAsync(payload).ConfigureAwait(false),
#if ANDROID
            // Installed from Google Play: Play knows the newest version and installs it (its own update screen).
            "appUpdate.getStoreStatus" => await WithinPrayer.Platforms.Android.PlayStoreUpdates.StatusAsync().ConfigureAwait(false),
            "appUpdate.openStore" => await WithinPrayer.Platforms.Android.PlayStoreUpdates.OpenAsync().ConfigureAwait(false),
#else
            "appUpdate.getStoreStatus" => new { source = "none" },
            "appUpdate.openStore" => new { opened = "none" },
#endif
            "settings.getSnapshot" => await GetSettingsSnapshotAsync(payload).ConfigureAwait(false),
            "settings.update" => await SetSettingsFieldAsync(payload).ConfigureAwait(false),
            // Same Core widget service as the browser backend; the host refreshes the Windows widget board on change.
            "widgets.getCatalog" or "widgets.getProfiles" or "widgets.createProfile" or "widgets.updateProfile" or
            "widgets.duplicateProfile" or "widgets.deleteProfile" or "widgets.getPreview" or "widgets.getInstalledInstances" or
            "widgets.assignProfile" => _widgetRpc.Execute(method, payload),
#if ANDROID
            "widgets.pin" => new { requested = await CustomWidgetPinning.RequestAsync(CorePayload.String(payload, "profileId") ?? "").ConfigureAwait(false) },
#else
            "widgets.pin" => new { requested = false },
#endif
            "widgets.companion.getState" => _windowsWidgetCompanion.GetState(),
            "widgets.companion.updateSettings" => await UpdateWidgetCompanionSettingsAsync(payload, cancellationToken).ConfigureAwait(false),
            "widgets.companion.open" => await _windowsWidgetCompanion.OpenAsync(cancellationToken).ConfigureAwait(false),
            "widgets.companion.close" => await _windowsWidgetCompanion.CloseAsync(cancellationToken).ConfigureAwait(false),
            "widgets.companion.beginDrag" => new { accepted = await _windowsWidgetCompanion.BeginDragAsync(cancellationToken).ConfigureAwait(false) },
            "onboarding.getSnapshot" => await BuildOnboardingSnapshotAsync().ConfigureAwait(false),
            "onboarding.complete" => _shell.CompleteOnboarding(),
            "automation.writeReports" => WriteAutomationReports(payload),
            // Saved native crashes, handed to the page once; it sends them only when diagnostic reports are on.
            "diagnostics.takeNativeCrashes" => NativeCrashStore.TakeAll(),
                _ => throw new InvalidOperationException($"Unknown MauiWebber RPC method: {method}")
            });
            if (operation.Kind is WithinPrayer.Core.Contracts.RpcOperationKind.Command or WithinPrayer.Core.Contracts.RpcOperationKind.CompatibilityAdapter) {
                var coordinated = await _application.CommandAsync(
                    new ApplicationCommandRequest(
                        operation.RequestId,
                        operation.CommandId ?? operation.RequestId,
                        method,
                        operation.Domain,
                        operation.ExpectedRevision),
                    _ => execute(),
                    cancellationToken).ConfigureAwait(false);
                return coordinated.Data;
            } else {
                return await _operations.RunAsync(
                    BuildOperationKey(method, payload),
                    currentRevision.Global,
                    _ => execute(),
                    cancellationToken).ConfigureAwait(false);
            }
    }

    private async Task<object> BuildBootstrapAsync(CancellationToken cancellationToken) {
        // Bootstrap only cheap projections needed before React can safely route.
        // Alarm is included because Android alarm launches can arrive before the
        // WebView navigation bridge is ready; the first React render must know
        // whether /alarm is the authoritative startup route.
#if ANDROID
        if (_adhanPlaybackService is AdhanPlaybackService androidPlayback &&
            AndroidAlarmLaunchCoordinator.TryGetPendingPayload(out var pendingAlarm)) {
            await androidPlayback.HandleAndroidAlarmLaunchAsync(
                pendingAlarm,
                source: "Bootstrap",
                presentationMode: AlarmPresentationMode.FullscreenActivity,
                showAlarmScreen: false).ConfigureAwait(false);
        }
#endif
        _calendarMonth = null; // a new UI session starts at the current month, like the browser
        var today = _schedule.Today();
        var alarm = await GetAlarmSnapshotStateAsync().ConfigureAwait(false);
        return new {
            contractVersion = WithinPrayer.Core.Contracts.AppProtocol.ContractVersion,
            persistenceSchemaVersion = WithinPrayer.Core.Contracts.AppProtocol.PersistenceSchemaVersion,
            revisions = _revisions.Snapshot(),
            startup = new {
                route = alarm.IsActive ? "/alarm" : "/",
                intent = alarm.IsActive ? "alarm" : (string?)null
            },
            projections = new {
                shell = _shell.Shell(),
                today,
                home = _homeService.Snapshot(_shell.Language()),
                alarm = alarm.Snapshot,
                // `automation` tells test drivers that writes go to the isolated automation data, never the user's settings.
                capabilities = new { platform = DeviceInfo.Platform.ToString().ToLowerInvariant(), native = true, events = true, automation = AutomationRuntime.IsEnabled }
            }
        };
    }

    private static string BuildOperationKey(string method, JsonElement payload) {
        if (payload.ValueKind != JsonValueKind.Object) return method;
        var body = JsonNode.Parse(payload.GetRawText()) as JsonObject;
        body?.Remove("_rpc");
        body?.Remove("_query");
        return body is null || body.Count == 0 ? method : $"{method}|{body.ToJsonString()}";
    }

    private async Task<(object Snapshot, bool IsActive)> GetAlarmSnapshotStateAsync() {
        var settings = _settingsService.Load();
        var language = ResolveLanguage(settings.Language);
        var model = await _adhanPlaybackService.GetActiveAlarmPresentationModelAsync().ConfigureAwait(false);
        if (model == null) {
            return (WebAlarmSnapshotFactory.Inactive(language), false);
        }

        return (WebAlarmSnapshotFactory.Active(
                language,
                model.PrayerClock,
                model.DelayFromBase,
                model.PrayerName,
                model.ReminderText,
                model.CanSnooze,
                model.MinDelayMinutes,
                model.MaxDelayMinutes,
                model.InitialDelayMinutes), true);
    }

    private async Task<object> GetAlarmSnapshotAsync() {
        var alarm = await GetAlarmSnapshotStateAsync().ConfigureAwait(false);
        return alarm.Snapshot;
    }

    private async Task<object> SnoozeAlarmAsync(JsonElement payload) {
        var scheduled = await _adhanPlaybackService
            .SnoozeActiveAlarmAsync(ReadInt(payload, "minutes", 0))
            .ConfigureAwait(false);
        return await CompleteAlarmActionAsync(payload, scheduled).ConfigureAwait(false);
    }

    private async Task<object> StopAlarmAsync(JsonElement payload) {
        await _adhanPlaybackService.StopAsync().ConfigureAwait(false);
        return await CompleteAlarmActionAsync(payload, completed: true).ConfigureAwait(false);
    }

    private async Task<object> CompleteAlarmActionAsync(JsonElement payload, bool completed) {
#if ANDROID
        // Downloaded web bundles can be older than the APK. Keep dismissing for callers
        // that don't send their own app.close request.
        if (ReadBool(payload, "closeFromFrontend", false)) {
            var alarm = await GetAlarmSnapshotStateAsync().ConfigureAwait(false);
            return new { snapshot = alarm.Snapshot, closeApp = completed && !alarm.IsActive };
        }
#endif
        if (completed) {
            await CloseAlarmHostAsync().ConfigureAwait(false);
        }
        return await GetAlarmSnapshotAsync().ConfigureAwait(false);
    }

    private static async Task CloseAlarmHostAsync() {
#if ANDROID
        await CloseAppAsync().ConfigureAwait(false);
#else
        var shell = Shell.Current;
        var sectionStack = shell?.CurrentItem?.CurrentItem?.Navigation?.NavigationStack;
        var webPage = sectionStack?.LastOrDefault() as MauiWebberPage
            ?? shell?.Navigation?.NavigationStack.LastOrDefault() as MauiWebberPage
            ?? shell?.CurrentPage as MauiWebberPage
            ?? Application.Current?.Windows.FirstOrDefault()?.Page as MauiWebberPage;
        if (webPage != null) await webPage.NavigateToRouteAsync("/", TimeSpan.FromSeconds(3)).ConfigureAwait(false);
#endif
    }

    private static Task<bool> CloseAppAsync() {
#if ANDROID
        return MainThread.InvokeOnMainThreadAsync(() =>
            Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is MainActivity activity && activity.DismissAlarmScreen());
#else
        return Task.FromResult(false);
#endif
    }

    // ---- Qibla: the same Core projection as the browser backend (QiblaProjection) ----
    // Location = the confirmed prayer location (no separate GPS request, never cached per process).
    // Preferences are persisted. Live headings are streamed to the UI as magnetic samples and never stored;
    // the UI converts them to true north with Core's WMM declination and applies Core's smoothing.

    private object BuildQiblaSnapshot() {
        var settings = _settingsService.Load();
        var qibla = settings.Qibla;
        return QiblaProjection.Build(new QiblaInputs(
            ResolveLanguage(settings.Language),
            settings.Location.Latitude,
            settings.Location.Longitude,
            settings.Location.City,
            settings.Location.Country,
            qibla.HeadingMode == QiblaHeadingMode.Manual ? "manual" : "auto",
            qibla.ManualHeading,
            qibla.DisplayMode,
            qibla.VisualFilter,
            qibla.ReadingMode.ToString(),
            qibla.FilterMode.ToString(),
            DateTime.UtcNow,
            qibla.SkyGuides));
    }

    private object UpdateQibla(Func<QiblaPreferences, QiblaPreferences> change) {
        var settings = _settingsService.Load();
        var next = change(settings.Qibla);
        if (!ReferenceEquals(next, settings.Qibla)) SaveSettings(CopySettings(settings, qibla: next));
        return BuildQiblaSnapshot();
    }

    private Task<object> GetQiblaAsync() => Task.FromResult(BuildQiblaSnapshot());

    private Task<object> SetQiblaHeadingModeAsync(JsonElement payload) {
        var mode = AppInputContract.RequiredChoice(ReadString(payload, "mode"), "qibla.headingMode", QiblaProjection.HeadingModes);
        return Task.FromResult(UpdateQibla(current => current.With(
            headingMode: mode == "manual" ? QiblaHeadingMode.Manual : QiblaHeadingMode.Sensor)));
    }

    /// <summary>Live headings are never persisted; kept for contract parity with the browser backend.</summary>
    private Task<object> UpdateQiblaHeadingAsync(JsonElement _) => GetQiblaAsync();

    private object AdjustQiblaManualHeading(JsonElement payload) {
        var delta = ReadDouble(payload, "delta");
        return UpdateQibla(current => current.HeadingMode == QiblaHeadingMode.Manual && double.IsFinite(delta)
            ? current.With(manualHeading: QiblaProjection.Normalize(current.ManualHeading + delta))
            : current);
    }

    private Task<object> CommitQiblaManualHeadingAsync() => GetQiblaAsync();

    private Task<object> SetQiblaDisplayModeAsync(JsonElement payload) {
        var mode = AppInputContract.RequiredChoice(ReadString(payload, "mode"), "qibla.displayMode", QiblaProjection.DisplayModes);
        return Task.FromResult(UpdateQibla(current => current.With(displayMode: mode)));
    }

    private Task<object> SetQiblaVisualFilterAsync(JsonElement payload) {
        var mode = AppInputContract.RequiredChoice(ReadString(payload, "mode"), "qibla.visualFilter", QiblaProjection.VisualFilters);
        return Task.FromResult(UpdateQibla(current => current.With(visualFilter: mode)));
    }

    private async Task<object> StartQiblaSensorAsync() {
        await MainThread.InvokeOnMainThreadAsync(StartQiblaBatteryMonitoring);
#if ANDROID
        if (_androidOrientation.Value.IsSupported) {
            await MainThread.InvokeOnMainThreadAsync(_androidOrientation.Value.Start);
            return BuildQiblaSnapshot();
        }
#endif
        if (!Compass.IsSupported) {
            // Same outcome as a browser without a compass: the UI shows the "unsupported" state.
            MauiWebberEventHub.PublishSensor(new { type = "qibla.sensor", status = "unsupported" });
            return BuildQiblaSnapshot();
        }

        await MainThread.InvokeOnMainThreadAsync(() => {
            if (!_qiblaCompassSubscribed) {
                Compass.ReadingChanged += OnQiblaCompassReadingChanged;
                _qiblaCompassSubscribed = true;
            }
            if (!Compass.IsMonitoring) {
                // No platform low-pass filter: smoothing happens once, in the UI, with Core's parameters.
                Compass.Start(SensorSpeed.Game, applyLowPassFilter: false);
            }
        });
        return BuildQiblaSnapshot();
    }

    private async Task<object> StopQiblaSensorAsync() {
        await MainThread.InvokeOnMainThreadAsync(() => {
            if (_qiblaBatterySubscribed) {
                Battery.Default.BatteryInfoChanged -= OnQiblaBatteryInfoChanged;
                _qiblaBatterySubscribed = false;
            }
#if ANDROID
            if (_androidOrientation.IsValueCreated) _androidOrientation.Value.Stop();
#endif
            if (_qiblaCompassSubscribed) {
                Compass.ReadingChanged -= OnQiblaCompassReadingChanged;
                _qiblaCompassSubscribed = false;
            }
            if (Compass.IsMonitoring) {
                Compass.Stop();
            }
        });
        return new { stopped = true };
    }

    private void StartQiblaBatteryMonitoring() {
        try {
            var battery = Battery.Default;
            if (!_qiblaBatterySubscribed) {
                battery.BatteryInfoChanged += OnQiblaBatteryInfoChanged;
                _qiblaBatterySubscribed = true;
            }
            PublishQiblaPowerSource(battery.PowerSource);
        } catch (Exception exception) {
            _logger.LogException(exception, "NativeAppBackend.QiblaBattery");
            PublishQiblaPowerSource(BatteryPowerSource.Unknown);
        }
    }

    private void OnQiblaBatteryInfoChanged(object? sender, BatteryInfoChangedEventArgs args) =>
        PublishQiblaPowerSource(args.PowerSource);

    private void PublishQiblaPowerSource(BatteryPowerSource source) =>
        MauiWebberEventHub.Publish(_revisions.Changed("qibla", null, "qibla.power", payload: new {
            chargerConnected = source is BatteryPowerSource.AC or BatteryPowerSource.Usb or BatteryPowerSource.Wireless
        }));

    private void OnQiblaCompassReadingChanged(object? sender, CompassChangedEventArgs args) {
        // Magnetic heading of the device's natural top edge. Declination (Core WMM) and screen rotation are
        // applied by the UI for every platform, so they are never applied twice.
        MauiWebberEventHub.PublishSensor(new {
            type = "qibla.heading",
            heading = args.Reading.HeadingMagneticNorth,
            reference = "magnetic",
            frame = "device",
            accuracy = (double?)null
        });
    }

    private async Task<object?> GetSettingsSnapshotAsync(JsonElement payload) {
        var section = ReadString(payload, "section");
        var settings = _settingsService.Load();
        return section switch {
            "locations" => _location.Snapshot(_shell.Language()),
            "theme" => _shell.ThemeSection(),
            "adhan" or "notifications" => _alerts.Snapshot(section, _shell.Language()),
            "permissions" => await BuildPermissionsSettingsAsync().ConfigureAwait(false),
            "alarmReminders" or "calendar" => _alerts.Snapshot(section, _shell.Language()),
            "about" => BuildAboutSettings(),
            null or "" => new {
                locations = _location.Snapshot(_shell.Language()),
                theme = _shell.ThemeSection(),
                adhan = _alerts.Snapshot("adhan", _shell.Language()),
                notifications = _alerts.Snapshot("notifications", _shell.Language()),
                permissions = await BuildPermissionsSettingsAsync().ConfigureAwait(false),
                alarmReminders = _alerts.Snapshot("alarmReminders", _shell.Language())
            },
            _ => throw new ArgumentException($"Unknown settings section '{section}'.", nameof(section))
        };
    }

    private object BuildAboutSettings() => new {
        name = WebCatalog.AboutInfo.Name,
        tagline = T("tagline"),
        privacy = T("privacy"),
        source = T("source"),
        maintainer = WebCatalog.AboutInfo.Maintainer,
        contact = T("contact"),
        email = WebCatalog.AboutInfo.Email,
        website = WebCatalog.AboutInfo.Website,
        websiteNote = T("websiteNote"),
        report = T("report"),
        remoteWebUrl = _webUpdater.RemoteBaseUrl.AbsoluteUri,
        defaultRemoteWebUrl = WebCatalog.AboutInfo.RemoteWebUrl
    };

    private async Task<object> SetSettingsFieldAsync(JsonElement payload) {
        var section = ReadString(payload, "section") ?? "";
        var field = ReadString(payload, "field") ?? "";
        if (!payload.TryGetProperty("value", out var value)) {
            return new { ok = false, section, field, error = "Missing value" };
        }

        if (string.Equals(section, "theme", StringComparison.Ordinal)) {
            return ApplyShellSideEffects(_shell.UpdateThemeField(field, value));
        }

        if (string.Equals(section, "locations", StringComparison.Ordinal) && string.Equals(field, "value", StringComparison.Ordinal)) {
            var confirmed = _location.Update(value, _shell.Language());
            ReconcileNotificationsInBackground("locations");
            return confirmed;
        }

        if (PrayerAlertSettingsService.Handles(section)) {
            var result = _alerts.Update(section, field, value, _shell.Language());
            if (section is "adhan" or "notifications" or "calendar") ReconcileNotificationsInBackground(section);
            if (section == "calendar") {
                // The month and occasions cards follow the main calendar and the chosen traditions.
                QueueWindowsWidgetRefresh("calendar-settings");
#if ANDROID
                global::WithinPrayer.Platforms.Android.WidgetUpdateCoordinator.RequestImmediateRefresh("calendar-settings");
#endif
            }
            return result;
        }

        // Same contract as the browser backend: an unknown section is an error, not a silent ok=false.
        throw new ArgumentException($"Unsupported settings patch '{section}.{field}' or invalid value shape.");
    }

    /// <summary>The interface sent its language file; when it changed, native texts (notifications, widgets) follow it.</summary>
    private object ApplyInterfaceLabels(JsonElement payload) {
        var changed = _shell.ApplyLabels(payload);
        if (changed) {
            LocalizationManager.NotifyLabelsChanged();
            ReconcileNotificationsInBackground("language");
        }
        return new { ok = true, changed };
    }

    /// <summary>Platform side effects after a shell/theme change: MAUI localization and native window theme.</summary>
    private object ApplyShellSideEffects(object result) {
        var settings = _settingsService.Load();
        LocalizationManager.SetLanguage(_shell.ResolveLanguage(settings.Language));
        ThemeManager.ApplyTheme(settings);
        return result;
    }

    private static string NativePlatformName() =>
        DeviceInfo.Platform == DevicePlatform.WinUI ? "windows"
        : DeviceInfo.Platform == DevicePlatform.Android ? "android"
        : DeviceInfo.Platform == DevicePlatform.iOS ? "ios"
        : DeviceInfo.Platform.ToString().ToLowerInvariant();

    /// <summary>
    /// The refreshed snapshot comes from Core (same as the browser). The native refresh (GPS fix when in GPS mode,
    /// notification schedule, widget snapshot cache) runs in the background and never holds the data call open.
    /// </summary>
    private object RefreshToday() {
        _ = Task.Run(async () => {
            try {
                await _today.HandleAsync("today.refresh", default, CancellationToken.None).ConfigureAwait(false);
            } catch (Exception exception) {
                _logger.LogException(exception, "NativeAppBackend.TodayRefresh");
            }
        });
        return _schedule.Today();
    }

    /// <summary>A changed location moves every prayer time: reschedule without holding the data call open.</summary>
    private void ReconcileNotificationsInBackground(string section) {
        _ = Task.Run(async () => {
            try {
                await _notificationBootstrapper
                    .EnsureScheduledAsync($"WebSettings:{section}", requestPermissions: false, force: true)
                    .ConfigureAwait(false);
            } catch (Exception exception) {
                _logger.LogException(exception, $"NativeAppBackend.Reconcile.{section}");
            }
        });
    }

    private async Task<PlatformOperationCompletion> RequestAllPermissionsAsync() {
        if (!AutomationRuntimeEnabled()) await ResolveAllPermissionsAsync().ConfigureAwait(false);
        return new PlatformOperationCompletion(await BuildPermissionsSettingsAsync().ConfigureAwait(false), "settings.permissions");
    }

    private async Task<PlatformOperationCompletion> RequestPermissionAsync(JsonElement payload) {
        ValidatePermission(payload);
        if (!AutomationRuntimeEnabled()) await ResolvePermissionAsync(payload).ConfigureAwait(false);
        return new PlatformOperationCompletion(await BuildPermissionsSettingsAsync().ConfigureAwait(false), "settings.permissions");
    }

    private static readonly HttpClient AdhanDownloadClient = new() { Timeout = TimeSpan.FromMinutes(3) };

    // A built-in adhan from the website the web app comes from, stored in the app's own folder.
    private async Task<PlatformOperationCompletion> DownloadAdhanSoundAsync(JsonElement payload) {
        var id = ReadString(payload, "id") ?? throw new ArgumentException("Adhan id is required.", nameof(payload));
        await AdhanSoundLibrary.DownloadAsync(id, _webUpdater.RemoteBaseUrl, AdhanDownloadClient).ConfigureAwait(false);
        return new PlatformOperationCompletion(_alerts.Snapshot("adhan", _shell.Language()), "settings.adhan");
    }

    private async Task<object> RemoveDownloadedAdhanSoundAsync(JsonElement payload) {
        var id = ReadString(payload, "id") ?? throw new ArgumentException("Adhan id is required.", nameof(payload));
        await _adhanPlaybackService.StopAsync().ConfigureAwait(false);
        AdhanSoundLibrary.RemoveDownload(id);
        return _alerts.Snapshot("adhan", _shell.Language());
    }

    private async Task<PlatformOperationCompletion> PreviewAdhanSoundAsync(JsonElement payload) {
        var id = ReadString(payload, "id") ?? _settingsService.Load().Notifications.SoundKey;
        var started = AutomationRuntimeEnabled() || await _adhanPlaybackService.PlayPreviewAsync(id).ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = started, simulated = AutomationRuntimeEnabled(), action = "previewSound", id }, null);
    }

    private async Task<PlatformOperationCompletion> StopAdhanSoundPreviewAsync() {
        if (!AutomationRuntimeEnabled()) await _adhanPlaybackService.StopAsync().ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = true, simulated = AutomationRuntimeEnabled(), action = "stopPreview" }, null);
    }

    private async Task<PlatformOperationCompletion> TestAdhanAlarmAsync(JsonElement payload) {
        var id = ReadString(payload, "id") ?? _settingsService.Load().Notifications.SoundKey;
        var scheduled = AutomationRuntimeEnabled() || await _adhanPlaybackService.ScheduleTestAlarmAsync(id, TimeSpan.FromSeconds(12)).ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = scheduled, simulated = AutomationRuntimeEnabled(), action = "testAlarm", id }, null);
    }

    private async Task<PlatformOperationCompletion> TestAdhanNotificationAsync(JsonElement payload) {
        var settings = _settingsService.Load();
        var id = ReadString(payload, "id") ?? settings.Notifications.SoundKey;
        // Windows posts prayer toasts through its own queue, so there the test stays a direct play.
        var started = AutomationRuntimeEnabled() || (OperatingSystem.IsWindows()
            ? await _adhanPlaybackService.PlayPreviewAsync(id).ConfigureAwait(false)
            : await LocalNotificationScheduler.ShowAdhanNotificationTestAsync(settings, id, _logger).ConfigureAwait(false));
        return new PlatformOperationCompletion(new { ok = started, simulated = AutomationRuntimeEnabled(), action = "testNotification", id }, null);
    }

    private async Task<PlatformOperationCompletion> TestQadaNotificationAsync() {
        var shown = AutomationRuntimeEnabled() || await LocalNotificationScheduler.ShowQadaReminderTestAsync(_logger).ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = shown, simulated = AutomationRuntimeEnabled(), action = "testQadaNotification" }, null);
    }

    private object QueuePlatformOperation(
        string method,
        string domain,
        JsonElement payload,
        Func<Task<PlatformOperationCompletion>> execute) {
        var operationId = ReadString(payload, "operationId") ?? Guid.NewGuid().ToString("N");
        _ = Task.Run(async () => {
            // Give the transport time to deliver the acknowledgement before an
            // interactive picker or external application can block the UI thread.
            await Task.Delay(25).ConfigureAwait(false);
            try {
                _logger.LogEvent("PlatformOperation.Start", $"operation={method};operationId={operationId}");
                var completion = await MainThread.InvokeOnMainThreadAsync(execute).ConfigureAwait(false);
                MauiWebberEventHub.Publish(_revisions.Changed(
                    domain,
                    operationId,
                    "platform.operation.completed",
                    payload: new {
                        operationId,
                        operation = method,
                        ok = true,
                        projectionKey = completion.ProjectionKey,
                        data = completion.Data
                    }));
                _logger.LogEvent("PlatformOperation.Completed", $"operation={method};operationId={operationId}");
            } catch (Exception exception) {
                _logger.LogException(exception, $"NativeAppBackend.{method}");
                MauiWebberEventHub.Publish(_revisions.Changed(
                    domain,
                    operationId,
                    "platform.operation.failed",
                    payload: new {
                        operationId,
                        operation = method,
                        ok = false,
                        error = exception.Message
                    }));
            }
        });
        return new { accepted = true, status = "pending", operationId };
    }

    // ---- "Next prayer" live wallpaper (Android): the lock screen of phones that take no app widgets there ----

    private static object WallpaperState() {
#if ANDROID
        var context = global::Android.App.Application.Context;
        var metrics = context.Resources?.DisplayMetrics;
        return new {
            supported = true,
            active = WithinPrayer.Platforms.Android.LiveWallpaper.IsActive(context),
            hasImage = WithinPrayer.Platforms.Android.LiveWallpaper.HasPicture,
            options = WithinPrayer.Platforms.Android.LiveWallpaper.Options.ToPayload(),
            screen = new { width = Math.Min(metrics?.WidthPixels ?? 1080, metrics?.HeightPixels ?? 2280), height = Math.Max(metrics?.WidthPixels ?? 1080, metrics?.HeightPixels ?? 2280) }
        };
#else
        return new { supported = false, active = false, hasImage = false };
#endif
    }

    private static object SetWallpaperOptions(JsonElement payload) {
#if ANDROID
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("options", out var options)) {
            WithinPrayer.Platforms.Android.LiveWallpaper.SaveOptions(WithinPrayer.Platforms.Android.LiveWallpaper.ReadOptions(options));
        }
#endif
        return WallpaperState();
    }

    /// <summary>The editor's live preview: the wallpaper's own drawing with the options being edited (not saved).</summary>
    private static async Task<object> WallpaperPreviewAsync(JsonElement payload) {
#if ANDROID
        var options = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("options", out var draft)
            ? WithinPrayer.Platforms.Android.LiveWallpaper.ReadOptions(draft)
            : WithinPrayer.Platforms.Android.LiveWallpaper.Options;
        return await WithinPrayer.Platforms.Android.LiveWallpaper.RenderPreview(
            global::Android.App.Application.Context, options, ReadInt(payload, "width", 540)).ConfigureAwait(false);
#else
        await Task.CompletedTask;
        return new { image = (string?)null };
#endif
    }

    private static Task<PlatformOperationCompletion> ApplyWallpaperAsync() {
#if ANDROID
        var opened = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity is { } activity
            && WithinPrayer.Platforms.Android.LiveWallpaper.OpenChooser(activity);
        return Task.FromResult(new PlatformOperationCompletion(new { ok = opened, action = "applyWallpaper" }, null));
#else
        return Task.FromResult(new PlatformOperationCompletion(new { ok = false, action = "applyWallpaper" }, null));
#endif
    }

    private async Task<PlatformOperationCompletion> PickWallpaperImageAsync() {
#if ANDROID
        var pick = await FilePicker.Default.PickAsync(new PickOptions {
            PickerTitle = T("liveWallpaperPickTitle"),
            FileTypes = FilePickerFileType.Images
        });
        if (pick == null) return new PlatformOperationCompletion(new { cancelled = true }, null);
        await using var source = await pick.OpenReadAsync();
        var saved = await WithinPrayer.Platforms.Android.LiveWallpaper.SavePictureAsync(global::Android.App.Application.Context, source).ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = saved, state = WallpaperState() }, null);
#else
        await Task.CompletedTask;
        return new PlatformOperationCompletion(new { ok = false }, null);
#endif
    }

    private static object ClearWallpaperImage() {
#if ANDROID
        WithinPrayer.Platforms.Android.LiveWallpaper.ClearPicture();
#endif
        return WallpaperState();
    }

    private async Task<PlatformOperationCompletion> ImportCustomAdhanSoundAsync() {
        if (AutomationRuntimeEnabled()) {
            return new PlatformOperationCompletion(_alerts.Snapshot("adhan", _shell.Language()), "settings.adhan");
        }

        var pick = await FilePicker.Default.PickAsync(new PickOptions {
            PickerTitle = T("PickAdhanSound"),
            FileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>> {
                { DevicePlatform.Android, new[] { "audio/*" } },
                { DevicePlatform.iOS, new[] { "public.audio" } },
                { DevicePlatform.MacCatalyst, new[] { "public.audio" } },
                { DevicePlatform.WinUI, WithinPrayer.Core.Services.AudioFileTypeDetector.PickerExtensions }
            })
        });
        if (pick == null) {
            return new PlatformOperationCompletion(new { cancelled = true }, null);
        }

        var suggestedName = Path.GetFileNameWithoutExtension(pick.FileName)?.Trim() ?? string.Empty;
        var customName = await PromptForCustomAdhanSoundNameAsync(suggestedName).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(customName)) {
            return new PlatformOperationCompletion(new { cancelled = true }, null);
        }

        var key = $"adhan_custom_{Guid.NewGuid():N}";
        var directory = AdhanSoundLibrary.GetCustomSoundsDirectory();
        Directory.CreateDirectory(directory);
        var header = new byte[64];
        string? targetPath = null;
        try {
            await using var source = await pick.OpenReadAsync();
            var headerLength = await source.ReadAsync(header.AsMemory());
            if (headerLength <= 0) throw new InvalidDataException("Selected audio file is empty.");
            var extension = AudioFileTypeDetector.ResolveExtension(pick.FileName, header.AsSpan(0, headerLength));
            var fileName = $"{key}{extension}";
            targetPath = Path.Combine(directory, fileName);
            await using (var target = File.Create(targetPath)) {
                await target.WriteAsync(header.AsMemory(0, headerLength));
                await source.CopyToAsync(target);
            }

            var settings = _settingsService.Load();
            var sounds = settings.Notifications.CustomSounds.ToList();
            sounds.Add(new CustomAdhanSound {
                Key = key,
                Name = customName.Trim(),
                FileName = fileName
            });
            var notifications = CopyNotifications(settings.Notifications, soundKey: key, customSounds: sounds);
            var updated = CopySettings(settings, notifications: notifications);
            SaveSettings(updated);
            return new PlatformOperationCompletion(_alerts.Snapshot("adhan", _shell.Language()), "settings.adhan");
        } catch {
            if (!string.IsNullOrWhiteSpace(targetPath) && File.Exists(targetPath)) File.Delete(targetPath);
            throw;
        }
    }

    private static async Task<string?> PromptForCustomAdhanSoundNameAsync(string suggestedName) {
        return await MainThread.InvokeOnMainThreadAsync(async () => {
            Page? page = Shell.Current
                ?? Application.Current?.Windows.FirstOrDefault()?.Page;
            if (page == null) {
                throw new InvalidOperationException("The app window is not ready to name the selected sound.");
            }

            return await page.DisplayPromptAsync(
                T("AddCustomAdhanSound"),
                T("CustomAdhanNamePrompt"),
                accept: T("add"),
                cancel: T("Cancel"),
                placeholder: T("CustomAdhanNamePlaceholder"),
                maxLength: 80,
                initialValue: suggestedName);
        }).ConfigureAwait(false);
    }

    private async Task<object> RemoveCustomAdhanSoundAsync(JsonElement payload) {
        var id = ReadString(payload, "id") ?? throw new ArgumentException("Custom sound id is required.", nameof(payload));
        var settings = _settingsService.Load();
        var existing = settings.Notifications.CustomSounds.FirstOrDefault(item =>
            string.Equals(item.Key, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Custom sound '{id}' was not found.");
        await _adhanPlaybackService.StopAsync().ConfigureAwait(false);
        var sounds = settings.Notifications.CustomSounds.Where(item =>
            !string.Equals(item.Key, id, StringComparison.OrdinalIgnoreCase)).ToList();
        var overrides = settings.Notifications.PrayerOverrides
            .Select(item => string.Equals(item.SoundKey, id, StringComparison.OrdinalIgnoreCase)
                ? new AdhanPrayerOverride { Prayer = item.Prayer, EnableVibration = item.EnableVibration, Mode = item.Mode }
                : item)
            .Where(item => item.HasEffect())
            .ToList();
        var nextSoundKey = string.Equals(settings.Notifications.SoundKey, id, StringComparison.OrdinalIgnoreCase)
            ? "adhan_default"
            : settings.Notifications.SoundKey;
        var updated = CopySettings(settings, notifications: CopyNotifications(
            settings.Notifications,
            soundKey: nextSoundKey,
            customSounds: sounds,
            prayerOverrides: overrides));
        SaveSettings(updated);
        var path = Path.Combine(AdhanSoundLibrary.GetCustomSoundsDirectory(), existing.FileName);
        if (File.Exists(path)) File.Delete(path);
        return _alerts.Snapshot("adhan", _shell.Language());
    }

    private static async Task<PlatformOperationCompletion> OpenEmailAsync(JsonElement payload) {
        var to = ReadString(payload, "to")?.Trim();
        if (string.IsNullOrWhiteSpace(to) || !to.Contains('@')) throw new ArgumentException("A valid email address is required.");
        if (!AutomationRuntimeEnabled()) {
            await Email.Default.ComposeAsync(new EmailMessage { To = new List<string> { to } });
        }
        return new PlatformOperationCompletion(new { opened = !AutomationRuntimeEnabled(), simulated = AutomationRuntimeEnabled(), target = to }, null);
    }

    private static Task<PlatformOperationCompletion> OpenPhoneAsync(JsonElement payload) {
        var number = ReadString(payload, "number")?.Trim();
        if (string.IsNullOrWhiteSpace(number)) throw new ArgumentException("A phone number is required.");
        if (!AutomationRuntimeEnabled()) PhoneDialer.Default.Open(number);
        return Task.FromResult(new PlatformOperationCompletion(new { opened = !AutomationRuntimeEnabled(), simulated = AutomationRuntimeEnabled(), target = number }, null));
    }

    private static async Task<PlatformOperationCompletion> OpenUrlAsync(JsonElement payload) {
        var value = ReadString(payload, "url")?.Trim();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")) {
            throw new ArgumentException("A valid HTTP(S) URL is required.");
        }
        var opened = AutomationRuntimeEnabled() || await Launcher.Default.OpenAsync(uri);
        if (!opened) throw new InvalidOperationException("Windows did not accept the external URL.");
        return new PlatformOperationCompletion(new { opened = !AutomationRuntimeEnabled(), simulated = AutomationRuntimeEnabled(), target = uri.AbsoluteUri }, null);
    }

    private static async Task<PlatformOperationCompletion> OpenIssueReportAsync() {
        var target = WebCatalog.AboutInfo.Email;
        if (!AutomationRuntimeEnabled()) {
            await Email.Default.ComposeAsync(new EmailMessage {
                Subject = "Within Prayer issue report",
                To = new List<string> { target }
            });
        }
        return new PlatformOperationCompletion(new { opened = !AutomationRuntimeEnabled(), simulated = AutomationRuntimeEnabled(), target }, null);
    }

    private static NotificationSettings CopyNotifications(
        NotificationSettings current,
        string? soundKey = null,
        IReadOnlyList<CustomAdhanSound>? customSounds = null,
        IReadOnlyList<AdhanPrayerOverride>? prayerOverrides = null) => new() {
        EnableAdhan = current.EnableAdhan,
        MobilePrimaryAdhanType = current.MobilePrimaryAdhanType,
        EnableVibration = current.EnableVibration,
        HideOnCloseOnWindows = current.HideOnCloseOnWindows,
        NextPrayerOnLockScreen = current.NextPrayerOnLockScreen,
        RunBackgroundServiceOnWindows = current.RunBackgroundServiceOnWindows,
        MinutesBefore = current.MinutesBefore,
        AdhanVolume = current.AdhanVolume,
        SoundKey = soundKey ?? current.SoundKey,
        CustomSounds = customSounds ?? current.CustomSounds,
        PrayerOverrides = prayerOverrides ?? current.PrayerOverrides,
        VibrationStrength = current.VibrationStrength,
        VibrationPattern = current.VibrationPattern,
        ReminderScope = current.ReminderScope,
        ReminderPrayer = current.ReminderPrayer,
        ReminderItems = current.ReminderItems.ToList(),
        ReminderOffsetsMinutes = current.ReminderOffsetsMinutes.ToList(),
        PendingDeferredReminder = current.PendingDeferredReminder
    };

    private sealed record PlatformOperationCompletion(object Data, string? ProjectionKey);

    private static bool AutomationRuntimeEnabled() => AutomationRuntime.IsEnabled;

    private async Task ResolveAllPermissionsAsync() {
        var snapshots = await _permissionCenter.GetSnapshotsAsync().ConfigureAwait(false);
        foreach (var snapshot in snapshots.Where(item => item.IsSupported && !item.IsGranted && item.Kind != AppPermissionKind.BackgroundLocation)) {
            await _permissionCenter.ResolveAsync(snapshot.Kind).ConfigureAwait(false);
        }
    }

    private async Task ResolvePermissionAsync(JsonElement payload) {
        var kind = ValidatePermission(payload);
        await _permissionCenter.ResolveAsync(kind).ConfigureAwait(false);
    }

    private static AppPermissionKind ValidatePermission(JsonElement payload) {
        var id = ReadString(payload, "id");
        if (string.IsNullOrWhiteSpace(id) || !Enum.TryParse<AppPermissionKind>(id, ignoreCase: true, out var kind)) {
            throw new ArgumentException($"Unknown permission id '{id ?? "<missing>"}'.", nameof(payload));
        }
        return kind;
    }

    private async Task<PlatformOperationCompletion> RefreshLocationAsync(JsonElement payload) {
        var settings = _settingsService.Load();
        var requestedSource = ReadString(payload, "source")?.Trim().ToLowerInvariant() ?? "auto";
        // Windows keeps a saved location until the user explicitly chooses a new one.
        if (requestedSource == "auto" &&
            (!LocationService.AllowsAutomaticRefresh(settings.Location) ||
             (OperatingSystem.IsWindows() && HasUsableCoordinates(settings.Location.Latitude, settings.Location.Longitude)))) {
            return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed = false }, "settings.locations");
        }
        if (AutomationRuntimeEnabled()) {
            return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed = false }, "settings.locations");
        }
        var useGps = requestedSource == "gps";
        if (useGps) {
            var status = await LocationPermissionStatus.CheckAsync().ConfigureAwait(false);
            if (OperatingSystem.IsWindows() && status == Microsoft.Maui.ApplicationModel.PermissionStatus.Unknown &&
                ReadBool(payload, "allowPermissionPrompt", false)) {
                status = await Microsoft.Maui.ApplicationModel.MainThread.InvokeOnMainThreadAsync(
                    Microsoft.Maui.ApplicationModel.Permissions.RequestAsync<AppLocationPermission>)
                    .ConfigureAwait(false);
            }
            if (status != Microsoft.Maui.ApplicationModel.PermissionStatus.Granted) {
                throw new InvalidOperationException(T("webLocationPermissionDenied"));
            }
        } else if (requestedSource == "auto" && !OperatingSystem.IsWindows()) {
            useGps = await LocationPermissionStatus.CheckAsync().ConfigureAwait(false) == Microsoft.Maui.ApplicationModel.PermissionStatus.Granted;
        }
        if (!useGps) return await RefreshIpLocationAsync(settings).ConfigureAwait(false);

        var gpsSettings = CopySettings(
            settings,
            location: new LocationSettings {
                Mode = LocationMode.Gps,
                City = settings.Location.City,
                Country = settings.Location.Country,
                CountryCode = settings.Location.CountryCode,
                Latitude = settings.Location.Latitude,
                Longitude = settings.Location.Longitude,
                TimeZoneId = settings.Location.TimeZoneId,
                LastUpdatedUtc = settings.Location.LastUpdatedUtc,
                Source = "gps"
            });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try {
            var updated = await _dataService.UpdateLocationAsync(gpsSettings, timeout.Token, forceRefresh: true)
                .ConfigureAwait(false);
            if (!HasUsableCoordinates(updated.Location.Latitude, updated.Location.Longitude)) {
                throw new InvalidOperationException(T("webGpsUnavailable"));
            }

            var changed = LocationChanged(settings.Location, updated.Location, "gps");
            if (changed) SaveSettings(updated);
            return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed }, "settings.locations");
        } catch (OperationCanceledException) {
            throw new InvalidOperationException(T("webGpsTimedOut"));
        }
    }

    private async Task<PlatformOperationCompletion> RefreshIpLocationAsync(AppSettings settings) {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var result = await _ipLocationService.GetCurrentLocationAsync(timeout.Token).ConfigureAwait(false)
            ?? throw new InvalidOperationException(T("webIpLocationUnavailable"));
        var location = new LocationSettings {
            Mode = LocationMode.Manual,
            City = result.City,
            Country = result.Country,
            CountryCode = result.CountryCode,
            Latitude = result.Latitude,
            Longitude = result.Longitude,
            TimeZoneId = string.IsNullOrWhiteSpace(result.TimeZoneId) ? settings.Location.TimeZoneId : result.TimeZoneId,
            LastUpdatedUtc = DateTime.UtcNow,
            Source = "ip"
        };
        var changed = LocationChanged(settings.Location, location, "ip");
        var updated = changed ? CopySettings(settings, location: location) : settings;
        if (changed) SaveSettings(updated);
        return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed }, "settings.locations");
    }

    private static bool LocationChanged(LocationSettings current, LocationSettings next, string source) {
        var currentSource = string.IsNullOrWhiteSpace(current.Source)
            ? current.Mode == LocationMode.Gps ? "gps" : "manual"
            : current.Source;
        return !string.Equals(currentSource, source, StringComparison.OrdinalIgnoreCase)
            || Math.Abs(current.Latitude - next.Latitude) >= 0.00001
            || Math.Abs(current.Longitude - next.Longitude) >= 0.00001
            || !string.Equals(current.CountryCode, next.CountryCode, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(current.City, next.City, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<PlatformOperationCompletion> ReverseGeocodeLocationAsync(JsonElement payload) {
        var settings = _settingsService.Load();
        var latitude = ReadDouble(payload, "latitude", settings.Location.Latitude);
        var longitude = ReadDouble(payload, "longitude", settings.Location.Longitude);
        if (!HasUsableCoordinates(latitude, longitude)) {
            throw new ArgumentException("Valid latitude and longitude are required.", nameof(payload));
        }

        var reverse = await _geoLookupService.ReverseAsync(latitude, longitude, CancellationToken.None)
            .ConfigureAwait(false);
        // The geocoded name goes through the same confirmation rules as a browser reverse-geocode.
        var confirmation = JsonSerializer.SerializeToElement(new {
            addressResolved = reverse is not null && !string.IsNullOrWhiteSpace(reverse.CountryCode),
            placeId = (long?)null,
            region = string.Empty,
            useGps = false,
            latitude,
            longitude,
            country = reverse?.CountryCode ?? string.Empty,
            countryName = string.IsNullOrWhiteSpace(reverse?.Country) ? T("UnknownCountry") : reverse.Country,
            city = string.IsNullOrWhiteSpace(reverse?.City) ? T("UnknownCity") : reverse.City,
            locationSource = "manual"
        });
        _location.Update(confirmation, _shell.Language());
        ReconcileNotificationsInBackground("locations");
        return new PlatformOperationCompletion(_location.Snapshot(_shell.Language()), "settings.locations");
    }

    private void SaveSettings(AppSettings settings) {
        _dataService.SaveSettings(settings);
    }

    private static bool HasUsableCoordinates(double latitude, double longitude) {
        return Math.Abs(latitude) <= 90 &&
               Math.Abs(longitude) <= 180 &&
               (Math.Abs(latitude) > 0.000001 || Math.Abs(longitude) > 0.000001);
    }

    private static object WriteAutomationReports(JsonElement payload) {
#if DEBUG && PRAY_AUTOMATION
        if (!AutomationRuntime.IsEnabled) {
            throw new InvalidOperationException("Automation report output is disabled. Build Debug with PrayAutomation=true and set PRAY_AUTOMATION=true.");
        }

        var runId = SanitizeAutomationFileName(ReadString(payload, "runId") ?? DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"));
        var root = Path.Combine(FileSystem.AppDataDirectory, "AutomationReports", runId);
        Directory.CreateDirectory(root);
        var passedPath = Path.Combine(root, "passed.md");
        var failedPath = Path.Combine(root, "failed.md");
        File.WriteAllText(passedPath, ReadString(payload, "passedMarkdown") ?? "# Passed scenarios\n\n0 passed.\n");
        File.WriteAllText(failedPath, ReadString(payload, "failedMarkdown") ?? "# Failed scenarios\n\n0 failed.\n");
        return new { ok = true, runId, passedPath, failedPath };
#else
        throw new InvalidOperationException("Automation report output is disabled. Build Debug with PrayAutomation=true and set PRAY_AUTOMATION=true.");
#endif
    }

    private static string SanitizeAutomationFileName(string value) {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(value.Select(character => invalid.Contains(character) ? '-' : character).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "automation" : sanitized;
    }

    private async Task<object> BuildPermissionsSettingsAsync() {
        IReadOnlyList<AppPermissionSnapshot> snapshots;
        try {
            snapshots = await _permissionCenter.GetSnapshotsAsync().ConfigureAwait(false);
        } catch (Exception exception) {
            _logger.LogException(exception, "NativeAppBackend.BuildPermissionsSettings");
            snapshots = Array.Empty<AppPermissionSnapshot>();
        }

        string alarmStatus;
        try {
            var alarm = await _alarmCapability.GetCurrentDecisionAsync().ConfigureAwait(false);
            alarmStatus = T($"PermissionsAlarmMode_{alarm.SupportStatus}");
        } catch (Exception exception) {
            _logger.LogException(exception, "NativeAppBackend.BuildAlarmPermissionSettings");
            alarmStatus = T("status_error");
        }

        return new {
            alarmMode = new {
                title = T("PermissionsAlarmModeTitle"),
                status = alarmStatus,
                description = T("PermissionsSubtitle")
            },
            items = snapshots.Where(item => item.IsSupported).Select(item => new {
                id = item.Kind.ToString(),
                isGranted = item.IsGranted,
                title = T(PermissionTitleKey(item.Kind)),
                role = item.IsCritical ? "critical" : "optional",
                description = T(PermissionDescriptionKey(item.Kind)),
                fallback = T(PermissionFallbackKey(item.Kind)),
                status = item.IsGranted ? T("PermissionStatus_Enabled") : T("PermissionStatus_Disabled"),
                action = item.IsGranted ? T("PermissionAction_OpenSettings") : T("PermissionAction_Request")
            }).ToList()
        };
    }

    private static string PermissionTitleKey(AppPermissionKind kind) {
        return kind switch {
            AppPermissionKind.Notifications => "PermissionsNotificationsTitle",
            AppPermissionKind.FullScreenIntents => "PermissionsFullScreenIntentTitle",
            AppPermissionKind.DisplayOverApps => "PermissionsOverlayTitle",
            AppPermissionKind.ExactAlarms => "PermissionsExactAlarmTitle",
            AppPermissionKind.Location => "PermissionsLocationTitle",
            AppPermissionKind.BackgroundLocation => "PermissionsBackgroundLocationTitle",
            _ => "PermissionsTitle"
        };
    }

    private static string PermissionDescriptionKey(AppPermissionKind kind) {
        return kind switch {
            AppPermissionKind.Notifications => "PermissionsNotificationsDescription",
            AppPermissionKind.FullScreenIntents => "PermissionsFullScreenIntentDescription",
            AppPermissionKind.DisplayOverApps => "PermissionsOverlayDescription",
            AppPermissionKind.ExactAlarms => "PermissionsExactAlarmDescription",
            AppPermissionKind.Location => "PermissionsLocationDescription",
            AppPermissionKind.BackgroundLocation => "PermissionsBackgroundLocationDescription",
            _ => "PermissionsSubtitle"
        };
    }

    private static string PermissionFallbackKey(AppPermissionKind kind) {
        return kind switch {
            AppPermissionKind.Notifications => "PermissionsNotificationsFallback",
            AppPermissionKind.FullScreenIntents => "PermissionsFullScreenIntentFallback",
            AppPermissionKind.DisplayOverApps => "PermissionsOverlayFallback",
            AppPermissionKind.ExactAlarms => "PermissionsExactAlarmFallback",
            AppPermissionKind.Location => "PermissionsLocationFallback",
            AppPermissionKind.BackgroundLocation => "PermissionsBackgroundLocationFallback",
            _ => "PermissionsSubtitle"
        };
    }

    private async Task<object> BuildOnboardingSnapshotAsync() {
        // Same Core projection as the browser; the native host supplies its own permission list.
        var permissions = await BuildPermissionsSettingsAsync().ConfigureAwait(false);
        return _shell.Onboarding(permissions, _location.Snapshot(_shell.Language()));
    }

    private static string T(string key) {
        return WebCatalog.Translate(ResolveLanguage(LocalizationManager.CurrentLanguage), key);
    }

    private static string ResolveLanguage(string language) {
        return string.IsNullOrWhiteSpace(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase)
            ? LocalizationManager.CurrentLanguage
            : language;
    }

    private async Task<object> UpdateWidgetCompanionSettingsAsync(JsonElement payload, CancellationToken cancellationToken) {
        var patch = WidgetRpcService.ParseCompanionPatch(payload);
        var previous = _widgets.Snapshot().Companion;
        if (patch.StartWithWindows.HasValue && !_windowsWidgetStartup.SetEnabled(patch.StartWithWindows.Value)) {
            throw new InvalidOperationException("Windows rejected the Companion startup registration change.");
        }
        WidgetCompanionSettings settings;
        try {
            settings = _widgets.UpdateCompanion(patch);
        } catch {
            if (patch.StartWithWindows.HasValue) _windowsWidgetStartup.SetEnabled(previous.StartWithWindows);
            throw;
        }
        var state = await _windowsWidgetCompanion.ApplySettingsAsync(settings, cancellationToken).ConfigureAwait(false);
        QueueWindowsWidgetRefresh("companion-settings");
        return new { settings, state, document = _widgets.Snapshot() };
    }

    private void QueueWindowsWidgetRefresh(string reason) {
        if (!OperatingSystem.IsWindows()) return;
        _ = _windowsWidgetPublisher.RefreshAsync(reason);
    }

    private static string? ReadString(JsonElement payload, string propertyName) {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(propertyName, out var property) ||
            property.ValueKind == JsonValueKind.Null) {
            return null;
        }

        if (property.ValueKind == JsonValueKind.String) {
            return property.GetString();
        }

        throw new ArgumentException($"Invalid '{propertyName}': expected a string.", propertyName);
    }

    private static double ReadDouble(JsonElement payload, string propertyName) {
        return ReadDouble(payload, propertyName, 0);
    }

    private static double ReadDouble(JsonElement payload, string propertyName, double fallback) {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(propertyName, out var property)) {
            return fallback;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetDouble(out var value) && double.IsFinite(value)) {
            return value;
        }

        throw new ArgumentException($"Invalid '{propertyName}': expected a finite number.", propertyName);
    }

    private static int ReadInt(JsonElement payload, string propertyName, int fallback) {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(propertyName, out var property)) {
            return fallback;
        }

        if (property.ValueKind == JsonValueKind.Number && property.TryGetInt32(out var value)) {
            return value;
        }

        if (property.ValueKind == JsonValueKind.String &&
            int.TryParse(property.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) {
            return value;
        }

        throw new ArgumentException($"Invalid '{propertyName}': expected an integer.", propertyName);
    }

    private static bool ReadBool(JsonElement payload, string propertyName, bool fallback) {
        if (payload.ValueKind != JsonValueKind.Object ||
            !payload.TryGetProperty(propertyName, out var property)) {
            return fallback;
        }

        return property.ValueKind switch {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(property.GetString(), out var value) => value,
            _ => throw new ArgumentException($"Invalid '{propertyName}': expected a boolean.", propertyName)
        };
    }

    private static bool TryGetObject(JsonElement payload, string propertyName, out JsonElement property) {
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(propertyName, out property)) {
            if (property.ValueKind == JsonValueKind.Object) return true;
            throw new ArgumentException($"Invalid '{propertyName}': expected an object.", propertyName);
        }

        property = default;
        return false;
    }

    private static AppSettings CopySettings(
        AppSettings current,
        LocationSettings? location = null,
        CalculationMethod? method = null,
        Madhhab? madhhab = null,
        HighLatitudeRule? highLatitudeRule = null,
        SunAngleSettings? sunAngles = null,
        PrayerOffsets? offsets = null,
        FastingOffsets? fastingOffsets = null,
        FastingReminderSettings? fastingReminders = null,
        NotificationSettings? notifications = null,
        AlarmRemindersSettings? alarmReminders = null,
        QiblaPreferences? qibla = null,
        ClockFormat? clockFormat = null,
        int? textScale = null,
        TasbihSettings? tasbih = null,
        string? language = null,
        bool? languageSelected = null,
        ThemeMode? themeMode = null,
        int? accentIndex = null,
        bool? onboardingCompleted = null) {
        return new AppSettings {
            Location = location ?? current.Location,
            Method = method ?? current.Method,
            Madhhab = madhhab ?? current.Madhhab,
            HighLatitudeRule = highLatitudeRule ?? current.HighLatitudeRule,
            SunAngles = sunAngles ?? current.SunAngles,
            Offsets = offsets ?? current.Offsets,
            FastingOffsets = fastingOffsets ?? current.FastingOffsets,
            FastingReminders = fastingReminders ?? current.FastingReminders,
            Notifications = notifications ?? current.Notifications,
            AlarmReminders = alarmReminders ?? current.AlarmReminders,
            Qibla = qibla ?? current.Qibla,
            ClockFormat = clockFormat ?? current.ClockFormat,
            TextScale = textScale ?? current.TextScale,
            Tasbih = tasbih ?? current.Tasbih,
            Calendar = current.Calendar,
            Language = language ?? current.Language,
            LanguageSelected = languageSelected ?? current.LanguageSelected,
            ThemeMode = themeMode ?? current.ThemeMode,
            AccentIndex = accentIndex ?? current.AccentIndex,
            OnboardingCompleted = onboardingCompleted ?? current.OnboardingCompleted
        };
    }

    private static double NormalizeAngle(double angle) {
        var normalized = (angle % 360 + 360) % 360;
        return normalized > 180 ? 360 - normalized : normalized;
    }
}
