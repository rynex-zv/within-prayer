using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public interface IAdhanPlaybackService {
    void Initialize();
    Task<bool> PlayPreviewAsync(string? soundKey);
    Task<bool> PlayScheduledAsync(AdhanNotificationPayload payload);
    Task<bool> ScheduleTestAlarmAsync(string? soundKey, TimeSpan delay);
    Task<AlarmPresentationModel?> GetActiveAlarmPresentationModelAsync();
    Task<bool> SnoozeActiveAlarmAsync(int delayMinutes);
    Task StopAsync();
}
