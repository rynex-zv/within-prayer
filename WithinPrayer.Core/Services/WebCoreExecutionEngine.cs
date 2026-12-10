using System.Text.Json;
using WithinPrayer.Core.Contracts;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <param name="Settings">
/// The shared <see cref="AppSettings"/> model (same as native). Domains move here from <see cref="WebState"/>
/// one at a time; a missing value means the envelope predates the move and is migrated on restore.
/// </param>
/// <param name="MigrationLevel">How many browser domains have been moved into <paramref name="Settings"/> (see <see cref="WebStateMigration"/>).</param>
public sealed record WebExecutionState(WebState State, AppRevision Revision, AppSettings? Settings = null, int MigrationLevel = 0);
/// <param name="StateChanged">False when the replacement state is identical to the input, so the host can skip persisting it.</param>
public sealed record WebExecutionResult(object? Data, IReadOnlyList<AppEvent> Events, string State, bool StateChanged = true);

/// <summary>Deterministic browser Core boundary: persisted state plus an operation produces data, events, and replacement state.</summary>
public static class WebCoreExecutionEngine {
    // Resident Core: the dispatcher that produced the last state stays in memory. When the host passes that exact
    // state back (the normal case: one page, one repository), it is reused instead of deserializing, migrating and
    // rebuilding every service on each call. Any other input (another tab wrote the repository, a test branches
    // from an older state, the previous call failed) falls back to a full restore, so results never depend on it.
    private static readonly Lock ResidentGate = new();
    private static string? _residentState;
    private static WebCoreRpcDispatcher? _resident;

    public static WebExecutionResult Execute(string? stateJson, string method, JsonElement payload) {
        lock (ResidentGate) {
            var reused = _resident is not null && stateJson is not null && string.Equals(stateJson, _residentState, StringComparison.Ordinal);
            var dispatcher = reused ? _resident! : Create(stateJson);
            _resident = null; // a failed dispatch may leave partial changes; only a completed call is reusable
            var settingsBefore = dispatcher.CaptureSettings();
            var data = dispatcher.Dispatch(method, payload);
            var events = dispatcher.DrainEvents();
            // Read-only calls do not change the state (guarded by a test over every query), so the ~10 KB state is
            // not serialized again just to find that out. Bootstrap resets session state and is always serialized.
            // Only for a state this engine produced itself (canonical form); anything else is restored, migrated and
            // re-captured as before.
            // A query that saved settings (e.g. Tasbih writing its default presets on first read) is captured fully:
            // every save replaces the settings instance, so an unchanged reference means nothing was saved.
            if (reused && !ForceFullCapture && ReferenceEquals(settingsBefore, dispatcher.CaptureSettings()) &&
                WebContractExporter.Classify(method) == RpcOperationKind.Query && method != "app.bootstrap") {
                _resident = dispatcher;
                _residentState = stateJson;
                return new WebExecutionResult(data, events, stateJson, StateChanged: false);
            }
            var replacement = JsonSerializer.Serialize(
                new WebExecutionState(dispatcher.CaptureState(), dispatcher.CaptureRevision(), dispatcher.CaptureSettings(), WebStateMigration.CurrentLevel),
                CoreJsonContext.Default.WebExecutionState);
            _resident = dispatcher;
            _residentState = replacement;
            return new WebExecutionResult(data, events, replacement, !string.Equals(replacement, stateJson, StringComparison.Ordinal));
        }
    }

    /// <summary>Tests turn this on to prove that read-only calls really leave the state unchanged.</summary>
    public static bool ForceFullCapture { get; set; }

    private static WebCoreRpcDispatcher Create(string? stateJson) {
        var persisted = Restore(stateJson);
        return new WebCoreRpcDispatcher(persisted.State, persisted.Revision, persisted.Settings);
    }

    private static WebExecutionState Restore(string? stateJson) {
        if (string.IsNullOrWhiteSpace(stateJson)) return Default();
        try {
            var envelope = JsonSerializer.Deserialize(stateJson, CoreJsonContext.Default.WebExecutionState);
            if (envelope?.State is not null && envelope.Revision is not null) {
                envelope.State.EnsureDefaults();
                envelope.State.ValidatePersisted();
                // Envelopes written before MigrationLevel existed but with Settings had only Tasbih migrated.
                var level = envelope.Settings is null ? 0 : Math.Max(envelope.MigrationLevel, 1);
                return envelope with {
                    Settings = WebStateMigration.Apply(envelope.State, envelope.Settings ?? new AppSettings(), level),
                    MigrationLevel = WebStateMigration.CurrentLevel
                };
            }

            var legacy = JsonSerializer.Deserialize(stateJson, CoreJsonContext.Default.WebState);
            if (legacy is not null) {
                legacy.EnsureDefaults();
                legacy.ValidatePersisted();
                return new WebExecutionState(legacy, new AppRevision(0, new Dictionary<string, long>(), 0), WebStateMigration.ToAppSettings(legacy));
            }
            throw new InvalidDataException("Persisted WebAssembly state envelope is incomplete.");
        } catch (JsonException exception) {
            throw new InvalidDataException(
                "Persisted WebAssembly state is corrupt. It was not replaced with Amsterdam defaults.", exception);
        }
    }

    private static WebExecutionState Default() =>
        new(WebState.Default(), new AppRevision(0, new Dictionary<string, long>(), 0), new AppSettings(), WebStateMigration.CurrentLevel);
}

/// <summary>
/// One-time, per-domain conversion of browser-only <see cref="WebState"/> data into the shared <see cref="AppSettings"/>.
/// Each level moves one domain; a persisted envelope records the level it reached so nothing migrates twice.
/// </summary>
public static class WebStateMigration {
    public const int CurrentLevel = 4;

    public static AppSettings ToAppSettings(WebState state) => Apply(state, new AppSettings(), 0);

    public static AppSettings Apply(WebState state, AppSettings settings, int fromLevel) {
        if (fromLevel < 1) settings = settings with { Tasbih = MigrateTasbih(state) };
        if (fromLevel < 2) settings = MigrateAppShell(state, settings);
        if (fromLevel < 3) settings = MigrateLocationAndQibla(state, settings);
        if (fromLevel < 4) settings = MigratePrayerAlerts(state, settings);
        return settings;
    }

    // Level 1: Tasbih.
    private static TasbihSettings MigrateTasbih(WebState state) => TasbihService.Normalize(new TasbihSettings {
        Presets = state.TasbihPresets.Select(preset => new TasbihPresetSettings {
            Id = preset.Id,
            Name = preset.Name,
            RepeatMode = TasbihService.FromWire(preset.RepeatMode),
            Items = preset.Items.Select(item => new TasbihItemSettings { Text = item.Text, TargetCount = item.TargetCount }).ToList()
        }).ToList(),
        SelectedPresetIndex = Math.Max(0, state.TasbihPresets.FindIndex(preset => preset.Id == state.SelectedTasbihPresetId)),
        Count = Math.Max(0, state.TasbihCount)
    });

    // Level 4: Adhan / notification / alarm-reminder sections, stored by the browser as raw UI JSON. They are
    // replayed through the same validated patch the UI uses today; a section that no longer validates keeps the
    // defaults instead of blocking the app.
    private static AppSettings MigratePrayerAlerts(WebState state, AppSettings settings) {
        settings = ReplaySection(settings, "adhan", state.AdhanSettingsJson);
        settings = ReplaySection(settings, "notifications", state.NotificationSettingsJson);
        settings = ReplaySection(settings, "alarmReminders", state.AlarmRemindersSettingsJson);
        try {
            settings = settings with { ClockFormat = PrayerAlertSettingsService.ParseClockFormat(state.ClockFormat, settings.ClockFormat) };
        } catch (ArgumentException) {
            // Unknown legacy clock format: keep the default.
        }
        return settings;
    }

    private static AppSettings ReplaySection(AppSettings settings, string section, string? json) {
        if (string.IsNullOrWhiteSpace(json)) return settings;
        try {
            using var document = System.Text.Json.JsonDocument.Parse(json);
            return PrayerAlertSettingsService.Apply(section, settings, document.RootElement);
        } catch (Exception exception) when (exception is System.Text.Json.JsonException or ArgumentException or InvalidOperationException) {
            return settings;
        }
    }

    // Level 3: confirmed location and Qibla preferences.
    private static AppSettings MigrateLocationAndQibla(WebState state, AppSettings settings) => settings with {
        Location = new LocationSettings {
            Mode = state.UseGps ? LocationMode.Gps : LocationMode.Manual,
            City = state.City,
            Country = state.Country,
            CountryCode = state.CountryCode,
            Latitude = state.Latitude,
            Longitude = state.Longitude,
            TimeZoneId = state.TimeZoneId,
            Source = state.LocationSource
        },
        Qibla = settings.Qibla.With(
            headingMode: state.HeadingMode == "manual" ? QiblaHeadingMode.Manual : QiblaHeadingMode.Sensor,
            manualHeading: QiblaProjection.Normalize(state.ManualHeading),
            displayMode: state.ReadingMode == "map" ? "map" : "compass",
            visualFilter: state.FilterMode is "night" or "contrast" ? state.FilterMode : "none",
            readingMode: Enum.TryParse<QiblaReadingMode>(state.QiblaReadingMode, out var reading) ? reading : QiblaReadingMode.Balanced,
            filterMode: Enum.TryParse<QiblaFilterMode>(state.QiblaFilterMode, out var filter) ? filter : QiblaFilterMode.Normal)
    };

    // Level 2: language, theme, accent, text size, onboarding.
    private static AppSettings MigrateAppShell(WebState state, AppSettings settings) => settings with {
        Language = WebCatalog.IsSupportedLanguage(state.Language) ? state.Language : "auto",
        LanguageSelected = WebCatalog.IsSupportedLanguage(state.Language),
        ThemeMode = state.ThemeMode switch { "dark" => ThemeMode.Dark, "light" => ThemeMode.Light, _ => ThemeMode.Auto },
        AccentIndex = WebCatalog.AccentColors.Contains(state.AccentColor) ? AppShellService.AccentIndex(state.AccentColor) : 6,
        TextScale = state.TextSize is >= 75 and <= 150 ? state.TextSize : AppShellService.DefaultTextSize,
        OnboardingCompleted = state.OnboardingCompleted
    };
}
