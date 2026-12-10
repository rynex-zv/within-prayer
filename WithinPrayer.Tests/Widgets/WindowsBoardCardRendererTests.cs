using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using Xunit;

namespace WithinPrayer.Tests.Widgets;

public sealed class WindowsBoardCardRendererTests {
    private static readonly long Now = DateTimeOffset.Parse("2026-12-04T02:00:00Z").ToUnixTimeMilliseconds();

    private static WidgetProjection Projection() => new() {
        Language = "en",
        NextPrayerId = "fajr",
        NextPrayerName = "Fajr",
        NextPrayerTime = "06:27",
        NextPrayerAtUnixMilliseconds = Now + 3 * 3_600_000 + 30 * 60_000,
        HijriDate = "23 Jumada II 1448",
        GregorianDate = "Friday, 4 December",
        LocationTitle = "Zoetermeer",
        PrayerRows = [
            new() { Id = "fajr", Name = "Fajr", Time = "06:27", TargetUnixMilliseconds = Now + 3 * 3_600_000, IsNext = true },
            new() { Id = "sunrise", Name = "Sunrise", Time = "08:30", TargetUnixMilliseconds = Now + 6 * 3_600_000 },
            new() { Id = "isha", Name = "Isha", Time = "18:10", TargetUnixMilliseconds = Now + 16 * 3_600_000 }
        ]
    };

    private static WidgetProfile Profile(WidgetTemplateKind template, string[] hidden, WidgetStyle? style = null) => new() {
        Id = "mine",
        Name = "Mine",
        Template = template,
        Hidden = hidden,
        Style = style ?? new WidgetStyle()
    };

    private static IEnumerable<string> Texts(string card) =>
        JsonNode.Parse(card)!.ToJsonString().Split("\"text\":\"").Skip(1).Select(part => part[..part.IndexOf('"')]);

    [Fact]
    public void NextPrayerCardLeavesOutHiddenPieces() {
        var renderer = new WindowsBoardCardRenderer();
        var full = Texts(renderer.Render(Profile(WidgetTemplateKind.NextPrayer, []), Projection(), WidgetFamily.Medium, Now)).ToArray();
        var trimmed = Texts(renderer.Render(Profile(WidgetTemplateKind.NextPrayer, ["countdown", "time"]), Projection(), WidgetFamily.Medium, Now)).ToArray();

        Assert.Contains("06:27", full);
        Assert.Contains(full, text => text.Contains("03:30"));
        Assert.DoesNotContain("06:27", trimmed);
        Assert.DoesNotContain(trimmed, text => text.Contains("03:30"));
        Assert.Contains("Fajr", trimmed);
    }

    [Fact]
    public void PrayerTimesCanDropSunrise() {
        var card = new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.DailyPrayer, ["sunrise"]), Projection(), WidgetFamily.Medium, Now);
        Assert.DoesNotContain("Sunrise", Texts(card));
        Assert.Contains("Isha", Texts(card));
    }

    [Fact]
    public void OwnColorsBecomeBackgroundPictureAndLightText() {
        var style = new WidgetStyle { FollowAppTheme = false, BackgroundColor = "#FF102030", PrimaryTextColor = "#FFFFFFFF", AccentColor = "#FF2EC4A6", BackgroundOpacity = 60 };
        var card = JsonNode.Parse(new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.DateAndPrayer, [], style), Projection(), WidgetFamily.Small, Now))!;

        var url = card["backgroundImage"]!["url"]!.GetValue<string>();
        Assert.StartsWith("data:image/png;base64,", url);
        var png = Convert.FromBase64String(url["data:image/png;base64,".Length..]);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
        Assert.Contains("\"color\":\"Light\"", card.ToJsonString());
    }

    [Fact]
    public void AppColorsLeaveTheBoardTheme() {
        var card = JsonNode.Parse(new WindowsBoardCardRenderer().Render(Profile(WidgetTemplateKind.NextPrayer, []), Projection(), WidgetFamily.Small, Now))!;
        Assert.Null(card["backgroundImage"]);
    }

    [Fact]
    public void ChooserListsEveryWidgetWithTheCurrentOneSelected() {
        var profiles = new[] {
            new WidgetProfile { Id = "default-next-prayer", Name = "widgetNextPrayer", IsBuiltIn = true },
            Profile(WidgetTemplateKind.QiblaBearing, [])
        };
        var card = JsonNode.Parse(new WindowsBoardCardRenderer().RenderChooser(profiles, "mine", "en", false))!;
        var choiceSet = card["body"]![1]!;
        Assert.Equal("mine", choiceSet["value"]!.GetValue<string>());
        Assert.Equal(2, choiceSet["choices"]!.AsArray().Count);
        Assert.Equal("Mine", choiceSet["choices"]![1]!["title"]!.GetValue<string>());
    }
}
