using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public interface IWindowsNotificationQueueService {
    void ReplaceSchedule(IReadOnlyList<PlannedNotification> notifications);
    void Clear();
}
