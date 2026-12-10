using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

public interface IPrayerTimesClient {
    Task<PrayerMonth> GetMonthAsync(AppSettings settings, int year, int month, CancellationToken cancellationToken);
}
