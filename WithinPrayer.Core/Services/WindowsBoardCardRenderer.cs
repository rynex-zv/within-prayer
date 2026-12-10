using System.Globalization;
using System.IO.Compression;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Windows 11 Widgets Board card (Adaptive Card JSON) for one widget: the same Home card as the app and Android,
/// with the widget's hidden pieces left out. A widget with its own colors gets its background (and transparency) as
/// a one-pixel picture behind the card; text is light or dark to match, and the accent becomes the closest color the
/// Board offers (Adaptive Cards only know named colors).
/// </summary>
public sealed class WindowsBoardCardRenderer {
    public const string VerbChoose = "choose";
    public const string VerbTasbihIncrement = "tasbih.increment";
    public const string VerbQadaPrayNext = "qada.prayNext";
    /// <summary>+1 for one prayer (data: { prayer }).</summary>
    public const string VerbQadaPray = "qada.pray";
    public const string VerbQadaFullDay = "qada.fullDay";

    public string Render(WidgetProfile profile, WidgetProjection projection, WidgetFamily family, long nowUnixMilliseconds) {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(projection);
        var language = projection.Language;
        var hidden = profile.IsBuiltIn ? (IReadOnlyList<string>)[] : profile.Hidden;
        bool Show(string piece) => !hidden.Contains(piece, StringComparer.Ordinal);
        var look = Look.From(profile);
        var body = new JsonArray();
        var actions = new JsonArray();
        var small = family == WidgetFamily.Small;

        var ready = projection.Status == "ready" || profile.Template is not (WidgetTemplateKind.NextPrayer or WidgetTemplateKind.DailyPrayer
            or WidgetTemplateKind.DateAndPrayer or WidgetTemplateKind.Fasting or WidgetTemplateKind.QiblaBearing or WidgetTemplateKind.Ruler or WidgetTemplateKind.SunPath);
        if (!ready) {
            body.Add(Text(string.IsNullOrWhiteSpace(projection.Error) ? Translate(language, "dataUnavailable", "—") : projection.Error, look, wrap: true));
        } else switch (profile.Template) {
            case WidgetTemplateKind.NextPrayer: {
                var remaining = projection.NextPrayerAtUnixMilliseconds - nowUnixMilliseconds;
                if (Show("label") || Show("countdown")) {
                    body.Add(Columns(
                        Show("label") ? Text(Translate(language, "nextPrayer"), look, muted: true, size: "Small") : null,
                        Show("countdown") && remaining > 0 ? Text(Countdown(remaining), look, accent: true, size: "Small", weight: "Bolder", end: true) : null));
                }
                var name = Text(projection.NextPrayerName, look, size: small ? "Large" : "ExtraLarge", weight: "Bolder");
                if (small) {
                    // Small is too narrow for name and time side by side: one under the other.
                    body.Add(Spaced(name, "Medium"));
                    if (Show("time")) body.Add(Spaced(Text(projection.NextPrayerTime, look, accent: true, size: "Large", weight: "Bolder"), "None"));
                } else {
                    body.Add(Show("time")
                        ? Columns(name, Text(projection.NextPrayerTime, look, accent: true, size: "Large", weight: "Bolder", end: true), spacing: "Medium")
                        : Spaced(name, "Medium"));
                }
                if (Show("progress")) body.Add(Progress(PrayerProgress(projection, nowUnixMilliseconds), look));
                break;
            }
            case WidgetTemplateKind.DailyPrayer: {
                var rows = projection.PrayerRows.Where(row => Show("sunrise") || !string.Equals(row.Id, "sunrise", StringComparison.OrdinalIgnoreCase)).ToList();
                if (small) {
                    // Small: the next prayer and the one after it.
                    var nextIndex = Math.Max(0, rows.FindIndex(row => row.IsNext));
                    rows = rows.Skip(nextIndex).Concat(rows.Take(nextIndex)).Take(3).ToList();
                }
                foreach (var row in rows) {
                    var highlight = row.IsNext && Show("highlight");
                    body.Add(Columns(
                        Text(row.Name, look, accent: highlight, weight: highlight ? "Bolder" : "Default", size: "Small"),
                        Text(row.Time, look, accent: highlight, weight: highlight ? "Bolder" : "Default", size: "Small", end: true), spacing: "None"));
                }
                break;
            }
            case WidgetTemplateKind.DateAndPrayer:
                if (Show("gregorian")) body.Add(Text(projection.GregorianDate, look, muted: true, size: "Small"));
                body.Add(Spaced(Text(projection.HijriDate, look, size: small ? "Large" : "ExtraLarge", weight: "Bolder", wrap: true), "Small"));
                if (Show("location") && !string.IsNullOrWhiteSpace(projection.LocationTitle)) body.Add(Spaced(Text(projection.LocationTitle, look, muted: true, size: "Small"), "Medium"));
                break;
            case WidgetTemplateKind.Fasting:
                if (Show("imsak")) body.Add(Pair(Translate(language, "imsak"), projection.ImsakTime, look, small));
                if (Show("imsak") && Show("iftar")) body.Add(new JsonObject { ["type"] = "TextBlock", ["text"] = " ", ["separator"] = true, ["spacing"] = "Small", ["size"] = "Small" });
                if (Show("iftar")) body.Add(Pair(Translate(language, "iftar"), projection.IftarTime, look, small));
                break;
            case WidgetTemplateKind.Tasbih:
                if (Show("phrase") && !string.IsNullOrWhiteSpace(projection.TasbihText)) body.Add(Text(projection.TasbihText, look, size: "Medium", weight: "Bolder", wrap: true, center: true));
                body.Add(Text(projection.TasbihCount.ToString(CultureInfo.InvariantCulture), look, accent: true, size: "ExtraLarge", weight: "Bolder", center: true));
                if (Show("progress") && projection.TasbihTarget > 0) {
                    body.Add(Text($"{projection.TasbihCount} / {projection.TasbihTarget}", look, muted: true, size: "Small", center: true));
                }
                actions.Add(Execute("+1", VerbTasbihIncrement));
                break;
            case WidgetTemplateKind.Qada: {
                var hasData = !string.IsNullOrEmpty(projection.QadaToday);
                if (Show("label")) body.Add(Text(Translate(language, "qadaTitle"), look, muted: true, size: "Small"));
                body.Add(Text(hasData ? projection.QadaToday : "—", look, size: "ExtraLarge", weight: "Bolder"));
                if (Show("caption")) body.Add(Text(hasData ? projection.QadaTodayLabel : Translate(language, "qadaWidgetEmpty"), look, muted: true, size: "Small", wrap: true));
                if (Show("button") && !string.IsNullOrEmpty(projection.QadaNextPrayerId)) actions.Add(Execute($"+1 {projection.QadaNextPrayerName}", VerbQadaPrayNext));
                break;
            }
            case WidgetTemplateKind.QadaTap or WidgetTemplateKind.QadaRemaining or WidgetTemplateKind.QadaByPrayer
                or WidgetTemplateKind.QadaPlan or WidgetTemplateKind.QadaActivity:
                QadaCard(profile.Template, projection.Qada, language, look, family, Show, body);
                break;
            case WidgetTemplateKind.Ruler:
                RulerCard(projection, look, family, nowUnixMilliseconds, Show, body);
                break;
            case WidgetTemplateKind.SunPath:
                SunPathCard(projection, look, family, nowUnixMilliseconds, Show, body);
                break;
            case WidgetTemplateKind.CalendarMonth:
                CalendarCard(Show("hijri") == projection.MainCalendarIsHijri ? projection.HijriCalendar ?? projection.Calendar : projection.Calendar, look, Show, body);
                break;
            case WidgetTemplateKind.Occasions:
                OccasionsCard(projection.Occasions, look, family, Show, body);
                break;
            case WidgetTemplateKind.MoonPhase:
                MoonCard(projection.Moon, look, family, Show, body);
                break;
            default: {
                var bearing = projection.QiblaBearingDegrees;
                if (Show("dial")) {
                    var dial = Picture(Compass(bearing, projection.Sky, look, Show), $"{bearing}°");
                    dial["size"] = "Auto";
                    dial["width"] = family == WidgetFamily.Small ? "72px" : "104px";
                    dial["height"] = dial["width"]!.GetValue<string>();
                    dial["horizontalAlignment"] = "Center";
                    body.Add(dial);
                }
                if (Show("degrees")) body.Add(Text($"{bearing}°", look, size: Show("dial") ? "Large" : "ExtraLarge", weight: "Bolder", center: true));
                if (Show("direction")) body.Add(Text(Translate(language, QiblaProjection.DirectionKey(bearing)), look, accent: true, size: "Small", weight: "Bolder", center: true));
                break;
            }
        }

        var card = Card(projection.IsRtl, body, actions);
        card["verticalContentAlignment"] = "Center";
        if (look.Background is { } background) card["backgroundImage"] = new JsonObject { ["url"] = background, ["fillMode"] = "Repeat" };
        return card.ToJsonString();
    }

    // ---------- Qada tracker cards (QadaWidgets.tsx) ----------

    private static void QadaCard(WidgetTemplateKind template, WidgetQadaData? qada, string language, Look look, WidgetFamily family, Func<string, bool> show, JsonArray body) {
        var small = family == WidgetFamily.Small;
        var label = Translate(language, template switch {
            WidgetTemplateKind.QadaTap => "homeWidget_qadaTap",
            WidgetTemplateKind.QadaRemaining => "homeWidget_qadaRemaining",
            WidgetTemplateKind.QadaByPrayer => "homeWidget_qadaByPrayer",
            WidgetTemplateKind.QadaPlan => "homeWidget_qadaPlan",
            _ => "homeWidget_qadaActivity"
        });
        if (qada is null || !qada.HasData) {
            body.Add(Text(label, look, muted: true, size: "Small"));
            body.Add(Spaced(Text(qada?.EmptyText ?? Translate(language, "qadaWidgetEmpty"), look, muted: true, size: "Small", wrap: true), "Small"));
            return;
        }
        switch (template) {
            case WidgetTemplateKind.QadaTap: {
                if (show("header")) body.Add(Columns(Text(label, look, muted: true, size: "Small"), small ? null : Text(qada.PrayedToday, look, muted: true, size: "Small", end: true)));
                var buttons = qada.Prayers.Select(prayer => {
                    var done = prayer.Planned > 0 && prayer.PrayedToday >= prayer.Planned;
                    var count = prayer.Planned > 0 ? $"{prayer.PrayedToday}/{prayer.Planned}" : prayer.PrayedToday.ToString(CultureInfo.InvariantCulture);
                    return Button($"+ {prayer.Name}", !small && show("counts") ? count : null, look, done, VerbQadaPray, new JsonObject { ["prayer"] = prayer.Id });
                }).ToList();
                if (!small && show("fullDay")) buttons.Add(Button($"✓ {qada.FullDayLabel}", null, look, true, VerbQadaFullDay, null, filled: true));
                foreach (var row in buttons.Chunk(3)) {
                    var columns = new JsonArray();
                    foreach (var button in row) columns.Add(button);
                    for (var pad = row.Length; pad < 3; pad++) columns.Add(new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["items"] = new JsonArray() });
                    body.Add(new JsonObject { ["type"] = "ColumnSet", ["spacing"] = "Small", ["columns"] = columns });
                }
                break;
            }
            case WidgetTemplateKind.QadaRemaining:
                if (show("label")) body.Add(Text(label, look, muted: true, size: "Small"));
                body.Add(Spaced(Text(qada.Headline, look, accent: qada.Finished, size: small ? "Medium" : "Large", weight: "Bolder", wrap: true), "Small"));
                if (show("summary")) {
                    var line = !small && qada.PrayedTotal.Length > 0 ? $"{qada.PrayedTotal} · {qada.PrayedThisWeek}" : qada.PrayedThisWeek;
                    body.Add(Spaced(Text(line, look, muted: true, size: "Small", wrap: true), "Small"));
                }
                break;
            case WidgetTemplateKind.QadaByPrayer:
                if (show("label")) body.Add(Text(label, look, muted: true, size: "Small"));
                foreach (var prayer in qada.Prayers) {
                    var owed = prayer.Owed ?? 0;
                    body.Add(Columns(Text(prayer.Name, look, size: "Small", weight: "Bolder"),
                        Text(qada.Quiet ? prayer.Prayed.ToString(CultureInfo.InvariantCulture) : $"⁦{prayer.Prayed} / {owed}⁩", look, muted: true, size: "Small", end: true), spacing: "Small"));
                    if (!qada.Quiet && show("bars")) {
                        var share = owed > 0 ? Math.Min(prayer.Prayed, owed) * 100.0 / owed : prayer.Prayed > 0 ? 100 : 0;
                        body.Add(Spaced(Progress(share, look, "4px"), "None"));
                    }
                }
                break;
            case WidgetTemplateKind.QadaPlan: {
                var total = show("total") && qada.PlanProgress.Length > 0 ? Text($"⁦{qada.PlanProgress}⁩", look, accent: qada.PlanComplete, size: "Small", weight: "Bolder", end: true) : null;
                if (show("label") || total != null) body.Add(Columns(show("label") ? Text(label, look, muted: true, size: "Small") : null, total));
                if (qada.PlanState != "active") {
                    body.Add(Spaced(Text(qada.PlanMessage, look, accent: qada.PlanState == "finished", muted: qada.PlanState != "finished", size: "Small", wrap: true), "Small"));
                    break;
                }
                foreach (var prayer in qada.Prayers.Where(item => item.Planned > 0)) {
                    var done = prayer.PrayedToday >= prayer.Planned;
                    body.Add(Columns(Text(prayer.Name, look, size: "Small"),
                        Text(done ? $"⁦{prayer.Planned} ✓⁩" : $"⁦{Math.Min(Math.Max(prayer.PrayedToday, 0), prayer.Planned)} / {prayer.Planned}⁩", look, accent: done, muted: !done, size: "Small", weight: done ? "Bolder" : "Default", end: true), spacing: "Small"));
                }
                break;
            }
            default: {
                if (show("label") || show("week")) {
                    body.Add(Columns(show("label") ? Text(label, look, muted: true, size: "Small") : null,
                        show("week") && !small ? Text(qada.PrayedThisWeek, look, muted: true, size: "Small", end: true) : null));
                }
                var weeks = family == WidgetFamily.Large ? 26 : small ? 9 : 17;
                body.Add(Spaced(Picture(Heatmap(qada, weeks, look), small ? "Qada" : label), "Small"));
                break;
            }
        }
    }

    /// <summary>The tracker's heatmap: the most recent whole weeks (Monday first), darker for more prayers made up.</summary>
    private static string Heatmap(WidgetQadaData qada, int weeks, Look look) {
        var from = DateTime.ParseExact(qada.ActivityFrom, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var lead = ((int)from.DayOfWeek + 6) % 7;
        var cells = Enumerable.Repeat<int?>(null, lead).Concat(qada.Activity.Select(count => (int?)count)).ToList();
        var totalWeeks = (cells.Count + 6) / 7;
        var tail = cells.Skip(Math.Max(0, totalWeeks - weeks) * 7).ToList();
        var shownWeeks = (tail.Count + 6) / 7;
        var max = Math.Max(1, qada.Activity.DefaultIfEmpty(0).Max());
        const int cell = 16, gap = 4;
        var picture = new WidgetPicture(shownWeeks * (cell + gap) - gap, 7 * (cell + gap) - gap);
        for (var index = 0; index < tail.Count; index++) {
            if (tail[index] is not { } count) continue;
            var level = count <= 0 ? 0 : Math.Min(4, (int)Math.Ceiling(count * 4.0 / max));
            var color = level == 0 ? look.Ink.WithAlpha(0.15) : look.Accent.WithAlpha(new[] { 0, 0.3, 0.5, 0.75, 1 }[level]);
            picture.Rect(color, index / 7 * (cell + gap), index % 7 * (cell + gap), cell, cell, 3);
        }
        return picture.ToDataUrl();
    }

    // ---------- Ruler and sun path (HomeWidgets.tsx) ----------

    private static void RulerCard(WidgetProjection projection, Look look, WidgetFamily family, long now, Func<string, bool> show, JsonArray body) {
        var small = family == WidgetFamily.Small;
        if (show("prayer")) body.Add(Text($"{projection.NextPrayerName} · ⁦{projection.NextPrayerTime}⁩", look, muted: true, size: "Small"));
        var remaining = projection.NextPrayerAtUnixMilliseconds - now;
        if (show("countdown") && remaining > 0) body.Add(Spaced(Text(Countdown(remaining), look, size: small ? "Large" : "ExtraLarge", weight: "Bolder"), "None"));
        var rows = projection.PrayerRows.Where(row => row.TargetUnixMilliseconds > 0).ToList();
        if (rows.Count < 2) return;
        body.Add(Spaced(Picture(Timeline(rows, now, look, small ? 300 : 600), projection.NextPrayerName), "Medium"));
        if (small) return;
        // Stations under the line: every prayer with its time, the next one in the accent color.
        var columns = new JsonArray();
        foreach (var row in rows) {
            columns.Add(new JsonObject {
                ["type"] = "Column", ["width"] = "stretch", ["spacing"] = "None",
                ["items"] = new JsonArray {
                    Text(row.Name, look, accent: row.IsNext, muted: !row.IsNext, size: "Small", center: true),
                    Spaced(Text(row.Time, look, accent: row.IsNext, size: "Small", weight: row.IsNext ? "Bolder" : "Default", center: true), "None")
                }
            });
        }
        body.Add(new JsonObject { ["type"] = "ColumnSet", ["spacing"] = "Small", ["columns"] = columns });
    }

    /// <summary>Evenly spaced stations on a line, filled up to now, with the next one ringed.</summary>
    private static string Timeline(IReadOnlyList<WidgetPrayerRow> rows, long now, Look look, int width) {
        const int height = 28;
        var picture = new WidgetPicture(width, height);
        var step = (double)width / rows.Count;
        double X(int index) => step * (index + 0.5);
        var nextIndex = rows.ToList().FindIndex(row => row.IsNext);
        var y = height / 2.0;
        picture.Line(look.Ink.WithAlpha(0.25), X(0), y, X(rows.Count - 1), y, 4);
        // Progress: past stations, then part of the way to the next one.
        var reached = X(0);
        if (nextIndex > 0) {
            var previous = rows[nextIndex - 1].TargetUnixMilliseconds;
            var next = rows[nextIndex].TargetUnixMilliseconds;
            var share = next > previous ? Math.Clamp((now - previous) / (double)(next - previous), 0, 1) : 0;
            reached = X(nextIndex - 1) + share * step;
        } else if (nextIndex < 0) reached = X(rows.Count - 1);
        picture.Line(look.Accent, X(0), y, reached, y, 4);
        for (var index = 0; index < rows.Count; index++) {
            var past = nextIndex < 0 || index < nextIndex;
            if (index == nextIndex) {
                picture.Ring(look.Accent, X(index), y, 9, 4);
            } else {
                picture.Circle(past ? look.Accent : look.Ink.WithAlpha(0.45), X(index), y, 6);
            }
        }
        return picture.ToDataUrl();
    }

    private static void SunPathCard(WidgetProjection projection, Look look, WidgetFamily family, long now, Func<string, bool> show, JsonArray body) {
        var small = family == WidgetFamily.Small;
        var remaining = projection.NextPrayerAtUnixMilliseconds - now;
        var next = show("next") ? Text($"{projection.NextPrayerName} ⁦{projection.NextPrayerTime}⁩", look, size: small ? "Default" : "Medium", weight: "Bolder") : null;
        var countdown = show("countdown") && remaining > 0 ? Text(Countdown(remaining), look, accent: true, size: "Small", weight: "Bolder", end: true) : null;
        if (next != null || countdown != null) body.Add(Columns(next, countdown));
        var sunrise = projection.PrayerRows.FirstOrDefault(row => string.Equals(row.Id, "Sunrise", StringComparison.OrdinalIgnoreCase));
        var maghrib = projection.PrayerRows.FirstOrDefault(row => string.Equals(row.Id, "Maghrib", StringComparison.OrdinalIgnoreCase));
        if (sunrise is null || maghrib is null || maghrib.TargetUnixMilliseconds <= sunrise.TargetUnixMilliseconds) return;
        body.Add(Spaced(Picture(SunArc(projection, sunrise, maghrib, now, look, small), projection.NextPrayerName), "Small"));
        if (!small) {
            body.Add(Spaced(Columns(Text($"{sunrise.Name} ⁦{sunrise.Time}⁩", look, muted: true, size: "Small"),
                Text($"{maghrib.Name} ⁦{maghrib.Time}⁩", look, muted: true, size: "Small", end: true)), "None"));
        }
    }

    /// <summary>The sun's arc from sunrise to maghrib, the day's prayers on it and the sun where it is now.</summary>
    private static string SunArc(WidgetProjection projection, WidgetPrayerRow sunrise, WidgetPrayerRow maghrib, long now, Look look, bool small) {
        int width = small ? 300 : 600, height = small ? 150 : 200;
        var picture = new WidgetPicture(width, height);
        var sun = WidgetPicture.Color.Parse("#F0A44C");
        double cx = width / 2.0, horizon = height - 14, rx = width / 2.0 - 24, ry = horizon - 24;
        var rtl = projection.IsRtl;
        (double X, double Y) Point(long at) {
            var t = Math.Clamp((at - sunrise.TargetUnixMilliseconds) / (double)(maghrib.TargetUnixMilliseconds - sunrise.TargetUnixMilliseconds), 0, 1);
            var angle = Math.PI * t;
            return (rtl ? cx + rx * Math.Cos(angle) : cx - rx * Math.Cos(angle), horizon - ry * Math.Sin(angle));
        }
        picture.Line(look.Ink.WithAlpha(0.25), 8, horizon, width - 8, horizon, 2);
        picture.Arc(look.Ink.WithAlpha(0.35), cx, horizon, rx, ry, 0, Math.PI, 3, dash: 9);
        var isDay = now >= sunrise.TargetUnixMilliseconds && now <= maghrib.TargetUnixMilliseconds;
        if (isDay) {
            var t = (now - sunrise.TargetUnixMilliseconds) / (double)(maghrib.TargetUnixMilliseconds - sunrise.TargetUnixMilliseconds);
            // Angles grow towards the top; the sun rises on the left (right in Arabic).
            if (rtl) picture.Arc(sun, cx, horizon, rx, ry, 0, Math.PI * t, 5);
            else picture.Arc(sun, cx, horizon, rx, ry, Math.PI, Math.PI - Math.PI * t, 5);
        }
        foreach (var row in projection.PrayerRows.Where(row => row.TargetUnixMilliseconds >= sunrise.TargetUnixMilliseconds && row.TargetUnixMilliseconds <= maghrib.TargetUnixMilliseconds)) {
            var (x, y) = Point(row.TargetUnixMilliseconds);
            if (row.IsNext) picture.Ring(sun, x, y, 9, 4);
            else picture.Circle(look.Ink.WithAlpha(0.8), x, y, 6);
        }
        if (isDay) {
            var (x, y) = Point(now);
            picture.Ring(sun.WithAlpha(0.3), x, y, 20, 3);
            picture.Circle(sun, x, y, 12);
        }
        return picture.ToDataUrl();
    }

    // ---------- Calendar and moon ----------

    private static void CalendarCard(WidgetCalendarData? calendar, Look look, Func<string, bool> show, JsonArray body) {
        if (calendar is null || calendar.Days.Count == 0) return;
        body.Add(Columns(Text(calendar.MonthTitle, look, size: "Small", weight: "Bolder"), show("other") ? Text(calendar.HijriTitle, look, muted: true, size: "Small", end: true) : null));
        var cells = new List<JsonObject>();
        if (show("weekdays")) {
            cells.AddRange(calendar.Weekdays.Select((name, index) => Text(name, look, accent: index == 5, muted: index != 5, size: "Small", weight: "Bolder", center: true)));
        }
        for (var pad = 0; pad < calendar.Leading; pad++) cells.Add(Text(" ", look, size: "Small"));
        foreach (var day in calendar.Days) {
            var text = Text(day.Day.ToString(CultureInfo.InvariantCulture), look, size: "Small", weight: day.IsToday ? "Bolder" : "Default", center: true);
            if (day.IsOccasion && !day.IsToday) text["color"] = day.Kind == "remembrance" ? "Default" : "Warning";
            if (day.IsOccasion && !day.IsToday && day.Kind == "remembrance") text["isSubtle"] = true;
            if (day.IsToday) text["color"] = look.AccentColor;
            cells.Add(text);
        }
        foreach (var week in cells.Chunk(7)) {
            var columns = new JsonArray();
            foreach (var cell in week) columns.Add(new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["spacing"] = "None", ["items"] = new JsonArray { cell } });
            for (var pad = week.Length; pad < 7; pad++) columns.Add(new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["spacing"] = "None", ["items"] = new JsonArray() });
            body.Add(new JsonObject { ["type"] = "ColumnSet", ["spacing"] = "None", ["columns"] = columns });
        }
    }

    /// <summary>
    /// The Home Qibla dial (viewBox 120, drawn at twice that): ring, north tick, needle, and, as on the Qibla page,
    /// the sun, moon and a pole's shadow at their directions from north while they are useful.
    /// </summary>
    private static string Compass(int bearing, WidgetSkyData? sky, Look look, Func<string, bool> show) {
        const double s = 2;
        var picture = new WidgetPicture(240, 240);
        (double X, double Y) At(double azimuth, double radius) {
            var a = azimuth * Math.PI / 180;
            return (s * (60 + radius * Math.Sin(a)), s * (60 - radius * Math.Cos(a)));
        }
        picture.Ring(look.Ink.WithAlpha(0.45), s * 60, s * 60, s * 54, s * 2);
        var (n1x, n1y) = At(0, 54);
        var (n2x, n2y) = At(0, 46);
        picture.Line(look.Ink, n1x, n1y, n2x, n2y, s * 2.5);
        if (sky?.ShadowAzimuth is { } shadow && show("shadow")) {
            // Dashed, as long as the shadow of a pole (within the dial).
            var reach = Math.Clamp(sky.ShadowLength / 3, 0.25, 1) * 46;
            for (var from = 0.0; from < reach; from += 10) {
                var (x1, y1) = At(shadow, from);
                var (x2, y2) = At(shadow, Math.Min(reach, from + 6));
                picture.Line(look.Ink.WithAlpha(0.75), x1, y1, x2, y2, s * 3);
            }
        }
        var (tipX, tipY) = At(bearing, 44);
        picture.Line(look.Accent, s * 60, s * 60, tipX, tipY, s * 3);
        picture.Rect(look.Accent, tipX - s * 6, tipY - s * 6, s * 12, s * 12, s * 2);
        picture.Circle(look.Ink, s * 60, s * 60, s * 4);
        if (sky?.SunAzimuth is { } sun && show("sun")) {
            var (x, y) = At(sun, 54);
            var gold = WidgetPicture.Color.Parse("#F5B301");
            for (var ray = 0; ray < 8; ray++) {
                var a = ray * Math.PI / 4;
                picture.Line(gold, x + Math.Sin(a) * s * 6.5, y - Math.Cos(a) * s * 6.5, x + Math.Sin(a) * s * 10, y - Math.Cos(a) * s * 10, s * 1.6);
            }
            picture.Circle(WidgetPicture.Color.Parse("#FCC419"), x, y, s * 5);
        }
        if (sky?.MoonAzimuth is { } moon && show("moon")) {
            var (x, y) = At(moon, 54);
            picture.Circle(WidgetPicture.Color.Parse("#3B4A5A"), x, y, s * 9);
            picture.Moon(WidgetPicture.Color.Parse("#EEF2F7"), WidgetPicture.Color.Parse("#3B4A5A"), x, y, s * 8, sky.MoonIllumination, sky.MoonWaxing, sky.Southern);
        }
        return picture.ToDataUrl();
    }

    /// <summary>The next occasions: name, date in the main calendar (and the other), how far away.</summary>
    private static void OccasionsCard(WidgetOccasionsData? occasions, Look look, WidgetFamily family, Func<string, bool> show, JsonArray body) {
        if (occasions is null) return;
        body.Add(Text(occasions.Title, look, muted: true, size: "Small", weight: "Bolder"));
        var count = family switch { WidgetFamily.Small => 1, WidgetFamily.Medium => 3, _ => 6 };
        foreach (var item in occasions.Items.Take(count)) {
            var date = show("other") ? $"{item.Date} · {item.OtherDate}" : item.Date;
            var name = Text(item.Label, look, size: "Small", weight: "Bolder", wrap: family == WidgetFamily.Small);
            body.Add(Spaced(Columns(name, show("when") ? Text(item.When, look, accent: item.DaysAway <= 1, size: "Small", end: true) : null), "Small"));
            body.Add(Spaced(Text(date, look, muted: true, size: "Small", wrap: family == WidgetFamily.Small), "None"));
        }
    }

    private static void MoonCard(WidgetMoonData? moon, Look look, WidgetFamily family, Func<string, bool> show, JsonArray body) {
        if (moon is null) return;
        var small = family == WidgetFamily.Small;
        var picture = new WidgetPicture(small ? 96 : 120, small ? 96 : 120);
        var size = picture.Width / 2.0;
        picture.Moon(WidgetPicture.Color.Parse("#F4F2EA"), look.Ink.WithAlpha(0.18), size, size, size - 4, moon.Illumination, moon.Phase < 0.5, moon.Southern);
        var image = new JsonObject { ["type"] = "Image", ["url"] = picture.ToDataUrl(), ["altText"] = moon.Name, ["width"] = small ? "48px" : "64px", ["height"] = small ? "48px" : "64px" };
        var details = new JsonArray { Text(moon.Name, look, size: small ? "Small" : "Medium", weight: "Bolder", wrap: true) };
        if (show("illumination")) details.Add(Spaced(Text(moon.Illuminated, look, muted: true, size: "Small"), "None"));
        if (small) {
            image["horizontalAlignment"] = "Center";
            body.Add(image);
            foreach (var item in details) {
                var block = item!.AsObject();
                block["horizontalAlignment"] = "Center";
            }
            body.Add(new JsonObject { ["type"] = "Container", ["items"] = details });
        } else {
            body.Add(new JsonObject {
                ["type"] = "ColumnSet",
                ["columns"] = new JsonArray {
                    new JsonObject { ["type"] = "Column", ["width"] = "auto", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray { image } },
                    new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["verticalContentAlignment"] = "Center", ["items"] = details }
                }
            });
        }
        if (small || !show("upcoming") || moon.Upcoming.Count == 0) return;
        var events = family == WidgetFamily.Large ? moon.Upcoming : moon.Upcoming.Where(item => item.Key is "full" or "new").ToList();
        var columns = new JsonArray();
        foreach (var item in events) {
            columns.Add(new JsonObject {
                ["type"] = "Column", ["width"] = "stretch",
                ["items"] = new JsonArray {
                    Text(item.Name, look, muted: true, size: "Small", center: true),
                    Spaced(Text(item.Date, look, size: "Small", weight: "Bolder", center: true), "None")
                }
            });
        }
        body.Add(new JsonObject { ["type"] = "ColumnSet", ["spacing"] = "Medium", ["separator"] = true, ["columns"] = columns });
    }

    private static JsonObject Picture(string dataUrl, string altText) => new() {
        ["type"] = "Image", ["url"] = dataUrl, ["altText"] = altText, ["size"] = "Stretch"
    };

    /// <summary>A tappable tile (a column that runs a Board action): the label and, optionally, a small line under it.</summary>
    private static JsonObject Button(string label, string? detail, Look look, bool highlighted, string verb, JsonObject? data, bool filled = false) {
        var items = new JsonArray { Text(label, look, accent: highlighted && !filled, size: "Small", weight: "Bolder", center: true) };
        if (detail != null) items.Add(Spaced(Text($"⁦{detail}⁩", look, muted: true, size: "Small", center: true), "None"));
        var action = new JsonObject { ["type"] = "Action.Execute", ["verb"] = verb, ["title"] = label };
        if (data != null) action["data"] = data;
        return new JsonObject {
            ["type"] = "Column",
            ["width"] = "stretch",
            ["style"] = filled ? look.AccentStyle : "emphasis",
            ["verticalContentAlignment"] = "Center",
            ["spacing"] = "Small",
            ["items"] = items,
            ["selectAction"] = action
        };
    }

    /// <summary>The Board's "Customize" card: pick which widget (built-in or your own) this Board widget shows.</summary>
    public string RenderChooser(IEnumerable<WidgetProfile> profiles, string selectedProfileId, string language, bool rtl) {
        var choices = new JsonArray();
        foreach (var profile in profiles) {
            choices.Add(new JsonObject { ["title"] = DisplayName(profile, language), ["value"] = profile.Id });
        }
        var body = new JsonArray {
            new JsonObject { ["type"] = "TextBlock", ["text"] = Translate(language, "widgetsPickTitle", "Choose a widget"), ["weight"] = "Bolder", ["wrap"] = true },
            new JsonObject { ["type"] = "Input.ChoiceSet", ["id"] = "profile", ["style"] = "compact", ["value"] = selectedProfileId, ["choices"] = choices }
        };
        var actions = new JsonArray { Execute(Translate(language, "save", "Save"), VerbChoose) };
        return Card(rtl, body, actions).ToJsonString();
    }

    /// <summary>A built-in widget's name is an i18n key; your own widgets keep the name you gave them.</summary>
    public static string DisplayName(WidgetProfile profile, string language) =>
        profile.IsBuiltIn ? Translate(language, profile.Name, profile.Name) : profile.Name;

    /// <summary>Home's progress rule (todayTime.ts calculatePrayerProgress), 0-100.</summary>
    public static double PrayerProgress(WidgetProjection projection, long now) {
        var next = projection.NextPrayerAtUnixMilliseconds;
        var rows = projection.PrayerRows;
        if (next <= 0 || rows.Count == 0) return 0;
        var nextIndex = projection.IsNextPrayerTomorrow ? -1 : rows.ToList().FindIndex(row => row.IsNext);
        long previous = nextIndex > 0
            ? rows[nextIndex - 1].TargetUnixMilliseconds
            : projection.IsNextPrayerTomorrow
                ? rows[^1].TargetUnixMilliseconds
                : nextIndex == 0 && rows[^1].TargetUnixMilliseconds > 0
                    // After midnight, before Fajr: the period started at last night's Isha.
                    ? rows[^1].TargetUnixMilliseconds - 86_400_000
                    : rows.Select(row => row.TargetUnixMilliseconds).Where(at => at > 0 && at <= now).DefaultIfEmpty(0).Max();
        if (previous <= 0 || next <= previous) return 0;
        return Math.Clamp((now - previous) * 100.0 / (next - previous), 0, 100);
    }

    private static JsonObject Card(bool rtl, JsonArray body, JsonArray actions) {
        var card = new JsonObject {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["rtl"] = rtl,
            ["body"] = body
        };
        if (actions.Count > 0) card["actions"] = actions;
        return card;
    }

    private static JsonObject Execute(string title, string verb) => new() { ["type"] = "Action.Execute", ["title"] = title, ["verb"] = verb };

    private static string Countdown(long remainingMilliseconds) {
        var minutes = (long)Math.Ceiling(remainingMilliseconds / 60_000.0);
        return $"⁦{minutes / 60:00}:{minutes % 60:00}⁩";
    }

    private static JsonObject Pair(string label, string time, Look look, bool small) => new() {
        ["type"] = "Container",
        ["items"] = new JsonArray {
            Text(label, look, muted: true, size: "Small"),
            Text(time, look, accent: true, size: small ? "Large" : "ExtraLarge", weight: "Bolder")
        }
    };

    private static JsonObject Progress(double percent, Look look, string height = "6px") {
        var filled = Math.Clamp((int)Math.Round(percent), 0, 100);
        var columns = new JsonArray();
        if (filled > 0) columns.Add(Bar(filled, look.AccentStyle, height));
        if (filled < 100) columns.Add(Bar(100 - filled, "emphasis", height));
        return new JsonObject { ["type"] = "ColumnSet", ["spacing"] = "Medium", ["columns"] = columns };
    }

    private static JsonObject Bar(int weight, string style, string height) => new() {
        ["type"] = "Column",
        ["width"] = $"{weight}",
        ["style"] = style,
        ["minHeight"] = height,
        ["spacing"] = "None",
        ["items"] = new JsonArray()
    };

    private static JsonObject Spaced(JsonObject element, string spacing) {
        element["spacing"] = spacing;
        return element;
    }

    private static JsonObject Columns(JsonObject? start, JsonObject? end, string spacing = "Default") {
        var columns = new JsonArray();
        if (start != null) columns.Add(new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray { start } });
        if (end != null) columns.Add(new JsonObject { ["type"] = "Column", ["width"] = "auto", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray { end } });
        return new JsonObject { ["type"] = "ColumnSet", ["spacing"] = spacing, ["columns"] = columns };
    }

    private static JsonObject Text(string value, Look look, bool muted = false, bool accent = false, string size = "Default",
        string weight = "Default", bool wrap = false, bool center = false, bool end = false) {
        var block = new JsonObject {
            ["type"] = "TextBlock",
            ["text"] = value,
            ["size"] = size,
            ["weight"] = weight,
            ["wrap"] = wrap,
            ["maxLines"] = wrap ? 3 : 1
        };
        var color = accent ? look.AccentColor : look.TextColor;
        if (color != null) block["color"] = color;
        if (muted) block["isSubtle"] = true;
        if (center) block["horizontalAlignment"] = "Center";
        else if (end) block["horizontalAlignment"] = "Right";
        return block;
    }

    private static string Translate(string language, string key, string? fallback = null) {
        try {
            return WebCatalog.Translate(language, key);
        } catch (InvalidOperationException) when (fallback != null) {
            return fallback;
        }
    }

    /// <summary>What the Board can show of a widget's own colors.</summary>
    private sealed record Look(string? Background, string? TextColor, string AccentColor, string AccentStyle) {
        /// <summary>Colors for drawn pictures: lines and dots (shown at partial strength), and the accent.</summary>
        public WidgetPicture.Color Ink { get; init; } = WidgetPicture.Color.Parse("#8C9DA2");
        public WidgetPicture.Color Accent { get; init; } = WidgetPicture.Color.Parse("#27B892");

        public static Look From(WidgetProfile profile) {
            if (profile.IsBuiltIn || profile.Style.FollowAppTheme) {
                var opacity = profile.IsBuiltIn ? 100 : profile.Style.BackgroundOpacity;
                // App colors: the Board's own theme. Transparency still applies (over the Board's card).
                return new Look(opacity < 100 ? Png(0x06, 0x25, 0x2B, opacity) : null, null, "Accent", "accent");
            }
            var style = profile.Style;
            var (_, br, bg, bb) = Argb(style.BackgroundColor);
            var (_, tr, tg, tb) = Argb(style.PrimaryTextColor);
            var (_, ar, ag, ab) = Argb(style.AccentColor);
            var text = Luminance(tr, tg, tb) > 0.5 ? "Light" : "Dark";
            var (accentColor, accentStyle) = Nearest(ar, ag, ab);
            return new Look(Png(br, bg, bb, style.BackgroundOpacity), text, accentColor, accentStyle) {
                Ink = WidgetPicture.Color.Parse(style.PrimaryTextColor) with { A = 255 },
                Accent = WidgetPicture.Color.Parse(style.AccentColor) with { A = 255 }
            };
        }

        /// <summary>Closest of the Board's named colors to the widget's accent.</summary>
        private static (string Color, string Style) Nearest(int r, int g, int b) {
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            if (max - min < 40) return (Luminance(r, g, b) > 0.5 ? "Light" : "Dark", "emphasis");
            double hue;
            if (max == r) hue = 60 * (((g - b) / (double)(max - min)) % 6);
            else if (max == g) hue = 60 * ((b - r) / (double)(max - min) + 2);
            else hue = 60 * ((r - g) / (double)(max - min) + 4);
            if (hue < 0) hue += 360;
            return hue switch {
                < 20 or >= 330 => ("Attention", "attention"),
                < 70 => ("Warning", "warning"),
                < 170 => ("Good", "good"),
                _ => ("Accent", "accent")
            };
        }

        private static double Luminance(int r, int g, int b) => (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;

        private static (int A, int R, int G, int B) Argb(string value) {
            var hex = (value ?? "").TrimStart('#');
            if (hex.Length == 6) hex = "FF" + hex;
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb)) return (255, 0, 0, 0);
            return ((int)(argb >> 24), (int)((argb >> 16) & 0xFF), (int)((argb >> 8) & 0xFF), (int)(argb & 0xFF));
        }
    }

    /// <summary>A 1x1 PNG of one color at the given opacity (0-100), as a data URL.</summary>
    internal static string Png(int r, int g, int b, int opacityPercent) {
        var alpha = (byte)Math.Round(Math.Clamp(opacityPercent, 0, 100) * 2.55);
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(output, "IHDR", [0, 0, 0, 1, 0, 0, 0, 1, 8, 6, 0, 0, 0]);
        using (var raw = new MemoryStream()) {
            using (var zlib = new ZLibStream(raw, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write([0, (byte)r, (byte)g, (byte)b, alpha]);
            Chunk(output, "IDAT", raw.ToArray());
        }
        Chunk(output, "IEND", []);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }

    private static void Chunk(Stream output, string type, byte[] data) {
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(BigEndian((uint)data.Length));
        output.Write(typeBytes);
        output.Write(data);
        output.Write(BigEndian(Crc32([.. typeBytes, .. data])));
    }

    private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static uint Crc32(byte[] data) {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data) {
            crc ^= value;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320u : crc >> 1;
        }
        return ~crc;
    }
}
