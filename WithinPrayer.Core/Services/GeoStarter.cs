using System.Text.Json;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>Small, embedded, network-independent second fallback. The original catalogue stays first.</summary>
public static class GeoStarter {
    private static readonly Lazy<JsonDocument> Document = new(() => {
        using var stream = typeof(GeoStarter).Assembly.GetManifestResourceStream("WithinPrayer.Core.Resources.Geo.starter.json")
            ?? throw new InvalidOperationException("Bundled place catalogue is missing.");
        return JsonDocument.Parse(stream);
    });

    public static IReadOnlyList<WebCountryOption> Countries { get; } = LoadCountries();
    public static IReadOnlyList<WebPlaceOption> Places { get; } = LoadPlaces();

    private static WebCountryOption[] LoadCountries() => Document.Value.RootElement.GetProperty("countries").EnumerateArray()
        .Select(row => new WebCountryOption(row[0].GetString()!, row[1].GetString()!, [])).ToArray();

    private static WebPlaceOption[] LoadPlaces() {
        var root = Document.Value.RootElement;
        var zones = root.GetProperty("timezones").EnumerateArray().Select(value => value.GetString()!).ToArray();
        var regions = root.GetProperty("regions").EnumerateArray().Select(value => value.GetString()!).ToArray();
        return root.GetProperty("rows").EnumerateArray().Select(row => {
            var country = Countries[row[2].GetInt32()];
            return new WebPlaceOption(country.Name, country.Code, row[1].GetString()!, row[4].GetDouble(), row[5].GetDouble(),
                zones[row[6].GetInt32()], row[0].GetInt64(), regions[row[3].GetInt32()]);
        }).ToArray();
    }
}
