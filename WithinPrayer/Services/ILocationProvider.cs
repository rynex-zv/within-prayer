using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public interface ILocationProvider {
    Task<LocationSettings> GetLocationAsync(LocationSettings current, CancellationToken cancellationToken);
}
