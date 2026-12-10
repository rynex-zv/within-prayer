using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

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
    public static readonly string[] PlanModes = ["none", "eachFard", "daily", "finishBy"];
    public static readonly string[] Distributions = ["balanced", "largest"];
    public const int MaxDailyPlan = 1000;
    public const int MaxCount = 1_000_000;
    public const int MaxYears = 120;
    public const int RecentHistory = 30;
    private const double DaysPerMonth = 30.436875;

    public static readonly string[] Methods = [
        "qada.getSnapshot", "qada.getHistory", "qada.preview",
        "qada.addSegment", "qada.updateSegment", "qada.removeSegment",
        "qada.addManual", "qada.importBalance", "qada.setMargin", "qada.setOwed",
        "qada.pray", "qada.prayFullDay", "qada.undo", "qada.revert", "qada.setPreferences", "qada.setPlan", "qada.export", "qada.previewBackup", "qada.importBackup", "qada.setReminders"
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
        var qada = Normalize(settings.Qada);
        var now = DateTime.SpecifyKind(_utcNow(), DateTimeKind.Utc);
        var today = LocationClock.Now(settings, now).Date;
        if (method == "qada.preview") return Preview(qada, payload, today);
        if (method == "qada.export") return new { json = Export(qada, now), fileName = $"pray-ad-free-qada-{today:yyyy-MM-dd}.json" };
        if (method == "qada.previewBackup") {
            var json = CorePayload.String(payload, "json");
            var current = BackupSummary(qada, null);
            return new { backup = BackupSummary(ReadBackup(json), ExportedAt(json)), current };
        }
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
            "qada.setPlan" => SetPlan(qada, payload, ctx),
            "qada.setReminders" => SetReminders(qada, payload),
            "qada.importBackup" => ReadBackup(CorePayload.String(payload, "json")),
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
        return Snapshot(Normalize(settings.Qada), LocationClock.Now(settings, _utcNow()).Date, null);
    }

    /// <summary>
    /// State saved by an older version has no value for parts added later, and the JSON reader leaves those null
    /// (it does not keep the property defaults). Fill them in so old data always loads.
    /// </summary>
    public static QadaSettings Normalize(QadaSettings? qada) {
        if (qada is null) return new QadaSettings();
        var plan = qada.Plan ?? new QadaPlan();
        var reminders = qada.Reminders ?? new QadaReminders();
        if (reminders.Items is null) reminders = reminders with { Items = new() };
        // Saved before "after each prayer" existed: the reader leaves the minutes at 0, not the default.
        if (!reminders.EachPrayer && reminders.EachPrayerMinutes == 0) reminders = reminders with { EachPrayerMinutes = 15 };
        if (plan.RestDays is null || plan.Mode is null || plan.FinishBy is null || plan.Distribution is null) {
            plan = plan with {
                RestDays = plan.RestDays ?? new(), Mode = plan.Mode ?? "none", FinishBy = plan.FinishBy ?? "", Distribution = plan.Distribution ?? "balanced"
            };
        }
        if (qada.Plan == plan && qada.Reminders == reminders && qada.Entries is not null && qada.Segments is not null && qada.Preferences is not null) return qada;
        return qada with {
            Entries = qada.Entries ?? new(),
            Segments = qada.Segments ?? new(),
            Preferences = qada.Preferences ?? new(),
            Plan = plan,
            Reminders = reminders
        };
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
                // Net of undo/revert entries (they are "prayed" entries with negative counts), never below zero.
                prayedThisWeek = Math.Max(0, qada.Entries.Where(entry => entry.Kind == "prayed" && InLastDays(entry.Day, today, 7))
                    .Sum(entry => entry.Counts.Values.Sum()))
            },
            segments = qada.Segments.Select(segment => SegmentView(segment, qada, quiet)).ToArray(),
            recent = HistoryRows(qada).Take(RecentHistory).ToArray(),
            historyCount = qada.Entries.Count,
            plan = new {
                mode = qada.Plan.Mode,
                dailyCount = qada.Plan.DailyCount,
                finishBy = qada.Plan.FinishBy,
                distribution = qada.Plan.Distribution,
                restDays = qada.Plan.RestDays
            },
            todayPlan = TodayPlanView(TodayPlan(qada, today, shown, prayedToday)),
            reminders = new {
                enabled = qada.Reminders.Enabled,
                items = qada.Reminders.Items.Select(item => new { anchor = item.Anchor, time = item.Time, minutes = item.Minutes }).ToArray(),
                eachPrayer = qada.Reminders.EachPrayer,
                eachPrayerMinutes = qada.Reminders.EachPrayerMinutes
            },
            forecast = Forecast(qada, today, shown.Sum(bucket => (long)bucket.Remaining), quiet),
            activity = Activity(qada, today),
            milestone = Milestone(qada, today),
            lastAction
        };
    }

    // ---------- Backup ----------

    public const string BackupFormat = "prayadfree.qada";
    public const int BackupVersion = 1;
    private const int MaxBackupLength = 50_000_000;
    private const int MaxBackupEntries = 1_000_000;
    private static readonly string[] Sources = ["period", "estimate", "segmentEdit", "segmentRemove", "manual", "import", "margin", "edit", "tap", "revert"];

    /// <summary>The whole Qada state as a readable, versioned JSON document (independent of how the app stores it).</summary>
    public static string Export(QadaSettings qada, DateTime now) {
        static JsonObject Counts(Dictionary<string, int> counts) {
            var node = new JsonObject();
            foreach (var (id, value) in counts.Where(pair => pair.Value != 0)) node[id] = value;
            return node;
        }
        var segments = new JsonArray();
        foreach (var segment in qada.Segments) {
            segments.Add(new JsonObject {
                ["id"] = segment.Id, ["method"] = segment.Method, ["from"] = segment.From, ["to"] = segment.To,
                ["years"] = segment.Years, ["months"] = segment.Months, ["durationDays"] = segment.DurationDays, ["totalDays"] = segment.TotalDays,
                ["calendar"] = segment.Calendar, ["missedPercent"] = Counts(segment.MissedPercent),
                ["excusedDaysPerMonth"] = segment.ExcusedDaysPerMonth, ["otherExcusedDays"] = segment.OtherExcusedDays,
                ["overlapDaysExcluded"] = segment.OverlapDaysExcluded, ["note"] = segment.Note
            });
        }
        var entries = new JsonArray();
        foreach (var entry in qada.Entries) {
            entries.Add(new JsonObject {
                ["id"] = entry.Id, ["kind"] = entry.Kind, ["source"] = entry.Source, ["counts"] = Counts(entry.Counts),
                ["segmentId"] = entry.SegmentId, ["revertsId"] = entry.RevertsId, ["note"] = entry.Note,
                ["at"] = entry.At.ToString("o", CultureInfo.InvariantCulture), ["day"] = entry.Day
            });
        }
        var document = new JsonObject {
            ["format"] = BackupFormat,
            ["version"] = BackupVersion,
            ["exportedAt"] = now.ToString("o", CultureInfo.InvariantCulture),
            ["preferences"] = new JsonObject {
                ["preset"] = qada.Preferences.Preset, ["includeWitr"] = qada.Preferences.IncludeWitr,
                ["quietMode"] = qada.Preferences.QuietMode, ["showAsDays"] = qada.Preferences.ShowAsDays
            },
            ["plan"] = new JsonObject {
                ["mode"] = qada.Plan.Mode, ["dailyCount"] = qada.Plan.DailyCount, ["finishBy"] = qada.Plan.FinishBy,
                ["distribution"] = qada.Plan.Distribution, ["restDays"] = new JsonArray(qada.Plan.RestDays.Select(day => (JsonNode)day).ToArray())
            },
            ["reminders"] = new JsonObject {
                ["enabled"] = qada.Reminders.Enabled,
                ["items"] = new JsonArray(qada.Reminders.Items.Select(item => (JsonNode)new JsonObject {
                    ["anchor"] = item.Anchor, ["time"] = item.Time, ["minutes"] = item.Minutes
                }).ToArray()),
                ["eachPrayer"] = qada.Reminders.EachPrayer,
                ["eachPrayerMinutes"] = qada.Reminders.EachPrayerMinutes
            },
            ["segments"] = segments,
            ["entries"] = entries,
            ["nextId"] = qada.NextId
        };
        return document.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Strict restore: the whole document is checked before anything changes, and any problem rejects it with one
    /// message in the person's language. Nothing is merged: a valid backup replaces the Qada data as a whole.
    /// </summary>
    public static QadaSettings ReadBackup(string? json) {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBackupLength) throw Invalid("qadaErrorBackup");
        try {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            return ParseBackup(document.RootElement);
        } catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException or OverflowException or KeyNotFoundException) {
            if (error is QadaInputException { Key: not "qadaErrorBackup" }) throw;
            throw Invalid("qadaErrorBackup");
        }
    }

    private static QadaSettings ParseBackup(JsonElement root) {
        static QadaInputException Bad() => Invalid("qadaErrorBackup");
        static JsonElement Get(JsonElement node, string name, JsonValueKind kind) =>
            node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : throw Bad();
        static string Text(JsonElement node, string name, int max = 200) {
            var value = Get(node, name, JsonValueKind.String).GetString()!;
            return value.Length <= max ? value : throw Bad();
        }
        static string? OptionalText(JsonElement node, string name, int max) {
            if (!node.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
            if (value.ValueKind != JsonValueKind.String) throw Bad();
            var text = value.GetString()!;
            return text.Length <= max ? text : throw Bad();
        }
        static int Int(JsonElement node, string name, int min, int max) {
            var value = Get(node, name, JsonValueKind.Number);
            return value.TryGetInt32(out var number) && number >= min && number <= max ? number : throw Bad();
        }
        static bool Flag(JsonElement node, string name) =>
            node.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : throw Bad();
        static string Pick(string value, string[] allowed) => Array.IndexOf(allowed, value) >= 0 ? value : throw Bad();
        static Dictionary<string, int> CountsOf(JsonElement node, int min, int max) {
            if (node.ValueKind != JsonValueKind.Object) throw Bad();
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject()) {
                if (Array.IndexOf(Prayers, property.Name) < 0 || !property.Value.TryGetInt32(out var value) || value < min || value > max) throw Bad();
                if (value != 0) counts[property.Name] = value;
            }
            return counts;
        }
        static string Day(string value, bool allowEmpty) {
            if (allowEmpty && value.Length == 0) return value;
            return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? value : throw Bad();
        }

        if (Text(root, "format") != BackupFormat || Int(root, "version", 1, BackupVersion) < 1) throw Bad();

        var prefsNode = Get(root, "preferences", JsonValueKind.Object);
        var preferences = new QadaPreferences {
            Preset = Pick(Text(prefsNode, "preset"), Presets),
            IncludeWitr = Flag(prefsNode, "includeWitr"),
            QuietMode = Flag(prefsNode, "quietMode"),
            ShowAsDays = Flag(prefsNode, "showAsDays")
        };

        var planNode = Get(root, "plan", JsonValueKind.Object);
        var restDays = new SortedSet<int>();
        foreach (var day in Get(planNode, "restDays", JsonValueKind.Array).EnumerateArray()) {
            restDays.Add(day.TryGetInt32(out var number) && number is >= 0 and <= 6 ? number : throw Bad());
        }
        if (restDays.Count == 7) throw Bad();
        var plan = new QadaPlan {
            Mode = Pick(Text(planNode, "mode"), PlanModes),
            DailyCount = Int(planNode, "dailyCount", 1, MaxDailyPlan),
            FinishBy = Day(Text(planNode, "finishBy"), allowEmpty: true),
            Distribution = Pick(Text(planNode, "distribution"), Distributions),
            RestDays = restDays.ToList()
        };

        // Reminders were added after the first backups: absent means off.
        var reminders = new QadaReminders();
        if (root.TryGetProperty("reminders", out var remindersNode)) {
            reminders = new QadaReminders {
                Enabled = Flag(remindersNode, "enabled"),
                Items = ReadReminderItems(Get(remindersNode, "items", JsonValueKind.Array)) ?? throw Bad(),
                // Added later again: older backups have neither field.
                EachPrayer = remindersNode.TryGetProperty("eachPrayer", out _) && Flag(remindersNode, "eachPrayer"),
                EachPrayerMinutes = remindersNode.TryGetProperty("eachPrayerMinutes", out var eachMinutes)
                    ? (eachMinutes.TryGetInt32(out var value) && value is >= 0 and <= 240 ? value : throw Bad())
                    : 15
            };
        }

        var segments = new List<QadaSegment>();
        var segmentIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in Get(root, "segments", JsonValueKind.Array).EnumerateArray()) {
            var from = Day(Text(node, "from", 10), allowEmpty: true);
            var to = Day(Text(node, "to", 10), allowEmpty: true);
            if ((from.Length == 0) != (to.Length == 0) || (from.Length > 0 && string.CompareOrdinal(from, to) > 0)) throw Bad();
            var excused = Get(node, "excusedDaysPerMonth", JsonValueKind.Number).GetDouble();
            if (excused is < 0 or > 30 || double.IsNaN(excused)) throw Bad();
            var segment = new QadaSegment {
                Id = Text(node, "id", 40),
                Method = Pick(Text(node, "method"), ["full", "estimate"]),
                From = from,
                To = to,
                Years = Int(node, "years", 0, 120),
                Months = Int(node, "months", 0, 1440),
                DurationDays = Int(node, "durationDays", 0, 44000),
                TotalDays = Int(node, "totalDays", 0, 44000),
                Calendar = Pick(Text(node, "calendar"), ["gregorian", "hijri"]),
                MissedPercent = CountsOf(Get(node, "missedPercent", JsonValueKind.Object), 0, 100),
                ExcusedDaysPerMonth = excused,
                OtherExcusedDays = Int(node, "otherExcusedDays", 0, 44000),
                OverlapDaysExcluded = Int(node, "overlapDaysExcluded", 0, 44000),
                Note = OptionalText(node, "note", 200)
            };
            if (segment.Id.Length == 0 || !segmentIds.Add(segment.Id)) throw Bad();
            segments.Add(segment);
        }

        var entriesNode = Get(root, "entries", JsonValueKind.Array);
        if (entriesNode.GetArrayLength() > MaxBackupEntries) throw Bad();
        var entries = new List<QadaEntry>(entriesNode.GetArrayLength());
        var entryIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in entriesNode.EnumerateArray()) {
            var at = DateTime.Parse(Text(node, "at", 40), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            var entry = new QadaEntry {
                Id = Text(node, "id", 40),
                Kind = Pick(Text(node, "kind"), ["owed", "prayed"]),
                Source = Pick(Text(node, "source"), Sources),
                Counts = CountsOf(Get(node, "counts", JsonValueKind.Object), -MaxCount, MaxCount),
                SegmentId = OptionalText(node, "segmentId", 40),
                RevertsId = OptionalText(node, "revertsId", 40),
                Note = OptionalText(node, "note", 200),
                At = DateTime.SpecifyKind(at, DateTimeKind.Utc),
                Day = Day(Text(node, "day", 10), allowEmpty: false)
            };
            if (entry.Id.Length == 0 || !entryIds.Add(entry.Id)) throw Bad();
            entries.Add(entry);
        }
        // A revert must point at an entry in the same backup.
        if (entries.Any(entry => entry.RevertsId is not null && !entryIds.Contains(entry.RevertsId))) throw Bad();

        var highest = entries.Select(entry => NumericId(entry.Id)).Concat(segments.Select(segment => NumericId(segment.Id))).DefaultIfEmpty(0).Max();
        var nextId = Int(root, "nextId", 1, int.MaxValue);
        return new QadaSettings {
            Entries = entries, Segments = segments, Preferences = preferences, Plan = plan, Reminders = reminders,
            NextId = (int)Math.Max(nextId, Math.Min(highest + 1, int.MaxValue))
        };
    }

    private static object BackupSummary(QadaSettings qada, string? exportedAt) {
        var buckets = Buckets(qada);
        return new {
            exportedAt,
            entries = qada.Entries.Count,
            segments = qada.Segments.Count,
            owed = buckets.Sum(bucket => (long)bucket.Owed),
            prayed = buckets.Sum(bucket => (long)bucket.Prayed),
            remaining = buckets.Sum(bucket => (long)bucket.Remaining)
        };
    }

    private static string? ExportedAt(string? json) {
        try {
            using var document = JsonDocument.Parse(json ?? "", new JsonDocumentOptions { MaxDepth = 16 });
            return document.RootElement.TryGetProperty("exportedAt", out var at) && at.ValueKind == JsonValueKind.String ? at.GetString() : null;
        } catch (JsonException) {
            return null;
        }
    }

    // ---------- Activity ----------

    /// <summary>Days shown in the home-widget activity heatmap (26 weeks).</summary>
    public const int ActivityDays = 182;

    /// <summary>Days sent to the Qada page: a full year of weeks (53), so its Year view can show twelve whole months.</summary>
    public const int ActivityPageDays = 371;

    /// <summary>Prayers made up per local day for the last <see cref="ActivityPageDays"/> days, oldest first (never below 0).</summary>
    private static object Activity(QadaSettings qada, DateTime today) {
        var from = today.AddDays(1 - ActivityPageDays);
        var counts = new long[ActivityPageDays];
        foreach (var entry in qada.Entries) {
            if (entry.Kind != "prayed" || !DateTime.TryParseExact(entry.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            var index = (int)(day - from).TotalDays;
            if (index is >= 0 and < ActivityPageDays) counts[index] += entry.Counts.Values.Sum(value => (long)value);
        }
        return new { from = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), counts = counts.Select(count => (int)Math.Clamp(count, 0, int.MaxValue)).ToArray() };
    }

    // ---------- Forecast ----------

    /// <summary>Days of making up needed before a forecast is shown, so a single busy day never sets the pace.</summary>
    public const int ForecastMinDays = 14;

    /// <summary>
    /// "At your recent pace you could finish around …", as a range from the last 14 and the last 30 days.
    /// Null until there are <see cref="ForecastMinDays"/> days of history, when nothing is left, when nothing was
    /// prayed recently, or in quiet mode. It only ever says when, never how far behind.
    /// </summary>
    private static object? Forecast(QadaSettings qada, DateTime today, long remaining, bool quiet) {
        if (quiet || remaining <= 0) return null;
        var perDay = new Dictionary<DateTime, long>();
        DateTime? first = null;
        foreach (var entry in qada.Entries) {
            if (entry.Kind != "prayed" || !DateTime.TryParseExact(entry.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            var net = entry.Counts.Values.Sum(value => (long)value);
            perDay[day] = perDay.GetValueOrDefault(day) + net;
            if (net > 0 && (first is null || day < first)) first = day;
        }
        if (first is null || (today - first.Value).TotalDays + 1 < ForecastMinDays) return null;
        double Pace(int days) {
            // Count only days the tracker existed, so a new user is not averaged over empty weeks.
            var window = (int)Math.Min(days, (today - first!.Value).TotalDays + 1);
            var sum = perDay.Where(pair => pair.Key <= today && pair.Key > today.AddDays(-window)).Sum(pair => pair.Value);
            return Math.Max(sum, 0) / (double)window;
        }
        var paces = new[] { Pace(14), Pace(30) }.Where(pace => pace > 0).ToArray();
        if (paces.Length == 0) return null;
        // Beyond a century the figure means nothing; say nothing rather than a far-off date.
        var spans = paces.Select(pace => Math.Ceiling(remaining / pace)).Where(days => days <= 36500).ToArray();
        if (spans.Length == 0) return null;
        string Date(double days) => today.AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new { from = Date(spans.Min()), to = Date(spans.Max()), pacePerDay = Math.Round(paces.Max(), 1) };
    }

    // ---------- OS home-screen widget ----------

    /// <summary>What the native qada widget shows, in the person's language. Never what is owed in quiet mode.</summary>
    public sealed record WidgetView(string Today, string TodayLabel, string Remaining, IReadOnlyList<WidgetPrayerRow> Rows, string NextPrayerId, string NextPrayerName);

    public static WidgetView Widget(QadaSettings? stored, DateTime today, string language) {
        var qada = Normalize(stored);
        var enabled = Enabled(qada).ToHashSet(StringComparer.Ordinal);
        var shown = Buckets(qada).Where(bucket => enabled.Contains(bucket.Id)).ToArray();
        var prayedToday = PrayedOn(qada, DateOnly.FromDateTime(today));
        var plan = TodayPlan(qada, today.Date, shown, prayedToday);
        var active = plan is { Rest: false, Finished: false, Expired: false } && plan.Counts.Count > 0 ? plan : null;
        string Name(string id) => WebCatalog.Translate(language, id);
        string N(long value) => value.ToString(CultureInfo.InvariantCulture);
        if (shown.All(bucket => bucket.Owed == 0 && bucket.Prayed == 0)) {
            return new WidgetView("0", WebCatalog.Translate(language, "qadaWidgetEmpty"), "", [], "", "");
        }
        var rows = active is null ? [] : Prayers.Where(id => active.Counts.GetValueOrDefault(id) > 0).Select(id => {
            var count = active.Counts[id];
            var done = prayedToday.GetValueOrDefault(id) >= count;
            return new WidgetPrayerRow { Id = id, Name = Name(id), Time = done ? $"{N(count)} ✓" : $"{N(Math.Max(0, prayedToday.GetValueOrDefault(id)))} / {N(count)}", IsNext = done };
        }).ToArray();
        var total = active?.Counts.Values.Sum() ?? 0;
        var todayText = active is null ? N(Math.Max(0, prayedToday.Values.Sum())) : active.Complete ? $"{N(total)} ✓" : $"{N(active.Done)} / {N(total)}";
        var next = active is not null
            ? rows.FirstOrDefault(row => !row.IsNext)?.Id ?? ""
            : shown.FirstOrDefault(bucket => bucket.Id != "witr" && bucket.Remaining > 0)?.Id ?? "";
        var remaining = shown.Sum(bucket => (long)bucket.Remaining);
        var remainingText = qada.Preferences.QuietMode || remaining == 0 ? "" : WebCatalog.Translate(language, "qadaRemainingPrayers").Replace("{n}", N(remaining));
        return new WidgetView(todayText, WebCatalog.Translate(language, active is null ? "qadaWidgetToday" : "qadaWidgetPlan"), remainingText, rows,
            next, next == "" ? "" : Name(next));
    }

    /// <summary>
    /// What the tracker's Home cards show (QadaWidgets.tsx), for home-screen and board widgets: the same numbers as
    /// the tracker, and in quiet mode nothing that is owed.
    /// </summary>
    public static WidgetQadaData WidgetCards(QadaSettings? stored, DateTime today, string language) {
        var qada = Normalize(stored);
        string T(string key) => WebCatalog.Translate(language, key);
        string Fill(string key, long n) => T(key).Replace("{n}", n.ToString(CultureInfo.InvariantCulture));
        var enabled = Enabled(qada).ToHashSet(StringComparer.Ordinal);
        var shown = Buckets(qada).Where(bucket => enabled.Contains(bucket.Id)).ToArray();
        var prayedToday = PrayedOn(qada, DateOnly.FromDateTime(today));
        var plan = TodayPlan(qada, today.Date, shown, prayedToday);
        var quiet = qada.Preferences.QuietMode;
        var owed = shown.Sum(bucket => (long)bucket.Owed);
        var remaining = shown.Sum(bucket => (long)bucket.Remaining);
        var prayed = shown.Sum(bucket => (long)bucket.Prayed);
        var finished = !quiet && owed > 0 && remaining == 0;
        var showPrayed = quiet || owed == 0;
        var headline = finished ? T("qadaWidgetFinished")
            : showPrayed ? Fill("qadaPrayedTotal", prayed)
            : qada.Preferences.ShowAsDays ? Fill("qadaRemainingDays", shown.Select(bucket => bucket.Remaining).DefaultIfEmpty(0).Max())
            : Fill("qadaRemainingPrayers", remaining);
        var week = Math.Max(0, qada.Entries.Where(entry => entry.Kind == "prayed" && InLastDays(entry.Day, today, 7)).Sum(entry => (long)entry.Counts.Values.Sum()));
        var state = plan is null || plan.Mode == "none" ? "none" : plan.Finished ? "finished" : plan.Rest ? "rest" : plan.Expired ? "expired" : "active";
        var active = state == "active" && plan!.Counts.Count > 0 ? plan : null;
        var total = active?.Counts.Values.Sum() ?? 0;
        var from = today.Date.AddDays(1 - ActivityDays);
        var activity = new long[ActivityDays];
        foreach (var entry in qada.Entries) {
            if (entry.Kind != "prayed" || !DateTime.TryParseExact(entry.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
            var index = (int)(day - from).TotalDays;
            if (index is >= 0 and < ActivityDays) activity[index] += entry.Counts.Values.Sum(value => (long)value);
        }
        return new WidgetQadaData {
            HasData = qada.Entries.Count > 0 || qada.Segments.Count > 0,
            Quiet = quiet,
            Prayers = shown.Select(bucket => new WidgetQadaPrayer {
                Id = bucket.Id,
                Name = T(bucket.Id),
                Owed = quiet ? null : bucket.Owed,
                Prayed = bucket.Prayed,
                PrayedToday = prayedToday.GetValueOrDefault(bucket.Id),
                Planned = active?.Counts.GetValueOrDefault(bucket.Id) ?? 0
            }).ToArray(),
            Headline = headline,
            Finished = finished,
            PrayedTotal = showPrayed ? "" : Fill("qadaPrayedTotal", prayed),
            PrayedThisWeek = Fill("qadaPrayedThisWeek", week),
            PrayedToday = Fill("qadaPrayedTodayCount", prayedToday.Values.Sum()),
            FullDayLabel = T("qadaFullDay"),
            EmptyText = T("qadaWidgetEmpty"),
            PlanState = state,
            PlanProgress = active is null || total <= 0 ? "" : active.Complete ? $"{total} ✓" : $"{active.Done} / {total}",
            PlanComplete = active?.Complete == true,
            PlanMessage = state switch {
                "none" => T("qadaWidgetNoPlan"),
                "finished" => T("qadaWidgetFinished"),
                "rest" => T("qadaRestDay"),
                "expired" => T("qadaPlanExpired"),
                _ => ""
            },
            ActivityFrom = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Activity = activity.Select(count => (int)Math.Clamp(count, 0, int.MaxValue)).ToArray()
        };
    }

    // ---------- Milestones ----------

    /// <summary>Days made up are counted in whole days of the five prayers; a year is 365 of them.</summary>
    public const int MilestoneEvery = 30;
    public const int MilestoneYear = 365;
    private const int MilestoneRecentDays = 14;

    /// <summary>
    /// The latest gentle marker: the first full day made up, then every 30 days, and every year. A day counts once
    /// each of the five prayers has one more made up (Witr is not needed). Undo and revert count back, and the date
    /// is when the marker was last reached. Never a streak and never anything about what is owed.
    /// </summary>
    private static object? Milestone(QadaSettings qada, DateTime today) {
        var fard = Prayers.Where(id => id != "witr").ToArray();
        var running = fard.ToDictionary(id => id, _ => 0L);
        var marker = 0L;
        string? reachedOn = null;
        foreach (var entry in qada.Entries.Where(entry => entry.Kind == "prayed").OrderBy(entry => entry.At)) {
            foreach (var id in fard) running[id] += entry.Counts.GetValueOrDefault(id);
            var days = Math.Max(0, running.Values.Min());
            var reached = MilestoneFor(days);
            if (reached > marker) reachedOn = entry.Day;
            marker = reached;
        }
        if (marker == 0 || reachedOn is null) return null;
        var on = DateTime.ParseExact(reachedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        return new {
            days = marker,
            years = marker % MilestoneYear == 0 ? marker / MilestoneYear : 0,
            reachedOn,
            recent = (today.Date - on.Date).TotalDays is >= 0 and <= MilestoneRecentDays
        };
    }

    private static long MilestoneFor(long days) {
        if (days <= 0) return 0;
        var best = days >= MilestoneEvery ? days / MilestoneEvery * MilestoneEvery : 1;
        var years = days / MilestoneYear * MilestoneYear;
        return Math.Max(best, years);
    }

    // ---------- Reminders ----------

    public static readonly string[] ReminderAnchors = ["time", "fajr", "dhuhr", "asr", "maghrib", "isha"];
    public const int MaxReminders = 3;
    /// <summary>The reminder sound: a soft double knock. Native hosts ship <see cref="ReminderSoundFile"/>; the browser plays it by id.</summary>
    public const string ReminderSoundId = "qada_soft_knock";
    public const string ReminderSoundFile = "qada_soft_knock.wav";
    /// <summary>Marks a qada reminder notification, so hosts can play the knock and open the tracker when tapped.</summary>
    public const string ReminderReturningData = "qada.reminder";

    private static QadaSettings SetReminders(QadaSettings qada, JsonElement payload) {
        var reminders = qada.Reminders;
        if (Bool(payload, "enabled") is { } enabled) reminders = reminders with { Enabled = enabled };
        if (Bool(payload, "eachPrayer") is { } eachPrayer) reminders = reminders with { EachPrayer = eachPrayer };
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("eachPrayerMinutes", out var eachMinutes) && eachMinutes.ValueKind != JsonValueKind.Null) {
            if (!eachMinutes.TryGetInt32(out var minutes) || minutes is < 0 or > 240) throw Invalid("qadaErrorReminder");
            reminders = reminders with { EachPrayerMinutes = minutes };
        }
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("items", out var items) && items.ValueKind != JsonValueKind.Null) {
            reminders = reminders with { Items = ReadReminderItems(items) ?? throw Invalid("qadaErrorReminder") };
        }
        return reminders.Enabled == qada.Reminders.Enabled && reminders.Items.SequenceEqual(qada.Reminders.Items) &&
            reminders.EachPrayer == qada.Reminders.EachPrayer && reminders.EachPrayerMinutes == qada.Reminders.EachPrayerMinutes
            ? qada : qada with { Reminders = reminders };
    }

    /// <summary>Null when anything is out of range (also used for backups).</summary>
    private static List<QadaReminderItem>? ReadReminderItems(JsonElement items) {
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > MaxReminders) return null;
        var list = new List<QadaReminderItem>();
        foreach (var node in items.EnumerateArray()) {
            if (node.ValueKind != JsonValueKind.Object) return null;
            var anchor = node.TryGetProperty("anchor", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()! : "";
            if (Array.IndexOf(ReminderAnchors, anchor) < 0) return null;
            var item = new QadaReminderItem { Anchor = anchor };
            if (anchor == "time") {
                var time = node.TryGetProperty("time", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()! : "";
                if (!TimeOnly.TryParseExact(time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return null;
                item = item with { Time = time };
            } else {
                if (!node.TryGetProperty("minutes", out var m) || !m.TryGetInt32(out var minutes) || minutes is < 0 or > 240) return null;
                item = item with { Minutes = minutes };
            }
            list.Add(item);
        }
        return list;
    }

    /// <summary>One reminder to show: when (in the clock of the <see cref="PrayerDay"/> it was made from) and what it says.</summary>
    /// <remarks><see cref="Prayer"/> is set for an "after each prayer" reminder: the prayer whose qada it suggests.</remarks>
    public sealed record ReminderAlert(int Index, DateTime Time, string Title, string Body, string? Prayer = null);

    /// <summary>Prayers an "after each prayer" reminder can follow (Witr has no time of its own).</summary>
    public static readonly string[] ReminderPrayers = ["fajr", "dhuhr", "asr", "maghrib", "isha"];
    /// <summary>Index of the first "after each prayer" reminder; the fixed ones use 0 … <see cref="MaxReminders"/> − 1.</summary>
    public const int EachPrayerIndexBase = 10;

    private static bool HasReminders(QadaReminders reminders) => reminders.Enabled && (reminders.Items.Count > 0 || reminders.EachPrayer);

    /// <summary>The reminder notification's returning data; an "after each prayer" one names its prayer ("qada.reminder:fajr").</summary>
    public static string ReminderData(string? prayer) => prayer is null ? ReminderReturningData : $"{ReminderReturningData}:{prayer}";

    public static bool IsReminderData(string? data) =>
        data is not null && (data == ReminderReturningData || data.StartsWith(ReminderReturningData + ":", StringComparison.Ordinal));

    /// <summary>The prayer an "after each prayer" reminder is for, or null.</summary>
    public static string? ReminderPrayer(string? data) {
        if (!IsReminderData(data) || data!.Length <= ReminderReturningData.Length + 1) return null;
        var prayer = data[(ReminderReturningData.Length + 1)..];
        return Array.IndexOf(ReminderPrayers, prayer) >= 0 ? prayer : null;
    }

    private static Dictionary<string, int> PrayedOn(QadaSettings qada, DateOnly date) {
        var day = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Prayers.ToDictionary(id => id, id => qada.Entries
            .Where(entry => entry.Kind == "prayed" && entry.Day == day)
            .Sum(entry => entry.Counts.TryGetValue(id, out var count) ? count : 0));
    }

    /// <summary>
    /// Prayers that get an "after each prayer" reminder on <paramref name="date"/>: those still with something to
    /// make up. With a plan, today only those today's suggestion includes and that are not done yet.
    /// </summary>
    private static string[] EachPrayerDue(QadaSettings qada, DateOnly date, DateOnly today) {
        if (!qada.Reminders.EachPrayer) return [];
        var enabled = Enabled(qada).ToHashSet(StringComparer.Ordinal);
        var shown = Buckets(qada).Where(bucket => enabled.Contains(bucket.Id)).ToArray();
        var remaining = shown.ToDictionary(bucket => bucket.Id, bucket => bucket.Remaining);
        var due = ReminderPrayers.Where(id => remaining.GetValueOrDefault(id) > 0).ToArray();
        if (date != today || qada.Plan.Mode == "none") return due;
        var prayedToday = PrayedOn(qada, today);
        if (TodayPlan(qada, today.ToDateTime(TimeOnly.MinValue), shown, prayedToday) is not { Counts.Count: > 0 } plan) return due;
        return due.Where(id => plan.Counts.GetValueOrDefault(id) > prayedToday.GetValueOrDefault(id)).ToArray();
    }

    /// <summary>
    /// Today's (or a later day's) qada reminders. None when reminders are off, when everything estimated is made up,
    /// on a rest day, or (for today) once today's plan is done. The text never mentions what was missed.
    /// Fixed times are read on the same clock as the day's prayer times.
    /// </summary>
    public static IReadOnlyList<ReminderAlert> ReminderAlerts(QadaSettings? stored, PrayerDay day, DateOnly today, string language) {
        var qada = Normalize(stored);
        if (!HasReminders(qada.Reminders) || day.Date < today) return [];
        if (ReminderState(qada, day.Date, today) != "on") return [];
        var title = WebCatalog.Translate(language, "qadaTitle");
        var body = WebCatalog.Translate(language, qada.Plan.Mode == "none" ? "qadaReminderBody" : "qadaReminderBodyPlan");
        var alerts = new List<ReminderAlert>();
        for (var index = 0; index < qada.Reminders.Items.Count; index++) {
            var item = qada.Reminders.Items[index];
            DateTime? at = item.Anchor == "time"
                ? TimeOnly.TryParseExact(item.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? day.Date.ToDateTime(time) : null
                : PrayerTime(day, item.Anchor) is { } prayerAt && prayerAt != default ? prayerAt.AddMinutes(item.Minutes) : null;
            if (at is { } value && value != default) alerts.Add(new ReminderAlert(index, value, title, body));
        }
        foreach (var prayer in EachPrayerDue(qada, day.Date, today)) {
            var prayerTime = PrayerTime(day, prayer);
            if (prayerTime == default) continue;
            var name = WebCatalog.Translate(language, $"prayer_{char.ToUpperInvariant(prayer[0])}{prayer[1..]}");
            alerts.Add(new ReminderAlert(
                EachPrayerIndexBase + Array.IndexOf(ReminderPrayers, prayer),
                prayerTime.AddMinutes(qada.Reminders.EachPrayerMinutes),
                string.Format(CultureInfo.InvariantCulture, WebCatalog.Translate(language, "qadaReminderPrayerTitle"), name),
                string.Format(CultureInfo.InvariantCulture, WebCatalog.Translate(language, "qadaReminderPrayerBody"), name),
                prayer));
        }
        return alerts.OrderBy(alert => alert.Time).ToArray();
    }

    /// <summary>
    /// Everything that changes which reminders are scheduled. Native hosts reschedule notifications when this changes,
    /// so it moves only when reminders, rest days, "today's plan is done" or "all made up" change, not on every tap.
    /// </summary>
    public static string ReminderScheduleKey(AppSettings settings, DateTime utcNow) {
        var qada = Normalize(settings.Qada);
        if (!HasReminders(qada.Reminders)) return "off";
        var today = DateOnly.FromDateTime(LocationClock.Now(settings, DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)));
        var items = string.Join(',', qada.Reminders.Items.Select(item => $"{item.Anchor}:{item.Time}:{item.Minutes}"));
        var each = qada.Reminders.EachPrayer
            ? $"each:{qada.Reminders.EachPrayerMinutes}:{string.Join('+', EachPrayerDue(qada, today, today))}/{string.Join('+', EachPrayerDue(qada, today.AddDays(1), today))}"
            : "each:off";
        return $"{items}|{each}|{qada.Plan.Mode}|{today:yyyyMMdd}:{ReminderState(qada, today, today)}|{ReminderState(qada, today.AddDays(1), today)}";
    }

    private static DateTime PrayerTime(PrayerDay day, string prayer) => prayer switch {
        "fajr" => day.Timings.Fajr,
        "dhuhr" => day.Timings.Dhuhr,
        "asr" => day.Timings.Asr,
        "maghrib" => day.Timings.Maghrib,
        "isha" => day.Timings.Isha,
        _ => default
    };

    private static string ReminderState(QadaSettings qada, DateOnly date, DateOnly today) {
        var buckets = Buckets(qada);
        var enabled = Enabled(qada).ToHashSet(StringComparer.Ordinal);
        var shown = buckets.Where(bucket => enabled.Contains(bucket.Id)).ToArray();
        if (shown.All(bucket => bucket.Remaining == 0)) return "finished";
        if (qada.Plan.Mode != "none" && qada.Plan.RestDays.Contains((int)date.DayOfWeek)) return "rest";
        if (date == today && qada.Plan.Mode != "none") {
            if (TodayPlan(qada, today.ToDateTime(TimeOnly.MinValue), shown, PrayedOn(qada, today)) is { Complete: true }) return "done";
        }
        return "on";
    }

    // ---------- Plan ----------

    private static QadaSettings SetPlan(QadaSettings qada, JsonElement payload, Ctx ctx) {
        var plan = qada.Plan;
        if (CorePayload.String(payload, "mode") is { } mode) plan = plan with { Mode = Choice(mode, PlanModes) };
        if (CorePayload.String(payload, "distribution") is { } distribution) plan = plan with { Distribution = Choice(distribution, Distributions) };
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("dailyCount", out var daily) && daily.ValueKind != JsonValueKind.Null) {
            if (daily.ValueKind != JsonValueKind.Number || !daily.TryGetDouble(out var number) || number is < 1 or > MaxDailyPlan) throw Invalid("qadaErrorPlanDaily");
            plan = plan with { DailyCount = (int)Math.Floor(number) };
        }
        if (CorePayload.String(payload, "finishBy") is { Length: > 0 } finishBy) {
            var date = ParseDate(finishBy, "finishBy");
            if (date <= ctx.Today) throw Invalid("qadaErrorPlanDate");
            if (date > ctx.Today.AddYears(100)) throw Invalid("qadaErrorPeriodTooLong");
            plan = plan with { FinishBy = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
        }
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("restDays", out var rest) && rest.ValueKind != JsonValueKind.Null) {
            if (rest.ValueKind != JsonValueKind.Array) throw Invalid("qadaErrorInvalid");
            var days = new SortedSet<int>();
            foreach (var item in rest.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out var day) || day is < 0 or > 6) throw Invalid("qadaErrorInvalid");
                days.Add(day);
            }
            if (days.Count == 7) throw Invalid("qadaErrorPlanRest");
            plan = plan with { RestDays = days.ToList() };
        }
        // A finish-by plan needs a date ahead; one that has passed is renewed when the plan is saved again.
        if (plan.Mode == "finishBy" && (string.IsNullOrEmpty(plan.FinishBy) || ParseDate(plan.FinishBy, "finishBy") <= ctx.Today)) throw Invalid("qadaErrorPlanDate");
        return SamePlan(plan, qada.Plan) ? qada : qada with { Plan = plan };
    }

    private static bool SamePlan(QadaPlan a, QadaPlan b) =>
        a.Mode == b.Mode && a.DailyCount == b.DailyCount && a.FinishBy == b.FinishBy && a.Distribution == b.Distribution && a.RestDays.SequenceEqual(b.RestDays);

    private static string Choice(string value, string[] allowed) => Array.IndexOf(allowed, value) >= 0 ? value : throw Invalid("qadaErrorInvalid");

    /// <summary>
    /// Today's suggestion. It is worked out from what remained at the start of today, so it stays the same all day
    /// while the person prays, and nothing from earlier days is ever added to it.
    /// </summary>
    private static PlanDay? TodayPlan(QadaSettings qada, DateTime today, IReadOnlyList<Bucket> shown, Dictionary<string, int> prayedToday) {
        var plan = qada.Plan;
        if (plan.Mode == "none") return null;
        var start = shown.ToDictionary(bucket => bucket.Id,
            bucket => Math.Max(bucket.Owed - Math.Max(bucket.Prayed - Math.Max(prayedToday[bucket.Id], 0), 0), 0));
        var total = start.Values.Sum(value => (long)value);
        var rest = plan.RestDays.Contains((int)today.DayOfWeek);
        int? daysLeft = null;
        var expired = false;
        var counts = new Dictionary<string, int>();
        if (total > 0 && !rest) {
            switch (plan.Mode) {
                case "eachFard":
                    counts = start.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, _ => 1);
                    break;
                case "daily":
                    counts = Distribute(plan.DailyCount, start, plan.Distribution);
                    break;
                case "finishBy":
                    var end = DateTime.TryParseExact(plan.FinishBy, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : today.AddDays(-1);
                    if (end < today) { expired = true; break; }
                    var left = 0;
                    for (var day = today; day <= end; day = day.AddDays(1)) if (!plan.RestDays.Contains((int)day.DayOfWeek)) left++;
                    left = Math.Max(left, 1);
                    daysLeft = left;
                    counts = plan.Distribution == "largest"
                        ? Distribute((long)Math.Ceiling(total / (double)left), start, "largest")
                        : start.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, pair => (int)Math.Ceiling(pair.Value / (double)left));
                    break;
            }
        }
        return new PlanDay(plan.Mode, rest, expired, total == 0, daysLeft, counts,
            counts.Sum(pair => Math.Min(Math.Max(prayedToday.GetValueOrDefault(pair.Key), 0), pair.Value)),
            counts.Count > 0 && counts.All(pair => prayedToday.GetValueOrDefault(pair.Key) >= pair.Value));
    }

    private sealed record PlanDay(string Mode, bool Rest, bool Expired, bool Finished, int? DaysLeft, Dictionary<string, int> Counts, int Done, bool Complete);

    private static object? TodayPlanView(PlanDay? day) => day is null ? null : new {
        mode = day.Mode,
        rest = day.Rest,
        expired = day.Expired,
        finished = day.Finished,
        daysLeft = day.DaysLeft,
        total = day.Counts.Values.Sum(),
        counts = day.Counts,
        done = day.Done,
        complete = day.Complete
    };

    /// <summary>Spreads <paramref name="amount"/> over the prayers that still have something left.</summary>
    private static Dictionary<string, int> Distribute(long amount, Dictionary<string, int> start, string distribution) {
        var open = Prayers.Where(id => start.GetValueOrDefault(id) > 0).ToArray();
        var result = open.ToDictionary(id => id, _ => 0);
        var total = open.Sum(id => (long)start[id]);
        amount = Math.Clamp(amount, 0, total);
        if (amount == 0) return result;
        if (distribution == "largest") {
            // One at a time to whichever prayer has the most left after what is already planned for today.
            for (var i = 0; i < amount; i++) {
                var pick = open.MaxBy(id => start[id] - result[id])!;
                result[pick]++;
            }
        } else {
            // In proportion to what is left; the rounding remainder goes to the largest fractions.
            var shares = open.Select(id => (Id: id, Exact: amount * (double)start[id] / total)).ToArray();
            foreach (var share in shares) result[share.Id] = Math.Min((int)Math.Floor(share.Exact), start[share.Id]);
            var rest = amount - result.Values.Sum(value => (long)value);
            foreach (var share in shares.OrderByDescending(share => share.Exact - Math.Floor(share.Exact)).ThenByDescending(share => start[share.Id])) {
                if (rest <= 0) break;
                if (result[share.Id] < start[share.Id]) { result[share.Id]++; rest--; }
            }
        }
        return result.Where(pair => pair.Value > 0).ToDictionary(pair => pair.Key, pair => pair.Value);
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
