using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

public sealed record PrayerCountryProfile(
    string CountryCode, string CountryName, CalculationMethod? Method, bool AutoEnabled,
    string EvidenceStatus, string TimetableValidation, IReadOnlyList<string> SourceIds);

/// <summary>
/// Explicit coverage of every bundled country. A missing verified mapping is never filled by a global,
/// neighbouring-country or broad regional default. Existing configurations are identified as inherited,
/// not reclassified as religiously verified merely because the software can calculate them.
/// </summary>
public static class PrayerCountryCatalog {
    private static readonly Lazy<IReadOnlyList<PrayerCountryProfile>> Profiles = new(Load);
    public static IReadOnlyList<PrayerCountryProfile> Countries => Profiles.Value;
    public static PrayerCountryProfile? Find(string? code) => string.IsNullOrWhiteSpace(code) ? null
        : Countries.FirstOrDefault(country => string.Equals(country.CountryCode, code.Trim(), StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<PrayerCountryProfile> Load() {
        using var stream = typeof(PrayerCountryCatalog).Assembly.GetManifestResourceStream("PrayAdFree.Core.Resources.PrayerCountries.country-methods.json")
            ?? throw new InvalidOperationException("Prayer country catalogue is missing.");
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1) throw new InvalidOperationException("Unsupported prayer country catalogue schema.");
        var sources = root.GetProperty("sources").EnumerateArray().Select(source => source.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal);
        var countries = new List<PrayerCountryProfile>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in root.GetProperty("countries").EnumerateArray()) {
            var code = row.GetProperty("countryCode").GetString()!;
            var methodValue = row.GetProperty("method");
            CalculationMethod? method = methodValue.ValueKind == JsonValueKind.Null ? null
                : Enum.Parse<CalculationMethod>(methodValue.GetString()!, ignoreCase: false);
            var enabled = row.GetProperty("autoEnabled").GetBoolean();
            var sourceIds = row.GetProperty("sourceIds").EnumerateArray().Select(value => value.GetString()!).ToArray();
            if (code.Length != 2 || !code.All(character => character is >= 'A' and <= 'Z') || !seen.Add(code)
                || method is CalculationMethod.Auto or CalculationMethod.Custom || method is { } value && !Enum.IsDefined(value)
                || enabled && (method is null || sourceIds.Length == 0) || sourceIds.Any(id => !sources.Contains(id)))
                throw new InvalidOperationException($"Invalid prayer country profile: {code}");
            countries.Add(new PrayerCountryProfile(code, row.GetProperty("countryName").GetString()!, method, enabled,
                row.GetProperty("evidenceStatus").GetString()!, row.GetProperty("timetableValidation").GetString()!, sourceIds));
        }
        return countries.AsReadOnly();
    }
}

public sealed class CountryPrayerMethodRequiredException(string countryCode)
    : ArgumentException($"An explicitly selected calculation method is required for country '{countryCode}'.", nameof(countryCode)) {
    public const string MessageKey = "ChoosePrayerCalculationMethod";
}
