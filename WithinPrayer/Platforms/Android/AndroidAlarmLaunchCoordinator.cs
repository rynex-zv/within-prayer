#if ANDROID
using Android.Util;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;

namespace WithinPrayer.Platforms.Android;

internal static class AndroidAlarmLaunchCoordinator {
    private const string LogTag = "WithinPrayer.Alarm";
    // A newer alarm always starts and replaces the old one; a run that never finishes can't block anything.
    private static readonly AlarmDispatchQueue Queue = new();

    public static void Enqueue(string? payloadText) {
        if (string.IsNullOrWhiteSpace(payloadText) ||
            !AdhanAlarmPayload.TryParse(payloadText, out _)) {
            return;
        }

        Queue.Enqueue(payloadText);
        Log.Info(LogTag, $"Coordinator.Enqueue atUtc={DateTime.UtcNow:O} payloadLength={payloadText.Length}");
    }

    public static bool TryGetPendingPayload(out AdhanAlarmPayload payload) {
        return AdhanAlarmPayload.TryParse(Queue.Pending, out payload);
    }

    public static void TryDispatchPending(string reason) {
        var start = Queue.TryStart();
        if (!start.Started) {
            Log.Info(LogTag, $"Coordinator.Dispatch skipped reason={reason} why={start.SkipReason}");
            return;
        }

        var payloadText = start.Payload!;
        var generation = start.Generation;
        if (start.Replaced != null) {
            Log.Info(LogTag, $"Coordinator.Dispatch replaces an unfinished run reason={reason}");
        }

        if (!AdhanAlarmPayload.TryParse(payloadText, out var payload)) {
            Queue.Complete(generation);
            return;
        }

        if (App.Services?.GetService(typeof(AdhanPlaybackService)) is not AdhanPlaybackService playbackService) {
            Log.Warn(LogTag, $"Coordinator.Dispatch services_unavailable reason={reason}");
            Queue.Complete(generation, keepPending: true);
            return;
        }

        Log.Info(LogTag, $"Coordinator.Dispatch start reason={reason} generation={generation} atUtc={DateTime.UtcNow:O}");
        _ = Task.Run(async () => {
            try {
                await playbackService.HandleAndroidAlarmLaunchAsync(payload, reason).ConfigureAwait(false);
                Log.Info(LogTag, $"Coordinator.Dispatch complete reason={reason} generation={generation} atUtc={DateTime.UtcNow:O}");
                Queue.Complete(generation);
            } catch (Exception exception) {
                Log.Error(LogTag, $"Coordinator.Dispatch failed reason={reason} error={exception}");
                Queue.Complete(generation, keepPending: true);
            }
        });
    }
}
#endif
