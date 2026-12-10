using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public sealed class NullWindowsAdhanAlarmService : IWindowsAdhanAlarmService {
    public void Schedule(DateTime when, AdhanNotificationPayload payload) {
    }

    public void Clear() {
    }
}
