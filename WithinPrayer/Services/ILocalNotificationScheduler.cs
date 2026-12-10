using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public interface ILocalNotificationScheduler {
    Task ScheduleAsync(IEnumerable<PrayerDay> days, AppSettings settings, CancellationToken cancellationToken, bool requestPermissions = true);
    Task CancelAsync();
}
