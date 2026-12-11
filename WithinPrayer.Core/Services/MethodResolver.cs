using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

public static class MethodResolver {
    private static readonly Dictionary<string, CalculationMethod> TimeZoneMethods = new(StringComparer.OrdinalIgnoreCase) {
        ["Asia/Dubai"] = CalculationMethod.Dubai,
        ["Asia/Baghdad"] = CalculationMethod.MuslimWorldLeague,
        ["Europe/Amsterdam"] = CalculationMethod.MuslimWorldLeague
    };

    public static CalculationMethod ResolveRequired(string? countryCode, string? timeZoneId = null) {
        if (string.IsNullOrWhiteSpace(countryCode)) {
            if (!string.IsNullOrWhiteSpace(timeZoneId) && TimeZoneMethods.TryGetValue(timeZoneId.Trim(), out var timeZoneMethod)) {
                return timeZoneMethod;
            }
            // No place name came back (offline, lookup failed): the time zone still tells the country.
            if (TimeZoneCountry.Of(timeZoneId) is { } zoneCountry) {
                countryCode = zoneCountry;
            } else {
                throw new ArgumentException(
                    "Automatic calculation requires a country code or a recognized location time zone. Select a location or choose a calculation method explicitly.",
                    nameof(countryCode));
            }
        }

        var profile = PrayerCountryCatalog.Find(countryCode);
        if (profile is { AutoEnabled: true, Method: { } method }) return method;
        if (profile is not null) throw new CountryPrayerMethodRequiredException(profile.CountryCode);
        throw new ArgumentException(
            $"No automatic calculation method is configured for country code '{countryCode}'. Choose a calculation method explicitly.",
            nameof(countryCode));
    }
}
