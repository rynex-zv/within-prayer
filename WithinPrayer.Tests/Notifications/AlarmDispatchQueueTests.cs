using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Notifications;

public sealed class AlarmDispatchQueueTests {
    private DateTime _now = new(2026, 12, 18, 11, 38, 0, DateTimeKind.Utc);

    private AlarmDispatchQueue NewQueue() => new(() => _now);

    [Fact]
    public void NewAlarmStartsWhileAnOlderRunNeverFinished() {
        // 18 Dec: Dhuhr's run never finished and Asr was skipped. A newer alarm must always start.
        var queue = NewQueue();
        queue.Enqueue("dhuhr");
        var dhuhr = queue.TryStart();
        Assert.True(dhuhr.Started);

        _now = _now.AddMinutes(94);
        queue.Enqueue("asr");
        var asr = queue.TryStart();

        Assert.True(asr.Started);
        Assert.Equal("asr", asr.Payload);
        Assert.Equal("dhuhr", asr.Replaced);
    }

    [Fact]
    public void NewAlarmReplacesARunningOneEvenWithinFourMinutes() {
        var queue = NewQueue();
        queue.Enqueue("test-1");
        Assert.True(queue.TryStart().Started);

        _now = _now.AddSeconds(20);
        queue.Enqueue("test-2");
        var second = queue.TryStart();

        Assert.True(second.Started);
        Assert.Equal("test-2", second.Payload);
    }

    [Fact]
    public void SameAlarmReportedAgainDoesNotStartTwice() {
        var queue = NewQueue();
        queue.Enqueue("asr");
        Assert.True(queue.TryStart().Started);

        queue.Enqueue("asr");
        var again = queue.TryStart();

        Assert.False(again.Started);
        Assert.Equal("same_alarm_running", again.SkipReason);
    }

    [Fact]
    public void SameAlarmStuckLongerThanFourMinutesStartsAgain() {
        var queue = NewQueue();
        queue.Enqueue("asr");
        Assert.True(queue.TryStart().Started);

        _now = _now + AlarmDispatchQueue.MaxAlarmDuration;
        Assert.True(queue.TryStart().Started);
    }

    [Fact]
    public void LateFinishOfAReplacedRunChangesNothing() {
        var queue = NewQueue();
        queue.Enqueue("dhuhr");
        var dhuhr = queue.TryStart();
        queue.Enqueue("asr");
        var asr = queue.TryStart();

        queue.Complete(dhuhr.Generation);

        Assert.Equal("asr", queue.Pending);
        Assert.False(queue.TryStart().Started); // asr itself is still the running one
        queue.Complete(asr.Generation);
        Assert.Null(queue.Pending);
    }

    [Fact]
    public void FinishedAlarmIsNotStartedAgain() {
        var queue = NewQueue();
        queue.Enqueue("asr");
        var run = queue.TryStart();
        queue.Complete(run.Generation);

        var again = queue.TryStart();
        Assert.False(again.Started);
        Assert.Equal("no_pending", again.SkipReason);
    }

    [Fact]
    public void FailedRunKeepsTheAlarmForTheNextTry() {
        var queue = NewQueue();
        queue.Enqueue("asr");
        var run = queue.TryStart();
        queue.Complete(run.Generation, keepPending: true);

        Assert.True(queue.TryStart().Started);
    }

    [Fact]
    public void LongestAlarmIsFourMinutes() {
        Assert.Equal(TimeSpan.FromMinutes(4), AlarmDispatchQueue.MaxAlarmDuration);
    }
}
