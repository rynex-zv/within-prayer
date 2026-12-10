using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>Verified display labels, independent of coordinates, identity and prayer calculation.</summary>
public static class GeoDisplayNames {
    private static readonly JsonDocument Data = Load();
    private static readonly Dictionary<string, string> IdsByName = BuildIndex();
    private static JsonDocument Load() {
        using var stream = typeof(GeoDisplayNames).Assembly.GetManifestResourceStream("WithinPrayer.Core.Resources.Geo.display-names.ar.json")
            ?? throw new InvalidOperationException("Geo display names resource is missing.");
        return JsonDocument.Parse(stream);
    }
    private static Dictionary<string, string> BuildIndex() {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var root = Data.RootElement;
        foreach (var property in root.GetProperty("originalNames").EnumerateObject()) {
            var code = root.GetProperty("countryCodes").GetProperty(property.Name).GetString();
            result[$"{code}|{property.Value.GetString()}"] = property.Name;
            if (root.GetProperty("names").TryGetProperty(property.Name, out var translated)) result[$"{code}|{translated.GetString()}"] = property.Name;
        }
        return result;
    }
    public static string Country(string? code, string fallback, string language) {
        if (language.StartsWith("ar", StringComparison.OrdinalIgnoreCase)
            && Data.RootElement.GetProperty("countries").TryGetProperty((code ?? "").Trim().ToUpperInvariant(), out var name)) return name.GetString()!;
        if (string.IsNullOrWhiteSpace(fallback) || string.Equals(fallback.Trim(), code?.Trim(), StringComparison.OrdinalIgnoreCase))
            return GeoStarter.Countries.FirstOrDefault(country => string.Equals(country.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase))?.Name ?? fallback;
        return fallback;
    }
    public static string City(LocationSettings location, string language) {
        var id = location.PlaceId?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (id is null) IdsByName.TryGetValue($"{location.CountryCode}|{location.City}", out id);
        if (id is null) return location.City;
        if (language.StartsWith("ar", StringComparison.OrdinalIgnoreCase))
            return Data.RootElement.GetProperty("names").TryGetProperty(id, out var arabic) ? arabic.GetString()! : location.City;
        if (Data.RootElement.GetProperty("names").TryGetProperty(id, out var verified) && location.City == verified.GetString()
            && Data.RootElement.GetProperty("originalNames").TryGetProperty(id, out var original)) return original.GetString()!;
        return location.City;
    }
}
