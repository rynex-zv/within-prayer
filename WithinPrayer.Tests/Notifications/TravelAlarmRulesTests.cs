using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Notifications;

/// <summary>Adhan alarms follow a traveller: checks around every prayer, one silent notice for a prayer missed by moving.</summary>
public sealed class TravelAlarmRulesTests {
    private static readonly WebPrayerMonthFactory Factory = new();
    private static PrayerDay Build(AppSettings settings, DateOnly date) => Factory.BuildDay(settings, date);

    private static AppSettings At(string city, string country, double latitude, double longitude, string zone) => new() {
        Location = new LocationSettings { Mode = LocationMode.Gps, City = city, CountryCode = country, Latitude = latitude, Longitude = longitude, TimeZoneId = zone, Source = "gps" }
    };

    // Same clock (UTC+3), Baghdad's prayers come about half an hour before Damascus's.
    private static readonly AppSettings Damascus = At("Damascus", "SY", 33.5138, 36.2765, "Asia/Damascus");
    private static readonly AppSettings Baghdad = At("Baghdad", "IQ", 33.3152, 44.3661, "Asia/Baghdad");
    private static readonly DateOnly Day = new(2026, 12, 11);

    private static DateTime AsrUtc(AppSettings settings) => LocationClock.ToUtc(Build(settings, Day).Timings.Asr, settings.Location.TimeZoneId);

    [Fact]
    public void The_check_runs_45_minutes_before_the_next_prayer() {
        var asr = AsrUtc(Damascus);
        var now = asr.AddHours(-2);
        Assert.Equal(asr - TravelAlarmRules.CheckBeforePrayer, TravelAlarmRules.NextCheckUtc(Damascus, now, Build));
    }

    [Fact]
    public void Closer_than_45_minutes_the_check_runs_just_after_the_prayer() {
        var asr = AsrUtc(Damascus);
        Assert.Equal(asr + TravelAlarmRules.CheckAfterPrayer, TravelAlarmRules.NextCheckUtc(Damascus, asr.AddMinutes(-20), Build));
    }

    [Fact]
    public void A_prayer_whose_bell_is_off_gets_no_check() {
        var asr = AsrUtc(Damascus);
        var settings = Damascus with {
            Notifications = new NotificationSettings { PrayerOverrides = [new AdhanPrayerOverride { Prayer = PrayerId.Asr, Mode = PrayerAlertMode.Off }] }
        };
        var next = TravelAlarmRules.NextCheckUtc(settings, asr.AddHours(-2), Build);
        Assert.NotNull(next);
        Assert.True(next > asr, "the check moves on to Maghrib");
        Assert.Null(TravelAlarmRules.NextCheckUtc(Damascus with { Notifications = new NotificationSettings { EnableAdhan = false } }, asr, Build));
    }

    [Fact]
    public void Travelling_east_past_a_prayer_that_had_not_rung_yet_is_reported_once() {
        var now = AsrUtc(Baghdad).AddMinutes(10); // Asr began in Baghdad, still ahead in Damascus
        Assert.True(AsrUtc(Damascus) > now);
        var missed = TravelAlarmRules.Missed(Baghdad, Damascus, now, null, Build);
        Assert.NotNull(missed);
        Assert.Equal(PrayerId.Asr, missed!.Prayer);
        Assert.Equal(AsrUtc(Baghdad), missed.StartUtc);
    }

    [Fact]
    public void A_prayer_that_already_rang_at_the_old_place_is_not_reported() {
        var now = AsrUtc(Damascus).AddMinutes(5); // rang in Damascus, then the move to Baghdad
        Assert.Null(TravelAlarmRules.Missed(Baghdad, Damascus, now, null, Build));
    }

    [Fact]
    public void Travelling_west_reports_nothing_the_alarm_is_just_moved_later() {
        var now = AsrUtc(Baghdad).AddMinutes(-5);
        Assert.Null(TravelAlarmRules.Missed(Damascus, Baghdad, now, null, Build));
    }

    [Fact]
    public void A_prayer_that_began_while_the_phone_was_off_is_reported() {
        var asr = AsrUtc(Damascus);
        var missed = TravelAlarmRules.Missed(Damascus, null, asr.AddMinutes(30), asr.AddMinutes(-50), Build);
        Assert.Equal(PrayerId.Asr, missed?.Prayer);
        // The app ran after the prayer began: its alarm had its chance.
        Assert.Null(TravelAlarmRules.Missed(Damascus, null, asr.AddMinutes(30), asr.AddMinutes(1), Build));
    }

    [Fact]
    public void Nothing_is_reported_once_the_prayer_time_is_over_or_the_bell_is_off() {
        var maghrib = LocationClock.ToUtc(Build(Damascus, Day).Timings.Maghrib, "Asia/Damascus");
        var asr = AsrUtc(Damascus);
        // Maghrib began while off, but the check is after Isha: Isha is current and began after the phone came back.
        var isha = LocationClock.ToUtc(Build(Damascus, Day).Timings.Isha, "Asia/Damascus");
        Assert.Null(TravelAlarmRules.Missed(Damascus, null, isha.AddMinutes(5), isha.AddMinutes(1), Build));
        var off = Damascus with {
            Notifications = new NotificationSettings { PrayerOverrides = [new AdhanPrayerOverride { Prayer = PrayerId.Asr, Mode = PrayerAlertMode.Off }] }
        };
        Assert.Null(TravelAlarmRules.Missed(off, null, asr.AddMinutes(10), asr.AddMinutes(-60), Build));
        Assert.True(maghrib > asr);
    }

    [Fact]
    public void Fajr_ends_at_sunrise() {
        var day = Build(Damascus, Day);
        var sunrise = LocationClock.ToUtc(day.Timings.Sunrise, "Asia/Damascus");
        var fajr = LocationClock.ToUtc(day.Timings.Fajr, "Asia/Damascus");
        Assert.Equal(PrayerId.Fajr, TravelAlarmRules.Missed(Damascus, null, sunrise.AddMinutes(-1), fajr.AddMinutes(-30), Build)?.Prayer);
        Assert.Null(TravelAlarmRules.Missed(Damascus, null, sunrise.AddMinutes(1), fajr.AddMinutes(-30), Build));
    }
}
