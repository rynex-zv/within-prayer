using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Which prayer days get notifications/alarms scheduled. One rule for every scheduler (in-app reschedule, the
/// notification bootstrapper, Android boot reschedule), all reading months through the same
/// <see cref="PrayerTimesService"/> and shared engine as Today and Calendar.
/// </summary>
public static class NotificationScheduleWindow {
    public const int MaxDays = 45;
    /// <summary>When fewer days than this remain in the current month, the next month is added.</summary>
    public const int NextMonthThreshold = 30;

    public static List<PrayerDay> Select(DateOnly today, PrayerMonth current, PrayerMonth? next) =>
        current.Days.Concat(next?.Days ?? [])
            .Where(day => day.Date >= today)
            .GroupBy(day => day.Date)
            .Select(group => group.First())
            .OrderBy(day => day.Date)
            .Take(MaxDays)
            .ToList();

    public static bool NeedsNextMonth(DateOnly today, PrayerMonth current) =>
        current.Days.Count(day => day.Date >= today) < NextMonthThreshold;

    public static async Task<List<PrayerDay>> BuildAsync(
        PrayerTimesService prayerTimes, AppSettings settings, DateTime today, CancellationToken cancellationToken, PrayerMonth? current = null) {
        var date = DateOnly.FromDateTime(today);
        current ??= await prayerTimes.GetMonthAsync(settings, today.Year, today.Month, cancellationToken).ConfigureAwait(false);
        PrayerMonth? next = null;
        if (NeedsNextMonth(date, current)) {
            var nextMonth = today.AddMonths(1);
            next = await prayerTimes.GetMonthAsync(settings, nextMonth.Year, nextMonth.Month, cancellationToken).ConfigureAwait(false);
        }
        return Select(date, current, next);
    }
}
