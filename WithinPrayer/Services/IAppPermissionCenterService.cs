using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public interface IAppPermissionCenterService {
    Task<IReadOnlyList<AppPermissionSnapshot>> GetSnapshotsAsync();
    Task<AlarmPermissionState> GetAlarmPermissionStateAsync();
    Task ResolveAsync(AppPermissionKind kind);
}
