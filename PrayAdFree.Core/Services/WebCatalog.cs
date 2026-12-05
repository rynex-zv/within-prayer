using System.Reflection;
using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

public static class WebCatalog {
    public static IReadOnlyList<WebLanguageOption> Languages { get; } = new[] {
        new WebLanguageOption("en", "English", "ltr"),
        new WebLanguageOption("ar", "العربية", "rtl")
    };

    public static bool IsSupportedLanguage(string? language) =>
        Languages.Any(item => string.Equals(item.Code, language, StringComparison.Ordinal));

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

    public static IReadOnlyList<WebPermissionItem> BrowserPermissionItems { get; } = new[] {
        new WebPermissionItem("location", "Location", "critical", "Browser geolocation can be requested here.", "Manual entry", "Available", "Grant"),
        new WebPermissionItem("notifications", "Notifications", "critical", "Browser notifications can be requested here.", "In-app messages", "Available", "Grant"),
        new WebPermissionItem("background", "Background activity", "optional", "Background native alarms are not available in browser web.", "Foreground only", "Not available", "Unavailable")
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

    // Built-in alarm-screen texts: authentic adhkar and duas only. Each id's text is the label
    // "AlarmReminder_<Id>" in every i18n file, so the settings page and the alarm screen read one list.
    public static IReadOnlyList<string> BuiltInAlarmReminderIds { get; } = new[] {
        "AdhanDua",
        "AdhanShahada",
        "IstighfarSalam",
        "Tawhid",
        "HelpDhikr",
        "TasbihAfterPrayer",
        "SayyidIstighfar",
        "EnterMosque",
        "LeaveMosque",
        "AfterWudu",
        "RabbanaAtina",
        "MuqallibQulub",
        "SubhanAllahBihamdihi",
        "LaHawla",
        "SalawatIbrahimiyya",
        "MuqimSalah",
        "ZalamtuNafsi",
        "Hasbiyallah",
        "LaTuzigh",
        "AfwAfiyah"
    };

    public static string AlarmReminderText(string language, string id) => Translate(language, $"AlarmReminder_{id}");

    public static IReadOnlyDictionary<string, string> Labels(string language) => LabelCatalog.ForLanguage(NormalizeLanguage(language));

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

        throw new InvalidOperationException($"Missing Core i18n key '{key}' for language '{NormalizeLanguage(language)}'.");
    }

    public static bool IsRtl(string language) => string.Equals(NormalizeLanguage(language), "ar", StringComparison.Ordinal);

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

    private static class LabelCatalog {
        private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Catalog = new(Load);

        public static IReadOnlyDictionary<string, string> ForLanguage(string language) {
            var catalog = Catalog.Value;
            return catalog.TryGetValue(language, out var labels) ? labels : catalog["en"];
        }

        private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Load() {
            var result = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var language in Languages.Select(item => item.Code)) {
                result[language] = LoadLanguage(language);
            }

            EnsureSameKeys(result);
            return result;
        }

        private static IReadOnlyDictionary<string, string> LoadLanguage(string language) {
            var resourceName = $"PrayAdFree.Core.Resources.i18n.{language}.json";
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName)
                ?? throw new InvalidOperationException($"Missing Core i18n resource: {resourceName}");
            var labels = (Dictionary<string, string>?)JsonSerializer.Deserialize(
                stream,
                typeof(Dictionary<string, string>),
                CoreJsonContext.Default)
                ?? throw new InvalidOperationException($"Invalid Core i18n resource: {resourceName}");
            return new Dictionary<string, string>(labels, StringComparer.Ordinal);
        }

        private static void EnsureSameKeys(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> catalog) {
            var englishKeys = catalog["en"].Keys.OrderBy(item => item, StringComparer.Ordinal).ToArray();
            foreach (var (language, labels) in catalog) {
                var keys = labels.Keys.OrderBy(item => item, StringComparer.Ordinal).ToArray();
                if (!englishKeys.SequenceEqual(keys)) {
                    throw new InvalidOperationException($"Core i18n resource '{language}' must have the same keys as 'en'.");
                }
            }
        }
    }
}

