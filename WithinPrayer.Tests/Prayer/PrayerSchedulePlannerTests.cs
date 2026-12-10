using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests;

public class PrayerSchedulePlannerTests {
    [Fact]
    public void BuildSchedule_UsesAdjustedPrayerTimesForMainAdhan() {
        var timings = new PrayerTimings {
            Fajr = DateTime.Today.AddHours(5),
            Sunrise = DateTime.Today.AddHours(6),
            Dhuhr = DateTime.Today.AddHours(12),
            Asr = DateTime.Today.AddHours(15),
            Maghrib = DateTime.Today.AddHours(18),
            Isha = DateTime.Today.AddHours(19),
            Imsak = DateTime.Today.AddHours(4).AddMinutes(30)
        };
        var day = new PrayerDay { Date = DateOnly.FromDateTime(DateTime.Today), Timings = timings };
        var settings = new NotificationSettings { EnableAdhan = true, MinutesBefore = 10 };
        var planner = new PrayerSchedulePlanner();

        var schedule = planner.BuildSchedule(day, settings);

        Assert.Contains(schedule, item => item.Prayer == PrayerId.Fajr && item.Time == DateTime.Today.AddHours(5));
        Assert.DoesNotContain(schedule, item => item.Prayer == PrayerId.Fajr && item.Time == DateTime.Today.AddHours(4).AddMinutes(50));
    }

    [Fact]
    public void BuildSchedule_SkipsPrayersWhoseBellIsOff_AndKeepsVibrateOnes() {
        var day = new PrayerDay {
            Date = DateOnly.FromDateTime(DateTime.Today),
            Timings = new PrayerTimings {
                Fajr = DateTime.Today.AddHours(5), Sunrise = DateTime.Today.AddHours(6), Dhuhr = DateTime.Today.AddHours(12),
                Asr = DateTime.Today.AddHours(15), Maghrib = DateTime.Today.AddHours(18), Isha = DateTime.Today.AddHours(19),
                Imsak = DateTime.Today.AddHours(4)
            }
        };
        var settings = new NotificationSettings {
            EnableAdhan = true,
            PrayerOverrides = [
                new AdhanPrayerOverride { Prayer = PrayerId.Asr, Mode = PrayerAlertMode.Off },
                new AdhanPrayerOverride { Prayer = PrayerId.Isha, Mode = PrayerAlertMode.Vibrate, SoundKey = "adhan_makkah" }
            ]
        };

        var schedule = new PrayerSchedulePlanner().BuildSchedule(day, settings);

        Assert.DoesNotContain(schedule, item => item.Prayer == PrayerId.Asr);
        Assert.Contains(schedule, item => item.Prayer == PrayerId.Isha);
        Assert.Equal(4, schedule.Count);
    }

    [Fact]
    public void Vibrate_mode_schedules_the_silent_sound_with_vibration_and_keeps_the_chosen_sound() {
        var vibrate = new AdhanPrayerOverride { Prayer = PrayerId.Isha, Mode = PrayerAlertMode.Vibrate, SoundKey = "adhan_makkah", EnableVibration = false };
        var adhan = new AdhanPrayerOverride { Prayer = PrayerId.Isha, SoundKey = "adhan_makkah", EnableVibration = false };

        Assert.Equal(AdhanPrayerOverrideRules.SilentSoundKey, vibrate.AlertSoundKey());
        Assert.True(vibrate.AlertVibration());
        Assert.Equal("adhan_makkah", vibrate.SoundKey);
        Assert.Equal("adhan_makkah", adhan.AlertSoundKey());
        Assert.False(adhan.AlertVibration());
        Assert.Null(((AdhanPrayerOverride?)null).AlertSoundKey());
        Assert.Equal(PrayerAlertSettingsService.SilentSoundKey, AdhanPrayerOverrideRules.SilentSoundKey);
    }
}
