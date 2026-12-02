using System.Text.Json;
using PrayAdFree.Core.Models;
using PrayAdFree.Core.Services;

namespace PrayAdFree.Tests.Web;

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
}
