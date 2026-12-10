using System.Text.Json;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>The browser keeps one Core dispatcher in memory; reuse must never change any result.</summary>
public sealed class ResidentCoreTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    [Fact]
    public void Chained_calls_match_a_fresh_restore_and_report_unchanged_state() {
        var state = WebCoreExecutionEngine.Execute(null, "tasbih.increment", Json(new { })).State;
        var chained = WebCoreExecutionEngine.Execute(state, "tasbih.increment", Json(new { }));   // resident path
        // A different input forces a restore; compare against the same step done from scratch.
        var fresh = WebCoreExecutionEngine.Execute(state + " ", "tasbih.increment", Json(new { }));
        Assert.Equal(JsonSerializer.Serialize(fresh.Data), JsonSerializer.Serialize(chained.Data));
        Assert.Equal(fresh.State, chained.State);
        Assert.True(chained.StateChanged);

        var query = WebCoreExecutionEngine.Execute(chained.State, "tasbih.getSnapshot", Json(new { }));
        Assert.False(query.StateChanged);
        Assert.Equal(chained.State, query.State);
    }

    [Fact]
    public void Branching_from_an_older_state_does_not_see_later_changes() {
        var start = WebCoreExecutionEngine.Execute(null, "tasbih.getSnapshot", Json(new { })).State;
        var once = WebCoreExecutionEngine.Execute(start, "tasbih.increment", Json(new { })).State;
        WebCoreExecutionEngine.Execute(once, "tasbih.increment", Json(new { }));
        // Back to `start` (e.g. another tab's write): count must be 1 after one increment, not 3.
        var branch = WebCoreExecutionEngine.Execute(start, "tasbih.increment", Json(new { }));
        Assert.Equal(once, branch.State);
    }

    [Fact]
    public void A_failed_call_does_not_leave_a_reusable_partial_state() {
        var state = WebCoreExecutionEngine.Execute(null, "tasbih.getSnapshot", Json(new { })).State;
        Assert.ThrowsAny<Exception>(() => WebCoreExecutionEngine.Execute(state, "no.such.method", Json(new { })));
        var after = WebCoreExecutionEngine.Execute(state, "tasbih.getSnapshot", Json(new { }));
        Assert.Equal(state, after.State);
    }
}
