using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

public static class WebCatalog {
    // Languages and texts belong to the web interface (see InterfaceLabelStore); the program has none of its own.
    public static IReadOnlyList<WebLanguageOption> Languages => InterfaceLabelStore.Languages;

    public static bool IsSupportedLanguage(string? language) => InterfaceLabelStore.Knows(language);

    public static IReadOnlyList<string> AccentColors { get; } = new[] {
        "teal", "green", "blue", "amber", "rose"
    };

    public static IReadOnlyList<WebShellTabOption> ShellTabs { get; } = new[] {
        new WebShellTabOption("today", "today", "sun"),
        new WebShellTabOption("calendar", "calendar", "calendar"),
        new WebShellTabOption("qibla", "qibla", "compass"),
        new WebShellTabOption("tasbih", "tasbih", "circle"),
        new WebShellTabOption("settings", "settings", "settings")
    };

    public static IReadOnlyList<WebLabeledOption> HeadingModes { get; } = new[] {
        new WebLabeledOption("auto", "auto"),
        new WebLabeledOption("manual", "manual")
    };

    public static IReadOnlyList<WebLabeledOption> QiblaReadingModes { get; } = new[] {
        new WebLabeledOption("Smooth", "CompassReading_Smooth"),
        new WebLabeledOption("Balanced", "CompassReading_Balanced"),
        new WebLabeledOption("Fast", "CompassReading_Fast"),
        new WebLabeledOption("Raw", "CompassReading_Raw")
    };

    public static IReadOnlyList<WebLabeledOption> QiblaFilterModes { get; } = new[] {
        new WebLabeledOption("Off", "CompassFilter_Off"),
        new WebLabeledOption("Normal", "CompassFilter_Normal"),
        new WebLabeledOption("Strict", "CompassFilter_Strict")
    };

    public static WebAdhanDefaults AdhanDefaults { get; } = new(
        Volume: 80,
        CalculationMethod: "Auto",
        Madhhab: "Shafi",
        HighLatitudeRule: "MiddleOfTheNight",
        FajrAngle: 18,
        IshaAngle: 17,
        ClockFormat: "24h");

    public static WebNotificationDefaults NotificationDefaults { get; } = new(
        EnableAdhan: true,
        MobilePrimaryAdhanType: "Full",
        HideOnCloseWindows: false,
        RunBackgroundServiceWindows: false,
        Vibration: false,
        VibrationStrength: "Medium",
        VibrationPattern: "Default",
        MinutesBefore: 10);

    public static IReadOnlyList<WebPlaceOption> Places { get; } = new[] {
        new WebPlaceOption("Netherlands", "NL", "Amsterdam", 52.3676, 4.9041, "Europe/Amsterdam", 2759794),
        new WebPlaceOption("Netherlands", "NL", "Rotterdam", 51.9244, 4.4777, "Europe/Amsterdam", 2747891),
        new WebPlaceOption("Netherlands", "NL", "Utrecht", 52.0907, 5.1214, "Europe/Amsterdam", 2745912),
        new WebPlaceOption("Saudi Arabia", "SA", "Makkah", 21.3891, 39.8579, "Asia/Riyadh", 104515),
        new WebPlaceOption("Saudi Arabia", "SA", "Madinah", 24.5247, 39.5692, "Asia/Riyadh", 109223),
        new WebPlaceOption("Saudi Arabia", "SA", "Riyadh", 24.7136, 46.6753, "Asia/Riyadh", 108410)
    }.Concat(GeoStarter.Places).GroupBy(place => place.Id).Select(group => group.First()).ToArray();

    public static IReadOnlyList<WebCountryOption> Countries => Places
        .GroupBy(item => new { item.CountryCode, item.Country })
        .Select(group => new WebCountryOption(
            group.Key.CountryCode,
            group.Key.Country,
            group.Select(item => item.City).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(item => item).ToArray()))
        .OrderBy(item => item.Name)
        .ToArray();

    /// <summary>Texts are language-file keys (Pray.web/src/i18n), translated when the projection is built.</summary>
    public static IReadOnlyList<WebPermissionItem> BrowserPermissionItems { get; } = new[] {
        new WebPermissionItem("location", "webPermLocation", "critical", "webPermLocationDescription", "webPermLocationFallback", "webPermAvailable", "webPermGrant"),
        new WebPermissionItem("notifications", "webPermNotifications", "critical", "webPermNotificationsDescription", "webPermNotificationsFallback", "webPermAvailable", "webPermGrant"),
        new WebPermissionItem("background", "webPermBackground", "optional", "webPermBackgroundDescription", "webPermBackgroundFallback", "webPermNotAvailable", "webPermUnavailable")
    };

    public static WebAboutInfo AboutInfo { get; } = new(
        Name: "Within Prayer",
        Maintainer: "Rynex",
        Email: "rynex@rynex.nl",
        Website: "https://pray.rynex.nl",
        RemoteWebUrl: WebStateDefaults.DefaultRemoteWebUrl);

    public static IReadOnlyList<WebAdhanSoundOption> DefaultAdhanSounds { get; } = new[] {
        new WebAdhanSoundOption("adhan_default", "Default", true, false, true)
    };

    public static IReadOnlyList<WebLabeledOption> QiblaDisplayModes { get; } = new[] {
        new WebLabeledOption("compass", "compass"),
        new WebLabeledOption("map", "map")
    };

    public static IReadOnlyList<WebLabeledOption> QiblaVisualFilters { get; } = new[] {
        new WebLabeledOption("none", "filter_none"),
        new WebLabeledOption("night", "filter_night"),
        new WebLabeledOption("contrast", "filter_contrast")
    };

    public static IReadOnlyList<WebLabeledOption> QiblaSkyGuides { get; } = new[] {
        new WebLabeledOption("sun", "qiblaSkySun"),
        new WebLabeledOption("moon", "qiblaSkyMoon"),
        new WebLabeledOption("shadow", "qiblaSkyShadow")
    };

    // Built-in alarm-screen texts: authentic adhkar and duas. The interface's language file is the only list:
    // every "AlarmReminder_<Id>" key in it is one entry, so a new dua ships with a web update alone.
    public const string AlarmReminderPrefix = "AlarmReminder_";

    public static IReadOnlyList<string> BuiltInAlarmReminderIds(string language) => Labels(language).Keys
        .Where(key => key.StartsWith(AlarmReminderPrefix, StringComparison.Ordinal) && key.Length > AlarmReminderPrefix.Length)
        .Select(key => key[AlarmReminderPrefix.Length..])
        .ToArray();

    public static string AlarmReminderText(string language, string id) => Translate(language, AlarmReminderPrefix + id);

    public static IReadOnlyDictionary<string, string> Labels(string language) => InterfaceLabelStore.Labels(language);

    /// <summary>A key the interface has not sent shows as the key: never an exception.</summary>
    public static string Translate(string language, string key) {
        var labels = Labels(language);
        if (labels.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) {
            return value;
        }

        var canonicalKey = string.IsNullOrEmpty(key)
            ? key
            : char.ToLowerInvariant(key[0]) + key[1..];
        if (labels.TryGetValue(canonicalKey, out value) && !string.IsNullOrWhiteSpace(value)) {
            return value;
        }

        return InterfaceLabelStore.BuiltInText(language, key) ?? key;
    }

    public static bool IsRtl(string language) => InterfaceLabelStore.IsRtl(language);

    public static string NormalizeLanguage(string? language) =>
        IsSupportedLanguage(language)
            ? language!
            : throw new ArgumentException($"Unsupported language: '{language ?? "<missing>"}'.", nameof(language));

    public static string NormalizeTheme(string? theme) => theme is "light" or "dark" or "system"
        ? theme
        : throw new ArgumentException($"Unsupported theme: '{theme ?? "<missing>"}'.", nameof(theme));

    public static string NormalizeAccent(string? accent) =>
        AccentColors.Contains(accent ?? "", StringComparer.Ordinal)
            ? accent!
            : throw new ArgumentException($"Unsupported accent: '{accent ?? "<missing>"}'.", nameof(accent));

    public static int ClampTextSize(int value) => value is >= 75 and <= 150
        ? value
        : throw new ArgumentOutOfRangeException(nameof(value), value, "Text size must be between 75 and 150.");

    public static object[] LocalizedOptions(IEnumerable<WebLabeledOption> options, string language) =>
        options.Select(item => new { id = item.Id, label = Translate(language, item.LabelKey) }).ToArray<object>();

    public static object[] LocalizedShellTabs(string language) =>
        ShellTabs.Select(item => new { id = item.Id, label = Translate(language, item.LabelKey), icon = item.Icon }).ToArray<object>();

    public static object AlarmLabels(string language) => new {
        title = Translate(language, "AlarmScreenTitle"),
        snooze = Translate(language, "AlarmSnoozeButton"),
        stop = Translate(language, "AlarmStopButton"),
        noActiveAlarm = Translate(language, "AlarmNoActive"),
        delayTemplate = Translate(language, "SnoozeDelayLabel")
    };

    public static string QiblaDisplayLabel(string language, string readingMode) =>
        Translate(language, readingMode == "map" ? "map" : "compass");

    public static string QiblaFilterLabel(string language, string filterMode) =>
        Translate(language, filterMode switch { "night" => "filter_night", "contrast" => "filter_contrast", _ => "filter_none" });

    public static string NativeActionMessageKey(string action) => action switch {
        "requestPermission" => "webPermissionRequestHandled",
        "requestAllPermissions" => "webPermissionsRequestHandled",
        "refreshGps" => "webGpsHandledByAdapter",
        "addCustomAdhanSound" or "testNotification" or "testQadaNotification" or "previewSound" or "removeCustomAdhanSound" => "webNativeAdhanUnavailable",
        _ => "webNativeActionUnavailable"
    };

    public static WebPlaceOption? FindPlace(string? countryCode, string? country, string? city) {
        return Places.FirstOrDefault(item =>
            (string.Equals(item.CountryCode, countryCode, StringComparison.OrdinalIgnoreCase) ||
             string.Equals(item.Country, country, StringComparison.OrdinalIgnoreCase)) &&
            string.Equals(item.City, city, StringComparison.OrdinalIgnoreCase));
    }

    public static WebPlaceOption? FindNearestPlace(double latitude, double longitude, double maxDistanceKm) {
        return Places
            .Select(place => new { Place = place, Distance = HaversineKm(latitude, longitude, place.Latitude, place.Longitude) })
            .Where(item => item.Distance <= maxDistanceKm)
            .OrderBy(item => item.Distance)
            .Select(item => item.Place)
            .FirstOrDefault();
    }

    private static double HaversineKm(double lat1, double lon1, double lat2, double lon2) {
        const double radius = 6371;
        var dLat = (lat2 - lat1) * Math.PI / 180d;
        var dLon = (lon2 - lon1) * Math.PI / 180d;
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180d) * Math.Cos(lat2 * Math.PI / 180d) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return radius * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }
}
