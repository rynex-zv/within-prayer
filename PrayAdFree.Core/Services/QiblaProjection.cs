using System.Globalization;

namespace PrayAdFree.Core.Services;

/// <summary>Everything a backend knows about Qibla, independent of how it stores it.</summary>
public sealed record QiblaInputs(
    string Language,
    double Latitude,
    double Longitude,
    string City,
    string Country,
    string HeadingMode,
    double ManualHeading,
    string DisplayMode,
    string VisualFilter,
    string Smoothing,
    string Deadband,
    DateTime UtcNow,
    string SkyGuides = "sun,moon");

/// <summary>
/// The single definition of the Qibla screen, used by the browser (WASM) and native backends alike.
/// Core owns every rule: the true-north bearing, magnetic declination (embedded WMM), the smoothing and
/// alignment parameters, the states and the labels. Live compass samples never go through Core per frame;
/// the UI applies these parameters to the sensor stream, identically on every platform.
/// Heading convention everywhere: degrees clockwise from TRUE north of the top edge of the screen.
/// </summary>
public static class QiblaProjection {
    public const double AlignedEnterDegrees = 3;
    public const double AlignedExitDegrees = 5;
    /// <summary>Sensor accuracy (degrees) above which the UI asks the user to calibrate.</summary>
    public const double CalibrateAboveDegrees = 20;
    /// <summary>No sensor sample within this window means the compass is unavailable.</summary>
    public const int SensorUnavailableAfterMs = 3000;

    public static readonly string[] HeadingModes = ["auto", "manual"];
    public static readonly string[] DisplayModes = ["compass", "map"];
    public static readonly string[] VisualFilters = ["none", "night", "contrast"];
    public static readonly string[] SmoothingModes = ["Smooth", "Balanced", "Fast", "Raw"];
    public static readonly string[] DeadbandModes = ["Off", "Normal", "Strict"];
    /// <summary>Real-world references the user can show next to the needle to check it (compass and map).</summary>
    public static readonly string[] SkyGuideIds = ["sun", "moon", "shadow"];

    /// <summary>Validates a sky-guide selection and returns its stored form (canonical order, "none" when empty).</summary>
    public static string StoreSkyGuides(IEnumerable<string?> guides) {
        var chosen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var guide in guides) chosen.Add(AppInputContract.RequiredChoice(guide, "qibla.skyGuides", SkyGuideIds));
        var ordered = SkyGuideIds.Where(chosen.Contains).ToArray();
        return ordered.Length == 0 ? "none" : string.Join(",", ordered);
    }

    /// <summary>The payload is { guides: ["sun", ...] }; anything else is rejected rather than guessed.</summary>
    public static IEnumerable<string?> ReadSkyGuidesPayload(System.Text.Json.JsonElement payload) {
        if (payload.ValueKind != System.Text.Json.JsonValueKind.Object || !payload.TryGetProperty("guides", out var guides) ||
            guides.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new ArgumentException("qibla.setSkyGuides needs a 'guides' array.", nameof(payload));
        return guides.EnumerateArray().Select(item => item.ValueKind == System.Text.Json.JsonValueKind.String ? item.GetString() : null).ToArray();
    }

    /// <summary>Reads a stored selection; unknown entries (from a newer or damaged file) are dropped.</summary>
    public static string[] ParseSkyGuides(string? stored) {
        if (string.IsNullOrWhiteSpace(stored)) return ["sun", "moon"];
        var parts = stored.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return SkyGuideIds.Where(parts.Contains).ToArray();
    }

    public static bool HasLocation(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude) &&
        Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180 &&
        !(latitude == 0 && longitude == 0);

    /// <summary>Exponential smoothing time constant per preference; rate independent, so 20 Hz and 60 Hz sensors agree.</summary>
    public static int SmoothingTimeConstantMs(string smoothing) => smoothing switch {
        "Smooth" => 400,
        "Balanced" => 200,
        "Fast" => 80,
        "Raw" => 0,
        _ => throw new ArgumentException($"Unsupported Qibla smoothing '{smoothing}'.", nameof(smoothing))
    };

    public static double DeadbandDegrees(string deadband) => deadband switch {
        "Off" => 0,
        "Normal" => 1,
        "Strict" => 2.5,
        _ => throw new ArgumentException($"Unsupported Qibla deadband '{deadband}'.", nameof(deadband))
    };

    public static double Normalize(double degrees) {
        var value = degrees % 360d;
        return value < 0 ? value + 360d : value;
    }

    /// <summary>Signed smallest angle from <paramref name="from"/> to <paramref name="to"/>, in (−180, 180].</summary>
    public static double SignedDelta(double from, double to) {
        var delta = (to - from + 540d) % 360d - 180d;
        return delta <= -180d ? 180d : delta;
    }

    public static string DirectionKey(double bearing) {
        string[] keys = [
            "QiblaDirection_North", "QiblaDirection_NorthEast", "QiblaDirection_East", "QiblaDirection_SouthEast",
            "QiblaDirection_South", "QiblaDirection_SouthWest", "QiblaDirection_West", "QiblaDirection_NorthWest"
        ];
        return keys[(int)Math.Round(Normalize(bearing) / 45d, MidpointRounding.AwayFromZero) % keys.Length];
    }

    public static string LocationTitle(string city, string country, double latitude, double longitude) {
        if (!string.IsNullOrWhiteSpace(city) && !string.IsNullOrWhiteSpace(country)) return $"{city.Trim()}, {country.Trim()}";
        if (!string.IsNullOrWhiteSpace(city)) return city.Trim();
        if (!string.IsNullOrWhiteSpace(country)) return country.Trim();
        return $"{latitude.ToString("0.####", CultureInfo.InvariantCulture)}, {longitude.ToString("0.####", CultureInfo.InvariantCulture)}";
    }

    public static object Build(QiblaInputs input) {
        var language = WebCatalog.NormalizeLanguage(input.Language);
        string T(string key) => WebCatalog.Translate(language, key);
        var headingMode = AppInputContract.RequiredChoice(input.HeadingMode, "qibla.headingMode", HeadingModes);
        var displayMode = AppInputContract.RequiredChoice(input.DisplayMode, "qibla.displayMode", DisplayModes);
        var visualFilter = AppInputContract.RequiredChoice(input.VisualFilter, "qibla.visualFilter", VisualFilters);
        var smoothing = AppInputContract.RequiredChoice(input.Smoothing, "qibla.smoothing", SmoothingModes);
        var deadband = AppInputContract.RequiredChoice(input.Deadband, "qibla.deadband", DeadbandModes);
        var hasLocation = HasLocation(input.Latitude, input.Longitude);

        var bearing = hasLocation ? QiblaCalculator.CalculateBearing(input.Latitude, input.Longitude) : 0;
        var model = WorldMagneticModel.Current;
        var field = hasLocation
            ? model.Calculate(input.Latitude, input.Longitude, 0, WorldMagneticModel.ToDecimalYear(input.UtcNow))
            : default;
        var manual = headingMode == "manual";
        var manualHeading = Normalize(input.ManualHeading);
        var manualNeedle = Normalize(bearing - manualHeading);
        var manualAligned = manual && hasLocation && Math.Abs(SignedDelta(0, manualNeedle)) <= AlignedEnterDegrees;
        var state = !hasLocation ? "noLocation"
            : displayMode == "map" ? "map"
            : manual ? (manualAligned ? "aligned" : "manual")
            : "sensor";

        return new {
            hasLocation,
            bearing,
            // Manual mode has a persisted heading. In auto mode the live heading exists only in the UI's sensor
            // stream and is never persisted, so a stale value can never be drawn as if it were live.
            heading = manual ? manualHeading : (double?)null,
            headingReference = "true",
            declination = hasLocation ? field.DeclinationDegrees : 0,
            declinationModel = model.Name,
            declinationWithinModelValidity = hasLocation && field.WithinModelValidity,
            latitude = input.Latitude,
            longitude = input.Longitude,
            needleRotation = manual ? manualNeedle : 0,
            compassRotation = manual ? Normalize(-manualHeading) : 0,
            directionLabel = hasLocation ? T(DirectionKey(bearing)) : "",
            locationTitle = hasLocation ? LocationTitle(input.City, input.Country, input.Latitude, input.Longitude) : "",
            statusMessage = !hasLocation ? T("qiblaNoLocation") : manualAligned ? T("aligned") : "",
            selectedHeadingMode = headingMode,
            selectedReadingMode = displayMode,
            selectedFilterMode = visualFilter,
            selectedSmoothing = smoothing,
            selectedDeadband = deadband,
            selectedSkyGuides = ParseSkyGuides(input.SkyGuides),
            displayMode = displayMode == "map" ? "Map" : "Compass",
            visualFilter = visualFilter switch { "night" => "Night", "contrast" => "Contrast", _ => "None" },
            state,
            isAligned = manualAligned,
            sensor = new {
                timeConstantMs = SmoothingTimeConstantMs(smoothing),
                deadbandDegrees = DeadbandDegrees(deadband),
                alignedEnterDegrees = AlignedEnterDegrees,
                alignedExitDegrees = AlignedExitDegrees,
                calibrateAboveDegrees = CalibrateAboveDegrees,
                unavailableAfterMs = SensorUnavailableAfterMs
            },
            headingModes = WebCatalog.LocalizedOptions(WebCatalog.HeadingModes, language),
            readingModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaDisplayModes, language),
            filterModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaVisualFilters, language),
            smoothingModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaReadingModes, language),
            deadbandModes = WebCatalog.LocalizedOptions(WebCatalog.QiblaFilterModes, language),
            skyGuideOptions = WebCatalog.LocalizedOptions(WebCatalog.QiblaSkyGuides, language),
            labels = WebCatalog.Labels(language)
        };
    }
}
