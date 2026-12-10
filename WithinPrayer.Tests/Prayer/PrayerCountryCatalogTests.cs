using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Prayer;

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
    public void Every_country_resolves_offline_without_timezone_or_neighbour_inference() {
        Assert.Equal(252, PrayerCountryCatalog.Countries.Count);
        foreach (var country in PrayerCountryCatalog.Countries) {
            Assert.True(country.AutoEnabled);
            Assert.NotNull(country.Method);
            Assert.NotEmpty(country.SourceIds);
            Assert.Equal(country.Method, MethodResolver.ResolveRequired(country.CountryCode));
            Assert.Equal(country.Method, MethodResolver.ResolveRequired(country.CountryCode.ToLowerInvariant(), "Asia/Dubai"));
            Assert.Equal(country.Method, MethodResolver.ResolveRequired(" " + country.CountryCode + " "));
        }
        Assert.Throws<ArgumentException>(() => MethodResolver.ResolveRequired("XX", "Asia/Dubai"));
    }

    [Fact]
    public void Global_reference_is_explicitly_distinguished_from_national_adoption() {
        var global = PrayerCountryCatalog.Countries.Where(country => country.EvidenceStatus == "global_authority_convention").ToArray();
        Assert.NotEmpty(global);
        Assert.All(global, country => {
            Assert.Equal(CalculationMethod.MuslimWorldLeague, country.Method);
            Assert.Contains("mwl-worldwide", country.SourceIds);
            Assert.Equal("not_validated", country.TimetableValidation);
        });
        Assert.Equal(CalculationMethod.UmmAlQura, MethodResolver.ResolveRequired("SA"));
        Assert.Equal(CalculationMethod.Singapore, MethodResolver.ResolveRequired("SG"));
        Assert.Equal(CalculationMethod.Tehran, MethodResolver.ResolveRequired("IR"));
        Assert.Equal(CalculationMethod.FcnaCanada, MethodResolver.ResolveRequired("CA"));
        Assert.Equal(CalculationMethod.Isna, MethodResolver.ResolveRequired("US"));
    }

    [Fact]
    public void Syria_uses_the_ministry_named_convention_without_claiming_exact_timetable_equivalence() {
        var syria = PrayerCountryCatalog.Find("sy")!;
        Assert.Contains("sy-mow-mwl-2025", syria.SourceIds);
        Assert.Contains("sy-aleppo-muharram-1447", syria.SourceIds);
        Assert.True(syria.AutoEnabled);
        Assert.Equal(CalculationMethod.MuslimWorldLeague, MethodResolver.ResolveRequired("SY"));
    }

    [Fact]
    public void Auto_calculates_at_every_bundled_place_in_four_seasons_or_reports_a_polar_day_explicitly() {
        var factory = new WebPrayerMonthFactory();
        foreach (var place in GeoStarter.Places) {
            var settings = new AppSettings { Method = CalculationMethod.Auto,
                Location = new LocationSettings { CountryCode = place.CountryCode, Latitude = place.Latitude,
                    Longitude = place.Longitude, TimeZoneId = place.TimeZoneId } };
            foreach (var date in new[] { new DateOnly(2026, 3, 20), new DateOnly(2026, 6, 21), new DateOnly(2026, 9, 22), new DateOnly(2026, 12, 21) }) {
                try {
                    var t = factory.BuildDay(settings, date).Timings;
                    Assert.True(t.Fajr < t.Sunrise && t.Sunrise < t.Dhuhr && t.Dhuhr < t.Asr
                        && t.Asr < t.Maghrib && t.Maghrib < t.Isha, $"{place.CountryCode}/{place.City}/{date}: unordered prayers");
                } catch (PrayerTimesUnavailableException) {
                    Assert.True(Math.Abs(place.Latitude) > 60, $"Unexpected unavailable day: {place.CountryCode}/{place.City}/{date}");
                }
            }
        }
    }

    [Fact]
    public void Canadian_recommendation_is_13_degrees_while_explicit_Isna_remains_15() {
        var settings = new AppSettings { Method = CalculationMethod.Auto,
            Location = new LocationSettings { CountryCode = "CA", Latitude = 43.6532, Longitude = -79.3832, TimeZoneId = "America/Toronto" } };
        Assert.Equal("13", CalculationMethodPresetCatalog.ResolvePreset(settings).Fajr);
        var factory = new WebPrayerMonthFactory();
        var date = new DateOnly(2026, 12, 1);
        var auto = factory.BuildDay(settings, date).Timings;
        var custom = factory.BuildDay(settings with { Method = CalculationMethod.Custom, SunAngles = new SunAngleSettings { Fajr = 13, Isha = 13 } }, date).Timings;
        Assert.Equal(custom.Fajr, auto.Fajr);
        Assert.Equal(custom.Isha, auto.Isha);
        Assert.Equal("15", CalculationMethodPresetCatalog.ResolvePreset(settings with { Method = CalculationMethod.Isna }).Fajr);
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
        Assert.Equal("known_city_timetable_differences", PrayerCountryCatalog.Find("SY")!.TimetableValidation);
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
    public void Syria_auto_renders_prayers_instead_of_the_choose_method_error() {
        var settings = new AppSettings { Language = "ar", Method = CalculationMethod.Auto,
            Location = new LocationSettings { CountryCode = "SY", City = "Aleppo", Latitude = 36.20124, Longitude = 37.16117, TimeZoneId = "Asia/Damascus" } };
        var service = new PrayerScheduleService(new InMemorySettingsRepository(settings), () => "ar", () => new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc), () => null, _ => { });
        var result = JsonSerializer.SerializeToElement(service.Today());
        Assert.True(result.GetProperty("todayTimings").GetArrayLength() >= 6);
        Assert.False(result.TryGetProperty("error", out _));
    }
}
