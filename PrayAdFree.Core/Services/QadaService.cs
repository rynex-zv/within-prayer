using System.Globalization;
using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// The Qada (missed prayers) domain for every platform. Browser (WASM) and native hosts call this over their own
/// <see cref="ISettingsRepository"/>, so estimates, the ledger, undo and revert are identical everywhere.
/// State lives in <see cref="AppSettings.Qada"/>. Every figure is an estimate the person can freely change:
/// nothing here blocks a choice, it only calculates and records.
/// </summary>
public sealed class QadaService {
    public static readonly string[] Prayers = ["fajr", "dhuhr", "asr", "maghrib", "isha", "witr"];
    public static readonly string[] Presets = ["none", "hanafi", "shafii", "maliki", "hanbali", "custom"];
    public static readonly string[] OverlapChoices = ["keep", "replace", "trim"];
    public const int MaxCount = 1_000_000;
    public const int MaxYears = 120;
    public const int RecentHistory = 30;
    private const double DaysPerMonth = 30.436875;

    public static readonly string[] Methods = [
        "qada.getSnapshot", "qada.getHistory", "qada.preview",
        "qada.addSegment", "qada.updateSegment", "qada.removeSegment",
        "qada.addManual", "qada.importBalance", "qada.setMargin", "qada.setOwed",
        "qada.pray", "qada.prayFullDay", "qada.undo", "qada.revert", "qada.setPreferences"
    ];

    private readonly ISettingsRepository _settings;
    private readonly Func<DateTime> _utcNow;

    public QadaService(ISettingsRepository settings, Func<DateTime>? utcNow = null) {
        _settings = settings;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public static bool Handles(string method) => Array.IndexOf(Methods, method) >= 0;

    /// <summary>
    /// Runs one Qada method. Anything the person entered that cannot be used comes back as one short message in
    /// their language (never a developer message), and nothing is saved.
    /// </summary>
    public object Execute(string method, JsonElement payload, string language) {
        try {
            return ExecuteCore(method, payload, language);
        } catch (QadaInputException error) {
            throw new InvalidOperationException(WebCatalog.Translate(language, error.Key));
        } catch (ArgumentException) when (Handles(method)) {
            throw new InvalidOperationException(WebCatalog.Translate(language, "qadaErrorInvalid"));
        }
    }

    private static QadaInputException Invalid(string key) => new(key);

    private static Dictionary<string, int> NonEmpty(Dictionary<string, int> counts) =>
        counts.Count == 0 ? throw Invalid("qadaErrorNothing") : counts;

    private object ExecuteCore(string method, JsonElement payload, string language) {
        var settings = _settings.Load();
        var qada = settings.Qada ?? new QadaSettings();
        var now = DateTime.SpecifyKind(_utcNow(), DateTimeKind.Utc);
        var today = LocationClock.Now(settings, now).Date;
        if (method == "qada.preview") return Preview(qada, payload, today);
        if (method == "qada.getHistory") return History(qada, CorePayload.Int(payload, "offset") ?? 0, CorePayload.Int(payload, "limit") ?? 50);

        var ctx = new Ctx(now, today);
        object? lastAction = null;
        var next = method switch {
            "qada.getSnapshot" => qada,
            "qada.addSegment" => AddSegment(qada, payload, ctx),
            "qada.updateSegment" => UpdateSegment(qada, payload, ctx),
            "qada.removeSegment" => RemoveSegment(qada, RequiredString(payload, "id"), ctx),
            "qada.addManual" => Append(qada, ctx, "owed", "manual", NonEmpty(Counts(payload, "counts", allowNegative: true)), note: Note(payload)),
            "qada.importBalance" => ImportBalance(qada, payload, ctx),
            "qada.setMargin" => SetMargin(qada, payload, ctx),
            "qada.setOwed" => SetOwed(qada, payload, ctx),
            "qada.pray" => Pray(qada, Counts(payload, "counts", allowNegative: false), ctx, out lastAction),
            "qada.prayFullDay" => Pray(qada, Enabled(qada).ToDictionary(id => id, _ => FullDays(payload)), ctx, out lastAction),
            "qada.undo" => Undo(qada, payload),
            "qada.revert" => Revert(qada, RequiredString(payload, "id"), ctx),
            "qada.setPreferences" => SetPreferences(qada, payload),
            _ => throw new ArgumentException($"Unknown Qada method '{method}'.", nameof(method))
        };
        if (!ReferenceEquals(next, settings.Qada)) _settings.Save(settings with { Qada = next });
        // Anything a person adds by hand can be taken back from the undo toast (periods are edited or removed instead).
        if (lastAction is null && method is "qada.addManual" or "qada.importBalance" or "qada.setMargin" or "qada.setOwed" or "qada.revert") {
            var known = qada.Entries.Select(entry => entry.Id).ToHashSet(StringComparer.Ordinal);
            var added = next.Entries.Where(entry => !known.Contains(entry.Id)).Select(entry => entry.Id).ToArray();
            if (added.Length > 0) lastAction = new { entryIds = added };
        }
        return Snapshot(next, today, lastAction);
    }

    public object Snapshot(string language) {
        var settings = _settings.Load();
        return Snapshot(settings.Qada ?? new QadaSettings(), LocationClock.Now(settings, _utcNow()).Date, null);
    }

    private sealed record Ctx(DateTime Now, DateTime Today) {
        public string Day => Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    // ---------- Totals ----------

    public sealed record Bucket(string Id, int Owed, int Prayed) {
        public int Remaining => Math.Max(Owed - Prayed, 0);
        public int Extra => Math.Max(Prayed - Owed, 0);
    }

    public static IReadOnlyList<Bucket> Buckets(QadaSettings qada) {
        var owed = Prayers.ToDictionary(id => id, _ => 0L);
        var prayed = Prayers.ToDictionary(id => id, _ => 0L);
        foreach (var entry in qada.Entries) {
            var target = entry.Kind == "prayed" ? prayed : owed;
            foreach (var (id, count) in entry.Counts) if (target.ContainsKey(id)) target[id] += count;
        }
        return Prayers.Select(id => new Bucket(id, Clamp(owed[id]), Clamp(prayed[id]))).ToArray();
    }

    private static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);

    /// <summary>Prayers shown and used by "full day": the five, plus Witr when enabled or when it has any data.</summary>
    private static IEnumerable<string> Enabled(QadaSettings qada) {
        var witrUsed = qada.Entries.Any(entry => entry.Counts.TryGetValue("witr", out var count) && count != 0);
        return Prayers.Where(id => id != "witr" || qada.Preferences.IncludeWitr || witrUsed);
    }

    private static object Snapshot(QadaSettings qada, DateTime today, object? lastAction) {
        var buckets = Buckets(qada);
        var enabled = Enabled(qada).ToHashSet(StringComparer.Ordinal);
        var shown = buckets.Where(bucket => enabled.Contains(bucket.Id)).ToArray();
        var day = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var prayedToday = Prayers.ToDictionary(id => id, id => qada.Entries
            .Where(entry => entry.Kind == "prayed" && entry.Day == day)
            .Sum(entry => entry.Counts.TryGetValue(id, out var count) ? count : 0));
        var quiet = qada.Preferences.QuietMode;
        return new {
            hasData = qada.Entries.Count > 0 || qada.Segments.Count > 0,
            today = day,
            preferences = new {
                preset = qada.Preferences.Preset,
                includeWitr = qada.Preferences.IncludeWitr,
                quietMode = quiet,
                showAsDays = qada.Preferences.ShowAsDays
            },
            presets = Presets,
            prayers = shown.Select(bucket => new {
                id = bucket.Id,
                // Quiet mode: owed/remaining are withheld from the projection itself, not only hidden by the UI.
                owed = quiet ? (int?)null : bucket.Owed,
                remaining = quiet ? (int?)null : bucket.Remaining,
                prayed = bucket.Prayed,
                extra = quiet ? (int?)null : bucket.Extra,
                prayedToday = prayedToday[bucket.Id]
            }).ToArray(),
            totals = new {
                owed = quiet ? (int?)null : shown.Sum(bucket => bucket.Owed),
                remaining = quiet ? (int?)null : shown.Sum(bucket => bucket.Remaining),
                extra = quiet ? (int?)null : shown.Sum(bucket => bucket.Extra),
                prayed = shown.Sum(bucket => bucket.Prayed),
                // Days of prayer left: the largest bucket decides how many full days remain.
                remainingDays = quiet ? (int?)null : shown.Select(bucket => bucket.Remaining).DefaultIfEmpty(0).Max(),
                prayedToday = prayedToday.Values.Sum(),
                prayedThisWeek = qada.Entries.Where(entry => entry.Kind == "prayed" && InLastDays(entry.Day, today, 7))
                    .Sum(entry => entry.Counts.Values.Where(count => count > 0).Sum())
            },
            segments = qada.Segments.Select(segment => SegmentView(segment, qada, quiet)).ToArray(),
            recent = HistoryRows(qada).Take(RecentHistory).ToArray(),
            historyCount = qada.Entries.Count,
            lastAction
        };
    }

    private static bool InLastDays(string day, DateTime today, int days) =>
        DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) &&
        date <= today && date > today.AddDays(-days);

    private static object SegmentView(QadaSegment segment, QadaSettings qada, bool quiet) {
        var owed = Prayers.ToDictionary(id => id, id => qada.Entries
            .Where(entry => entry.SegmentId == segment.Id && entry.Kind == "owed")
            .Sum(entry => entry.Counts.TryGetValue(id, out var count) ? count : 0));
        return new {
            id = segment.Id,
            method = segment.Method,
            from = segment.From,
            to = segment.To,
            dated = Dated(segment),
            years = segment.Years,
            months = segment.Months,
            durationDays = segment.DurationDays,
            calendar = segment.Calendar,
            days = SpanDays(segment),
            effectiveDays = EffectiveDays(segment),
            missedPercent = segment.MissedPercent,
            excusedDaysPerMonth = segment.ExcusedDaysPerMonth,
            otherExcusedDays = segment.OtherExcusedDays,
            overlapDaysExcluded = segment.OverlapDaysExcluded,
            note = segment.Note,
            counts = quiet ? null : owed.Where(pair => pair.Value != 0).ToDictionary(pair => pair.Key, pair => pair.Value)
        };
    }

    // ---------- History ----------

    private static IEnumerable<object> HistoryRows(QadaSettings qada) {
        var reverted = qada.Entries.Where(entry => entry.RevertsId is not null).Select(entry => entry.RevertsId!).ToHashSet(StringComparer.Ordinal);
        return qada.Entries
            .OrderByDescending(entry => entry.At)
            .ThenByDescending(entry => NumericId(entry.Id))
            .Select(entry => (object)new {
                id = entry.Id,
                kind = entry.Kind,
                source = entry.Source,
                at = entry.At.ToString("o", CultureInfo.InvariantCulture),
                day = entry.Day,
                counts = entry.Counts.Where(pair => pair.Value != 0).ToDictionary(pair => pair.Key, pair => pair.Value),
                segmentId = entry.SegmentId,
                revertsId = entry.RevertsId,
                note = entry.Note,
                reverted = reverted.Contains(entry.Id),
                revertible = Revertible(entry) && !reverted.Contains(entry.Id)
            });
    }

    private static object History(QadaSettings qada, int offset, int limit) {
        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit, 1, 200);
        return new { total = qada.Entries.Count, offset, items = HistoryRows(qada).Skip(offset).Take(limit).ToArray() };
    }

    /// <summary>Period rows follow their period (edit or remove it instead); revert rows are not reverted again.</summary>
    private static bool Revertible(QadaEntry entry) => entry.SegmentId is null && entry.RevertsId is null && entry.Counts.Values.Any(count => count != 0);

    private static long NumericId(string id) => long.TryParse(id.AsSpan(id.IndexOf('-') + 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0;

    // ---------- Ledger writes ----------

    private static QadaSettings Append(QadaSettings qada, Ctx ctx, string kind, string source, Dictionary<string, int> counts,
        string? segmentId = null, string? revertsId = null, string? note = null) {
        // A total never goes below zero: lowering by more than is there lowers it to zero. A hidden negative
        // remainder would otherwise silently swallow later additions.
        var current = Prayers.ToDictionary(id => id, id => qada.Entries.Where(entry => entry.Kind == kind)
            .Sum(entry => (long)entry.Counts.GetValueOrDefault(id)));
        counts = counts
            .Select(pair => (pair.Key, Value: pair.Value < 0 ? (int)Math.Max(pair.Value, -Math.Max(current.GetValueOrDefault(pair.Key), 0)) : pair.Value))
            .Where(pair => pair.Value != 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        if (counts.Count == 0) return qada;
        var entry = new QadaEntry {
            Id = $"e-{qada.NextId}", Kind = kind, Source = source, Counts = counts, SegmentId = segmentId,
            RevertsId = revertsId, Note = note, At = ctx.Now, Day = ctx.Day
        };
        return qada with { Entries = [.. qada.Entries, entry], NextId = qada.NextId + 1 };
    }

    /// <summary>Taps of one local day share one "tap" entry, so years of daily use stay a small ledger.</summary>
    private static QadaSettings Pray(QadaSettings qada, Dictionary<string, int> counts, Ctx ctx, out object? lastAction) {
        counts = counts.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, pair => pair.Value);
        if (counts.Count == 0) throw Invalid("qadaErrorNothing");
        var index = qada.Entries.FindLastIndex(entry => entry.Kind == "prayed" && entry.Source == "tap" && entry.Day == ctx.Day);
        var reverted = index >= 0 && qada.Entries.Any(entry => entry.RevertsId == qada.Entries[index].Id);
        QadaSettings next;
        string id;
        if (index >= 0 && !reverted) {
            var entry = qada.Entries[index];
            var merged = new Dictionary<string, int>(entry.Counts, StringComparer.Ordinal);
            foreach (var (prayer, count) in counts) merged[prayer] = checked(merged.GetValueOrDefault(prayer) + count);
            var entries = qada.Entries.ToList();
            entries[index] = entry with { Counts = merged, At = ctx.Now };
            next = qada with { Entries = entries };
            id = entry.Id;
        } else {
            next = Append(qada, ctx, "prayed", "tap", counts);
            id = next.Entries[^1].Id;
        }
        lastAction = new { entryId = id, counts };
        return next;
    }

    /// <summary>
    /// Takes back exactly what a recent action added: <c>entryIds</c> removes whole entries, <c>entryId</c> + <c>counts</c>
    /// subtracts one tap from a day's coalesced entry (the entry disappears when nothing is left in it).
    /// </summary>
    private static QadaSettings Undo(QadaSettings qada, JsonElement payload) {
        var ids = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("entryIds", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(item => item.GetString() ?? "").ToArray()
            : [RequiredString(payload, "entryId")];
        var counts = Counts(payload, "counts", allowNegative: false);
        var entries = qada.Entries.ToList();
        foreach (var id in ids) {
            var index = entries.FindIndex(entry => entry.Id == id);
            if (index < 0) throw Invalid("qadaErrorNotFound");
            var entry = entries[index];
            if (entry.SegmentId is not null) throw Invalid("qadaErrorPeriodEdit");
            if (entries.Any(item => item.RevertsId == id)) throw Invalid("qadaErrorAlreadyReverted");
            if (counts.Count == 0 || ids.Length > 1) {
                entries.RemoveAt(index);
                continue;
            }
            var left = new Dictionary<string, int>(entry.Counts, StringComparer.Ordinal);
            foreach (var (prayer, count) in counts) {
                var current = left.GetValueOrDefault(prayer);
                var value = current - Math.Min(count, Math.Max(current, 0));
                if (value == 0) left.Remove(prayer); else left[prayer] = value;
            }
            if (left.Count == 0) entries.RemoveAt(index); else entries[index] = entry with { Counts = left };
        }
        return qada with { Entries = entries };
    }

    private static QadaSettings Revert(QadaSettings qada, string id, Ctx ctx) {
        var entry = qada.Entries.FirstOrDefault(item => item.Id == id) ?? throw Invalid("qadaErrorNotFound");
        if (!Revertible(entry)) throw Invalid("qadaErrorCannotRevert");
        if (qada.Entries.Any(item => item.RevertsId == id)) throw Invalid("qadaErrorAlreadyReverted");
        var negated = entry.Counts.ToDictionary(pair => pair.Key, pair => -pair.Value);
        return Append(qada, ctx, entry.Kind, "revert", negated, revertsId: id);
    }

    private static QadaSettings ImportBalance(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var owed = Counts(payload, "owed", allowNegative: false);
        var prayed = Counts(payload, "prayed", allowNegative: false);
        if (owed.Count == 0 && prayed.Count == 0) throw Invalid("qadaErrorNothing");
        var note = Note(payload);
        var next = Append(qada, ctx, "owed", "import", owed, note: note);
        return Append(next, ctx, "prayed", "import", prayed, note: note);
    }

    /// <summary>Personal safety margin (احتياط): a percent of what is owed now and/or fixed numbers, as its own visible entry.</summary>
    private static QadaSettings SetMargin(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var percent = CorePayload.Int(payload, "percent") ?? 0;
        if (percent is < 0 or > 100) throw Invalid("qadaErrorPercent");
        var counts = Counts(payload, "counts", allowNegative: false);
        var buckets = Buckets(qada).ToDictionary(bucket => bucket.Id);
        var only = CorePayload.String(payload, "prayer");
        if (only is not null) AppInputContract.RequiredChoice(only, "qada.prayer", Prayers);
        if (percent > 0) {
            foreach (var id in Enabled(qada).Where(id => only is null || id == only)) {
                var add = (int)Math.Ceiling(buckets[id].Owed * percent / 100.0);
                if (add > 0) counts[id] = counts.GetValueOrDefault(id) + add;
            }
        }
        if (counts.Count == 0) throw Invalid("qadaErrorNothing");
        return Append(qada, ctx, "owed", "margin", counts, note: percent > 0 ? $"{percent}%" : null);
    }

    /// <summary>Direct edit of one prayer's owed total; recorded as the difference so history stays honest.</summary>
    private static QadaSettings SetOwed(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var prayer = AppInputContract.RequiredChoice(CorePayload.String(payload, "prayer"), "qada.prayer", Prayers);
        var value = CorePayload.Int(payload, "value") ?? throw Invalid("qadaErrorNumber");
        if (value is < 0 or > MaxCount) throw Invalid("qadaErrorNumber");
        var current = Buckets(qada).First(bucket => bucket.Id == prayer).Owed;
        return Append(qada, ctx, "owed", "edit", new Dictionary<string, int> { [prayer] = value - current });
    }

    private static QadaSettings SetPreferences(QadaSettings qada, JsonElement payload) {
        var prefs = qada.Preferences;
        var preset = CorePayload.String(payload, "preset");
        if (preset is not null) {
            preset = AppInputContract.RequiredChoice(preset, "qada.preset", Presets);
            // A preset only suggests values; each one can still be changed on its own afterwards.
            prefs = prefs with { Preset = preset, IncludeWitr = preset switch { "hanafi" => true, "none" or "custom" => prefs.IncludeWitr, _ => false } };
        }
        if (Bool(payload, "includeWitr") is { } witr) prefs = prefs with { IncludeWitr = witr, Preset = preset ?? (prefs.Preset == "none" ? "none" : "custom") };
        if (Bool(payload, "quietMode") is { } quiet) prefs = prefs with { QuietMode = quiet };
        if (Bool(payload, "showAsDays") is { } days) prefs = prefs with { ShowAsDays = days };
        return prefs == qada.Preferences ? qada : qada with { Preferences = prefs };
    }

    // ---------- Segments ----------

    private sealed record SegmentInput(QadaSegment Segment, string? Overlap);

    private static SegmentInput ReadSegment(JsonElement payload, DateTime today, QadaPreferences prefs, string id) {
        var method = AppInputContract.RequiredChoice(CorePayload.String(payload, "method") ?? "full", "qada.method", "full", "estimate");
        var calendar = AppInputContract.RequiredChoice(CorePayload.String(payload, "calendar") ?? "gregorian", "qada.calendar", "gregorian", "hijri");
        DateTime from = default, to = default;
        int years = 0, months = 0, durationDays = 0, totalDays = 0;
        var dated = false;
        var fromText = CorePayload.String(payload, "from");
        var toText = CorePayload.String(payload, "to");
        if (fromText is not null || toText is not null) {
            dated = true;
            from = ParseDate(fromText, "from");
            to = ParseDate(toText, "to");
            if (to < from) throw Invalid("qadaErrorEndBeforeStart");
            // Only days that have passed can be missed: a range reaching into the future stops at yesterday.
            if (to >= today) to = today.AddDays(-1);
            if (to < from) throw Invalid("qadaErrorNotStarted");
        } else {
            // A duration is only an amount of time, not a place on the timeline: two "1 year" entries are two years,
            // and "one more month" just adds a month. Its length uses the chosen calendar's real month and year lengths.
            years = NonNegative(payload, "years", MaxYears);
            months = NonNegative(payload, "months", MaxYears * 12);
            durationDays = NonNegative(payload, "days", MaxYears * 366);
            if (years + months + durationDays == 0) throw Invalid("qadaErrorEnterPeriod");
            Calendar cal = calendar == "hijri" ? new UmAlQuraCalendar() : new GregorianCalendar();
            var start = cal.AddDays(cal.AddMonths(cal.AddYears(today, -years), -months), -durationDays);
            totalDays = (int)(today - start).TotalDays;
        }
        if ((dated ? (to - from).TotalDays : totalDays) > MaxYears * 366) throw Invalid("qadaErrorPeriodTooLong");

        var percent = new Dictionary<string, int>(StringComparer.Ordinal);
        var includeWitr = Bool(payload, "includeWitr") ?? prefs.IncludeWitr;
        foreach (var prayer in Prayers) {
            if (prayer == "witr" && !includeWitr) continue;
            if (method == "full") { percent[prayer] = 100; continue; }
            var value = Percent(payload, prayer);
            if (value > 0) percent[prayer] = value;
        }
        var excused = Double(payload, "excusedDaysPerMonth") ?? 0;
        if (excused is < 0 or > 30) throw Invalid("qadaErrorExcused");
        var segment = new QadaSegment {
            Id = id, Method = method, Calendar = calendar,
            From = dated ? from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
            To = dated ? to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
            Years = years, Months = months, DurationDays = durationDays, TotalDays = totalDays,
            MissedPercent = percent,
            ExcusedDaysPerMonth = excused,
            OtherExcusedDays = NonNegative(payload, "otherExcusedDays", MaxYears * 366),
            Note = Note(payload)
        };
        var overlap = CorePayload.String(payload, "overlap");
        if (overlap is not null) AppInputContract.RequiredChoice(overlap, "qada.overlap", OverlapChoices);
        return new SegmentInput(segment, overlap);
    }

    private static int Percent(JsonElement payload, string prayer) {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("missedPercent", out var map) || map.ValueKind != JsonValueKind.Object) return 0;
        if (!map.TryGetProperty(prayer, out var value)) return 0;
        var number = value.ValueKind == JsonValueKind.Number ? value.GetDouble() : throw Invalid("qadaErrorPercent");
        if (number is < 0 or > 100) throw Invalid("qadaErrorPercent");
        return (int)Math.Round(number);
    }

    private static bool Dated(QadaSegment segment) => segment.From.Length > 0 && segment.To.Length > 0;

    public static int SpanDays(QadaSegment segment) => Dated(segment)
        ? (int)(ParseDate(segment.To, "to") - ParseDate(segment.From, "from")).TotalDays + 1
        : segment.TotalDays;

    /// <summary>Days owed: the span minus the optional excused days and any overlap the person chose to trim.</summary>
    public static int EffectiveDays(QadaSegment segment) {
        var span = SpanDays(segment);
        var excused = (int)Math.Round(segment.ExcusedDaysPerMonth * span / DaysPerMonth, MidpointRounding.AwayFromZero);
        return Math.Max(0, span - excused - segment.OtherExcusedDays - segment.OverlapDaysExcluded);
    }

    /// <summary>Owed per prayer, rounded up (when unsure, the calculation leans to the careful side).</summary>
    public static Dictionary<string, int> SegmentCounts(QadaSegment segment) {
        var days = EffectiveDays(segment);
        return segment.MissedPercent
            .Where(pair => pair.Value > 0)
            .ToDictionary(pair => pair.Key, pair => (int)Math.Ceiling(days * pair.Value / 100.0), StringComparer.Ordinal);
    }

    /// <summary>Only dated periods can overlap; durations have no place on the timeline.</summary>
    private static List<(QadaSegment Segment, int Days)> Overlaps(QadaSettings qada, QadaSegment candidate) {
        if (!Dated(candidate)) return [];
        var from = ParseDate(candidate.From, "from");
        var to = ParseDate(candidate.To, "to");
        var result = new List<(QadaSegment, int)>();
        foreach (var segment in qada.Segments.Where(item => item.Id != candidate.Id && Dated(item))) {
            var start = Max(from, ParseDate(segment.From, "from"));
            var end = Min(to, ParseDate(segment.To, "to"));
            if (end >= start) result.Add((segment, (int)(end - start).TotalDays + 1));
        }
        return result;
    }

    /// <summary>Days of the candidate covered by any other segment (union, so two overlapping old periods are not subtracted twice).</summary>
    private static int OverlapUnionDays(QadaSettings qada, QadaSegment candidate) {
        if (!Dated(candidate)) return 0;
        var from = ParseDate(candidate.From, "from");
        var to = ParseDate(candidate.To, "to");
        var ranges = qada.Segments.Where(item => item.Id != candidate.Id && Dated(item))
            .Select(item => (Start: Max(from, ParseDate(item.From, "from")), End: Min(to, ParseDate(item.To, "to"))))
            .Where(range => range.End >= range.Start)
            .OrderBy(range => range.Start)
            .ToList();
        var total = 0;
        DateTime? curStart = null, curEnd = null;
        foreach (var (start, end) in ranges) {
            if (curEnd is null || start > curEnd.Value.AddDays(1)) {
                if (curStart is not null) total += (int)(curEnd!.Value - curStart.Value).TotalDays + 1;
                curStart = start; curEnd = end;
            } else if (end > curEnd) curEnd = end;
        }
        if (curStart is not null) total += (int)(curEnd!.Value - curStart.Value).TotalDays + 1;
        return total;
    }

    private static object Preview(QadaSettings qada, JsonElement payload, DateTime today) {
        var id = CorePayload.String(payload, "id") ?? "preview";
        var input = ReadSegment(payload, today, qada.Preferences, id);
        var segment = input.Segment;
        var overlaps = Overlaps(qada, segment);
        var trimmed = segment with { OverlapDaysExcluded = OverlapUnionDays(qada, segment) };
        return new {
            from = segment.From,
            to = segment.To,
            dated = Dated(segment),
            days = SpanDays(segment),
            effectiveDays = EffectiveDays(segment),
            counts = SegmentCounts(segment),
            trimmedEffectiveDays = EffectiveDays(trimmed),
            trimmedCounts = SegmentCounts(trimmed),
            overlaps = overlaps.Select(item => new { id = item.Segment.Id, from = item.Segment.From, to = item.Segment.To, method = item.Segment.Method, days = item.Days }).ToArray()
        };
    }

    private static QadaSettings ResolveOverlap(QadaSettings qada, ref QadaSegment segment, string? overlap, Ctx ctx) {
        var overlaps = Overlaps(qada, segment);
        if (overlaps.Count == 0) return qada;
        switch (overlap) {
            case null:
                throw Invalid("qadaErrorOverlapChoice");
            case "keep":
                return qada;
            case "trim":
                segment = segment with { OverlapDaysExcluded = OverlapUnionDays(qada, segment) };
                return qada;
            default: // replace
                foreach (var (old, _) in overlaps) qada = RemoveSegment(qada, old.Id, ctx);
                return qada;
        }
    }

    private static QadaSettings AddSegment(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var id = $"s-{qada.NextId}";
        qada = qada with { NextId = qada.NextId + 1 };
        var input = ReadSegment(payload, ctx.Today, qada.Preferences, id);
        var segment = input.Segment;
        qada = ResolveOverlap(qada, ref segment, input.Overlap, ctx);
        qada = qada with { Segments = [.. qada.Segments, segment] };
        return Append(qada, ctx, "owed", segment.Method == "full" ? "period" : "estimate", SegmentCounts(segment), segmentId: segment.Id, note: segment.Note);
    }

    /// <summary>Recomputes one period; only its owed numbers change (recorded as the difference), prayed counts never do.</summary>
    private static QadaSettings UpdateSegment(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var id = RequiredString(payload, "id");
        var index = qada.Segments.FindIndex(item => item.Id == id);
        if (index < 0) throw Invalid("qadaErrorNotFound");
        var input = ReadSegment(payload, ctx.Today, qada.Preferences, id);
        var segment = input.Segment;
        qada = ResolveOverlap(qada, ref segment, input.Overlap, ctx);
        index = qada.Segments.FindIndex(item => item.Id == id);
        var before = SegmentOwed(qada, id);
        var after = SegmentCounts(segment);
        var delta = Prayers.ToDictionary(p => p, p => after.GetValueOrDefault(p) - before.GetValueOrDefault(p));
        var segments = qada.Segments.ToList();
        segments[index] = segment;
        return Append(qada with { Segments = segments }, ctx, "owed", "segmentEdit", delta, segmentId: id, note: segment.Note);
    }

    private static QadaSettings RemoveSegment(QadaSettings qada, string id, Ctx ctx) {
        if (qada.Segments.All(item => item.Id != id)) throw Invalid("qadaErrorNotFound");
        var owed = SegmentOwed(qada, id);
        var next = qada with { Segments = qada.Segments.Where(item => item.Id != id).ToList() };
        return Append(next, ctx, "owed", "segmentRemove", owed.ToDictionary(pair => pair.Key, pair => -pair.Value), segmentId: id);
    }

    private static Dictionary<string, int> SegmentOwed(QadaSettings qada, string id) =>
        Prayers.ToDictionary(p => p, p => qada.Entries
            .Where(entry => entry.SegmentId == id && entry.Kind == "owed")
            .Sum(entry => entry.Counts.GetValueOrDefault(p)));

    // ---------- Payload helpers ----------

    private static Dictionary<string, int> Counts(JsonElement payload, string name, bool allowNegative) {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty(name, out var map) || map.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return result;
        if (map.ValueKind != JsonValueKind.Object) throw Invalid("qadaErrorNumber");
        foreach (var property in map.EnumerateObject()) {
            AppInputContract.RequiredChoice(property.Name, "qada.prayer", Prayers);
            var value = CorePayload.Int(map, property.Name) ?? 0;
            if (!allowNegative && value < 0) throw Invalid("qadaErrorNumber");
            if (Math.Abs(value) > MaxCount) throw Invalid("qadaErrorNumber");
            if (value != 0) result[property.Name] = value;
        }
        return result;
    }

    /// <summary>How many full days one call records (quick repeated presses are sent together).</summary>
    private static int FullDays(JsonElement payload) {
        var times = CorePayload.Int(payload, "times") ?? 1;
        return times is >= 1 and <= 1000 ? times : throw Invalid("qadaErrorNumber");
    }

    private static string RequiredString(JsonElement payload, string name) =>
        CorePayload.String(payload, name) is { Length: > 0 } value ? value : throw Invalid("qadaErrorInvalid");

    private static string? Note(JsonElement payload) {
        var note = CorePayload.String(payload, "note")?.Trim();
        return string.IsNullOrEmpty(note) ? null : note.Length > 200 ? note[..200] : note;
    }

    private static int NonNegative(JsonElement payload, string name, int max) {
        var value = CorePayload.Int(payload, name) ?? 0;
        return value >= 0 && value <= max ? value : throw Invalid(value < 0 ? "qadaErrorNumber" : "qadaErrorPeriodTooLong");
    }

    private static bool? Bool(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value)
            ? value.ValueKind switch {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => throw Invalid("qadaErrorInvalid")
            }
            : null;

    private static double? Double(JsonElement payload, string name) =>
        payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty(name, out var value)
            ? value.ValueKind switch {
                JsonValueKind.Number => value.GetDouble(),
                JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => throw Invalid("qadaErrorNumber")
            }
            : null;

    private static DateTime ParseDate(string? value, string name) =>
        DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date.Date
            : throw Invalid("qadaErrorDates");

    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}

/// <summary>An input the Qada tracker cannot use; <see cref="Key"/> is the i18n key of the message shown to the person.</summary>
public sealed class QadaInputException(string key) : InvalidOperationException(key) {
    public string Key { get; } = key;
}
