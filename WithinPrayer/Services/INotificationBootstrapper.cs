namespace WithinPrayer.Services;

public interface INotificationBootstrapper {
    Task EnsureScheduledAsync(string reason, bool requestPermissions, bool force = false);
}
