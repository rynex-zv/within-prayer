using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using Xunit;

namespace WithinPrayer.Tests.Widgets;

/// <summary>The Home cards added as widgets: qada tracker cards, ruler, sun path, calendar and moon.</summary>
public sealed class HomeCardWidgetTests {
    private static readonly DateTime Today = new(2026, 12, 4, 10, 0, 0);
    private static readonly long Now = DateTimeOffset.Parse("2026-12-04T10:00:00Z").ToUnixTimeMilliseconds();

    private static QadaSettings Qada(bool quiet = false) => new() {
        Entries = [
            new QadaEntry { Id = "1", Kind = "owed", Source = "manual", Counts = new() { ["fajr"] = 10, ["dhuhr"] = 10, ["asr"] = 10, ["maghrib"] = 10, ["isha"] = 10 }, Day = "2026-11-01", At = new DateTime(2026, 11, 1) },
            new QadaEntry { Id = "2", Kind = "prayed", Source = "tap", Counts = new() { ["fajr"] = 2 }, Day = "2026-12-04", At = new DateTime(2026, 12, 4, 8, 0, 0) },
            new QadaEntry { Id = "3", Kind = "prayed", Source = "tap", Counts = new() { ["isha"] = 1 }, Day = "2026-12-01", At = new DateTime(2026, 12, 1, 8, 0, 0) }
        ],
        Preferences = new QadaPreferences { QuietMode = quiet, ShowAsDays = false },
        Plan = new QadaPlan { Mode = "eachFard" },
        NextId = 4
    };

    private static WidgetProfile Profile(WidgetTemplateKind template, params string[] hidden) => new() {
        Id = "mine", Name = "Mine", Template = template, Hidden = hidden, Style = new WidgetStyle()
    };

    private static WidgetProjection Projection(QadaSettings? qada = null) {
        var settings = new AppSettings { Qada = qada ?? Qada() };
        var basis = new WidgetProjection {
            Language = "en",
            NextPrayerId = "Dhuhr",
            NextPrayerName = "Dhuhr",
            NextPrayerTime = "12:31",
            NextPrayerAtUnixMilliseconds = Now + 2 * 3_600_000,
            PrayerRows = [
                new() { Id = "Fajr", Name = "Fajr", Time = "06:27", TargetUnixMilliseconds = Now - 4 * 3_600_000 },
                new() { Id = "Sunrise", Name = "Sunrise", Time = "08:30", TargetUnixMilliseconds = Now - 2 * 3_600_000 },
                new() { Id = "Dhuhr", Name = "Dhuhr", Time = "12:31", TargetUnixMilliseconds = Now + 2 * 3_600_000, IsNext = true },
                new() { Id = "Asr", Name = "Asr", Time = "14:10", TargetUnixMilliseconds = Now + 4 * 3_600_000 },
                new() { Id = "Maghrib", Name = "Maghrib", Time = "16:30", TargetUnixMilliseconds = Now + 6 * 3_600_000 },
                new() { Id = "Isha", Name = "Isha", Time = "18:10", TargetUnixMilliseconds = Now + 8 * 3_600_000 }
            ]
        };
        return WidgetCardData.Apply(basis, settings, Today, "en");
    }

    /// <summary>Every value of a property in the card (text blocks, image urls, action verbs).</summary>
    private static IEnumerable<string> Values(string card, string property) {
        var found = new List<string>();
        void Walk(JsonNode? node) {
            if (node is JsonObject obj) {
                foreach (var (key, child) in obj) {
                    if (key == property && child is JsonValue value && value.TryGetValue<string>(out var text)) found.Add(text);
                    else Walk(child);
                }
            } else if (node is JsonArray array) {
                foreach (var child in array) Walk(child);
            }
        }
        Walk(JsonNode.Parse(card));
        return found;
    }

    private static IEnumerable<string> Texts(string card) => Values(card, "text");

    [Fact]
    public void QadaCardsUseTheTrackersNumbers() {
        var qada = Projection().Qada!;
        Assert.True(qada.HasData);
        Assert.Equal(5, qada.Prayers.Count);
        Assert.Equal(2, qada.Prayers.Single(item => item.Id == "fajr").PrayedToday);
        Assert.Equal(10, qada.Prayers.Single(item => item.Id == "fajr").Owed);
        Assert.Equal("About 47 prayers left", qada.Headline);
        Assert.Equal("active", qada.PlanState);
        Assert.Equal(182, qada.Activity.Count);
        Assert.Equal(2, qada.Activity[^1]);
    }

    [Fact]
    public void QuietModeLeavesOutWhatIsOwed() {
        var qada = Projection(Qada(quiet: true)).Qada!;
        Assert.All(qada.Prayers, prayer => Assert.Null(prayer.Owed));
        Assert.DoesNotContain("left", qada.Headline);
        var card = new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.QadaByPrayer), Projection(Qada(quiet: true)), WidgetFamily.Medium, Now);
        Assert.DoesNotContain(Texts(card), text => text.Contains("/ 10"));
    }

    [Fact]
    public void RecordCardOffersOneTapPerPrayerAndFullDay() {
        var card = new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.QadaTap), Projection(), WidgetFamily.Medium, Now);
        Assert.Equal(5, Values(card, "verb").Count(verb => verb == "qada.pray"));
        Assert.Contains("qada.fullDay", Values(card, "verb"));
        Assert.Contains("isha", Values(card, "prayer"));

        var trimmed = new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.QadaTap, "fullDay", "counts"), Projection(), WidgetFamily.Medium, Now);
        Assert.DoesNotContain("qada.fullDay", Values(trimmed, "verb"));
        Assert.DoesNotContain("2/1", Texts(trimmed).Select(text => text.Trim('⁦', '⁩')));
    }

    [Theory]
    [InlineData(WidgetTemplateKind.QadaTap)]
    [InlineData(WidgetTemplateKind.QadaRemaining)]
    [InlineData(WidgetTemplateKind.QadaByPrayer)]
    [InlineData(WidgetTemplateKind.QadaPlan)]
    [InlineData(WidgetTemplateKind.QadaActivity)]
    [InlineData(WidgetTemplateKind.Ruler)]
    [InlineData(WidgetTemplateKind.SunPath)]
    [InlineData(WidgetTemplateKind.CalendarMonth)]
    [InlineData(WidgetTemplateKind.MoonPhase)]
    public void EveryNewCardRendersAtEverySize(WidgetTemplateKind template) {
        foreach (var family in new[] { WidgetFamily.Small, WidgetFamily.Medium, WidgetFamily.Large }) {
            var json = new WindowsBoardCardRenderer().Render(Profile(template), Projection(), family, Now);
            Assert.NotEmpty(JsonNode.Parse(json)!["body"]!.AsArray());
            foreach (var image in Values(json, "url")) {
                Assert.StartsWith("data:image/png;base64,", image);
                var png = Convert.FromBase64String(image["data:image/png;base64,".Length..]);
                Assert.Equal(0x89, png[0]);
            }
        }
    }

    [Fact]
    public void HiddenPiecesAreLeftOut() {
        var renderer = new WindowsBoardCardRenderer();
        Assert.Contains("Dhuhr · ⁦12:31⁩", Texts(renderer.Render(Profile(WidgetTemplateKind.Ruler), Projection(), WidgetFamily.Medium, Now)));
        Assert.DoesNotContain("Dhuhr · ⁦12:31⁩", Texts(renderer.Render(Profile(WidgetTemplateKind.Ruler, "prayer"), Projection(), WidgetFamily.Medium, Now)));
        // The calendar card shows the Hijri month by default, the Gregorian months it spans as its subtitle.
        var hijri = Projection().HijriCalendar!;
        var gregorian = Projection().Calendar!;
        var card = Texts(renderer.Render(Profile(WidgetTemplateKind.CalendarMonth), Projection(), WidgetFamily.Medium, Now));
        Assert.Contains(hijri.MonthTitle, card);
        Assert.Contains(hijri.HijriTitle, card);
        Assert.DoesNotContain(hijri.HijriTitle, Texts(renderer.Render(Profile(WidgetTemplateKind.CalendarMonth, "other"), Projection(), WidgetFamily.Medium, Now)));
        Assert.Contains(gregorian.MonthTitle, Texts(renderer.Render(Profile(WidgetTemplateKind.CalendarMonth, "hijri"), Projection(), WidgetFamily.Medium, Now)));
        var moon = Projection().Moon!;
        Assert.DoesNotContain(moon.Illuminated, Texts(renderer.Render(Profile(WidgetTemplateKind.MoonPhase, "illumination"), Projection(), WidgetFamily.Medium, Now)));
    }

    [Fact]
    public void CalendarShowsThisMonth() {
        var calendar = Projection().Calendar!;
        Assert.Equal("December 2026", calendar.MonthTitle);
        Assert.Equal(31, calendar.Days.Count);
        Assert.Equal(2, calendar.Leading); // 1 December 2026 is a Tuesday
        Assert.True(calendar.Days[3].IsToday);
        Assert.Equal(7, calendar.Weekdays.Count);
        Assert.Equal("Sunday", calendar.WeekdaysLong[0]);
        // The Hijri month around 4 December 2026 (Umm al-Qura): 24 Jumada al-Thani 1448; 1 Rajab is 10 December 2026.
        var hijri = Projection().HijriCalendar!;
        Assert.StartsWith("Jumada", hijri.MonthTitle);
        Assert.Contains("1448", hijri.MonthTitle);
        Assert.Single(hijri.Days, day => day.IsToday);
        Assert.Equal(1, hijri.Days[0].Day);
    }

    [Fact]
    public void MoonPhaseMatchesKnownFullMoon() {
        // Full moon of 24 December 2026, 01:28 UTC.
        var (phase, illumination) = MoonModel.Phase(new DateTime(2026, 12, 24, 1, 28, 0, DateTimeKind.Utc));
        Assert.InRange(illumination, 0.98, 1);
        Assert.Equal("full", MoonModel.Name(phase));
        var upcoming = MoonModel.Upcoming(new DateTime(2026, 12, 4, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(4, upcoming.Count);
        var full = upcoming.Single(item => item.Key == "full").At;
        Assert.InRange(full, new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 24, 9, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void SkyGuidesMatchTheQiblaPage() {
        // Amsterdam, 4 December 2026 at solar noon (about 11:40 UTC): the sun stands low in the south.
        var (azimuth, altitude) = SkyModel.SunPosition(new DateTime(2026, 12, 4, 11, 40, 0, DateTimeKind.Utc), 52.37, 4.9);
        Assert.InRange(azimuth, 170, 190);
        Assert.InRange(altitude, 13, 16);
        var day = SkyModel.Guides(new DateTime(2026, 12, 4, 11, 40, 0, DateTimeKind.Utc), 52.37, 4.9);
        Assert.NotNull(day.SunAzimuth);
        var shadow = day.ShadowAzimuth!.Value;
        Assert.True(shadow > 350 || shadow < 10, $"shadow {shadow}");
        // Midnight: no sun and so no shadow.
        var night = SkyModel.Guides(new DateTime(2026, 12, 4, 23, 40, 0, DateTimeKind.Utc), 52.37, 4.9);
        Assert.Null(night.SunAzimuth);
        Assert.Null(night.ShadowAzimuth);
    }

    [Fact]
    public void QiblaDialCanHideTheSkyGuides() {
        var settings = new AppSettings { Location = new AppSettings().Location with { Latitude = 52.37, Longitude = 4.9 } };
        var projection = WidgetCardData.Apply(new WidgetProjection { Language = "en", QiblaBearingDegrees = 119 }, settings, Today, "en");
        Assert.NotNull(projection.Sky);
        var renderer = new WindowsBoardCardRenderer();
        var shown = Values(renderer.Render(Profile(WidgetTemplateKind.QiblaBearing), projection, WidgetFamily.Medium, Now), "url").Single();
        var bare = Values(renderer.Render(Profile(WidgetTemplateKind.QiblaBearing, "sun", "moon", "shadow"), projection, WidgetFamily.Medium, Now), "url").Single();
        Assert.StartsWith("data:image/png;base64,", shown);
        Assert.Equal(bare == shown, projection.Sky!.SunAzimuth is null && projection.Sky.MoonAzimuth is null && projection.Sky.ShadowAzimuth is null);
        WidgetPieces.Validate(WidgetTemplateKind.QiblaBearing, ["sun", "moon", "shadow"]);
    }

    [Fact]
    public void NewTemplatesCanBeCreatedWithPiecesHidden() {
        var service = new WidgetProfileService(new InMemoryWidgetProfileRepository());
        foreach (var (template, pieces) in WidgetPieces.ByTemplate.Where(pair => pair.Key >= WidgetTemplateKind.QadaTap)) {
            var created = service.Create(template, "Test");
            var updated = service.Update(created.Id, new WidgetProfilePatch { Hidden = pieces.Take(1).ToArray() });
            Assert.Equal(pieces[0], Assert.Single(updated.Hidden));
        }
        Assert.Contains(service.Snapshot().Profiles, profile => profile.IsBuiltIn && profile.Id == "default-moon-phase");
        Assert.Contains(service.Snapshot().Profiles, profile => profile.IsBuiltIn && profile.Id == "default-qada-tap");
    }
}
