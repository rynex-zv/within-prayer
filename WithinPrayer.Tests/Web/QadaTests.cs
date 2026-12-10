using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>The Qada tracker is one Core domain shared by the browser and native hosts.</summary>
public sealed class QadaTests {
    private static readonly DateTime Now = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);

    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    private static QadaService NewService(out SettingsService repository, DateTime? now = null) {
        repository = new SettingsService(new InMemorySettingsStore());
        var clock = now ?? Now;
        return new QadaService(repository, () => clock);
    }

    private static JsonElement Run(QadaService service, string method, object payload) =>
        JsonSerializer.SerializeToElement(service.Execute(method, Json(payload), "en"));

    private static int Remaining(JsonElement snapshot, string prayer) =>
        snapshot.GetProperty("prayers").EnumerateArray().First(item => item.GetProperty("id").GetString() == prayer).GetProperty("remaining").GetInt32();

    private static JsonElement Prayer(JsonElement snapshot, string prayer) =>
        snapshot.GetProperty("prayers").EnumerateArray().First(item => item.GetProperty("id").GetString() == prayer);

    [Fact]
    public void Period_of_one_year_owes_every_day_and_subtracts_excused_days() {
        var service = NewService(out _);
        var plain = Run(service, "qada.preview", new { from = "2010-01-01", to = "2010-12-31" });
        Assert.Equal(365, plain.GetProperty("effectiveDays").GetInt32());
        Assert.Equal(365, plain.GetProperty("counts").GetProperty("fajr").GetInt32());
        Assert.False(plain.GetProperty("counts").TryGetProperty("witr", out _));

        var excused = Run(service, "qada.preview", new { from = "2010-01-01", to = "2010-12-31", excusedDaysPerMonth = 7 });
        Assert.Equal(281, excused.GetProperty("effectiveDays").GetInt32());
    }

    [Fact]
    public void Duration_has_no_dates_and_uses_the_chosen_calendar_length() {
        var service = NewService(out _);
        var gregorian = Run(service, "qada.preview", new { years = 1 });
        Assert.Equal(365, gregorian.GetProperty("days").GetInt32());
        Assert.False(gregorian.GetProperty("dated").GetBoolean());
        Assert.Equal("", gregorian.GetProperty("to").GetString());
        var hijri = Run(service, "qada.preview", new { years = 1, calendar = "hijri" });
        Assert.InRange(hijri.GetProperty("days").GetInt32(), 354, 355);
    }

    [Fact]
    public void Durations_never_overlap_so_another_year_or_month_simply_adds() {
        var service = NewService(out _);
        Run(service, "qada.addSegment", new { years = 1 });
        var second = Run(service, "qada.addSegment", new { years = 1 });
        Assert.Equal(730, Remaining(second, "fajr"));
        var month = Run(service, "qada.addSegment", new { months = 1 });
        Assert.Equal(730 + 30, Remaining(month, "fajr"));
        // A dated period does not conflict with durations either.
        var dated = Run(service, "qada.addSegment", new { from = "2025-12-02", to = "2026-12-01" });
        Assert.Equal(730 + 30 + 365, Remaining(dated, "fajr"));
        var segment = second.GetProperty("segments")[1];
        Assert.Equal(1, segment.GetProperty("years").GetInt32());
        Assert.False(segment.GetProperty("dated").GetBoolean());
    }

    [Fact]
    public void A_period_reaching_into_the_future_stops_at_yesterday() {
        var service = NewService(out _);
        var preview = Run(service, "qada.preview", new { from = "2026-11-01", to = "2026-12-31" });
        Assert.Equal("2026-12-01", preview.GetProperty("to").GetString());
        Assert.Equal(31, preview.GetProperty("days").GetInt32());
        Assert.Throws<InvalidOperationException>(() => service.Execute("qada.preview", Json(new { from = "2027-01-01", to = "2027-02-01" }), "en"));
    }

    [Fact]
    public void Estimate_rounds_up_per_prayer() {
        var service = NewService(out _);
        var preview = Run(service, "qada.preview", new {
            method = "estimate", from = "2020-01-01", to = "2020-04-09",
            missedPercent = new { fajr = 75, dhuhr = 0, maghrib = 33 }
        });
        Assert.Equal(100, preview.GetProperty("days").GetInt32());
        Assert.Equal(75, preview.GetProperty("counts").GetProperty("fajr").GetInt32());
        Assert.Equal(33, preview.GetProperty("counts").GetProperty("maghrib").GetInt32());
        Assert.False(preview.GetProperty("counts").TryGetProperty("dhuhr", out _));
    }

    [Fact]
    public void Overlap_asks_first_and_then_respects_each_choice() {
        var service = NewService(out _);
        Run(service, "qada.addSegment", new { from = "2010-01-01", to = "2010-12-31" });
        Assert.Throws<InvalidOperationException>(() => service.Execute("qada.addSegment", Json(new { from = "2010-07-01", to = "2011-06-30" }), "en"));

        var preview = Run(service, "qada.preview", new { from = "2010-07-01", to = "2011-06-30" });
        Assert.Equal(184, preview.GetProperty("overlaps")[0].GetProperty("days").GetInt32());
        Assert.Equal(181, preview.GetProperty("trimmedEffectiveDays").GetInt32());

        var trimmed = Run(service, "qada.addSegment", new { from = "2010-07-01", to = "2011-06-30", overlap = "trim" });
        Assert.Equal(365 + 181, Remaining(trimmed, "fajr"));

        var kept = Run(service, "qada.addSegment", new { from = "2010-01-01", to = "2010-01-10", overlap = "keep" });
        Assert.Equal(365 + 181 + 10, Remaining(kept, "fajr"));

        var replaced = Run(service, "qada.addSegment", new { from = "2009-01-01", to = "2012-12-31", overlap = "replace" });
        Assert.Single(replaced.GetProperty("segments").EnumerateArray());
        Assert.Equal(1461, Remaining(replaced, "fajr"));
    }

    [Fact]
    public void Editing_a_period_changes_owed_only() {
        var service = NewService(out _);
        var added = Run(service, "qada.addSegment", new { from = "2010-01-01", to = "2010-12-31" });
        var id = added.GetProperty("segments")[0].GetProperty("id").GetString();
        Run(service, "qada.pray", new { counts = new { fajr = 5 } });
        var edited = Run(service, "qada.updateSegment", new { id, from = "2010-07-01", to = "2010-12-31" });
        Assert.Equal(184, Prayer(edited, "fajr").GetProperty("owed").GetInt32());
        Assert.Equal(5, Prayer(edited, "fajr").GetProperty("prayed").GetInt32());

        var removed = Run(service, "qada.removeSegment", new { id });
        Assert.Equal(0, Prayer(removed, "fajr").GetProperty("owed").GetInt32());
        Assert.Equal(5, Prayer(removed, "fajr").GetProperty("extra").GetInt32());
    }

    [Fact]
    public void Taps_of_one_day_share_one_entry_and_undo_restores_the_ledger() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 10, isha = 10 } });
        var before = JsonSerializer.Serialize(repository.Load().Qada.Entries);

        var first = Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        var day = Run(service, "qada.prayFullDay", new { });
        Assert.Equal(2, repository.Load().Qada.Entries.Count);
        Assert.Equal(8, Remaining(day, "fajr"));
        Assert.Equal(6, day.GetProperty("totals").GetProperty("prayedToday").GetInt32());

        var action = day.GetProperty("lastAction");
        Run(service, "qada.undo", new { entryId = action.GetProperty("entryId").GetString(), counts = action.GetProperty("counts") });
        var undoFirst = first.GetProperty("lastAction");
        Run(service, "qada.undo", new { entryId = undoFirst.GetProperty("entryId").GetString(), counts = undoFirst.GetProperty("counts") });
        Assert.Equal(before, JsonSerializer.Serialize(repository.Load().Qada.Entries));
    }

    [Fact]
    public void Praying_past_the_estimate_is_extra_never_an_error() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { asr = 2 } });
        var snapshot = Run(service, "qada.pray", new { counts = new { asr = 5 } });
        Assert.Equal(0, Remaining(snapshot, "asr"));
        Assert.Equal(3, Prayer(snapshot, "asr").GetProperty("extra").GetInt32());
    }

    [Fact]
    public void Manual_lowering_margin_and_direct_edit_are_all_allowed_and_revertible() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { dhuhr = 100 } });
        var margin = Run(service, "qada.setMargin", new { percent = 10 });
        Assert.Equal(110, Remaining(margin, "dhuhr"));
        var lowered = Run(service, "qada.addManual", new { counts = new { dhuhr = -30 } });
        Assert.Equal(80, Remaining(lowered, "dhuhr"));
        var edited = Run(service, "qada.setOwed", new { prayer = "dhuhr", value = 50 });
        Assert.Equal(50, Remaining(edited, "dhuhr"));

        var editId = edited.GetProperty("lastAction").GetProperty("entryIds")[0].GetString();
        var reverted = Run(service, "qada.revert", new { id = editId });
        Assert.Equal(80, Remaining(reverted, "dhuhr"));
        Assert.Throws<InvalidOperationException>(() => service.Execute("qada.revert", Json(new { id = editId }), "en"));
        var row = reverted.GetProperty("recent").EnumerateArray().First(item => item.GetProperty("id").GetString() == editId);
        Assert.True(row.GetProperty("reverted").GetBoolean());
    }

    [Fact]
    public void Lowering_more_than_is_owed_stops_at_zero_and_later_additions_count() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 10 } });
        var lowered = Run(service, "qada.addManual", new { counts = new { fajr = -50 } });
        Assert.Equal(0, Prayer(lowered, "fajr").GetProperty("owed").GetInt32());
        var added = Run(service, "qada.addManual", new { counts = new { fajr = 5 } });
        Assert.Equal(5, Prayer(added, "fajr").GetProperty("owed").GetInt32());
        // Reverting an addition after the total was edited down cannot go negative either.
        var add = Run(service, "qada.addManual", new { counts = new { asr = 10 } }).GetProperty("lastAction").GetProperty("entryIds")[0].GetString();
        Run(service, "qada.setOwed", new { prayer = "asr", value = 0 });
        Run(service, "qada.revert", new { id = add });
        var later = Run(service, "qada.addManual", new { counts = new { asr = 3 } });
        Assert.Equal(3, Prayer(later, "asr").GetProperty("owed").GetInt32());
    }

    [Fact]
    public void Full_day_can_record_several_days_at_once() {
        var service = NewService(out _);
        var snapshot = Run(service, "qada.prayFullDay", new { times = 4 });
        Assert.Equal(4, Prayer(snapshot, "isha").GetProperty("prayed").GetInt32());
        Assert.Equal(20, snapshot.GetProperty("totals").GetProperty("prayedToday").GetInt32());
        Assert.Throws<InvalidOperationException>(() => service.Execute("qada.prayFullDay", Json(new { times = 0 }), "en"));
    }

    [Fact]
    public void Input_errors_are_short_messages_in_the_persons_language_and_save_nothing() {
        var service = NewService(out var repository);
        var before = JsonSerializer.Serialize(repository.Load().Qada);
        var english = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.addSegment", Json(new { years = 500 }), "en"));
        Assert.Equal(WebCatalog.Translate("en", "qadaErrorPeriodTooLong"), english.Message);
        var arabic = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.addSegment", Json(new { from = "2025-05-01", to = "2025-01-01" }), "ar"));
        Assert.Equal(WebCatalog.Translate("ar", "qadaErrorEndBeforeStart"), arabic.Message);
        var unknownChoice = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.setPreferences", Json(new { preset = "nope" }), "en"));
        Assert.Equal(WebCatalog.Translate("en", "qadaErrorInvalid"), unknownChoice.Message);
        var empty = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.addManual", Json(new { counts = new { } }), "en"));
        Assert.Equal(WebCatalog.Translate("en", "qadaErrorNothing"), empty.Message);
        Assert.Equal(before, JsonSerializer.Serialize(repository.Load().Qada));
    }

    [Fact]
    public void Import_records_both_sides() {
        var service = NewService(out _);
        var snapshot = Run(service, "qada.importBalance", new { owed = new { fajr = 500 }, prayed = new { fajr = 120 } });
        Assert.Equal(380, Remaining(snapshot, "fajr"));
        Assert.Equal(2, snapshot.GetProperty("lastAction").GetProperty("entryIds").GetArrayLength());
    }

    [Fact]
    public void Quiet_mode_withholds_owed_figures_from_the_projection() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 10 } });
        var quiet = Run(service, "qada.setPreferences", new { quietMode = true });
        Assert.Equal(JsonValueKind.Null, Prayer(quiet, "fajr").GetProperty("remaining").ValueKind);
        Assert.Equal(JsonValueKind.Null, quiet.GetProperty("totals").GetProperty("remainingDays").ValueKind);
        Assert.Equal(0, Prayer(quiet, "fajr").GetProperty("prayed").GetInt32());
    }

    [Fact]
    public void Presets_only_suggest_and_witr_can_be_changed_independently() {
        var service = NewService(out _);
        var hanafi = Run(service, "qada.setPreferences", new { preset = "hanafi" });
        Assert.True(hanafi.GetProperty("preferences").GetProperty("includeWitr").GetBoolean());
        Assert.Equal(6, hanafi.GetProperty("prayers").GetArrayLength());
        var custom = Run(service, "qada.setPreferences", new { includeWitr = false });
        Assert.Equal("custom", custom.GetProperty("preferences").GetProperty("preset").GetString());
        Assert.Equal(5, custom.GetProperty("prayers").GetArrayLength());
    }

    [Fact]
    public void Ledger_survives_a_settings_round_trip() {
        var service = NewService(out var repository);
        Run(service, "qada.addSegment", new { method = "estimate", years = 2, missedPercent = new { fajr = 100, asr = 50 }, note = "University" });
        Run(service, "qada.pray", new { counts = new { fajr = 3 } });
        var reloaded = new QadaService(repository, () => Now);
        var snapshot = Run(reloaded, "qada.getSnapshot", new { });
        Assert.Equal("University", snapshot.GetProperty("segments")[0].GetProperty("note").GetString());
        Assert.Equal(3, Prayer(snapshot, "fajr").GetProperty("prayed").GetInt32());
    }

    [Fact]
    public void Browser_and_native_paths_produce_identical_snapshots() {
        (string Method, object Payload)[] script = [
            ("qada.addSegment", new { from = "2015-01-01", to = "2015-03-31" }),
            ("qada.addManual", new { counts = new { maghrib = 4 } }),
            ("qada.setPreferences", new { showAsDays = false }),
            ("qada.getSnapshot", new { })
        ];
        string? state = null;
        var browser = new List<JsonElement>();
        foreach (var (method, payload) in script) {
            var result = WebCoreExecutionEngine.Execute(state, method, Json(payload));
            state = result.State;
            browser.Add(JsonSerializer.SerializeToElement(result.Data));
        }
        var service = NewService(out _, DateTime.UtcNow);
        var native = script.Select(step => Run(service, step.Method, step.Payload)).ToList();
        // Timestamps differ between the two runs; totals and periods must not.
        for (var i = 0; i < script.Length; i++) {
            Assert.Equal(browser[i].GetProperty("prayers").GetRawText(), native[i].GetProperty("prayers").GetRawText());
            Assert.Equal(browser[i].GetProperty("totals").GetRawText(), native[i].GetProperty("totals").GetRawText());
        }
    }

    private static Dictionary<string, int> PlanCounts(JsonElement snapshot) =>
        snapshot.GetProperty("todayPlan").GetProperty("counts").EnumerateObject().ToDictionary(item => item.Name, item => item.Value.GetInt32());

    [Fact]
    public void Plan_each_fard_suggests_one_for_every_prayer_with_something_left() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 10, isha = 3 } });
        var snapshot = Run(service, "qada.setPlan", new { mode = "eachFard" });
        Assert.Equal(new Dictionary<string, int> { ["fajr"] = 1, ["isha"] = 1 }, PlanCounts(snapshot));
        Assert.Equal(2, snapshot.GetProperty("todayPlan").GetProperty("total").GetInt32());
    }

    [Fact]
    public void Plan_daily_spreads_balanced_or_largest_first() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 300, dhuhr = 100 } });
        var balanced = Run(service, "qada.setPlan", new { mode = "daily", dailyCount = 8, distribution = "balanced" });
        Assert.Equal(new Dictionary<string, int> { ["fajr"] = 6, ["dhuhr"] = 2 }, PlanCounts(balanced));
        var largest = Run(service, "qada.setPlan", new { distribution = "largest" });
        Assert.Equal(new Dictionary<string, int> { ["fajr"] = 8 }, PlanCounts(largest));
        // Never more than what is left.
        var service2 = NewService(out _);
        Run(service2, "qada.addManual", new { counts = new { asr = 3 } });
        Assert.Equal(new Dictionary<string, int> { ["asr"] = 3 }, PlanCounts(Run(service2, "qada.setPlan", new { mode = "daily", dailyCount = 50 })));
    }

    [Fact]
    public void Plan_suggestion_stays_the_same_while_praying_today() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 30 } });
        Run(service, "qada.setPlan", new { mode = "finishBy", finishBy = "2026-12-11" });
        var before = Run(service, "qada.getSnapshot", new { });
        Assert.Equal(10, before.GetProperty("todayPlan").GetProperty("daysLeft").GetInt32());
        Assert.Equal(3, PlanCounts(before)["fajr"]);
        Run(service, "qada.pray", new { counts = new { fajr = 2 } });
        var during = Run(service, "qada.getSnapshot", new { });
        Assert.Equal(3, PlanCounts(during)["fajr"]);
        Assert.Equal(2, during.GetProperty("todayPlan").GetProperty("done").GetInt32());
        Assert.False(during.GetProperty("todayPlan").GetProperty("complete").GetBoolean());
        Run(service, "qada.pray", new { counts = new { fajr = 5 } });
        var after = Run(service, "qada.getSnapshot", new { });
        Assert.Equal(3, after.GetProperty("todayPlan").GetProperty("done").GetInt32());
        Assert.True(after.GetProperty("todayPlan").GetProperty("complete").GetBoolean());
    }

    [Fact]
    public void Plan_rest_days_have_no_suggestion_and_are_not_counted() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 30 } });
        // 2026-12-02 is a Wednesday (3).
        var rest = Run(service, "qada.setPlan", new { mode = "daily", dailyCount = 5, restDays = new[] { 3 } });
        Assert.True(rest.GetProperty("todayPlan").GetProperty("rest").GetBoolean());
        Assert.Equal(0, rest.GetProperty("todayPlan").GetProperty("total").GetInt32());
        // Finish by Fri 11 Dec resting on Saturdays and Sundays: Wed..Fri 11 = 10 days minus 2 weekend days.
        var finish = Run(service, "qada.setPlan", new { mode = "finishBy", finishBy = "2026-12-11", restDays = new[] { 0, 6 } });
        Assert.Equal(8, finish.GetProperty("todayPlan").GetProperty("daysLeft").GetInt32());
        Assert.Equal(4, PlanCounts(finish)["fajr"]);
    }

    [Fact]
    public void Plan_says_when_finished_and_when_the_date_has_passed() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 1 } });
        Run(service, "qada.setPlan", new { mode = "finishBy", finishBy = "2026-12-05" });
        Assert.False(Run(service, "qada.getSnapshot", new { }).GetProperty("todayPlan").GetProperty("finished").GetBoolean());
        var later = new QadaService(repository, () => Now.AddDays(10));
        var expired = Run(later, "qada.getSnapshot", new { }).GetProperty("todayPlan");
        Assert.True(expired.GetProperty("expired").GetBoolean());
        Assert.Equal(0, expired.GetProperty("total").GetInt32());
        Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        // Today's suggestion stays (it started the day with 1 left); tomorrow the plan reports it is finished.
        var tomorrow = new QadaService(repository, () => Now.AddDays(1));
        Assert.True(Run(tomorrow, "qada.getSnapshot", new { }).GetProperty("todayPlan").GetProperty("finished").GetBoolean());
    }

    [Fact]
    public void Plan_rejects_bad_values_in_the_persons_language_and_keeps_the_old_plan() {
        var service = NewService(out var repository);
        Run(service, "qada.setPlan", new { mode = "daily", dailyCount = 5 });
        var before = JsonSerializer.Serialize(repository.Load().Qada.Plan);
        void Fails(object payload, string key) {
            var error = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.setPlan", Json(payload), "ar"));
            Assert.Equal(WebCatalog.Translate("ar", key), error.Message);
        }
        Fails(new { dailyCount = 0 }, "qadaErrorPlanDaily");
        Fails(new { dailyCount = 5000 }, "qadaErrorPlanDaily");
        Fails(new { mode = "finishBy", finishBy = "2026-12-01" }, "qadaErrorPlanDate");
        Fails(new { mode = "finishBy" }, "qadaErrorPlanDate");
        Fails(new { restDays = new[] { 0, 1, 2, 3, 4, 5, 6 } }, "qadaErrorPlanRest");
        Fails(new { restDays = new[] { 9 } }, "qadaErrorInvalid");
        Fails(new { mode = "always" }, "qadaErrorInvalid");
        Assert.Equal(before, JsonSerializer.Serialize(repository.Load().Qada.Plan));
    }

    [Fact]
    public void State_saved_before_the_plan_existed_still_loads_in_the_browser_engine() {
        var settings = new AppSettings { Qada = new QadaSettings { Entries = [new QadaEntry { Id = "e-1", Kind = "owed", Source = "manual", Counts = new() { ["fajr"] = 4 }, Day = "2026-12-01" }], NextId = 2 } };
        var state = new WebExecutionState(WebState.Default(), new AppRevision(0, new Dictionary<string, long>(), 0), settings, 99);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(state))!;
        Assert.True(node["Settings"]!["Qada"]!.AsObject().Remove("Plan"));
        var result = WebCoreExecutionEngine.Execute(node.ToJsonString(), "qada.getSnapshot", Json(new { }));
        var snapshot = JsonSerializer.SerializeToElement(result.Data);
        Assert.Equal("none", snapshot.GetProperty("plan").GetProperty("mode").GetString());
        Assert.Equal(4, Remaining(snapshot, "fajr"));
        var saved = WebCoreExecutionEngine.Execute(result.State, "qada.setPlan", Json(new { mode = "eachFard" }));
        var after = JsonSerializer.SerializeToElement(saved.Data);
        Assert.Equal(1, after.GetProperty("todayPlan").GetProperty("counts").GetProperty("fajr").GetInt32());
    }

    [Fact]
    public void Forecast_waits_for_two_weeks_then_gives_a_range_and_never_shows_in_quiet_mode() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 1000 } });
        QadaService At(int daysAgo) => new(repository, () => Now.AddDays(-daysAgo));
        // 13 days of 5 a day: not enough history yet.
        for (var ago = 12; ago >= 0; ago--) Run(At(ago), "qada.pray", new { counts = new { fajr = 5 } });
        Assert.Equal(JsonValueKind.Null, Run(service, "qada.getSnapshot", new { }).GetProperty("forecast").ValueKind);
        // From day 14 on: remaining 1000 - 70 = 930 at 5 a day = 186 days.
        Run(At(13), "qada.pray", new { counts = new { fajr = 5 } });
        var forecast = Run(service, "qada.getSnapshot", new { }).GetProperty("forecast");
        Assert.Equal(Now.AddDays(186).ToString("yyyy-MM-dd"), forecast.GetProperty("from").GetString());
        Assert.Equal(Now.AddDays(186).ToString("yyyy-MM-dd"), forecast.GetProperty("to").GetString());
        Assert.Equal(5.0, forecast.GetProperty("pacePerDay").GetDouble());
        Run(service, "qada.setPreferences", new { quietMode = true });
        Assert.Equal(JsonValueKind.Null, Run(service, "qada.getSnapshot", new { }).GetProperty("forecast").ValueKind);
    }

    [Fact]
    public void Forecast_is_a_range_when_the_recent_pace_changed_and_hidden_when_nothing_was_prayed_lately() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 2000 } });
        QadaService At(int daysAgo) => new(repository, () => Now.AddDays(-daysAgo));
        // 10 a day from 29 to 14 days ago, then 2 a day for the last 14 days.
        for (var ago = 29; ago >= 14; ago--) Run(At(ago), "qada.pray", new { counts = new { fajr = 10 } });
        for (var ago = 13; ago >= 0; ago--) Run(At(ago), "qada.pray", new { counts = new { fajr = 2 } });
        var forecast = Run(service, "qada.getSnapshot", new { }).GetProperty("forecast");
        // Remaining 2000 - 160 - 28 = 1812; 14-day pace 2 -> 906 days; 30-day pace 188/30 -> 290 days.
        Assert.Equal(Now.AddDays(290).ToString("yyyy-MM-dd"), forecast.GetProperty("from").GetString());
        Assert.Equal(Now.AddDays(906).ToString("yyyy-MM-dd"), forecast.GetProperty("to").GetString());
        // Nothing prayed in the last 30 days: no forecast, rather than "never".
        var later = new QadaService(repository, () => Now.AddDays(40));
        Assert.Equal(JsonValueKind.Null, Run(later, "qada.getSnapshot", new { }).GetProperty("forecast").ValueKind);
    }

    [Fact]
    public void Activity_counts_each_day_net_of_undo_for_the_last_53_weeks() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 100 } });
        new QadaService(repository, () => Now.AddDays(-3)).Execute("qada.pray", Json(new { counts = new { fajr = 4 } }), "en");
        new QadaService(repository, () => Now.AddDays(-400)).Execute("qada.pray", Json(new { counts = new { fajr = 9 } }), "en");
        var tap = Run(service, "qada.pray", new { counts = new { fajr = 3 } });
        Run(service, "qada.undo", new { entryId = tap.GetProperty("lastAction").GetProperty("entryId").GetString(), counts = new { fajr = 1 } });
        var activity = Run(service, "qada.getSnapshot", new { }).GetProperty("activity");
        var counts = activity.GetProperty("counts").EnumerateArray().Select(item => item.GetInt32()).ToArray();
        Assert.Equal(QadaService.ActivityPageDays, counts.Length);
        Assert.Equal(Now.AddDays(1 - QadaService.ActivityPageDays).ToString("yyyy-MM-dd"), activity.GetProperty("from").GetString());
        Assert.Equal(2, counts[^1]);
        Assert.Equal(4, counts[^4]);
        Assert.Equal(6, counts.Sum());
    }

    private static (QadaService Service, SettingsService Repository) Filled() {
        var service = NewService(out var repository);
        Run(service, "qada.addSegment", new { method = "full", calendar = "gregorian", from = "2020-01-01", to = "2020-12-31", note = "<b>年</b> \"quoted\"" });
        Run(service, "qada.addSegment", new { method = "estimate", calendar = "hijri", years = 2, missedPercent = new { fajr = 50, isha = 20 } });
        var manual = Run(service, "qada.addManual", new { counts = new { asr = 7 }, note = "note" });
        Run(service, "qada.revert", new { id = manual.GetProperty("lastAction").GetProperty("entryIds")[0].GetString() });
        Run(service, "qada.pray", new { counts = new { fajr = 3, dhuhr = 1 } });
        Run(service, "qada.setPreferences", new { preset = "hanafi", showAsDays = false });
        Run(service, "qada.setPlan", new { mode = "daily", dailyCount = 7, distribution = "largest", restDays = new[] { 5 } });
        Run(service, "qada.setReminders", new { enabled = true, items = new object[] { new { anchor = "isha", minutes = 30 }, new { anchor = "time", time = "06:45" } } });
        return (service, repository);
    }

    private static string ExportJson(QadaService service) =>
        JsonSerializer.SerializeToElement(service.Execute("qada.export", Json(new { }), "en")).GetProperty("json").GetString()!;

    [Fact]
    public void Backup_round_trip_restores_everything_exactly() {
        var (source, sourceRepository) = Filled();
        var json = ExportJson(source);
        var expected = Run(source, "qada.getSnapshot", new { });
        var target = NewService(out var targetRepository);
        Run(target, "qada.addManual", new { counts = new { maghrib = 99 } });
        var restored = Run(target, "qada.importBackup", new { json });
        foreach (var part in new[] { "prayers", "totals", "segments", "preferences", "plan", "todayPlan", "recent" }) {
            Assert.Equal(expected.GetProperty(part).GetRawText(), restored.GetProperty(part).GetRawText());
        }
        // Replaced, not merged: the 99 Maghrib from before are gone; and ids keep counting up after restore.
        Assert.Equal(JsonSerializer.Serialize(sourceRepository.Load().Qada), JsonSerializer.Serialize(targetRepository.Load().Qada));
        var next = Run(target, "qada.addManual", new { counts = new { isha = 1 } });
        Assert.DoesNotContain(next.GetProperty("lastAction").GetProperty("entryIds")[0].GetString(), sourceRepository.Load().Qada.Entries.Select(entry => entry.Id));
    }

    [Fact]
    public void Backup_preview_describes_both_sides_and_changes_nothing() {
        var (source, _) = Filled();
        var json = ExportJson(source);
        var target = NewService(out var repository);
        Run(target, "qada.addManual", new { counts = new { maghrib = 4 } });
        var before = JsonSerializer.Serialize(repository.Load().Qada);
        var preview = JsonSerializer.SerializeToElement(target.Execute("qada.previewBackup", Json(new { json }), "en"));
        Assert.Equal(4, preview.GetProperty("current").GetProperty("owed").GetInt64());
        Assert.Equal(Run(source, "qada.getHistory", new { offset = 0, limit = 1 }).GetProperty("total").GetInt32(), preview.GetProperty("backup").GetProperty("entries").GetInt32());
        Assert.Equal(4, preview.GetProperty("backup").GetProperty("prayed").GetInt64());
        Assert.False(string.IsNullOrEmpty(preview.GetProperty("backup").GetProperty("exportedAt").GetString()));
        Assert.Equal(before, JsonSerializer.Serialize(repository.Load().Qada));
    }

    [Fact]
    public void Damaged_or_foreign_backups_are_rejected_in_the_persons_language_and_nothing_changes() {
        var (source, _) = Filled();
        var good = ExportJson(source);
        var target = NewService(out var repository);
        Run(target, "qada.addManual", new { counts = new { maghrib = 4 } });
        var before = JsonSerializer.Serialize(repository.Load().Qada);
        var node = System.Text.Json.Nodes.JsonNode.Parse(good)!;
        string With(Action<System.Text.Json.Nodes.JsonNode> change) { var copy = node.DeepClone(); change(copy); return copy.ToJsonString(); }
        var bad = new[] {
            "", "not json", "{}", "[]", good[..(good.Length / 2)],
            With(n => n["format"] = "prayadfree.home-layout"),
            With(n => n["version"] = 99),
            With(n => n["entries"]![0]!["counts"]!["fajr2"] = 1),
            With(n => n["entries"]![0]!["counts"]!["fajr"] = 2_000_000_000),
            With(n => n["entries"]![0]!["kind"] = "stolen"),
            With(n => n["entries"]![1]!["id"] = n["entries"]![0]!["id"]!.GetValue<string>()),
            With(n => { foreach (var entry in n["entries"]!.AsArray()) if (entry!["revertsId"] is not null) entry["revertsId"] = "e-9999"; }),
            With(n => n["segments"]![0]!["from"] = "2020-13-45"),
            With(n => n["plan"]!["restDays"] = new System.Text.Json.Nodes.JsonArray(0, 1, 2, 3, 4, 5, 6)),
            With(n => n["preferences"]!["quietMode"] = "yes"),
            With(n => n["entries"]![0]!["note"] = new string('x', 5000)),
        };
        foreach (var json in bad) {
            foreach (var method in new[] { "qada.previewBackup", "qada.importBackup" }) {
                var error = Assert.Throws<InvalidOperationException>(() => target.Execute(method, Json(new { json }), "ar"));
                Assert.Equal(WebCatalog.Translate("ar", "qadaErrorBackup"), error.Message);
            }
        }
        Assert.Equal(before, JsonSerializer.Serialize(repository.Load().Qada));
    }
    [Fact]
    public void Week_total_subtracts_undone_and_reverted_prayers() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 300 } });
        var burst = Run(service, "qada.pray", new { counts = new { fajr = 242, isha = 90 } });
        Run(service, "qada.undo", JsonSerializer.Deserialize<object>(burst.GetProperty("lastAction").GetRawText())!);
        var reverted = Run(service, "qada.pray", new { counts = new { dhuhr = 60 } });
        var id = reverted.GetProperty("recent")[0].GetProperty("id").GetString();
        Run(service, "qada.revert", new { id });
        var snapshot = Run(service, "qada.pray", new { counts = new { fajr = 8 } });
        Assert.Equal(8, snapshot.GetProperty("totals").GetProperty("prayedToday").GetInt32());
        Assert.Equal(8, snapshot.GetProperty("totals").GetProperty("prayedThisWeek").GetInt32());
    }

    // ---------- Reminders ----------

    private static PrayerDay Day(DateOnly date) => new() {
        Date = date, TimeZoneId = "UTC",
        Timings = new PrayerTimings {
            Fajr = date.ToDateTime(new TimeOnly(5, 0)), Sunrise = date.ToDateTime(new TimeOnly(6, 30)), Dhuhr = date.ToDateTime(new TimeOnly(12, 0)),
            Asr = date.ToDateTime(new TimeOnly(15, 0)), Maghrib = date.ToDateTime(new TimeOnly(17, 30)), Isha = date.ToDateTime(new TimeOnly(19, 0)),
            Imsak = date.ToDateTime(new TimeOnly(4, 50))
        }
    };

    private static readonly DateOnly Today = new(2026, 12, 2); // a Wednesday

    [Fact]
    public void Reminders_are_validated_and_bad_input_keeps_the_old_ones() {
        var service = NewService(out _);
        var saved = Run(service, "qada.setReminders", new { enabled = true, items = new object[] { new { anchor = "time", time = "20:00" }, new { anchor = "maghrib", minutes = 15 } } });
        var reminders = saved.GetProperty("reminders");
        Assert.True(reminders.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, reminders.GetProperty("items").GetArrayLength());
        Assert.Equal("maghrib", reminders.GetProperty("items")[1].GetProperty("anchor").GetString());

        object[][] bad = [
            [new { anchor = "time", time = "25:00" }],
            [new { anchor = "time", time = "8pm" }],
            [new { anchor = "sunrise", minutes = 5 }],
            [new { anchor = "isha", minutes = 241 }],
            [new { anchor = "isha", minutes = -1 }],
            [new { anchor = "isha", minutes = 1 }, new { anchor = "isha", minutes = 2 }, new { anchor = "isha", minutes = 3 }, new { anchor = "isha", minutes = 4 }]
        ];
        foreach (var items in bad) {
            var error = Assert.Throws<InvalidOperationException>(() => service.Execute("qada.setReminders", Json(new { items }), "ar"));
            Assert.Equal(WebCatalog.Translate("ar", "qadaErrorReminder"), error.Message);
        }
        Assert.Equal(2, Run(service, "qada.getSnapshot", new { }).GetProperty("reminders").GetProperty("items").GetArrayLength());
        // Turning them off keeps the list for next time.
        var off = Run(service, "qada.setReminders", new { enabled = false });
        Assert.False(off.GetProperty("reminders").GetProperty("enabled").GetBoolean());
        Assert.Equal(2, off.GetProperty("reminders").GetProperty("items").GetArrayLength());
    }

    [Fact]
    public void Reminder_alerts_follow_prayer_times_and_never_mention_counts() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 123 } });
        Assert.Empty(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "en")); // off by default
        Run(service, "qada.setReminders", new { enabled = true, items = new object[] { new { anchor = "time", time = "20:00" }, new { anchor = "maghrib", minutes = 15 } } });
        var alerts = QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "en");
        Assert.Equal([Today.ToDateTime(new TimeOnly(17, 45)), Today.ToDateTime(new TimeOnly(20, 0))], alerts.Select(alert => alert.Time)); // in time order
        Assert.All(alerts, alert => {
            Assert.Equal(WebCatalog.Translate("en", "qadaReminderBody"), alert.Body);
            Assert.DoesNotMatch("[0-9]", alert.Title + alert.Body);
        });
        Assert.Empty(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(-1)), Today, "en")); // never the past
        // Everything made up: nothing to remind about.
        Run(service, "qada.pray", new { counts = new { fajr = 123 } });
        Assert.Empty(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(1)), Today, "en"));
    }

    [Fact]
    public void Reminders_skip_rest_days_and_today_once_the_plan_is_done() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 100 } });
        Run(service, "qada.setReminders", new { enabled = true, items = new object[] { new { anchor = "isha", minutes = 0 } } });
        Run(service, "qada.setPlan", new { mode = "daily", dailyCount = 2, restDays = new[] { 4 } }); // Thursdays off
        var today = QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "en");
        Assert.Equal(WebCatalog.Translate("en", "qadaReminderBodyPlan"), Assert.Single(today).Body);
        Assert.Empty(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(1)), Today, "en")); // Thursday
        Assert.Single(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(2)), Today, "en"));

        var settings = repository.Load();
        var keyBefore = QadaService.ReminderScheduleKey(settings, Now);
        Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        // One tap that doesn't finish the plan doesn't touch the notification schedule.
        Assert.Equal(keyBefore, QadaService.ReminderScheduleKey(repository.Load(), Now));
        Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        Assert.Empty(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "en"));
        Assert.NotEqual(keyBefore, QadaService.ReminderScheduleKey(repository.Load(), Now));
        Assert.Single(QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(2)), Today, "en"));
        Assert.Equal("off", QadaService.ReminderScheduleKey(new AppSettings(), Now));
    }

    [Fact]
    public void Each_prayer_reminders_follow_each_prayer_with_its_own_qada() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 10, dhuhr = 10, asr = 10, maghrib = 10, isha = 10 } });
        Run(service, "qada.setReminders", new { enabled = true, items = Array.Empty<object>(), eachPrayer = true, eachPrayerMinutes = 20 });
        var alerts = QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "ar");
        Assert.Equal(QadaService.ReminderPrayers, alerts.Select(alert => alert.Prayer));
        Assert.Equal(Today.ToDateTime(new TimeOnly(5, 20)), alerts[0].Time);
        Assert.Equal(Today.ToDateTime(new TimeOnly(19, 20)), alerts[^1].Time);
        Assert.Equal("قضاء الفجر", alerts[0].Title);
        Assert.Contains("الفجر", alerts[0].Body);
        Assert.All(alerts, alert => Assert.DoesNotMatch("[0-9]", alert.Title + alert.Body));
        Assert.Equal("qada.reminder:fajr", QadaService.ReminderData(alerts[0].Prayer));
        Assert.Equal("fajr", QadaService.ReminderPrayer("qada.reminder:fajr"));
        Assert.Null(QadaService.ReminderPrayer("qada.reminder"));
        Assert.Null(QadaService.ReminderPrayer("qada.reminder:witr"));
        Assert.True(QadaService.IsReminderData("qada.reminder"));

        // A prayer with nothing left to make up gets no reminder.
        Run(service, "qada.pray", new { counts = new { asr = 10 } });
        Assert.DoesNotContain("asr", QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(1)), Today, "en").Select(alert => alert.Prayer));

        // With "one with each fard", today's reminder for a prayer goes once that prayer's qada is done, and the schedule key moves.
        Run(service, "qada.setPlan", new { mode = "eachFard" });
        var key = QadaService.ReminderScheduleKey(repository.Load(), Now);
        Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        Assert.NotEqual(key, QadaService.ReminderScheduleKey(repository.Load(), Now));
        var today = QadaService.ReminderAlerts(repository.Load().Qada, Day(Today), Today, "en").Select(alert => alert.Prayer!).ToArray();
        Assert.Equal(["dhuhr", "maghrib", "isha"], today);
        Assert.Contains("fajr", QadaService.ReminderAlerts(repository.Load().Qada, Day(Today.AddDays(1)), Today, "en").Select(alert => alert.Prayer));

        // Bad minutes keep the old value.
        Assert.Throws<InvalidOperationException>(() => service.Execute("qada.setReminders", Json(new { eachPrayerMinutes = 241 }), "en"));
        Assert.Equal(20, repository.Load().Qada.Reminders.EachPrayerMinutes);
        Run(service, "qada.setReminders", new { eachPrayer = false });
        Assert.Equal("off", QadaService.ReminderScheduleKey(repository.Load(), Now));
    }

    [Fact]
    public void Milestones_mark_the_first_day_every_thirty_days_and_each_year() {
        var service = NewService(out _);
        Run(service, "qada.addManual", new { counts = new { fajr = 900, dhuhr = 900, asr = 900, maghrib = 900, isha = 900 } });
        Assert.Equal(JsonValueKind.Null, Run(service, "qada.getSnapshot", new { }).GetProperty("milestone").ValueKind);
        // Four of five prayers is not yet a day.
        Run(service, "qada.pray", new { counts = new { fajr = 1, dhuhr = 1, asr = 1, maghrib = 1 } });
        Assert.Equal(JsonValueKind.Null, Run(service, "qada.getSnapshot", new { }).GetProperty("milestone").ValueKind);
        var first = Run(service, "qada.pray", new { counts = new { isha = 1 } }).GetProperty("milestone");
        Assert.Equal(1, first.GetProperty("days").GetInt32());
        Assert.True(first.GetProperty("recent").GetBoolean());
        Run(service, "qada.prayFullDay", new { times = 30 });
        Assert.Equal(30, Run(service, "qada.getSnapshot", new { }).GetProperty("milestone").GetProperty("days").GetInt32());
        var year = Run(service, "qada.prayFullDay", new { times = 340 }).GetProperty("milestone");
        Assert.Equal(365, year.GetProperty("days").GetInt32());
        Assert.Equal(1, year.GetProperty("years").GetInt32());
    }

    [Fact]
    public void Os_widget_shows_todays_plan_and_offers_the_next_prayer_but_never_owed_in_quiet_mode() {
        var service = NewService(out var repository);
        var today = Today.ToDateTime(TimeOnly.MinValue);
        Assert.Equal("", QadaService.Widget(repository.Load().Qada, today, "en").NextPrayerId);
        Run(service, "qada.addManual", new { counts = new { fajr = 10, dhuhr = 10, asr = 10, maghrib = 10, isha = 10 } });
        var plain = QadaService.Widget(repository.Load().Qada, today, "en");
        Assert.Equal("0", plain.Today);
        Assert.Equal("fajr", plain.NextPrayerId);
        Assert.Contains("50", plain.Remaining);
        Run(service, "qada.setPlan", new { mode = "eachFard" });
        Run(service, "qada.pray", new { counts = new { fajr = 1 } });
        var planned = QadaService.Widget(repository.Load().Qada, today, "en");
        Assert.Equal("1 / 5", planned.Today);
        Assert.Equal("dhuhr", planned.NextPrayerId);
        Assert.Equal("1 ✓", planned.Rows[0].Time);
        Run(service, "qada.setPreferences", new { quietMode = true });
        Assert.Equal("", QadaService.Widget(repository.Load().Qada, today, "en").Remaining);
    }

    [Fact]
    public void Each_prayer_reminders_survive_a_backup() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { fajr = 3 } });
        Run(service, "qada.setReminders", new { enabled = true, eachPrayer = true, eachPrayerMinutes = 5 });
        var json = ExportJson(service);
        var target = NewService(out var restored);
        Run(target, "qada.importBackup", new { json });
        Assert.True(restored.Load().Qada.Reminders.EachPrayer);
        Assert.Equal(5, restored.Load().Qada.Reminders.EachPrayerMinutes);
    }

    [Fact]
    public void Browser_alert_plan_includes_quiet_qada_reminders_even_with_adhan_off() {
        var service = NewService(out var repository);
        Run(service, "qada.addManual", new { counts = new { isha = 5 } });
        Run(service, "qada.setReminders", new { enabled = true, items = new object[] { new { anchor = "time", time = "23:30" } } });
        var settings = repository.Load() with {
            Location = new LocationSettings { Mode = LocationMode.Manual, City = "Makkah", Country = "Saudi Arabia", CountryCode = "SA",
                Latitude = 21.3891, Longitude = 39.8579, TimeZoneId = "Asia/Riyadh", Source = "manual" },
            Notifications = new NotificationSettings { EnableAdhan = false }
        };
        var plan = JsonSerializer.SerializeToElement(PrayerAlertPlan.Upcoming(settings, Now, "en", new WebPrayerMonthFactory()));
        Assert.True(plan.GetProperty("enabled").GetBoolean());
        var items = plan.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count); // today and tomorrow, 23:30 Makkah
        Assert.All(items, item => Assert.Equal("qada_soft_knock", item.GetProperty("soundId").GetString()));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 20, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), items[0].GetProperty("atUnixMilliseconds").GetInt64());

        // With adhan on, prayers and reminders come in time order.
        var both = JsonSerializer.SerializeToElement(PrayerAlertPlan.Upcoming(settings with { Notifications = new NotificationSettings() }, Now, "en", new WebPrayerMonthFactory()));
        var times = both.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("atUnixMilliseconds").GetInt64()).ToList();
        Assert.Equal(times.Order(), times);
        Assert.Equal(2, both.GetProperty("items").EnumerateArray().Count(item => item.GetProperty("prayer").GetString()!.StartsWith("qada")));
    }

    [Fact]
    public void Old_backups_without_reminders_still_restore() {
        var (source, _) = Filled();
        var node = System.Text.Json.Nodes.JsonNode.Parse(ExportJson(source))!.AsObject();
        Assert.True(node.Remove("reminders"));
        var target = NewService(out var repository);
        var restored = Run(target, "qada.importBackup", new { json = node.ToJsonString() });
        Assert.False(restored.GetProperty("reminders").GetProperty("enabled").GetBoolean());
        Assert.True(repository.Load().Qada.Entries.Count > 0);
    }
}
