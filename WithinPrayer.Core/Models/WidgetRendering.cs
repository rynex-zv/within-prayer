namespace WithinPrayer.Core.Models;

public sealed record WidgetHostCapabilities {
    public WidgetPlatform Platform { get; init; } = WidgetPlatform.Preview;
    public WidgetSurface Surface { get; init; } = WidgetSurface.Preview;
    public WidgetFamily Family { get; init; } = WidgetFamily.Medium;
    public int WidthDp { get; init; } = 300;
    public int HeightDp { get; init; } = 180;
    public int MaxTextItems { get; init; } = 8;
    public int MaxActions { get; init; } = 2;
    public bool SupportsBackgroundColor { get; init; } = true;
    public bool SupportsBackgroundOpacity { get; init; } = true;
    public bool SupportsFullColor { get; init; } = true;
    public bool SupportsLiveCountdown { get; init; } = true;
    public bool IsAuthenticated { get; init; } = true;
}

public sealed record WidgetPrayerRow {
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Time { get; init; } = "";
    public long TargetUnixMilliseconds { get; init; }
    public bool IsNext { get; init; }
}

public sealed record WidgetProjection {
    public long GeneratedAtUnixMilliseconds { get; init; }
    public string Language { get; init; } = "en";
    public bool IsRtl { get; init; }
    public string Status { get; init; } = "ready";
    public string Error { get; init; } = "";
    public string LocationTitle { get; init; } = "";
    public string LocationSource { get; init; } = "";
    public string HijriDate { get; init; } = "";
    public string GregorianDate { get; init; } = "";
    public string NextPrayerId { get; init; } = "";
    public string NextPrayerName { get; init; } = "";
    public string NextPrayerTime { get; init; } = "";
    public long NextPrayerAtUnixMilliseconds { get; init; }
    public bool IsNextPrayerTomorrow { get; init; }
    public IReadOnlyList<WidgetPrayerRow> PrayerRows { get; init; } = [];
    public string ImsakTime { get; init; } = "";
    public string IftarTime { get; init; } = "";
    public string FastingTargetName { get; init; } = "";
    public long FastingTargetAtUnixMilliseconds { get; init; }
    public string TasbihPresetName { get; init; } = "";
    public string TasbihText { get; init; } = "";
    public int TasbihCount { get; init; }
    public int TasbihTarget { get; init; }
    public int QiblaBearingDegrees { get; init; }
    /// <summary>Qada today: "done / planned" (✓ when done) or how many were made up today. Never what is owed.</summary>
    public string QadaToday { get; init; } = "";
    public string QadaTodayLabel { get; init; } = "";
    /// <summary>Remaining, or empty in quiet mode.</summary>
    public string QadaRemaining { get; init; } = "";
    /// <summary>Today's plan per prayer (Time holds "done / planned"; IsNext marks a done prayer).</summary>
    public IReadOnlyList<WidgetPrayerRow> QadaRows { get; init; } = [];
    /// <summary>The prayer "+1" records: the first one in today's plan that isn't done, else Fajr.</summary>
    public string QadaNextPrayerId { get; init; } = "";
    public string QadaNextPrayerName { get; init; } = "";
    /// <summary>The qada tracker's Home cards (record taps, remaining, by prayer, today's plan, activity).</summary>
    public WidgetQadaData? Qada { get; init; }
    /// <summary>This month's calendar card, Gregorian month.</summary>
    public WidgetCalendarData? Calendar { get; init; }
    /// <summary>This month's calendar card, Hijri month (the card's default; the "hijri" piece off shows <see cref="Calendar"/>).</summary>
    public WidgetCalendarData? HijriCalendar { get; init; }
    /// <summary>The main calendar of the calendar settings; the month card's "hijri" piece (now "main calendar") off shows the other.</summary>
    public bool MainCalendarIsHijri { get; init; } = true;
    /// <summary>The next occasions card.</summary>
    public WidgetOccasionsData? Occasions { get; init; }
    /// <summary>The moon phase card.</summary>
    public WidgetMoonData? Moon { get; init; }
    /// <summary>Sun, moon and shadow for the Qibla dial (as on the Qibla page), at the time the widget was drawn.</summary>
    public WidgetSkyData? Sky { get; init; }
}

/// <summary>What the qada Home cards show, in the person's language. In quiet mode nothing owed is included.</summary>
public sealed record WidgetQadaData {
    public bool HasData { get; init; }
    public bool Quiet { get; init; }
    public IReadOnlyList<WidgetQadaPrayer> Prayers { get; init; } = [];
    /// <summary>The big line of the "remaining" card: remaining prayers or days, or (quiet / nothing owed) what was made up.</summary>
    public string Headline { get; init; } = "";
    /// <summary>Nothing left: the headline is the "finished" line.</summary>
    public bool Finished { get; init; }
    /// <summary>"n made up so far" (empty when the headline already says it).</summary>
    public string PrayedTotal { get; init; } = "";
    public string PrayedThisWeek { get; init; } = "";
    public string PrayedToday { get; init; } = "";
    public string FullDayLabel { get; init; } = "";
    public string EmptyText { get; init; } = "";
    /// <summary>"none", "rest", "expired", "finished" or "active".</summary>
    public string PlanState { get; init; } = "none";
    /// <summary>"done / total", or "total ✓" once today's plan is done; empty without an active plan.</summary>
    public string PlanProgress { get; init; } = "";
    public bool PlanComplete { get; init; }
    /// <summary>What the plan card says when there is no list (no plan, rest day, date passed, finished).</summary>
    public string PlanMessage { get; init; } = "";
    /// <summary>First day of <see cref="Activity"/> (yyyy-MM-dd).</summary>
    public string ActivityFrom { get; init; } = "";
    /// <summary>Prayers made up per day, oldest first (26 weeks).</summary>
    public IReadOnlyList<int> Activity { get; init; } = [];
}

public sealed record WidgetQadaPrayer {
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Null in quiet mode.</summary>
    public int? Owed { get; init; }
    public int Prayed { get; init; }
    public int PrayedToday { get; init; }
    /// <summary>Today's plan for this prayer (0 = not in today's plan).</summary>
    public int Planned { get; init; }
}

public sealed record WidgetCalendarData {
    public string MonthTitle { get; init; } = "";
    /// <summary>The same days in the other calendar (the Hijri months of a Gregorian grid, and the reverse).</summary>
    public string HijriTitle { get; init; } = "";
    /// <summary>Short weekday names, Sunday first.</summary>
    public IReadOnlyList<string> Weekdays { get; init; } = [];
    /// <summary>Full weekday names, Sunday first, for a card wide enough to show them.</summary>
    public IReadOnlyList<string> WeekdaysLong { get; init; } = [];
    /// <summary>Empty cells before day 1 (0 = the month starts on Sunday).</summary>
    public int Leading { get; init; }
    public IReadOnlyList<WidgetCalendarDay> Days { get; init; } = [];
}

public sealed record WidgetOccasionsData {
    public string Title { get; init; } = "";
    public IReadOnlyList<WidgetOccasion> Items { get; init; } = [];
}

public sealed record WidgetOccasion {
    public string Label { get; init; } = "";
    public string Kind { get; init; } = "";
    /// <summary>A night: it begins at Maghrib of <see cref="Date"/>.</summary>
    public bool Eve { get; init; }
    /// <summary>In the main calendar.</summary>
    public string Date { get; init; } = "";
    public string OtherDate { get; init; } = "";
    public string Weekday { get; init; } = "";
    public int DaysAway { get; init; }
    /// <summary>"Today", "Tomorrow", "In 5 days".</summary>
    public string When { get; init; } = "";
}

public sealed record WidgetCalendarDay {
    public int Day { get; init; }
    public bool IsToday { get; init; }
    /// <summary>An Islamic occasion falls on this day.</summary>
    public bool IsOccasion { get; init; }
    /// <summary>The kind of its main occasion (eid, night, fast, holy, birth, remembrance, event, season), or empty.</summary>
    public string Kind { get; init; } = "";
}

public sealed record WidgetMoonData {
    /// <summary>0 = new, 0.25 = first quarter, 0.5 = full, 0.75 = last quarter.</summary>
    public double Phase { get; init; }
    public double Illumination { get; init; }
    /// <summary>South of the equator the lit side is mirrored.</summary>
    public bool Southern { get; init; }
    public string Name { get; init; } = "";
    public string Illuminated { get; init; } = "";
    public IReadOnlyList<WidgetMoonEvent> Upcoming { get; init; } = [];
}

/// <summary>
/// The sky guides of the Qibla page for a widget dial: azimuths in degrees clockwise from true north. A guide is null
/// while it would not help (below the horizon, nearly overhead, a crescent lost in the glare, a sun too low for a shadow).
/// </summary>
public sealed record WidgetSkyData {
    public double? SunAzimuth { get; init; }
    public double? MoonAzimuth { get; init; }
    public double MoonIllumination { get; init; }
    public bool MoonWaxing { get; init; }
    /// <summary>South of the equator the moon's lit side is mirrored.</summary>
    public bool Southern { get; init; }
    public double? ShadowAzimuth { get; init; }
    /// <summary>Shadow of a pole of height 1 (at most 4).</summary>
    public double ShadowLength { get; init; }
}

/// <summary>A main phase ("new", "firstQuarter", "full", "lastQuarter") and its date.</summary>
public sealed record WidgetMoonEvent(string Key, string Name, string Date);

public sealed record WidgetRenderText(string Key, string Text, string Role, bool Required, string AccessibilityLabel);
public sealed record WidgetRenderRow(string Key, string Label, string Value, bool Highlighted, string AccessibilityLabel);
public sealed record WidgetRenderAction(string Id, string Label, string DeepLink, string AccessibilityLabel);

public sealed record WidgetRenderTree {
    public string ProfileId { get; init; } = "";
    public long ProfileRevision { get; init; }
    public string Status { get; init; } = "ready";
    public string Error { get; init; } = "";
    public bool IsRtl { get; init; }
    public WidgetFamily Family { get; init; }
    public WidgetStyle Style { get; init; } = new();
    public IReadOnlyList<WidgetRenderText> Texts { get; init; } = [];
    public IReadOnlyList<WidgetRenderRow> Rows { get; init; } = [];
    public IReadOnlyList<WidgetRenderAction> Actions { get; init; } = [];
    public long? CountdownTargetUnixMilliseconds { get; init; }
    public double? Progress { get; init; }
    public IReadOnlyList<string> OmittedProjection { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
}

public sealed record WindowsAdaptiveCardTextBlock {
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type { get; init; } = "TextBlock";
    [System.Text.Json.Serialization.JsonPropertyName("text")]
    public string Text { get; init; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("size")]
    public string Size { get; init; } = "Default";
    [System.Text.Json.Serialization.JsonPropertyName("weight")]
    public string Weight { get; init; } = "Default";
    [System.Text.Json.Serialization.JsonPropertyName("wrap")]
    public bool Wrap { get; init; } = true;
}

public sealed record WindowsAdaptiveCardAction {
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type { get; init; } = "Action.OpenUrl";
    [System.Text.Json.Serialization.JsonPropertyName("title")]
    public string Title { get; init; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("url")]
    public string Url { get; init; } = "";
    [System.Text.Json.Serialization.JsonPropertyName("tooltip")]
    public string Tooltip { get; init; } = "";
}

public sealed record WindowsAdaptiveCardDocument {
    [System.Text.Json.Serialization.JsonPropertyName("$schema")]
    public string Schema { get; init; } = "http://adaptivecards.io/schemas/adaptive-card.json";
    [System.Text.Json.Serialization.JsonPropertyName("type")]
    public string Type { get; init; } = "AdaptiveCard";
    [System.Text.Json.Serialization.JsonPropertyName("version")]
    public string Version { get; init; } = "1.5";
    [System.Text.Json.Serialization.JsonPropertyName("rtl")]
    public bool Rtl { get; init; }
    [System.Text.Json.Serialization.JsonPropertyName("body")]
    public IReadOnlyList<WindowsAdaptiveCardTextBlock> Body { get; init; } = [];
    [System.Text.Json.Serialization.JsonPropertyName("actions")]
    public IReadOnlyList<WindowsAdaptiveCardAction> Actions { get; init; } = [];
}

public sealed record WindowsWidgetInstanceProjection {
    public string InstanceId { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public long ProfileRevision { get; init; }
    public long UpdatedAtUnixMilliseconds { get; init; }
    public IReadOnlyDictionary<WidgetFamily, WidgetRenderTree> RenderTrees { get; init; } = new Dictionary<WidgetFamily, WidgetRenderTree>();
}

public sealed record WindowsWidgetProjectionBundle {
    public int SchemaVersion { get; init; } = 1;
    public long Revision { get; init; }
    public IReadOnlyDictionary<string, WindowsWidgetInstanceProjection> Instances { get; init; } = new Dictionary<string, WindowsWidgetInstanceProjection>();
}
