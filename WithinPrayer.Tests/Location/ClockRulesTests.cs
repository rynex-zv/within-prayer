using NodaTime;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Location;

/// <summary>
/// Clock rules come from the system first where it has IANA zones (so a country's clock change reaches the app with
/// a system update, without an app update), and from NodaTime's built-in database otherwise.
/// </summary>
public sealed class ClockRulesTests {
    [Theory]
    [InlineData("Europe/Amsterdam")]
    [InlineData("America/New_York")]
    [InlineData("Asia/Riyadh")]
    [InlineData("Australia/Sydney")]
    public void System_rules_show_the_same_clock_as_the_built_in_database(string id) {
        var system = LocationClock.ClockZone(id, preferSystem: true);
        var builtIn = LocationClock.ClockZone(id, preferSystem: false);
        Assert.NotNull(system);
        Assert.NotNull(builtIn);
        for (var instant = Instant.FromUtc(2026, 1, 1, 0, 0); instant < Instant.FromUtc(2028, 1, 1, 0, 0); instant += Duration.FromHours(6)) {
            Assert.Equal(builtIn!.GetUtcOffset(instant), system!.GetUtcOffset(instant));
        }
    }

    [Fact]
    public void An_unknown_zone_is_unknown_in_both() {
        Assert.Null(LocationClock.ClockZone("Mars/Olympus_Mons", preferSystem: true));
        Assert.Null(LocationClock.ClockZone("Mars/Olympus_Mons", preferSystem: false));
        Assert.False(LocationClock.IsKnown("Mars/Olympus_Mons"));
    }

    [Fact]
    public void Windows_keeps_the_built_in_database() {
        // Windows zones only approximate IANA ones; Android, iOS and Linux use the system's IANA data.
        Assert.Equal(!OperatingSystem.IsWindows() && !OperatingSystem.IsBrowser(), LocationClock.PreferSystemRules);
    }
}
