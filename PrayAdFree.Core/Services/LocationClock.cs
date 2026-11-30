using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// Prayer times are wall-clock times in the <em>location's</em> time zone (<see cref="PrayerDay.TimeZoneId"/>).
/// Anything that compares them with "now" must use the location's clock, and anything that hands them to the
/// operating system (notifications, alarms) must convert them to the device's clock. One rule for Today, widgets,
/// snooze and scheduling, so a manual city in another time zone behaves the same everywhere.
/// </summary>
public static class LocationClock {
    public static TimeZoneInfo? Zone(string? timeZoneId) {
        if (string.IsNullOrWhiteSpace(timeZoneId)) return null;
        try {
            return TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        } catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException) {
            return null;
        }
    }

    /// <summary>The current wall-clock time at the configured location (device time if the zone is unknown).</summary>
    public static DateTime Now(AppSettings settings, DateTime utcNow) {
        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        return Zone(settings.Location.TimeZoneId) is { } zone ? TimeZoneInfo.ConvertTimeFromUtc(utc, zone) : utc.ToLocalTime();
    }

    /// <summary>The same day with every prayer time converted from the location's clock to <paramref name="device"/>'s.</summary>
    public static PrayerDay ToDeviceTime(PrayerDay day, TimeZoneInfo device) {
        var zone = Zone(day.TimeZoneId);
        if (zone is null || zone.Id == device.Id || zone.HasSameRules(device)) return day;
        DateTime Convert(DateTime time) => TimeZoneInfo.ConvertTime(DateTime.SpecifyKind(time, DateTimeKind.Unspecified), zone, device);
        var t = day.Timings;
        return new PrayerDay {
            Date = day.Date,
            Hijri = day.Hijri,
            TimeZoneId = device.Id,
            Timings = new PrayerTimings {
                Fajr = Convert(t.Fajr), Sunrise = Convert(t.Sunrise), Dhuhr = Convert(t.Dhuhr), Asr = Convert(t.Asr),
                Maghrib = Convert(t.Maghrib), Isha = Convert(t.Isha), Imsak = Convert(t.Imsak)
            }
        };
    }
}
