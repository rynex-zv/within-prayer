using System.Collections.Generic;

namespace WithinPrayer.Core.Models;

/// <summary>
/// Qada (missed prayers) tracker. Totals are never stored: they are always derived from <see cref="Entries"/>,
/// an append-mostly ledger, so history, undo and revert work the same everywhere.
/// </summary>
public sealed record QadaSettings {
    public List<QadaEntry> Entries { get; init; } = new();
    /// <summary>Periods of life registered by date range (full or estimated). Each one owns the entries tagged with its id.</summary>
    public List<QadaSegment> Segments { get; init; } = new();
    public QadaPreferences Preferences { get; init; } = new();
    public QadaPlan Plan { get; init; } = new();
    public QadaReminders Reminders { get; init; } = new();
    /// <summary>Next numeric id for entries and segments; ids stay unique after removals.</summary>
    public int NextId { get; init; } = 1;
}

/// <summary>One ledger row. Counts are keyed by prayer id (fajr, dhuhr, asr, maghrib, isha, witr) and may be negative.</summary>
public sealed record QadaEntry {
    public string Id { get; init; } = "";
    /// <summary>"owed" adds to what is owed (negative lowers it); "prayed" records prayers made up.</summary>
    public string Kind { get; init; } = "owed";
    /// <summary>period, estimate, segmentEdit, segmentRemove, manual, import, margin, edit, tap, revert.</summary>
    public string Source { get; init; } = "manual";
    public Dictionary<string, int> Counts { get; init; } = new();
    public string? SegmentId { get; init; }
    public string? RevertsId { get; init; }
    public string? Note { get; init; }
    /// <summary>UTC time of the change (last change for a coalesced daily tap entry).</summary>
    public DateTime At { get; init; }
    /// <summary>Local date (yyyy-MM-dd, location time zone) the entry belongs to.</summary>
    public string Day { get; init; } = "";
}

public sealed record QadaSegment {
    public string Id { get; init; } = "";
    /// <summary>"full" (every prayer missed) or "estimate" (a share of each prayer missed).</summary>
    public string Method { get; init; } = "full";
    /// <summary>Inclusive first and last day (yyyy-MM-dd, Gregorian). Empty for a duration, which has no dates.</summary>
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    /// <summary>Duration as entered (years, months, days); used when From/To are empty.</summary>
    public int Years { get; init; }
    public int Months { get; init; }
    public int DurationDays { get; init; }
    /// <summary>Length of an undated duration in days, measured with the chosen calendar when it was entered.</summary>
    public int TotalDays { get; init; }
    /// <summary>Calendar the person used to enter it ("gregorian" or "hijri"); display only.</summary>
    public string Calendar { get; init; } = "gregorian";
    /// <summary>Percent missed per prayer id (0–100). Full segments use 100 for each included prayer.</summary>
    public Dictionary<string, int> MissedPercent { get; init; } = new();
    /// <summary>Average days per month not owed (e.g. menstruation). Optional helper, 0 when unused.</summary>
    public double ExcusedDaysPerMonth { get; init; }
    /// <summary>Other days not owed (e.g. postpartum). Optional helper.</summary>
    public int OtherExcusedDays { get; init; }
    /// <summary>Days removed because the person chose to trim the overlap with earlier periods.</summary>
    public int OverlapDaysExcluded { get; init; }
    public string? Note { get; init; }
}

public sealed record QadaPreferences {
    /// <summary>"none", "hanafi", "shafii", "maliki", "hanbali" or "custom". Suggestions only.</summary>
    public string Preset { get; init; } = "none";
    public bool IncludeWitr { get; init; }
    /// <summary>Hides every owed/remaining figure; only prayed counts are shown.</summary>
    public bool QuietMode { get; init; }
    /// <summary>Show what remains as days of prayer instead of prayer counts.</summary>
    public bool ShowAsDays { get; init; } = true;
}

/// <summary>
/// The person's repayment plan. It only ever produces today's suggestion, recomputed each day from what remained
/// at the start of the day; a short day is never carried forward.
/// </summary>
public sealed record QadaPlan {
    /// <summary>"none", "eachFard" (one per prayer), "daily" (<see cref="DailyCount"/> a day) or "finishBy" (<see cref="FinishBy"/>).</summary>
    public string Mode { get; init; } = "none";
    public int DailyCount { get; init; } = 5;
    /// <summary>Last day of the plan (yyyy-MM-dd, Gregorian), for "finishBy".</summary>
    public string FinishBy { get; init; } = "";
    /// <summary>"balanced" (in proportion to what remains) or "largest" (the biggest prayer first).</summary>
    public string Distribution { get; init; } = "balanced";
    /// <summary>Weekdays without a suggestion (0 = Sunday … 6 = Saturday).</summary>
    public List<int> RestDays { get; init; } = new();
}

/// <summary>Gentle reminders for qada. They never mention what was missed, and stay quiet on rest days and once today's plan is done.</summary>
public sealed record QadaReminders {
    public bool Enabled { get; init; }
    /// <summary>Up to three reminders a day.</summary>
    public List<QadaReminderItem> Items { get; init; } = new();
    /// <summary>After each prayer, a reminder for the same prayer's qada ("pray Fajr, then a Fajr qada").</summary>
    public bool EachPrayer { get; init; }
    /// <summary>Minutes after each prayer time for <see cref="EachPrayer"/> (0–240).</summary>
    public int EachPrayerMinutes { get; init; } = 15;
}

public sealed record QadaReminderItem {
    /// <summary>"time" (at <see cref="Time"/>, the person's clock) or a prayer id (fajr … isha) for "after that prayer".</summary>
    public string Anchor { get; init; } = "time";
    /// <summary>"HH:mm", for a "time" reminder.</summary>
    public string Time { get; init; } = "20:00";
    /// <summary>Minutes after the prayer time, for a prayer-anchored reminder.</summary>
    public int Minutes { get; init; } = 15;
}
