using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Keeps adhan alarms right while the user travels with the app closed. The location is checked
/// <see cref="CheckBeforePrayer"/> before every prayer (on the road times shift about a minute per hour, so the
/// check cannot be overtaken) and once just after it (so "the app was alive when this prayer began" is known).
/// When a move or a phone that was switched off made a prayer begin without its alarm, the app shows one silent
/// notice while that prayer's time lasts; it never sounds a late adhan.
/// </summary>
public static class TravelAlarmRules {
    public static readonly TimeSpan CheckBeforePrayer = TimeSpan.FromMinutes(45);
    public static readonly TimeSpan CheckAfterPrayer = TimeSpan.FromMinutes(1);

    private static readonly PrayerId[] Prayers = [PrayerId.Fajr, PrayerId.Dhuhr, PrayerId.Asr, PrayerId.Maghrib, PrayerId.Isha];

    /// <summary>A prayer's time: from its adhan until the next one (Fajr until sunrise).</summary>
    public sealed record PrayerWindow(PrayerId Prayer, DateTime StartUtc, DateTime EndUtc, DateTime StartLocal);

    /// <summary>The prayer windows around <paramref name="utcNow"/> (yesterday to tomorrow) in UTC, oldest first.</summary>
    public static IReadOnlyList<PrayerWindow> Windows(AppSettings settings, DateTime utcNow, Func<AppSettings, DateOnly, PrayerDay> buildDay) {
        var today = DateOnly.FromDateTime(LocationClock.Now(settings, utcNow));
        var days = new[] { today.AddDays(-1), today, today.AddDays(1), today.AddDays(2) }.Select(date => buildDay(settings, date)).ToList();
        var result = new List<PrayerWindow>();
        for (var index = 0; index < days.Count - 1; index++) {
            var day = days[index];
            DateTime Utc(DateTime local, PrayerDay owner) => LocationClock.ToUtc(local, owner.TimeZoneId);
            foreach (var prayer in Prayers) {
                var start = day.Timings.Get(prayer);
                var end = prayer switch {
                    PrayerId.Fajr => Utc(day.Timings.Sunrise, day),
                    PrayerId.Dhuhr => Utc(day.Timings.Asr, day),
                    PrayerId.Asr => Utc(day.Timings.Maghrib, day),
                    PrayerId.Maghrib => Utc(day.Timings.Isha, day),
                    _ => Utc(days[index + 1].Timings.Fajr, days[index + 1])
                };
                var startUtc = Utc(start, day);
                if (end > startUtc) result.Add(new PrayerWindow(prayer, startUtc, end, start));
            }
        }
        return result;
    }

    /// <summary>True when the user turned this prayer's bell off (or all adhan alerts).</summary>
    public static bool IsOff(AppSettings settings, PrayerId prayer) =>
        !settings.Notifications.EnableAdhan ||
        settings.Notifications.PrayerOverrides.FirstOrDefault(item => item.Prayer == prayer).IsOff();

    /// <summary>
    /// When to look again: <see cref="CheckBeforePrayer"/> before the next alerted prayer, or just after it when
    /// that moment is already close. Null when no prayer is alerted.
    /// </summary>
    public static DateTime? NextCheckUtc(AppSettings settings, DateTime utcNow, Func<AppSettings, DateOnly, PrayerDay> buildDay) {
        var next = Windows(settings, utcNow, buildDay).FirstOrDefault(window => window.StartUtc > utcNow && !IsOff(settings, window.Prayer));
        if (next is null) return null;
        var before = next.StartUtc - CheckBeforePrayer;
        return before > utcNow.AddMinutes(1) ? before : next.StartUtc + CheckAfterPrayer;
    }

    /// <summary>
    /// The prayer that began without its alarm and whose time still lasts, or null. Missed when the move cancelled
    /// an alarm that had not rung yet (the prayer was still ahead at the old place), or when the phone was off as it
    /// began (<paramref name="offSinceUtc"/>: the last moment the app is known to have run, given after a boot only).
    /// </summary>
    public static PrayerWindow? Missed(
        AppSettings current, AppSettings? previous, DateTime utcNow, DateTime? offSinceUtc,
        Func<AppSettings, DateOnly, PrayerDay> buildDay) {
        var window = Windows(current, utcNow, buildDay).LastOrDefault(item => item.StartUtc <= utcNow && utcNow < item.EndUtc);
        if (window is null || IsOff(current, window.Prayer)) return null;

        if (offSinceUtc is { } off && window.StartUtc > off) return window;
        if (previous is null) return null;
        // The same prayer at the old place: the one of that name closest in time.
        var old = Windows(previous, utcNow, buildDay)
            .Where(item => item.Prayer == window.Prayer)
            .OrderBy(item => Math.Abs((item.StartUtc - window.StartUtc).Ticks))
            .FirstOrDefault();
        return old is not null && old.StartUtc > utcNow ? window : null;
    }
}
