using System.Text.Json;
using PrayAdFree.Core.Models;
using PrayAdFree.Core.Services;

namespace PrayAdFree.Tests.Prayer;

public sealed class PrayerCountryCatalogTests {
    [Fact]
    public void Every_bundled_country_has_an_explicit_unique_prayer_profile() {
        var expected = GeoStarter.Countries.Select(country => country.Code).Order().ToArray();
        var actual = PrayerCountryCatalog.Countries.Select(country => country.CountryCode).Order().ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal(actual.Length, actual.Distinct().Count());
        Assert.All(PrayerCountryCatalog.Countries, profile => Assert.False(string.IsNullOrWhiteSpace(profile.CountryName)));
    }

    [Fact]
    public void Unreviewed_countries_never_inherit_a_worldwide_or_neighbouring_method() {
        var pending = PrayerCountryCatalog.Countries.Where(country => !country.AutoEnabled).ToArray();
        Assert.True(pending.Length > 200);
        foreach (var country in pending) {
            // Even a known UAE zone must not override a specified country's pending status.
            Assert.Throws<CountryPrayerMethodRequiredException>(() => MethodResolver.ResolveRequired(country.CountryCode, "Asia/Dubai"));
        }
    }

    [Fact]
    public void Existing_auto_bindings_are_preserved_but_not_relabelled_as_verified() {
        var inherited = PrayerCountryCatalog.Countries.Where(country => country.AutoEnabled).ToArray();
        Assert.Equal(23, inherited.Length);
        foreach (var country in inherited) {
            Assert.Equal("inherited_not_revalidated", country.EvidenceStatus);
            Assert.Equal("not_validated", country.TimetableValidation);
            Assert.Equal(country.Method, MethodResolver.ResolveRequired(country.CountryCode));
        }
    }

    [Fact]
    public void Syrian_authority_identifies_the_method_but_timetable_differences_block_new_auto_activation() {
        var syria = PrayerCountryCatalog.Find("sy")!;
        Assert.Equal(CalculationMethod.MuslimWorldLeague, syria.Method);
        Assert.Contains("sy-mow-mwl-2025", syria.SourceIds);
        Assert.Contains("sy-aleppo-muharram-1447", syria.SourceIds);
        Assert.False(syria.AutoEnabled);
        Assert.Throws<CountryPrayerMethodRequiredException>(() => MethodResolver.ResolveRequired("SY"));
    }

    [Fact]
    public void Official_Aleppo_reference_is_not_silently_treated_as_an_exact_generic_Mwl_match() {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Prayer", "TestData", "syria-aleppo-muharram-1447.json")));
        var root = document.RootElement;
        var coordinates = root.GetProperty("coordinatesUsedForAudit");
        var settings = new AppSettings { Method = CalculationMethod.MuslimWorldLeague,
            Location = new LocationSettings { CountryCode = "SY", Latitude = coordinates.GetProperty("latitude").GetDouble(),
                Longitude = coordinates.GetProperty("longitude").GetDouble(), TimeZoneId = "Asia/Damascus" } };
        var mismatch = false;
        foreach (var row in root.GetProperty("referenceRows").EnumerateArray()) {
            var date = DateOnly.ParseExact(row.GetProperty("date").GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var actual = new WebPrayerMonthFactory().BuildDay(settings, date).Timings;
            mismatch |= actual.Fajr.ToString("HH:mm") != row.GetProperty("fajr").GetString()
                || actual.Maghrib.ToString("HH:mm") != row.GetProperty("maghrib").GetString();
        }
        Assert.True(mismatch, "Re-run the documented official timetable review before changing its status.");
        Assert.Equal("mismatch_requires_review", PrayerCountryCatalog.Find("SY")!.TimetableValidation);
        Assert.False(PrayerCountryCatalog.Find("SY")!.AutoEnabled);
    }

    [Fact]
    public void Malaysian_preset_and_engine_use_the_officially_updated_18_degree_Fajr_parameter() {
        var settings = new AppSettings { Method = CalculationMethod.Jakim,
            Location = new LocationSettings { CountryCode = "MY", Latitude = 3.139, Longitude = 101.6869, TimeZoneId = "Asia/Kuala_Lumpur" } };
        var preset = CalculationMethodPresetCatalog.ResolvePreset(settings);
        Assert.Equal("18", preset.Fajr);
        Assert.Equal("18", preset.Isha);
        var date = new DateOnly(2026, 12, 1);
        var factory = new WebPrayerMonthFactory();
        var actual = factory.BuildDay(settings, date);
        var explicitAngles = factory.BuildDay(settings with { Method = CalculationMethod.Custom, SunAngles = new SunAngleSettings { Fajr = 18, Isha = 18 } }, date);
        Assert.Equal(explicitAngles.Timings.Fajr, actual.Timings.Fajr);
        Assert.Equal(explicitAngles.Timings.Isha, actual.Timings.Isha);
        var oldAngles = factory.BuildDay(settings with { Method = CalculationMethod.Custom, SunAngles = new SunAngleSettings { Fajr = 20, Isha = 18 } }, date);
        Assert.True(actual.Timings.Fajr > oldAngles.Timings.Fajr);
    }

    [Fact]
    public void A_known_country_requiring_confirmation_shows_a_short_localized_message_instead_of_exception_details() {
        var settings = new AppSettings { Language = "ar", Method = CalculationMethod.Auto,
            Location = new LocationSettings { CountryCode = "SY", City = "Aleppo", Latitude = 36.20124, Longitude = 37.16117, TimeZoneId = "Asia/Damascus" } };
        var service = new PrayerScheduleService(new InMemorySettingsRepository(settings), () => "ar", () => new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), () => null, _ => { });
        var result = JsonSerializer.SerializeToElement(service.Today());
        var message = result.GetProperty("statusMessage").GetString();
        Assert.Equal(WebCatalog.Translate("ar", CountryPrayerMethodRequiredException.MessageKey), message);
        Assert.DoesNotContain("Arg_", message);
        Assert.DoesNotContain("countryCode", message);
    }
}
