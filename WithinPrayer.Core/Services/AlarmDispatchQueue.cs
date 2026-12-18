using System;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Decides when an arriving adhan alarm is handed to playback. A newer alarm is never skipped: it replaces
/// whatever is still running. Only the same alarm arriving again (the receiver, the activity and the app's
/// own resume all report it) waits for the run already handling it, and never longer than an alarm may last.
/// A late finish of a replaced run changes nothing.
/// </summary>
public sealed class AlarmDispatchQueue {
    /// <summary>The longest any alarm (sound, vibration, alarm screen) may run.</summary>
    public static readonly TimeSpan MaxAlarmDuration = TimeSpan.FromMinutes(4);

    private readonly object _sync = new();
    private readonly Func<DateTime> _utcNow;
    private string? _pending;
    private string? _running;
    private long _runningGeneration;
    private DateTime _runningSinceUtc;
    private long _generation;

    public AlarmDispatchQueue(Func<DateTime>? utcNow = null) {
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public string? Pending {
        get { lock (_sync) return _pending; }
    }

    public void Enqueue(string payload) {
        if (string.IsNullOrWhiteSpace(payload)) return;
        lock (_sync) _pending = payload;
    }

    /// <summary>Starts a run for the pending alarm, or says why there is nothing new to start.</summary>
    public AlarmDispatchStart TryStart() {
        lock (_sync) {
            if (string.IsNullOrWhiteSpace(_pending)) {
                return AlarmDispatchStart.Skip("no_pending");
            }

            var replaced = _running;
            if (replaced != null &&
                string.Equals(replaced, _pending, StringComparison.Ordinal) &&
                _utcNow() - _runningSinceUtc < MaxAlarmDuration) {
                return AlarmDispatchStart.Skip("same_alarm_running");
            }

            _generation++;
            _running = _pending;
            _runningGeneration = _generation;
            _runningSinceUtc = _utcNow();
            return AlarmDispatchStart.Start(_pending, _generation, replaced);
        }
    }

    /// <summary>Ends a run. keepPending leaves the alarm queued so the next trigger tries it again.</summary>
    public void Complete(long generation, bool keepPending = false) {
        lock (_sync) {
            if (generation != _runningGeneration || _running == null) {
                return;
            }

            var finished = _running;
            _running = null;
            if (!keepPending && string.Equals(_pending, finished, StringComparison.Ordinal)) {
                _pending = null;
            }
        }
    }
}

public readonly record struct AlarmDispatchStart(bool Started, string? Payload, long Generation, string? Replaced, string? SkipReason) {
    public static AlarmDispatchStart Skip(string reason) => new(false, null, 0, null, reason);
    public static AlarmDispatchStart Start(string payload, long generation, string? replaced) => new(true, payload, generation, replaced, null);
}
