using NodaTime.TimeZones;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The country of an IANA time zone (the tz database's zone.tab: Asia/Damascus → SY), for a location whose place-name
/// lookup gave no country (offline, the lookup service failed). Zones shared by several countries (Europe/Zurich is
/// also Liechtenstein's) give the zone's own country, which is right for prayer-time defaults.
/// </summary>
public static class TimeZoneCountry {
    private static readonly Lazy<Dictionary<string, string>> Countries = new(() => {
        var source = TzdbDateTimeZoneSource.Default;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var location in source.ZoneLocations ?? []) map.TryAdd(location.ZoneId, location.CountryCode);
        foreach (var (alias, canonical) in source.CanonicalIdMap) {
            if (!map.ContainsKey(alias) && map.TryGetValue(canonical, out var code)) map[alias] = code;
        }
        return map;
    });

    /// <summary>Two-letter country code, or null for unknown and country-less zones (UTC, Etc/GMT+3).</summary>
    public static string? Of(string? timeZoneId) =>
        !string.IsNullOrWhiteSpace(timeZoneId) && Countries.Value.TryGetValue(timeZoneId.Trim(), out var code) ? code : null;
}
