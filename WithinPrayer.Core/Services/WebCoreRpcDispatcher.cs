using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Contracts;

namespace WithinPrayer.Core.Services;

public sealed class WebCoreRpcDispatcher {
    private readonly AppRevisionCoordinator _revisions;
    private readonly WidgetProfileService _widgets;
    private WebState _state = WebState.Default();
    // Shared model (same as native). Domains that moved off WebState read and write it through these.
    private readonly InMemorySettingsRepository _settingsService;
    private readonly TasbihService _tasbih;
    private readonly HomeLayoutService _home;
    private readonly QadaService _qada;
    private readonly AppShellService _shell;
    private readonly LocationService _location;
    private readonly PrayerAlertSettingsService _alerts;
    private readonly PrayerScheduleService _schedule;
    private readonly WidgetRpcService _widgetRpc;
    private string? _deviceLanguage;

    public WebCoreRpcDispatcher(WebState? state = null, AppRevision? revision = null, AppSettings? settings = null) {
        _state = state ?? WebState.Default();
        _state.EnsureDefaults();
        _settingsService = new InMemorySettingsRepository(settings ?? WebStateMigration.ToAppSettings(_state));
        _tasbih = new TasbihService(_settingsService);
        _home = new HomeLayoutService(_settingsService);
        _qada = new QadaService(_settingsService);
        _shell = new AppShellService(_settingsService, () => _deviceLanguage);
        _location = new LocationService(_settingsService);
        _alerts = new PrayerAlertSettingsService(_settingsService, PrayerAlertPlatform.Browser);
        // Calendar month is session state on every platform: default (unset) means "the current month".
        _schedule = new PrayerScheduleService(_settingsService, () => CurrentLanguage, () => DateTime.UtcNow,
            () => _state.SelectedMonth == default ? null : _state.SelectedMonth,
            month => _state.SelectedMonth = month);
        _revisions = new AppRevisionCoordinator(revision);
        _widgets = new WidgetProfileService(new InMemoryWidgetProfileRepository(_state.WidgetProfiles.Profiles.Count == 0 ? null : _state.WidgetProfiles));
        _widgetRpc = new WidgetRpcService(_widgets, _settingsService, () => CurrentLanguage, _schedule, _ => PersistWidgetProfiles());
        _state.WidgetProfiles = _widgets.Snapshot();
    }

    public WebState CaptureState() => _state;
    public AppSettings CaptureSettings() => _settingsService.Load();

    private LocationSettings Location => _settingsService.Load().Location;

    public AppRevision CaptureRevision() => _revisions.Snapshot();

    /// <summary>The effective UI language (shared settings; "auto" follows the browser language).</summary>
    private string CurrentLanguage => _shell.Language();

    public object? Dispatch(string method, JsonElement payload) {
        _deviceLanguage = ReadNestedString(payload, "_platform", "language") ?? _deviceLanguage;
        // The location's time zone comes from its coordinates (CoordinateTimeZone, applied on load/save), never
        // from the browser: a VPN-reported place used to get the device zone and showed shifted prayer times.
        var operationKind = WebContractExporter.Classify(method);
        var domain = ReadNestedString(payload, "_rpc", "domain") ?? method.Split('.')[0];
        var ifRevision = ReadNestedLong(payload, "_query", "ifRevision");
        var current = _revisions.Snapshot();
        if (method != "app.bootstrap" && operationKind == RpcOperationKind.Query && ifRevision > 0 &&
            current.Domains.TryGetValue(domain, out var domainRevision) && domainRevision == ifRevision) {
            return new { notModified = true, revision = domainRevision };
        }
        var result = method switch {
            "app.bootstrap" => Bootstrap(),
            "app.getShellSnapshot" => _shell.Shell(),
            "app.getLocalization" => Labels(),
            "app.getLanguageObject" => _shell.LanguageObject(GetString(payload, "language", null)),
            "app.setLanguage" => _shell.SetLanguage(GetString(payload, "language", null)),
            "app.setLabels" => _shell.SetLabels(payload),
            "app.setTheme" => _shell.SetTheme(GetString(payload, "theme", null)),
            "app.close" => new { closed = false },

            "today.getSnapshot" or "today.refresh" => _schedule.Today(),

            "calendar.getSnapshot" or "calendar.setMonth" or "calendar.today" or "calendar.nextMonth" or "calendar.previousMonth" =>
                _schedule.Execute(method, GetString(payload, "month", null)),

            "qibla.getSnapshot" => QiblaSnapshot(),
            "qibla.startSensor" => QiblaSnapshot(),
            "qibla.stopSensor" => new { stopped = true },
            "qibla.updateHeading" => SetHeading(GetDouble(payload, "heading", _state.Heading)),
            "qibla.setHeadingMode" => SetHeadingMode(GetString(payload, "mode", null)),
            "qibla.adjustManualHeading" => AdjustManualHeading(GetDouble(payload, "delta", 0)),
            "qibla.commitManualHeading" => QiblaSnapshot(),
            "qibla.setDisplayMode" => SetDisplayMode(GetString(payload, "mode", null)),
            "qibla.setVisualFilter" => SetVisualFilter(GetString(payload, "mode", null)),
            "qibla.setSkyGuides" => SetSkyGuides(payload),

            "tasbih.getSnapshot" or "tasbih.increment" or "tasbih.reset" or "tasbih.selectPreset" or
            "tasbih.addPreset" or "tasbih.updatePreset" or "tasbih.removePreset" or "tasbih.addItem" or
            "tasbih.updateItem" or "tasbih.moveItem" or "tasbih.removeItem" => _tasbih.Execute(method, payload, CurrentLanguage),

            "qada.getSnapshot" or "qada.getHistory" or "qada.preview" or "qada.addSegment" or "qada.updateSegment" or
            "qada.removeSegment" or "qada.addManual" or "qada.importBalance" or "qada.setMargin" or "qada.setOwed" or
            "qada.pray" or "qada.prayFullDay" or "qada.undo" or "qada.revert" or "qada.setPreferences" or "qada.setPlan" or "qada.export" or "qada.previewBackup" or "qada.importBackup" or "qada.setReminders" =>
                _qada.Execute(method, payload, CurrentLanguage),

            "home.getSnapshot" or "home.export" or "home.import" or "home.setMode" or "home.addWidget" or "home.moveWidget" or
            "home.swapWidgets" or "home.resizeWidget" or "home.removeWidget" or "home.copyLayout" or "home.reset" =>
                _home.Execute(method, payload, CurrentLanguage),

            "alarm.getSnapshot" or "alarm.snooze" or "alarm.stop" => AlarmSnapshot(),
            "alerts.getUpcoming" => PrayerAlertPlan.Upcoming(_settingsService.Load(), DateTime.UtcNow, CurrentLanguage, new WebPrayerMonthFactory()),
            "alarm.test" => NativeAction("testAlarm", ok: false),
            "notification.test" => NativeAction("testNotification", ok: false),
            "notification.testQada" => NativeAction("testQadaNotification", ok: false),
            "permissions.request" => NativeAction("requestPermission", ok: true),
            "permissions.requestAll" => NativeAction("requestAllPermissions", ok: true),
            "location.refresh" => NativeAction("refreshGps", ok: false),
            "location.reverseGeocode" => NativeAction("reverseGeocode", ok: false),
            "adhan.sound.addCustom" => NativeAction("addCustomAdhanSound", ok: false),
            "adhan.sound.preview" => NativeAction("previewSound", ok: false),
            "adhan.sound.removeCustom" => NativeAction("removeCustomAdhanSound", ok: false),
            // The browser keeps its downloads in Cache Storage (browserAdhanSounds.ts); these are for the apps.
            "adhan.sound.download" or "adhan.sound.removeDownload" => NativeAction("removeCustomAdhanSound", ok: false),
            "external.openUrl" => new { ok = true, action = "openUrl", platform = "web", intent = CloneJsonValue(payload) },
            "external.openEmail" => new { ok = true, action = "openEmail", platform = "web", intent = CloneJsonValue(payload) },
            "external.call" => new { ok = true, action = "call", platform = "web", intent = CloneJsonValue(payload) },
            "external.reportIssue" => NativeAction("reportIssue", ok: false),
            // The live lock-screen wallpaper is the Android app's alone.
            "wallpaper.getState" => new { supported = false, active = false, hasImage = false },
            "wallpaper.getPreview" => new { image = (string?)null },
            "wallpaper.apply" or "wallpaper.pickImage" or "wallpaper.clearImage" or "wallpaper.setOptions" => NativeAction("wallpaper", ok: false),
            // Only the Android app installed from Google Play answers "play"; the browser has no store.
            "appUpdate.getStoreStatus" => new { source = "none" },
            "appUpdate.openStore" => new { opened = "none" },

            "settings.getSnapshot" => SettingsSnapshot(GetString(payload, "section", "")),
            "settings.update" => SetSettingsField(payload),

            // Same Core widget service as the native host.
            "widgets.getCatalog" or "widgets.getProfiles" or "widgets.createProfile" or "widgets.updateProfile" or
            "widgets.duplicateProfile" or "widgets.deleteProfile" or "widgets.getPreview" or "widgets.getInstalledInstances" or
            "widgets.assignProfile" => _widgetRpc.Execute(method, payload),
            // Only Android can put a widget on the home screen for the user.
            "widgets.pin" => new { requested = false },
            "widgets.companion.getState" => new { supported = false, isOpen = false, settings = _widgets.Snapshot().Companion, error = "Windows Companion is unavailable in the browser." },
            "widgets.companion.updateSettings" => UpdateWidgetCompanionSettings(payload),
            "widgets.companion.open" or "widgets.companion.close" or "widgets.companion.beginDrag" => throw new PlatformNotSupportedException("Windows Companion is unavailable in the browser."),

            "onboarding.getSnapshot" => OnboardingSnapshot(),
            "onboarding.complete" => _shell.CompleteOnboarding(),
            "mauiWebber.getRemoteUrl" => RemoteUrlSnapshot(),
            "mauiWebber.setRemoteUrl" => SetRemoteUrl(GetString(payload, "url", _state.RemoteWebUrl)),
            "mauiWebber.pullRemote" => BrowserUnavailable(T("webRemotePullUnavailable")),
            "mauiWebber.useEmbedded" => BrowserUnavailable(T("webEmbeddedResetUnavailable")),
            "mauiWebber.setKeepAfterAppUpdate" => BrowserUnavailable(T("webEmbeddedResetUnavailable")),
            _ => throw new InvalidOperationException($"No web core handler for \"{method}\".")
        };
        if (operationKind is RpcOperationKind.Command or RpcOperationKind.CompatibilityAdapter) {
            _revisions.Changed(domain, ReadNestedString(payload, "_rpc", "requestId"), invalidationKey: $"{domain}.*");
        }
        return result;
    }

    public IReadOnlyList<AppEvent> DrainEvents() => _revisions.DrainEvents();

    private object Bootstrap() {
        // A new app session starts the calendar at the current month (native keeps it in memory only).
        _state.SelectedMonth = default;
        return BootstrapSnapshot();
    }

    private object BootstrapSnapshot() => new {
        contractVersion = AppProtocol.ContractVersion,
        persistenceSchemaVersion = AppProtocol.PersistenceSchemaVersion,
        revisions = _revisions.Snapshot(),
        startup = new { route = "/", intent = (string?)null },
        projections = new {
            shell = _shell.Shell(),
            today = _schedule.Today(),
            home = _home.Snapshot(CurrentLanguage),
            capabilities = new { platform = "browser", native = false, events = true }
        }
    };

    private static long ReadNestedLong(JsonElement payload, string parent, string name) {
        return payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(parent, out var node) && node.ValueKind == JsonValueKind.Object &&
            node.TryGetProperty(name, out var value) && value.TryGetInt64(out var result) ? result : 0;
    }

    private static string? ReadNestedString(JsonElement payload, string parent, string name) {
        return payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(parent, out var node) && node.ValueKind == JsonValueKind.Object &&
            node.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }


    private object QiblaSnapshot() {
        var settings = _settingsService.Load();
        return QiblaProjection.Build(new QiblaInputs(
            CurrentLanguage,
            settings.Location.Latitude,
            settings.Location.Longitude,
            settings.Location.City,
            settings.Location.Country,
            settings.Qibla.HeadingMode == QiblaHeadingMode.Manual ? "manual" : "auto",
            settings.Qibla.ManualHeading,
            settings.Qibla.DisplayMode,
            settings.Qibla.VisualFilter,
            settings.Qibla.ReadingMode.ToString(),
            settings.Qibla.FilterMode.ToString(),
            DateTime.UtcNow,
            settings.Qibla.SkyGuides));
    }

    private object UpdateQibla(Func<QiblaPreferences, QiblaPreferences> change) {
        var settings = _settingsService.Load();
        _settingsService.Save(settings with { Qibla = change(settings.Qibla) });
        return QiblaSnapshot();
    }

    /// <summary>
    /// Live headings are a UI stream and are never persisted (a saved heading would be drawn as if live on
    /// the next visit). Kept for contract compatibility; identical on the native backend.
    /// </summary>
    private object SetHeading(double _) => QiblaSnapshot();

    private object SetHeadingMode(string? mode) {
        var heading = AppInputContract.RequiredChoice(mode, "qibla.headingMode", QiblaProjection.HeadingModes);
        return UpdateQibla(current => current.With(headingMode: heading == "manual" ? QiblaHeadingMode.Manual : QiblaHeadingMode.Sensor));
    }

    private object AdjustManualHeading(double delta) =>
        UpdateQibla(current => current.HeadingMode == QiblaHeadingMode.Manual && double.IsFinite(delta)
            ? current.With(manualHeading: QiblaProjection.Normalize(current.ManualHeading + delta))
            : current);

    private object SetDisplayMode(string? mode) {
        var display = AppInputContract.RequiredChoice(mode, "qibla.displayMode", QiblaProjection.DisplayModes);
        return UpdateQibla(current => current.With(displayMode: display));
    }

    private object SetVisualFilter(string? mode) {
        var filter = AppInputContract.RequiredChoice(mode, "qibla.visualFilter", QiblaProjection.VisualFilters);
        return UpdateQibla(current => current.With(visualFilter: filter));
    }

    private object SetSkyGuides(JsonElement payload) {
        var stored = QiblaProjection.StoreSkyGuides(QiblaProjection.ReadSkyGuidesPayload(payload));
        return UpdateQibla(current => current.With(skyGuides: stored));
    }

    private object AlarmSnapshot() => WebAlarmSnapshotFactory.Inactive(CurrentLanguage);

    private object SettingsSnapshot(string? section) {
        return section switch {
            "locations" => _location.Snapshot(CurrentLanguage),
            "theme" => _shell.ThemeSection(),
            "adhan" or "notifications" or "alarmReminders" or "calendar" => _alerts.Snapshot(section, CurrentLanguage),
            "permissions" => PermissionsSnapshot(),
            "about" => AboutSnapshot(),
            null or "" => new { locations = SettingsSnapshot("locations"), theme = SettingsSnapshot("theme"), adhan = SettingsSnapshot("adhan") },
            _ => throw new ArgumentException($"Unknown settings section '{section}'.", nameof(section))
        };
    }

    private object SetSettingsField(JsonElement payload) {
        var section = GetString(payload, "section", "");
        var field = GetString(payload, "field", "");
        var value = payload.TryGetProperty("value", out var valueElement) ? valueElement : default;

        if (section == "theme") {
            return _shell.UpdateThemeField(field ?? "", value);
        }

        if (section == "locations" && field == "value") {
            return _location.Update(value, CurrentLanguage);
        }

        if (PrayerAlertSettingsService.Handles(section ?? "")) {
            return _alerts.Update(section!, field ?? "value", value, CurrentLanguage);
        }

        throw new ArgumentException($"Unsupported settings patch '{section}.{field}' or invalid value shape.");
    }

    private object NativeAction(string action, bool ok) {
        var messageKey = WebCatalog.NativeActionMessageKey(action);
        return new { ok, action, platform = "web", message = T(messageKey), messageKey };
    }

    private object BrowserUnavailable(string error) => new {
        status = "notAvailable",
        version = "browser",
        lastPulledVersion = "browser",
        error
    };

    private object RemoteUrlSnapshot() => new {
        url = _state.RemoteWebUrl,
        manifestUrl = BuildManifestUrl(_state.RemoteWebUrl),
        lastPulledVersion = "browser",
        // The browser has no app update that could replace its interface.
        isCustom = false,
        keepAfterAppUpdate = false
    };

    private object AboutSnapshot() => new {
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
        remoteWebUrl = _state.RemoteWebUrl,
        defaultRemoteWebUrl = WebCatalog.AboutInfo.RemoteWebUrl
    };

    private object SetRemoteUrl(string? url) {
        _state.RemoteWebUrl = NormalizeRemoteUrl(url);
        return RemoteUrlSnapshot();
    }

    private object OnboardingSnapshot() => _shell.Onboarding(PermissionItems(), _location.Snapshot(CurrentLanguage));

    private object PermissionsSnapshot() => new {
        alarmMode = new { title = T("webExactAlarms"), status = T("webExactAlarmsUnavailable"), description = T("webExactAlarmsDescription") },
        items = PermissionItems()
    };

    private object PermissionItems() => WebCatalog.BrowserPermissionItems
        .Select(item => new { id = item.Id, isGranted = false, title = T(item.Title), role = item.Role, description = T(item.Description), fallback = T(item.Fallback), status = T(item.Status), action = T(item.Action) })
        .ToArray();

    /// <summary>Prayer calculation input: the shared settings with the effective UI language.</summary>
    private AppSettings BuildSettings() => _settingsService.Load() with { Language = CurrentLanguage };

    private string LocationTitle() =>
        QiblaProjection.LocationTitle(Location.City, Location.Country, Location.Latitude, Location.Longitude);

    private string DirectionLabel(double bearing) {
        string[] labels = ["N", "NE", "E", "SE", "S", "SW", "W", "NW"];
        return labels[(int)Math.Round(NormalizeDegrees(bearing) / 45d) % labels.Length];
    }

    private object UpdateWidgetCompanionSettings(JsonElement payload) {
        var settings = _widgetRpc.UpdateCompanion(payload);
        return new { settings, document = _widgets.Snapshot(), state = new { supported = false, isOpen = false, settings, error = "Windows Companion is unavailable in the browser." } };
    }

    private void PersistWidgetProfiles() => _state.WidgetProfiles = _widgets.Snapshot();

    private double NormalizeDegrees(double value) {
        var normalized = value % 360d;
        return normalized < 0 ? normalized + 360d : normalized;
    }

    private string? GetString(JsonElement payload, string property, string? fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(property, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.String) return value.GetString();
        if (value.ValueKind == JsonValueKind.Null) return fallback;
        throw new ArgumentException($"Invalid '{property}': expected a string.", property);
    }

    private double GetDouble(JsonElement payload, string property, double fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(property, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) && double.IsFinite(number)) return number;
        throw new ArgumentException($"Invalid '{property}': expected a finite number.", property);
    }

    private bool GetBool(JsonElement payload, string property, bool fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(property, out var value)) return fallback;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        throw new ArgumentException($"Invalid '{property}': expected a boolean.", property);
    }

    private int GetInt(JsonElement payload, string property, int fallback) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(property, out var value)) return fallback;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        throw new ArgumentException($"Invalid '{property}': expected an integer.", property);
    }

    private static string RequiredStringValue(JsonElement value, string field) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new ArgumentException($"Invalid '{field}': expected a non-empty string.", field);

    private string NormalizeRemoteUrl(string? value) {
        var candidate = string.IsNullOrWhiteSpace(value) ? WebStateDefaults.DefaultRemoteWebUrl : value.Trim();
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) || uri.Scheme != "https") {
            throw new InvalidOperationException("Remote web URL must be an https URL.");
        }

        if (uri.AbsolutePath.EndsWith("web.manifest.json", StringComparison.OrdinalIgnoreCase)) {
            var builder = new UriBuilder(uri) { Path = uri.AbsolutePath[..^"web.manifest.json".Length], Query = "" };
            uri = builder.Uri;
        }

        var text = uri.GetLeftPart(UriPartial.Path);
        return text.EndsWith("/", StringComparison.Ordinal) ? text : text + "/";
    }

    private string BuildManifestUrl(string baseUrl) => new Uri(new Uri(baseUrl), "web.manifest.json").ToString();

    private object Labels() => WebCatalog.Labels(CurrentLanguage);

    private string T(string key) {
        return WebCatalog.Translate(CurrentLanguage, key);
    }

    private static object? CloneJsonValue(JsonElement value) =>
        value.ValueKind == JsonValueKind.Undefined ? null : value.Clone();

}
