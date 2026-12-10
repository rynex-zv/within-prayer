using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Localization;

// The 12-hour markers are interface texts: Arabic shows ص/م, never the device culture's AM/PM.
public sealed class ClockTextTests {
    [Fact]
    public void Every_language_names_its_morning_and_evening_markers() {
        foreach (var language in new[] { "ar", "en", "es", "fr", "id", "tr" }) {
            var labels = InterfaceLabelsForTests.Load(language);
            Assert.False(string.IsNullOrWhiteSpace(labels.GetValueOrDefault("clockAm")), $"{language}: clockAm");
            Assert.False(string.IsNullOrWhiteSpace(labels.GetValueOrDefault("clockPm")), $"{language}: clockPm");
        }
        Assert.Equal("ص", InterfaceLabelsForTests.Load("ar")["clockAm"]);
        Assert.Equal("م", InterfaceLabelsForTests.Load("ar")["clockPm"]);
    }

    [Fact]
    public void Twelve_hour_clock_uses_the_language_markers_and_falls_back_to_am_pm() {
        Assert.Equal("4:27 PM", ClockText.TwelveHour(new DateTime(2026, 12, 9, 16, 27, 0), "en"));
        Assert.Equal("6:05:09 AM", ClockText.TwelveHour(new DateTime(2026, 12, 9, 6, 5, 9), null, seconds: true));
        Assert.Equal("12:00 PM", ClockText.TwelveHour(new DateTime(2026, 12, 9, 12, 0, 0), "en"));
    }
}
