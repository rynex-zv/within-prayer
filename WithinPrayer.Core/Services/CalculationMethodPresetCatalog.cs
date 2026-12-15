using System.Globalization;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

public static class CalculationMethodPresetCatalog {
    // Every exposed method is represented completely by the shared engine.
    // Jafari and Tehran use their documented Maghrib solar angles in
    // WebPrayerMonthFactory instead of approximating Maghrib as sunset.
    public static IReadOnlyList<CalculationMethod> SupportedMethods { get; } = new[] {
        CalculationMethod.Auto,
        CalculationMethod.Jafari,
        CalculationMethod.Karachi,
        CalculationMethod.Isna,
        CalculationMethod.MuslimWorldLeague,
        CalculationMethod.UmmAlQura,
        CalculationMethod.Egypt,
        CalculationMethod.Tehran,
        CalculationMethod.Gulf,
        CalculationMethod.Kuwait,
        CalculationMethod.Qatar,
        CalculationMethod.Singapore,
        CalculationMethod.France,
        CalculationMethod.Turkey,
        CalculationMethod.Russia,
        CalculationMethod.Moonsighting,
        CalculationMethod.Dubai,
        CalculationMethod.Jakim,
        CalculationMethod.Tunisia,
        CalculationMethod.Algeria,
        CalculationMethod.Kemenag,
        CalculationMethod.Morocco,
        CalculationMethod.Portugal,
        CalculationMethod.Jordan,
        CalculationMethod.FcnaCanada,
        CalculationMethod.Custom
    };

    private static readonly IReadOnlyDictionary<CalculationMethod, SunAnglePreset> Presets =
        new Dictionary<CalculationMethod, SunAnglePreset> {
            [CalculationMethod.Jafari] = new("16", "14"),
            [CalculationMethod.Karachi] = new("18", "18"),
            [CalculationMethod.Isna] = new("15", "15"),
            [CalculationMethod.MuslimWorldLeague] = new("18", "17"),
            [CalculationMethod.UmmAlQura] = new("18.5", "90 min"),
            [CalculationMethod.Egypt] = new("19.5", "17.5"),
            [CalculationMethod.Tehran] = new("17.7", "14"),
            [CalculationMethod.Gulf] = new("19.5", "90 min"),
            [CalculationMethod.Kuwait] = new("18", "17.5"),
            [CalculationMethod.Qatar] = new("18", "90 min"),
            [CalculationMethod.Singapore] = new("20", "18"),
            [CalculationMethod.France] = new("12", "12"),
            [CalculationMethod.Turkey] = new("18", "17"),
            [CalculationMethod.Russia] = new("16", "15"),
            [CalculationMethod.Moonsighting] = new("18", "General shafaq"),
            [CalculationMethod.Dubai] = new("18.2", "18.2"),
            [CalculationMethod.Jakim] = new("18", "18"),
            [CalculationMethod.Tunisia] = new("18", "18"),
            [CalculationMethod.Algeria] = new("18", "17"),
            [CalculationMethod.Kemenag] = new("20", "18"),
            [CalculationMethod.Morocco] = new("19", "17"),
            [CalculationMethod.Portugal] = new("18", "77 min"),
            [CalculationMethod.Jordan] = new("18", "18"),
            [CalculationMethod.FcnaCanada] = new("13", "13")
        };

    public static SunAnglePreset ResolvePreset(AppSettings settings) {
        var method = settings.Method == CalculationMethod.Auto
            ? MethodResolver.ResolveRequired(settings.Location.CountryCode, settings.Location.TimeZoneId)
            : settings.Method;

        if (method == CalculationMethod.Custom) {
            var custom = settings.SunAngles.Clamped();
            return new SunAnglePreset(
                FormatAngle(custom.Fajr),
                custom.IshaMinutesAfterMaghrib > 0
                    ? $"{custom.IshaMinutesAfterMaghrib.ToString(CultureInfo.InvariantCulture)} min"
                    : FormatAngle(custom.Isha));
        }

        return Presets.TryGetValue(method, out var preset)
            ? preset
            : throw new InvalidOperationException($"No verified display preset exists for calculation method '{method}'.");
    }

    /// <summary>
    /// The Fajr angle and Isha rule the chosen method uses now, as Custom
    /// values. Editing them on the settings page switches to Custom, and it
    /// then starts from the times the user already had instead of defaults.
    /// </summary>
    public static SunAngleSettings EffectiveSunAngles(AppSettings settings) {
        if (settings.Method == CalculationMethod.Custom) return settings.SunAngles.Clamped();
        SunAnglePreset preset;
        try {
            preset = ResolvePreset(settings);
        } catch (ArgumentException) {
            return settings.SunAngles; // Auto with no place yet: nothing better to show.
        }
        var fajr = ParseNumber(preset.Fajr) ?? settings.SunAngles.Fajr;
        if (preset.Isha.EndsWith(" min", StringComparison.Ordinal) &&
            int.TryParse(preset.Isha[..^4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)) {
            return new SunAngleSettings { Fajr = fajr, Isha = settings.SunAngles.Isha, IshaMinutesAfterMaghrib = minutes };
        }
        // "General shafaq" (Moonsighting) has no single angle: keep the stored one.
        return new SunAngleSettings { Fajr = fajr, Isha = ParseNumber(preset.Isha) ?? settings.SunAngles.Isha };
    }

    private static double? ParseNumber(string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static string FormatAngle(double value) {
        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    public sealed class SunAnglePreset {
        public SunAnglePreset(string fajr, string isha) {
            Fajr = fajr;
            Isha = isha;
        }

        public string Fajr { get; }
        public string Isha { get; }
    }
}
