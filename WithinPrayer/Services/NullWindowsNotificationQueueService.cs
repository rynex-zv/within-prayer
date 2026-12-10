using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public sealed class NullWindowsNotificationQueueService : IWindowsNotificationQueueService {
    public void ReplaceSchedule(IReadOnlyList<PlannedNotification> notifications) {
    }

    public void Clear() {
    }
}
