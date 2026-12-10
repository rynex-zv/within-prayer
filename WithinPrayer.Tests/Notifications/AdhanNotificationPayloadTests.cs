using WithinPrayer.Core.Models;

namespace WithinPrayer.Tests;

public sealed class AdhanNotificationPayloadTests {
    [Fact]
    public void BuildPlay_TryParse_Roundtrip() {
        var payload = AdhanNotificationPayload.BuildPlay(PrayerId.Dhuhr, "adhan_default");

        var ok = AdhanNotificationPayload.TryParse(payload, out var parsed);

        Assert.True(ok);
        Assert.Equal(PrayerId.Dhuhr, parsed.Prayer);
        Assert.Equal("adhan_default", parsed.SoundKey);
    }

    [Fact]
    public void Test_payloads_are_marked_and_real_ones_are_not() {
        Assert.True(AdhanNotificationPayload.TryParse(AdhanNotificationPayload.BuildPlay(PrayerId.Fajr, "adhan_builtin_03", isTest: true), out var test));
        Assert.True(test.IsTest);
        Assert.True(AdhanNotificationPayload.TryParse("play|0|adhan_default", out var real));
        Assert.False(real.IsTest);
        Assert.False(AdhanNotificationPayload.TryParse("play|0|adhan_default|other", out _));

        var when = new DateTime(2026, 12, 3, 22, 0, 0);
        Assert.True(AdhanAlarmPayload.TryParse(AdhanAlarmPayload.Build(PrayerId.Isha, "adhan_default", when, when, isTest: true), out var alarm));
        Assert.True(alarm.IsTest);
        Assert.Equal(AdhanAlarmPayload.Build(alarm), AdhanAlarmPayload.Build(PrayerId.Isha, "adhan_default", when, when, isTest: true));
        Assert.True(AdhanAlarmPayload.TryParse(AdhanAlarmPayload.Build(PrayerId.Isha, "adhan_default", when, when), out var realAlarm));
        Assert.False(realAlarm.IsTest);
    }

    [Fact]
    public void TryParse_RejectsEmpty() {
        var ok = AdhanNotificationPayload.TryParse("", out _);
        Assert.False(ok);
    }

    [Fact]
    public void TryParse_RejectsInvalidFormat() {
        var ok = AdhanNotificationPayload.TryParse("bad|format", out _);
        Assert.False(ok);
    }
}
