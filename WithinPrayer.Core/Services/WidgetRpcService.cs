using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Widget profiles, assignments and previews for every platform. Hosts provide only storage (through
/// <see cref="WidgetProfileService"/>'s repository) and a hook after a change (browser: persist the envelope;
/// Windows: refresh the widget board). Windows Companion window operations stay in the native host.
/// </summary>
public sealed class WidgetRpcService {
    public static readonly string[] Methods = [
        "widgets.getCatalog", "widgets.getProfiles", "widgets.createProfile", "widgets.updateProfile",
        "widgets.duplicateProfile", "widgets.deleteProfile", "widgets.getPreview", "widgets.getInstalledInstances",
        "widgets.assignProfile"
    ];

    private readonly WidgetProfileService _widgets;
    private readonly ISettingsRepository _settings;
    private readonly Func<string> _language;
    private readonly PrayerScheduleService _schedule;
    private readonly Action<string> _changed;
    private readonly WebPrayerMonthFactory _months = new();
    private readonly WidgetProjectionFactory _projections = new();
    private readonly WidgetLayoutResolver _layout = new();

    public WidgetRpcService(
        WidgetProfileService widgets,
        ISettingsRepository settings,
        Func<string> language,
        PrayerScheduleService schedule,
        Action<string> changed) {
        _widgets = widgets;
        _settings = settings;
        _language = language;
        _schedule = schedule;
        _changed = changed;
    }

    public static bool Handles(string method) => Array.IndexOf(Methods, method) >= 0;

    public object Execute(string method, JsonElement payload) {
        // Android widgets (placing, choosing a widget) write the same file from outside this service.
        _widgets.RefreshFromStorage();
        switch (method) {
            case "widgets.getCatalog":
                return WidgetProfileService.Catalog;
            case "widgets.getProfiles":
                return _widgets.Snapshot();
            case "widgets.getInstalledInstances":
                return _widgets.Snapshot().Assignments;
            case "widgets.createProfile": {
                var templateName = RequiredString(payload, "template");
                if (!Enum.TryParse<WidgetTemplateKind>(templateName, true, out var template)) {
                    throw new ArgumentException($"Unknown widget template '{templateName}'.", "template");
                }
                var profile = _widgets.Create(template, CorePayload.String(payload, "name"));
                _changed("create-profile");
                return new { profile, document = _widgets.Snapshot(), preview = RequestedPreview(payload, profile) };
            }
            case "widgets.updateProfile": {
                var patch = JsonSerializer.Deserialize(RequiredObject(payload, "patch"), CoreJsonContext.Default.WidgetProfilePatch)
                    ?? throw new ArgumentException("Widget profile patch is required.", "patch");
                var profile = _widgets.Update(RequiredString(payload, "id"), patch);
                _changed("update-profile");
                return new { profile, document = _widgets.Snapshot(), preview = RequestedPreview(payload, profile) };
            }
            case "widgets.duplicateProfile": {
                var profile = _widgets.Duplicate(RequiredString(payload, "id"), CorePayload.String(payload, "name"));
                _changed("duplicate-profile");
                return new { profile, document = _widgets.Snapshot() };
            }
            case "widgets.deleteProfile": {
                var document = _widgets.Delete(RequiredString(payload, "id"));
                _changed("delete-profile");
                return new { document };
            }
            case "widgets.assignProfile": {
                var assignment = JsonSerializer.Deserialize(RequiredObject(payload, "assignment"), CoreJsonContext.Default.WidgetInstanceAssignment)
                    ?? throw new ArgumentException("Widget assignment is required.", "assignment");
                var confirmed = _widgets.Assign(assignment);
                _changed("assign-profile");
                return new { assignment = confirmed, document = _widgets.Snapshot() };
            }
            case "widgets.getPreview": {
                var profile = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("profile", out var profileElement) && profileElement.ValueKind == JsonValueKind.Object
                    ? _widgets.ValidatePreview(JsonSerializer.Deserialize(profileElement, CoreJsonContext.Default.WidgetProfile)
                        ?? throw new ArgumentException("Widget preview profile is required.", "profile"))
                    : _widgets.Find(RequiredString(payload, "profileId"));
                var capabilities = JsonSerializer.Deserialize(RequiredObject(payload, "capabilities"), CoreJsonContext.Default.WidgetHostCapabilities)
                    ?? throw new ArgumentException("Widget host capabilities are required.", "capabilities");
                return Preview(profile, capabilities, PreviewLanguage(CorePayload.String(payload, "language")));
            }
            default:
                throw new ArgumentException($"Unknown widget method '{method}'.", nameof(method));
        }
    }

    /// <summary>Validated companion settings update; the native host applies the Windows side effects.</summary>
    public WidgetCompanionSettings UpdateCompanion(JsonElement payload) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("patch", out var patchElement)) {
            throw new ArgumentException("Widget companion settings patch is required.");
        }
        var patch = JsonSerializer.Deserialize(patchElement, CoreJsonContext.Default.WidgetCompanionSettingsPatch)
            ?? throw new ArgumentException("Widget companion settings patch is invalid.");
        var settings = _widgets.UpdateCompanion(patch);
        _changed("companion-settings");
        return settings;
    }

    public static WidgetCompanionSettingsPatch ParseCompanionPatch(JsonElement payload) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("patch", out var patchElement)) {
            throw new ArgumentException("Widget companion settings patch is required.");
        }
        return JsonSerializer.Deserialize(patchElement, CoreJsonContext.Default.WidgetCompanionSettingsPatch)
            ?? throw new ArgumentException("Widget companion settings patch is invalid.");
    }

    public object Preview(WidgetProfile profile, WidgetHostCapabilities capabilities, string language) {
        var settings = _settings.Load() with { Language = _language() };
        var projection = BuildProjection(settings, _schedule.LocalNow(settings), language, _months, _projections);
        return new { profile, projection, renderTree = _layout.Resolve(profile, projection, capabilities) };
    }

    /// <summary>
    /// The widget projection for every surface: in-app previews (all platforms), the Windows widget board and
    /// Android home-screen widgets. <paramref name="locationNow"/> is the location's wall clock (<see cref="LocationClock"/>).
    /// </summary>
    public static WidgetProjection BuildProjection(AppSettings settings, DateTime locationNow, string language,
        WebPrayerMonthFactory? months = null, WidgetProjectionFactory? projections = null) {
        months ??= new WebPrayerMonthFactory();
        projections ??= new WidgetProjectionFactory();
        try {
            var day = months.BuildDay(settings, DateOnly.FromDateTime(locationNow));
            var tomorrow = months.TryBuildDay(settings, DateOnly.FromDateTime(locationNow.AddDays(1)));
            var tasbih = TasbihService.WidgetInput(settings.Tasbih);
            return WidgetCardData.Apply(projections.Build(day, tomorrow, settings, locationNow, language, LocationService.SourceOf(settings.Location),
                tasbih.PresetName, tasbih.ItemText, tasbih.Count, tasbih.Target), settings, locationNow, language);
        } catch (Exception exception) when (exception is ArgumentException or InvalidOperationException) {
            // Cards that need no prayer times (qada, calendar, moon) still work without a location.
            return WidgetCardData.Apply(projections.Error(exception is PrayerTimesUnavailableException
                ? WebCatalog.Translate(language, PrayerTimesUnavailableException.MessageKey)
                : exception.Message, language), settings, locationNow, language);
        }
    }

    private object? RequestedPreview(JsonElement payload, WidgetProfile profile) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("previewCapabilities", out var value) || value.ValueKind != JsonValueKind.Object) return null;
        var capabilities = JsonSerializer.Deserialize(value, CoreJsonContext.Default.WidgetHostCapabilities)
            ?? throw new ArgumentException("Widget preview capabilities are invalid.", "previewCapabilities");
        return Preview(profile, capabilities, PreviewLanguage(CorePayload.String(payload, "previewLanguage")));
    }

    private string PreviewLanguage(string? language) => string.IsNullOrWhiteSpace(language)
        ? _language()
        : WebCatalog.IsSupportedLanguage(language) ? language
        : throw new ArgumentException($"Unsupported widget preview language '{language}'.", "language");

    private static string RequiredString(JsonElement payload, string property) =>
        CorePayload.String(payload, property) is { Length: > 0 } value
            ? value
            : throw new ArgumentException($"Missing '{property}'.", property);

    private static JsonElement RequiredObject(JsonElement payload, string property) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : throw new ArgumentException($"Invalid '{property}': expected an object.", property);
}
