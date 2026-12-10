using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
#if WINDOWS
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
#endif

namespace WithinPrayer.Services;

public sealed class WindowsNotificationQueueService : IWindowsNotificationQueueService {
    private readonly IAdhanPlaybackService _adhanPlaybackService;
    private readonly ISettingsRepository _settings;
    private readonly IAppLogger _logger;
    private readonly object _lock = new();
    private List<PlannedNotification> _queue = new();
    private CancellationTokenSource? _armCts;

    public WindowsNotificationQueueService(IAdhanPlaybackService adhanPlaybackService, ISettingsRepository settings, IAppLogger logger) {
        _adhanPlaybackService = adhanPlaybackService;
        _settings = settings;
        _logger = logger;
    }

    public void ReplaceSchedule(IReadOnlyList<PlannedNotification> notifications) {
        if (!OperatingSystem.IsWindows()) {
            return;
        }

        var normalized = NotificationScheduleSelector.Normalize(notifications, DateTime.Now).ToList();

        lock (_lock) {
            _queue = normalized;
            ArmNextLocked();
        }
    }

    public void Clear() {
        lock (_lock) {
            _queue.Clear();
            _armCts?.Cancel();
            _armCts?.Dispose();
            _armCts = null;
        }
    }

    private void ArmNextLocked() {
        _armCts?.Cancel();
        _armCts?.Dispose();
        _armCts = null;

        if (_queue.Count == 0) {
            return;
        }

        var next = _queue[0];
        var delay = next.NotifyTime - DateTime.Now;
        if (delay <= TimeSpan.Zero) {
            _ = Task.Run(ProcessDueAsync);
            return;
        }

        var cts = new CancellationTokenSource();
        _armCts = cts;
        var token = cts.Token;
        _ = Task.Run(async () => {
            try {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (token.IsCancellationRequested) {
                    return;
                }

                await ProcessDueAsync().ConfigureAwait(false);
            } catch (OperationCanceledException) {
            } catch (Exception ex) {
                _logger.LogException(ex, "WindowsNotificationQueueService.ArmNext");
            }
        }, token);
    }

    private async Task ProcessDueAsync() {
        while (true) {
            PlannedNotification? current;
            lock (_lock) {
                if (_queue.Count == 0) {
                    return;
                }

                if (_queue[0].NotifyTime > DateTime.Now.AddMilliseconds(200)) {
                    ArmNextLocked();
                    return;
                }

                current = _queue[0];
                _queue.RemoveAt(0);
                ArmNextLocked();
            }

            try {
                var playedAdhan = false;
                var playFallbackAudio = false;
                if (current.PlayAdhan && AdhanNotificationPayload.TryParse(current.ReturningData, out var payload)) {
                    var notifications = _settings.Load().Notifications;
                    if ((notifications.EnableAdhan || payload.IsTest) && notifications.AdhanVolume > 0 &&
                        !AdhanSoundLibrary.IsSilent(payload.SoundKey)) {
                        playedAdhan = await _adhanPlaybackService.PlayScheduledAsync(payload).ConfigureAwait(false);
                        playFallbackAudio = !playedAdhan;
                    }
                }

                _logger.LogEvent(
                    "WindowsQueueDue",
                    $"id={current.NotificationId};time={current.NotifyTime:O};playAdhan={current.PlayAdhan};played={playedAdhan}");

                ShowToast(current, playFallbackAudio);
            } catch (Exception ex) {
                _logger.LogException(ex, "WindowsNotificationQueueService.ProcessDue");
            }
        }
    }

    private void ShowToast(PlannedNotification notification, bool playFallbackAudio) {
#if WINDOWS
        if (string.IsNullOrWhiteSpace(notification.Title) || string.IsNullOrWhiteSpace(notification.Description)) {
            return;
        }

        var builder = new AppNotificationBuilder()
            .AddArgument("source", "prayer_schedule")
            .AddArgument("id", notification.NotificationId.ToString())
            .AddText(notification.Title)
            .AddText(notification.Description);

        var qadaReminder = QadaService.IsReminderData(notification.ReturningData);
        if (QadaService.ReminderPrayer(notification.ReturningData) is { } qadaPrayer) {
            // "Prayed it" records one qada of that prayer (handled in Platforms/Windows/App.xaml.cs).
            builder.AddButton(new AppNotificationButton(LocalizationManager.Translate("qadaReminderPrayedAction"))
                .AddArgument("source", "prayer_schedule")
                .AddArgument("action", "qadaPrayed")
                .AddArgument("prayer", qadaPrayer));
        }
        if (playFallbackAudio) {
            builder.SetAudioEvent(AppNotificationSoundEvent.Alarm);
        } else if (string.Equals(notification.ReturningData, LocalNotificationScheduler.OccasionSoundData, StringComparison.Ordinal)) {
            // An occasion notification set to "sound" (Windows has no vibration: "vibrate" stays silent).
            builder.SetAudioEvent(AppNotificationSoundEvent.Default);
        } else {
            builder.MuteAudio();
        }

        var appNotification = builder.BuildNotification();

        appNotification.Tag = $"prayer_{notification.NotificationId}_{notification.NotifyTime:yyyyMMddHHmmss}";
        AppNotificationManager.Default.Show(appNotification);
        if (qadaReminder) {
            PlayQadaKnock(_logger);
        }
#else
        _ = notification;
        _ = playFallbackAudio;
#endif
    }

#if WINDOWS
    /// <summary>Toasts of an unpackaged app can't use a custom sound file, so the toast stays muted and the app plays the knock.</summary>
    public static void PlayQadaKnock(IAppLogger logger) {
        try {
            var path = Path.Combine(AppContext.BaseDirectory, "NotifySounds", QadaService.ReminderSoundFile);
            if (!File.Exists(path)) {
                logger.LogEvent("QadaKnockMissing", path);
                return;
            }
            using var player = new System.Media.SoundPlayer(path);
            player.Play();
        } catch (Exception ex) {
            logger.LogException(ex, "WindowsNotificationQueueService.PlayQadaKnock");
        }
    }
#endif
}
