using WithinPrayer.Core.Models;
using WithinPrayer.Models;

namespace WithinPrayer.Services;

public interface ITodayProjectionSource {
    string LocationTitle { get; }
    string HijriDate { get; }
    string GregorianDate { get; }
    PrayerId NextPrayerId { get; }
    DateTime NextPrayerTime { get; }
    string NextPrayerClock { get; }
    string NextPrayerBaseClock { get; }
    bool ShowNextPrayerBaseClock { get; }
    string NextPrayerDayId { get; }
    string Countdown { get; }
    string StatusMessage { get; }
    string ImsakTime { get; }
    string IftarTime { get; }
    bool IsImsakNext { get; }
    bool IsIftarNext { get; }
    string NextFastingCountdown { get; }
    ClockFormat CurrentClockFormat { get; }
    IEnumerable<PrayerTimeRow> TodayTimings { get; }
    Task RefreshAsync();
    void UpdateCountdown(DateTime now);
}

