using PrayAdFree.Core.Models;
using NodaTime;

namespace PrayAdFree.Core.Services;

/// <summary>
/// Prayer times are wall-clock times in the <em>location's</em> time zone (<see cref="PrayerDay.TimeZoneId"/>).
/// Anything that compares them with "now" must use the location's clock, and anything that hands them to the
/// operating system (notifications, alarms) must convert them to the device's clock. One rule for Today, widgets,
/// snooze and scheduling, so a manual city in another time zone behaves the same everywhere.
/// </summary>
public static class LocationClock {
    // TZDB resolves IANA zones directly, including zones without any Windows mapping.
    public static bool IsKnown(string? id) => !string.IsNullOrWhiteSpace(id) && (DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is not null || Zone(id) is not null);

    public static DateTime FromUtc(DateTime utc, string id) {
        var instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone
            ? instant.InZone(zone).LocalDateTime.ToDateTimeUnspecified()
            : TimeZoneInfo.ConvertTimeFromUtc(instant.ToDateTimeUtc(), Zone(id) ?? throw new ArgumentException($"Unknown time zone: {id}"));
    }

    public static DateTime ToUtc(DateTime local, string id) => DateTimeZoneProviders.Tzdb.GetZoneOrNull(id) is { } zone
        ? zone.AtLeniently(LocalDateTime.FromDateTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified))).ToDateTimeUtc()
        : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone(id) ?? throw new ArgumentException($"Unknown time zone: {id}"));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ClockSignatures = new(StringComparer.Ordinal);

    /// <summary>True when both zones show the same time at every moment from 2024 to 2035 (Amsterdam and Berlin).</summary>
    public static bool SameClock(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal) || ClockSignature(a) == ClockSignature(b);

    private static string ClockSignature(string id) => ClockSignatures.GetOrAdd(id, key => {
        var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(key)
            ?? (TimeZoneInfo.TryConvertWindowsIdToIanaId(key, out var iana) ? DateTimeZoneProviders.Tzdb.GetZoneOrNull(iana) : null);
        if (zone == null) return "?" + key;
        var text = new System.Text.StringBuilder();
        for (var instant = Instant.FromUtc(2024, 1, 1, 0, 0); instant < Instant.FromUtc(2036, 1, 1, 0, 0); instant += Duration.FromHours(6))
            text.Append(zone.GetUtcOffset(instant).Seconds).Append(',');
        return text.ToString();
    });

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
        return IsKnown(settings.Location.TimeZoneId) ? FromUtc(utc, settings.Location.TimeZoneId) : utc.ToLocalTime();
    }

    /// <summary>The same day with every prayer time converted from the location's clock to <paramref name="device"/>'s.</summary>
    public static PrayerDay ToDeviceTime(PrayerDay day, TimeZoneInfo device) {
        if (!IsKnown(day.TimeZoneId) || day.TimeZoneId == device.Id) return day;
        DateTime Convert(DateTime time) => TimeZoneInfo.ConvertTimeFromUtc(ToUtc(time, day.TimeZoneId), device);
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
