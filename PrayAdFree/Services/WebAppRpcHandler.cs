using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MauiWebber;
using PrayAdFree.Core.Models;
using PrayAdFree.Core.Services;
using Microsoft.Maui.Devices.Sensors;
#if ANDROID
using Pray_Ad_Free.Platforms.Android;
#endif

namespace Pray_Ad_Free.Services;

public sealed class NativeAppBackend {
    private static readonly JsonSerializerOptions WidgetJsonOptions = new(JsonSerializerDefaults.Web) { PropertyNameCaseInsensitive = true };
    private readonly TodayWebRpcHandler _today;
    private readonly ICalendarProjectionSource _calendar;
    private readonly IQiblaProjectionSource _qibla;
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
    private readonly AppShellService _shell;
    private readonly LocationService _location;
    private readonly PrayerAlertSettingsService _alerts;
    private readonly IWindowsWidgetProjectionPublisher _windowsWidgetPublisher;
    private readonly IWindowsWidgetCompanionService _windowsWidgetCompanion;
    private readonly IWindowsWidgetStartupRegistration _windowsWidgetStartup;
    private readonly WidgetProjectionFactory _widgetProjectionFactory = new();
    private readonly WidgetLayoutResolver _widgetLayoutResolver = new();
    private readonly WebPrayerMonthFactory _widgetPrayerFactory = new();
    private readonly IslamicOccasionCatalog _islamicOccasions = new();
    private readonly object _bootstrapSync = new();
    private Task<object>? _bootstrapTask;
    private DateTime _bootstrapCreatedUtc;
    private static readonly TimeSpan PreloadedBootstrapMaxAge = TimeSpan.FromSeconds(30);
    private DateTime _calendarMonth = DateTime.Today;
    private bool _qiblaCompassSubscribed;

    public NativeAppBackend(
        TodayWebRpcHandler today,
        ICalendarProjectionSource calendar,
        IQiblaProjectionSource qibla,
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
        _calendar = calendar;
        _qibla = qibla;
        _settingsService = settingsService;
        _tasbihService = new TasbihService(settingsService);
        // "auto" language follows the operating system UI language, like the browser follows navigator.language.
        _shell = new AppShellService(settingsService, () => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName);
        // Places this device resolved before (geocoding cache) are offered next to the shared catalog.
        _alerts = new PrayerAlertSettingsService(settingsService, new PrayerAlertPlatform(
            NativePlatformName(), AdhanSoundLibrary.BuiltinCatalog, AdhanSoundLibrary.IsPlayableCustomSound));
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
        _calendarMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        App.AppResumed += OnAppResumed;
    }

    private void OnAppResumed(object? sender, EventArgs args) {
        MauiWebberEventHub.Publish(_revisions.Changed("app", null, "backend.resumed", invalidationKey: "app.*"));
        MauiWebberEventHub.Publish(_revisions.Changed("today", null, "domain.invalidated", invalidationKey: "today.snapshot"));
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
            var method = operation.Method;
            var currentRevision = _revisions.Snapshot();
            if (method != "app.bootstrap" && operation.Kind == PrayAdFree.Core.Contracts.RpcOperationKind.Query && operation.IfRevision > 0 &&
                currentRevision.Domains.TryGetValue(operation.Domain, out var domainRevision) && domainRevision == operation.IfRevision) {
                return new { notModified = true, revision = domainRevision };
            }
            var execute = new Func<Task<object?>>(async () => method switch {
            "app.bootstrap" => await ConsumeBootstrapAsync().ConfigureAwait(false),
            "today.getSnapshot" => await _today.HandleAsync(method, payload, cancellationToken).ConfigureAwait(false),
            // Same contract as the browser backend: the command result IS the refreshed snapshot.
            "today.refresh" => await _today.HandleAsync("today.refresh", default, cancellationToken).ConfigureAwait(false),
            "mauiWebber.trace" => new { ok = true },
            // Same Core service as the browser backend; the host only applies its platform side effects.
            "app.getShellSnapshot" => _shell.Shell(),
            "app.getLocalization" => WebCatalog.Labels(_shell.Language()),
            "app.getLanguageObject" => _shell.LanguageObject(ReadString(payload, "language")),
            "app.setLanguage" => ApplyShellSideEffects(_shell.SetLanguage(ReadString(payload, "language"))),
            "app.setTheme" => ApplyShellSideEffects(_shell.SetTheme(ReadString(payload, "theme") ?? ReadString(payload, "themeMode"))),
            "calendar.getSnapshot" => await GetCalendarAsync(payload).ConfigureAwait(false),
            "calendar.setMonth" => await SetCalendarMonthAsync(payload).ConfigureAwait(false),
            "calendar.today" => await MoveCalendarAsync(0, today: true).ConfigureAwait(false),
            "calendar.nextMonth" => await MoveCalendarAsync(1).ConfigureAwait(false),
            "calendar.previousMonth" => await MoveCalendarAsync(-1).ConfigureAwait(false),
            "qibla.getSnapshot" => await GetQiblaAsync().ConfigureAwait(false),
            "qibla.startSensor" => await StartQiblaSensorAsync().ConfigureAwait(false),
            "qibla.stopSensor" => await StopQiblaSensorAsync().ConfigureAwait(false),
            "qibla.setHeadingMode" => await SetQiblaHeadingModeAsync(payload).ConfigureAwait(false),
            "qibla.updateHeading" => await UpdateQiblaHeadingAsync(payload).ConfigureAwait(false),
            "qibla.adjustManualHeading" => AdjustQiblaManualHeading(payload),
            "qibla.commitManualHeading" => await CommitQiblaManualHeadingAsync().ConfigureAwait(false),
            "qibla.setDisplayMode" => await SetQiblaDisplayModeAsync(payload).ConfigureAwait(false),
            "qibla.setVisualFilter" => await SetQiblaVisualFilterAsync(payload).ConfigureAwait(false),
            // Same Core domain service as the browser backend.
            "tasbih.getSnapshot" or "tasbih.increment" or "tasbih.reset" or "tasbih.selectPreset" or
            "tasbih.addPreset" or "tasbih.updatePreset" or "tasbih.removePreset" or "tasbih.addItem" or
            "tasbih.updateItem" or "tasbih.moveItem" or "tasbih.removeItem" =>
                _tasbihService.Execute(method, payload, ResolveLanguage(_settingsService.Load().Language)),
            "alarm.getSnapshot" => await GetAlarmSnapshotAsync().ConfigureAwait(false),
            "alarm.snooze" => await SnoozeAlarmAsync(payload).ConfigureAwait(false),
            "alarm.stop" => await StopAlarmAsync().ConfigureAwait(false),
            "alarm.test" => QueuePlatformOperation(method, "alarm", payload, () => TestAdhanAlarmAsync(payload)),
            "notification.test" => QueuePlatformOperation(method, "notification", payload, () => TestAdhanNotificationAsync(payload)),
            "permissions.request" => QueuePlatformOperation(method, "permissions", payload, () => RequestPermissionAsync(payload)),
            "permissions.requestAll" => QueuePlatformOperation(method, "permissions", payload, RequestAllPermissionsAsync),
            "location.refresh" => QueuePlatformOperation(method, "location", payload, () => RefreshLocationAsync(payload)),
            "location.reverseGeocode" => QueuePlatformOperation(method, "location", payload, () => ReverseGeocodeLocationAsync(payload)),
            "adhan.sound.preview" => QueuePlatformOperation(method, "adhan", payload, () => PreviewAdhanSoundAsync(payload)),
            "adhan.sound.stopPreview" => QueuePlatformOperation(method, "adhan", payload, StopAdhanSoundPreviewAsync),
            "adhan.sound.addCustom" => QueuePlatformOperation(method, "adhan", payload, ImportCustomAdhanSoundAsync),
            "adhan.sound.removeCustom" => await RemoveCustomAdhanSoundAsync(payload).ConfigureAwait(false),
            "external.openEmail" => QueuePlatformOperation(method, "external", payload, () => OpenEmailAsync(payload)),
            "external.call" => QueuePlatformOperation(method, "external", payload, () => OpenPhoneAsync(payload)),
            "external.openUrl" => QueuePlatformOperation(method, "external", payload, () => OpenUrlAsync(payload)),
            "external.reportIssue" => QueuePlatformOperation(method, "external", payload, OpenIssueReportAsync),
            "settings.getSnapshot" => await GetSettingsSnapshotAsync(payload).ConfigureAwait(false),
            "settings.update" => await SetSettingsFieldAsync(payload).ConfigureAwait(false),
            "widgets.getCatalog" => WidgetProfileService.Catalog,
            "widgets.getProfiles" => _widgets.Snapshot(),
            "widgets.createProfile" => CreateWidgetProfile(payload),
            "widgets.updateProfile" => UpdateWidgetProfile(payload),
            "widgets.duplicateProfile" => DuplicateWidgetProfile(payload),
            "widgets.deleteProfile" => DeleteWidgetProfile(payload),
            "widgets.getPreview" => BuildWidgetPreview(payload),
            "widgets.getInstalledInstances" => _widgets.Snapshot().Assignments,
            "widgets.assignProfile" => AssignWidgetProfile(payload),
            "widgets.companion.getState" => _windowsWidgetCompanion.GetState(),
            "widgets.companion.updateSettings" => await UpdateWidgetCompanionSettingsAsync(payload, cancellationToken).ConfigureAwait(false),
            "widgets.companion.open" => await _windowsWidgetCompanion.OpenAsync(cancellationToken).ConfigureAwait(false),
            "widgets.companion.close" => await _windowsWidgetCompanion.CloseAsync(cancellationToken).ConfigureAwait(false),
            "widgets.companion.beginDrag" => new { accepted = await _windowsWidgetCompanion.BeginDragAsync(cancellationToken).ConfigureAwait(false) },
            "onboarding.getSnapshot" => await BuildOnboardingSnapshotAsync().ConfigureAwait(false),
            "onboarding.complete" => _shell.CompleteOnboarding(),
            "automation.writeReports" => WriteAutomationReports(payload),
                _ => throw new InvalidOperationException($"Unknown MauiWebber RPC method: {method}")
            });
            if (operation.Kind is PrayAdFree.Core.Contracts.RpcOperationKind.Command or PrayAdFree.Core.Contracts.RpcOperationKind.CompatibilityAdapter) {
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
        var today = await _today.HandleAsync("today.getSnapshot", default, cancellationToken).ConfigureAwait(false);
        var alarm = await GetAlarmSnapshotStateAsync().ConfigureAwait(false);
        return new {
            contractVersion = PrayAdFree.Core.Contracts.AppProtocol.ContractVersion,
            persistenceSchemaVersion = PrayAdFree.Core.Contracts.AppProtocol.PersistenceSchemaVersion,
            revisions = _revisions.Snapshot(),
            startup = new {
                route = alarm.IsActive ? "/alarm" : "/",
                intent = alarm.IsActive ? "alarm" : (string?)null
            },
            projections = new {
                shell = _shell.Shell(),
                today,
                alarm = alarm.Snapshot,
                capabilities = new { platform = DeviceInfo.Platform.ToString().ToLowerInvariant(), native = true, events = true }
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
        if (scheduled) {
            await CloseAlarmHostAsync().ConfigureAwait(false);
        }

        return await GetAlarmSnapshotAsync().ConfigureAwait(false);
    }

    private async Task<object> StopAlarmAsync() {
        await _adhanPlaybackService.StopAsync().ConfigureAwait(false);
        await CloseAlarmHostAsync().ConfigureAwait(false);
        return await GetAlarmSnapshotAsync().ConfigureAwait(false);
    }

    private static async Task CloseAlarmHostAsync() {
        var shell = Shell.Current;
        var sectionStack = shell?.CurrentItem?.CurrentItem?.Navigation?.NavigationStack;
        var webPage = sectionStack?.LastOrDefault() as MauiWebberPage
            ?? shell?.Navigation?.NavigationStack.LastOrDefault() as MauiWebberPage
            ?? shell?.CurrentPage as MauiWebberPage
            ?? Application.Current?.Windows.FirstOrDefault()?.Page as MauiWebberPage;
        if (webPage != null) await webPage.NavigateToRouteAsync("/", TimeSpan.FromSeconds(3)).ConfigureAwait(false);
    }

    private async Task<object> GetCalendarAsync(JsonElement payload) {
        var requestedMonth = ReadString(payload, "month");
        if (!string.IsNullOrWhiteSpace(requestedMonth) &&
            DateTime.TryParse($"{requestedMonth}-01", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)) {
            _calendarMonth = new DateTime(parsed.Year, parsed.Month, 1);
        }

        await LoadCalendarMonthAsync().ConfigureAwait(false);
        return BuildCalendarSnapshot();
    }

    private Task<object> SetCalendarMonthAsync(JsonElement payload) {
        return GetCalendarAsync(payload);
    }

    private async Task<object> MoveCalendarAsync(int offset, bool today = false) {
        _calendarMonth = today
            ? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1)
            : _calendarMonth.AddMonths(offset);
        await LoadCalendarMonthAsync().ConfigureAwait(false);
        return BuildCalendarSnapshot();
    }

    private async Task LoadCalendarMonthAsync() {
        var changed = _calendar.SelectedMonth.Year != _calendarMonth.Year ||
                      _calendar.SelectedMonth.Month != _calendarMonth.Month;
        if (changed) {
            _calendar.SelectedMonth = _calendarMonth;
        } else {
            await _calendar.LoadAsync().ConfigureAwait(false);
        }

        while (_calendar.IsBusy) {
            await Task.Delay(20).ConfigureAwait(false);
        }

        // Do not return a new header paired with stale days from the previous month.
        if (_calendar.Days.Count == 0 ||
            _calendar.Days[0].SourceDate.Year != _calendarMonth.Year ||
            _calendar.Days[0].SourceDate.Month != _calendarMonth.Month) {
            await _calendar.LoadAsync().ConfigureAwait(false);
            while (_calendar.IsBusy) await Task.Delay(20).ConfigureAwait(false);
        }
    }

    private object BuildCalendarSnapshot() {
        var settings = _dataService.LoadSettings();
        var occasions = _islamicOccasions.ForMadhhab(settings.Madhhab)
            .GroupBy(item => (item.HijriMonth, item.HijriDay))
            .ToDictionary(group => group.Key, group => group.First());
        var enrichedDays = _calendar.Days.Select(day => {
            var hijri = ParseHijri(day.Hijri);
            occasions.TryGetValue((hijri.Month, hijri.Day), out var occasion);
            return new {
                sourceDate = day.SourceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                weekday = (int)day.SourceDate.ToDateTime(TimeOnly.MinValue).DayOfWeek,
                dayNumber = day.SourceDate.Day,
                date = day.Date,
                hijri = LocalizeHijriDate(day.Hijri),
                hijriDay = hijri.Day,
                hijriMonth = hijri.Month,
                hijriMonthName = LocalizeHijriMonth(hijri.MonthName),
                hijriYear = hijri.Year,
                fajr = day.Fajr,
                sunrise = day.Sunrise,
                dhuhr = day.Dhuhr,
                asr = day.Asr,
                maghrib = day.Maghrib,
                isha = day.Isha,
                isToday = IsToday(day),
                occasionKey = occasion?.LabelKey,
                occasionColor = occasion?.Color,
                occasionImportance = occasion?.Importance
            };
        }).ToList();
        var firstHijri = enrichedDays.FirstOrDefault();
        var lastHijri = enrichedDays.LastOrDefault();
        var hijriMonthLabel = firstHijri is null ? "" :
            firstHijri.hijriMonth == lastHijri!.hijriMonth
                ? $"{firstHijri.hijriMonthName} {firstHijri.hijriYear}"
                : $"{firstHijri.hijriMonthName} – {lastHijri.hijriMonthName} {lastHijri.hijriYear}";
        return new {
            selectedMonth = _calendarMonth.ToString("MMMM yyyy", CultureInfo.CurrentUICulture),
            selectedMonthValue = _calendarMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            monthName = _calendarMonth.ToString("MMMM", CultureInfo.CurrentUICulture),
            yearNumber = _calendarMonth.Year,
            monthNumber = _calendarMonth.Month,
            hijriMonthLabel,
            statusMessage = _calendar.StatusMessage,
            days = enrichedDays
        };
    }

    private static (int Day, int Month, string MonthName, int Year) ParseHijri(string value) {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return (0, 0, "", 0);
        _ = int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var day);
        _ = int.TryParse(parts[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var year);
        var monthName = string.Join(" ", parts[1..^1]);
        return (day, HijriMonthNumber(monthName), monthName, year);
    }

    private static int HijriMonthNumber(string name) {
        var normalized = name.ToLowerInvariant().Replace("ḥ", "h").Replace("ḍ", "d").Replace("ṭ", "t").Replace("ʿ", "").Replace("ā", "a").Replace("ī", "i").Replace("ū", "u");
        if (normalized.Contains("muharram")) return 1;
        if (normalized.Contains("safar")) return 2;
        if (normalized.Contains("rabi") && (normalized.Contains("awwal") || normalized.Contains("first"))) return 3;
        if (normalized.Contains("rabi")) return 4;
        if (normalized.Contains("jumad") && (normalized.Contains("ula") || normalized.Contains("awwal") || normalized.Contains("first"))) return 5;
        if (normalized.Contains("jumad")) return 6;
        if (normalized.Contains("rajab")) return 7;
        if (normalized.Contains("shaban")) return 8;
        if (normalized.Contains("ramadan")) return 9;
        if (normalized.Contains("shawwal")) return 10;
        if (normalized.Contains("qadah") || normalized.Contains("qida")) return 11;
        if (normalized.Contains("hijjah") || normalized.Contains("hijja")) return 12;
        return 0;
    }

    private static string LocalizeHijriMonth(string value) {
        return LocalizeHijriDate($"1 {value} 1").Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).SkipLast(1).Aggregate("", (a, b) => string.IsNullOrEmpty(a) ? b : $"{a} {b}");
    }

    private static bool IsToday(CalendarDayRow day) {
        return day.SourceDate == DateOnly.FromDateTime(DateTime.Today);
    }

    private static string LocalizeHijriDate(string value) {
        if (!string.Equals(LocalizationManager.CurrentLanguage, "ar", StringComparison.OrdinalIgnoreCase)) {
            return value;
        }

        return value
            .Replace("Muḥarram", "محرم", StringComparison.OrdinalIgnoreCase)
            .Replace("Safar", "صفر", StringComparison.OrdinalIgnoreCase)
            .Replace("Rabīʿ al-awwal", "ربيع الأول", StringComparison.OrdinalIgnoreCase)
            .Replace("Rabi' al-Awwal", "ربيع الأول", StringComparison.OrdinalIgnoreCase)
            .Replace("Rabīʿ al-thānī", "ربيع الآخر", StringComparison.OrdinalIgnoreCase)
            .Replace("Jumādá al-ūlá", "جمادى الأولى", StringComparison.OrdinalIgnoreCase)
            .Replace("Jumādá al-ākhirah", "جمادى الآخرة", StringComparison.OrdinalIgnoreCase)
            .Replace("Rajab", "رجب", StringComparison.OrdinalIgnoreCase)
            .Replace("Shaʿbān", "شعبان", StringComparison.OrdinalIgnoreCase)
            .Replace("Ramaḍān", "رمضان", StringComparison.OrdinalIgnoreCase)
            .Replace("Shawwāl", "شوال", StringComparison.OrdinalIgnoreCase)
            .Replace("Dhū al-Qaʿdah", "ذو القعدة", StringComparison.OrdinalIgnoreCase)
            .Replace("Dhū al-Ḥijjah", "ذو الحجة", StringComparison.OrdinalIgnoreCase);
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
            DateTime.UtcNow));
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
            "alarmReminders" => _alerts.Snapshot(section, _shell.Language()),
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
        phone = WebCatalog.AboutInfo.Phone,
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
            if (section is "adhan" or "notifications") ReconcileNotificationsInBackground(section);
            return result;
        }

        // Same contract as the browser backend: an unknown section is an error, not a silent ok=false.
        throw new ArgumentException($"Unsupported settings patch '{section}.{field}' or invalid value shape.");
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
        var id = ReadString(payload, "id") ?? _settingsService.Load().Notifications.SoundKey;
        var started = AutomationRuntimeEnabled() || await _adhanPlaybackService.PlayPreviewAsync(id).ConfigureAwait(false);
        return new PlatformOperationCompletion(new { ok = started, simulated = AutomationRuntimeEnabled(), action = "testNotification", id }, null);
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
                { DevicePlatform.WinUI, new[] { ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".flac", ".wma", ".opus", ".amr", ".3gp", ".mp4", ".aiff", ".aif", ".caf" } }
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
                ? new AdhanPrayerOverride { Prayer = item.Prayer, EnableVibration = item.EnableVibration }
                : item)
            .Where(item => item.SoundKey != null || item.EnableVibration != null)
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
                Subject = "Pray Ad Free issue report",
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
        foreach (var snapshot in snapshots.Where(item => item.IsSupported && !item.IsGranted)) {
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
        // Shared rule: a background refresh never replaces a place the user chose by hand.
        if (requestedSource == "auto" && !LocationService.AllowsAutomaticRefresh(settings.Location)) {
            return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed = false }, "settings.locations");
        }
        var locationPermissionGranted = await IsLocationPermissionGrantedAsync().ConfigureAwait(false);
        if (requestedSource == "gps" && !locationPermissionGranted) {
            throw new InvalidOperationException(T("webLocationPermissionDenied"));
        }
        var useGps = requestedSource == "gps" || (requestedSource == "auto" && locationPermissionGranted);
        if (AutomationRuntimeEnabled()) {
            return new PlatformOperationCompletion(new { location = _location.Snapshot(_shell.Language()), changed = false }, "settings.locations");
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

    private static Task<bool> IsLocationPermissionGrantedAsync() {
        return Microsoft.Maui.ApplicationModel.MainThread.InvokeOnMainThreadAsync(async () =>
            await Microsoft.Maui.ApplicationModel.Permissions.CheckStatusAsync<Microsoft.Maui.ApplicationModel.Permissions.LocationWhenInUse>()
                == Microsoft.Maui.ApplicationModel.PermissionStatus.Granted);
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
            _ => "PermissionsSubtitle"
        };
    }

    private async Task<object> BuildOnboardingSnapshotAsync() {
        var permissionSettings = await BuildPermissionsSettingsAsync().ConfigureAwait(false);
        var settings = _settingsService.Load();
        return new {
            language = ResolveLanguage(settings.Language),
            languages = LocalizationManager.GetAvailableLanguages().Select(item => new { code = item.Code, name = item.Name }).ToList(),
            steps = new[] { T("language"), T("PermissionsTitle"), T("Location") },
            step = "location",
            title = T("OnboardingLocationTitle"),
            subtitle = T("OnboardingManualLocationHint"),
            permissions = permissionSettings,
            location = _location.Snapshot(_shell.Language())
        };
    }

    private static string T(string key) {
        return WebCatalog.Translate(ResolveLanguage(LocalizationManager.CurrentLanguage), key);
    }

    private static string ResolveLanguage(string language) {
        return string.IsNullOrWhiteSpace(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase)
            ? LocalizationManager.CurrentLanguage
            : language;
    }

    private object CreateWidgetProfile(JsonElement payload) {
        var templateText = RequireString(payload, "template");
        if (!Enum.TryParse<WidgetTemplateKind>(templateText, true, out var template)) {
            throw new ArgumentException($"Unknown widget template '{templateText}'.", "template");
        }
        var profile = _widgets.Create(template, ReadString(payload, "name"));
        QueueWindowsWidgetRefresh("create-profile");
        var preview = TryBuildRequestedWidgetPreview(payload, profile);
        return new { profile, document = _widgets.Snapshot(), preview };
    }

    private object UpdateWidgetProfile(JsonElement payload) {
        var id = RequireString(payload, "id");
        if (!TryGetObject(payload, "patch", out var value)) throw new ArgumentException("Widget profile patch is required.", "patch");
        var patch = JsonSerializer.Deserialize<WidgetProfilePatch>(value.GetRawText(), WidgetJsonOptions)
            ?? throw new ArgumentException("Widget profile patch is required.", "patch");
        var profile = _widgets.Update(id, patch);
        QueueWindowsWidgetRefresh("update-profile");
        var preview = TryBuildRequestedWidgetPreview(payload, profile);
        return new { profile, document = _widgets.Snapshot(), preview };
    }

    private object DuplicateWidgetProfile(JsonElement payload) {
        var profile = _widgets.Duplicate(RequireString(payload, "id"), ReadString(payload, "name"));
        QueueWindowsWidgetRefresh("duplicate-profile");
        return new { profile, document = _widgets.Snapshot() };
    }

    private object DeleteWidgetProfile(JsonElement payload) {
        var document = _widgets.Delete(RequireString(payload, "id"));
        QueueWindowsWidgetRefresh("delete-profile");
        return new { document };
    }

    private object AssignWidgetProfile(JsonElement payload) {
        if (!TryGetObject(payload, "assignment", out var value)) throw new ArgumentException("Widget assignment is required.", "assignment");
        var assignment = JsonSerializer.Deserialize<WidgetInstanceAssignment>(value.GetRawText(), WidgetJsonOptions)
            ?? throw new ArgumentException("Widget assignment is required.", "assignment");
        var confirmed = _widgets.Assign(assignment);
        QueueWindowsWidgetRefresh("assign-profile");
        return new { assignment = confirmed, document = _widgets.Snapshot() };
    }

    private async Task<object> UpdateWidgetCompanionSettingsAsync(JsonElement payload, CancellationToken cancellationToken) {
        if (!payload.TryGetProperty("patch", out var patchValue)) throw new ArgumentException("Widget companion settings patch is required.");
        var patch = JsonSerializer.Deserialize<WidgetCompanionSettingsPatch>(patchValue.GetRawText(), WidgetJsonOptions)
            ?? throw new ArgumentException("Widget companion settings patch is invalid.");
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

    private object BuildWidgetPreview(JsonElement payload) {
        var profile = TryGetObject(payload, "profile", out var profileValue)
            ? _widgets.ValidatePreview(JsonSerializer.Deserialize<WidgetProfile>(profileValue.GetRawText(), WidgetJsonOptions)
                ?? throw new ArgumentException("Widget preview profile is required.", "profile"))
            : _widgets.Find(RequireString(payload, "profileId"));
        if (!TryGetObject(payload, "capabilities", out var value)) throw new ArgumentException("Widget capabilities are required.", "capabilities");
        var capabilities = JsonSerializer.Deserialize<WidgetHostCapabilities>(value.GetRawText(), WidgetJsonOptions)
            ?? throw new ArgumentException("Widget capabilities are required.", "capabilities");
        return BuildWidgetPreview(profile, capabilities, NormalizeWidgetLanguage(ReadString(payload, "language") ?? ResolveLanguage(LocalizationManager.CurrentLanguage)));
    }

    private object? TryBuildRequestedWidgetPreview(JsonElement payload, WidgetProfile profile) {
        if (!TryGetObject(payload, "previewCapabilities", out var value)) return null;
        var capabilities = JsonSerializer.Deserialize<WidgetHostCapabilities>(value.GetRawText(), WidgetJsonOptions)
            ?? throw new ArgumentException("Widget preview capabilities are invalid.", "previewCapabilities");
        return BuildWidgetPreview(profile, capabilities, NormalizeWidgetLanguage(ReadString(payload, "previewLanguage") ?? ResolveLanguage(LocalizationManager.CurrentLanguage)));
    }

    private object BuildWidgetPreview(WidgetProfile profile, WidgetHostCapabilities capabilities, string language) {
        WidgetProjection projection;
        try {
            var settings = _dataService.LoadSettings();
            var now = DateTime.Now;
            var today = _widgetPrayerFactory.BuildDay(settings, DateOnly.FromDateTime(now));
            var tomorrow = _widgetPrayerFactory.BuildDay(settings, DateOnly.FromDateTime(now.AddDays(1)));
            var tasbih = TasbihService.WidgetInput(settings.Tasbih);
            projection = _widgetProjectionFactory.Build(
                today,
                tomorrow,
                settings,
                now,
                language,
                settings.Location.Source,
                tasbih.PresetName,
                tasbih.ItemText,
                tasbih.Count,
                tasbih.Target);
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            projection = _widgetProjectionFactory.Error(exception.Message, ResolveLanguage(LocalizationManager.CurrentLanguage));
        }
        return new {
            profile,
            projection,
            renderTree = _widgetLayoutResolver.Resolve(profile, projection, capabilities)
        };
    }

    private static string RequireString(JsonElement payload, string propertyName) =>
        ReadString(payload, propertyName) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new ArgumentException($"Missing '{propertyName}'.", propertyName);

    private static string NormalizeWidgetLanguage(string language) => language switch {
        "ar" => "ar",
        "en" => "en",
        _ => throw new ArgumentException($"Unsupported widget preview language '{language}'.", "language")
    };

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
