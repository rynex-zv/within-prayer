using System.Text.Json;
using Plugin.LocalNotification;
using Plugin.LocalNotification.EventArgs;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

/// <summary>
/// The "Prayed it" button on an "after each prayer" qada reminder: records one qada of that prayer (the same
/// <c>qada.pray</c> the tracker uses, so it shows in history and can be reverted there) and removes the reminder.
/// Subscribed when the app process starts (<see cref="MauiProgram"/>), so it also works when Android starts the
/// process only for the button, without opening the app.
/// </summary>
public static class QadaReminderActions {
    public const int PrayedActionId = 54012;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static void OnActionTapped(NotificationActionEventArgs e) {
        if (e?.ActionId != PrayedActionId || QadaService.ReminderPrayer(e.Request?.ReturningData) is not { } prayer) return;
        var notificationId = e.Request!.NotificationId;
        _ = Task.Run(() => RecordPrayedAsync(prayer, notificationId));
    }

    /// <summary>Records one qada of <paramref name="prayer"/>; false when the app's services are not available.</summary>
    public static async Task<bool> RecordPrayedAsync(string prayer, int? notificationId) {
        var services = IPlatformApplication.Current?.Services;
        var logger = services?.GetService(typeof(IAppLogger)) as IAppLogger;
        await Gate.WaitAsync().ConfigureAwait(false);
        try {
            if (services?.GetService(typeof(SettingsService)) is not SettingsService settings) return false;
            using var payload = JsonDocument.Parse($"{{\"counts\":{{\"{prayer}\":1}}}}");
            new QadaService(settings).Execute("qada.pray", payload.RootElement.Clone(), LocalizationManager.CurrentLanguage);
            logger?.LogEvent("QadaReminderPrayed", $"prayer={prayer};notifId={notificationId}");
            return true;
        } catch (Exception exception) {
            logger?.LogException(exception, "QadaReminderActions.RecordPrayedAsync");
            return false;
        } finally {
            Gate.Release();
            if (notificationId is { } id) {
                try { LocalNotificationCenter.Current.Cancel(id); } catch { }
            }
        }
    }
}
