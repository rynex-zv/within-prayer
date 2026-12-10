using WithinPrayer.Core.Models;
using NodaTime;
using NodaTime.TimeZones;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Prayer times are wall-clock times in the <em>location's</em> time zone (<see cref="PrayerDay.TimeZoneId"/>).
/// Anything that compares them with "now" must use the location's clock, and anything that hands them to the
/// operating system (notifications, alarms) must convert them to the device's clock. One rule for Today, widgets,
/// snooze and scheduling, so a manual city in another time zone behaves the same everywhere.
/// </summary>
public static class LocationClock {
    // TZDB resolves IANA zones directly, including zones without any Windows mapping.
    public static bool IsKnown(string? id) => !string.IsNullOrWhiteSpace(id) && (ClockZone(id) is not null || Zone(id) is not null);

    /// <summary>
    /// Clock rules come from the phone's own time-zone data first (Android, iOS and Linux use IANA zones and update
    /// them with the system, so a country that changes its clock is right even if the app is never updated again),
    /// then from the tz database built into NodaTime. Not on Windows, whose zones only approximate IANA ones, nor in
    /// the browser, where .NET carries its own copy anyway.
    /// </summary>
    public static bool PreferSystemRules { get; set; } = !OperatingSystem.IsWindows() && !OperatingSystem.IsBrowser();

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(bool, string), DateTimeZone?> Clocks = new();

    /// <summary>The clock rules for a zone ID (IANA, or Windows), or null when neither source knows it.</summary>
    public static DateTimeZone? ClockZone(string? id) => ClockZone(id, PreferSystemRules);

    public static DateTimeZone? ClockZone(string? id, bool preferSystem) {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return Clocks.GetOrAdd((preferSystem, id), key => {
            if (key.Item1 && SystemClock(key.Item2) is { } system) return system;
            return DateTimeZoneProviders.Tzdb.GetZoneOrNull(key.Item2)
                ?? (TimeZoneInfo.TryConvertWindowsIdToIanaId(key.Item2, out var iana) ? DateTimeZoneProviders.Tzdb.GetZoneOrNull(iana) : null);
        });
    }

    // The system zone through NodaTime, used only if it shows the same offsets as the system itself for the next two
    // years (a guard against conversion surprises); otherwise the built-in database is used.
    private static DateTimeZone? SystemClock(string id) {
        try {
            if (Zone(id) is not { } info) return null;
            var zone = BclDateTimeZone.FromTimeZoneInfo(info);
            var start = SystemClockNow();
            for (var instant = start; instant < start + Duration.FromDays(730); instant += Duration.FromHours(12)) {
                if (zone.GetUtcOffset(instant).ToTimeSpan() != info.GetUtcOffset(instant.ToDateTimeUtc())) return null;
            }
            return zone;
        } catch (Exception exception) when (exception is not OutOfMemoryException) {
            return null;
        }
    }

    private static Instant SystemClockNow() => Instant.FromDateTimeUtc(DateTime.UtcNow);

    public static DateTime FromUtc(DateTime utc, string id) {
        var instant = Instant.FromDateTimeUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        return ClockZone(id) is { } zone
            ? instant.InZone(zone).LocalDateTime.ToDateTimeUnspecified()
            : TimeZoneInfo.ConvertTimeFromUtc(instant.ToDateTimeUtc(), Zone(id) ?? throw new ArgumentException($"Unknown time zone: {id}"));
    }

    public static DateTime ToUtc(DateTime local, string id) => ClockZone(id) is { } zone
        ? zone.AtLeniently(LocalDateTime.FromDateTime(DateTime.SpecifyKind(local, DateTimeKind.Unspecified))).ToDateTimeUtc()
        : TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Zone(id) ?? throw new ArgumentException($"Unknown time zone: {id}"));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> ClockSignatures = new(StringComparer.Ordinal);

    /// <summary>True when both zones show the same time at every moment from 2024 to 2035 (Amsterdam and Berlin).</summary>
    public static bool SameClock(string a, string b) =>
        string.Equals(a, b, StringComparison.Ordinal) || ClockSignature(a) == ClockSignature(b);

    private static string ClockSignature(string id) => ClockSignatures.GetOrAdd(id, key => {
        // Always the built-in database: the time-zone map was built with it, so "same clock" must mean the same here.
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
