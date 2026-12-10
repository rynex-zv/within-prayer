namespace WithinPrayer.Services;

public interface IIpLocationService {
    Task<GeoLocationResult?> GetCurrentLocationAsync(CancellationToken cancellationToken);
}
