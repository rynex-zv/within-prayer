using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public interface IWindowsAdhanAlarmService {
    void Schedule(DateTime when, AdhanNotificationPayload payload);
    void Clear();
}
