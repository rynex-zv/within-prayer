#if ANDROID
using Android.Content;
using Android.Graphics;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;
using AColor = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// Draws the Home cards that have no fixed widget layout (qada tracker cards, ruler, sun path, calendar, moon) as one
/// picture at the widget's size, the way HomeWidgets.tsx and QadaWidgets.tsx draw them. Text uses the system font,
/// and Amiri for Arabic. The layout (hw_picture) adds live countdowns and the qada tap zones over the picture.
/// </summary>
internal sealed class AndroidCardPainter {
    private readonly Context _context;
    private readonly Canvas _canvas;
    private readonly AndroidHomeWidgetRenderer.Palette _palette;
    private readonly bool _rtl;
    private readonly float _d;
    private readonly float _sp;
    private readonly IReadOnlyList<string> _hidden;

    public Bitmap Bitmap { get; }
    public int Width { get; }
    public int Height { get; }
    /// <summary>What each tap zone (left to right, top row first) records: a prayer id, "fullDay", or null.</summary>
    public string?[] Taps { get; } = new string?[6];
    /// <summary>Where the overlay's zones start (px from the top), so they line up with the drawn buttons.</summary>
    public int TapsTop { get; private set; }
    public int TapsInset { get; private set; }
    /// <summary>A live countdown over the picture: its left edge (or right edge when <c>AnchorRight</c>) and top (px), size (sp), color.</summary>
    public (float X, float Y, float SizeSp, AColor Color, bool Bold, bool AnchorRight)? Countdown { get; private set; }
    public string Description { get; private set; } = "";

    public AndroidCardPainter(Context context, int widthPx, int heightPx, AndroidHomeWidgetRenderer.Palette palette, bool rtl, IReadOnlyList<string> hidden) {
        _context = context;
        var metrics = context.Resources?.DisplayMetrics;
        _d = metrics?.Density ?? 2f;
        _sp = metrics?.ScaledDensity ?? _d;
        Width = Math.Max(1, widthPx);
        Height = Math.Max(1, heightPx);
        Bitmap = Bitmap.CreateBitmap(Width, Height, Bitmap.Config.Argb8888!)!;
        _canvas = new Canvas(Bitmap);
        _palette = palette;
        _rtl = rtl;
        _hidden = hidden;
    }

    private bool Show(string piece) => !_hidden.Contains(piece, StringComparer.Ordinal);
    private float Dp(float value) => value * _d;
    private float WidthDp => Width / _d;
    private float HeightDp => Height / _d;

    public void Paint(HomeWidgetKind kind, WidgetProjection projection, long now) {
        switch (kind) {
            case HomeWidgetKind.QadaTap: QadaTap(projection.Qada); break;
            case HomeWidgetKind.QadaRemaining: QadaRemaining(projection.Qada); break;
            case HomeWidgetKind.QadaByPrayer: QadaByPrayer(projection.Qada); break;
            case HomeWidgetKind.QadaPlan: QadaPlan(projection.Qada); break;
            case HomeWidgetKind.QadaActivity: QadaActivity(projection.Qada); break;
            case HomeWidgetKind.Ruler: Ruler(projection, now); break;
            case HomeWidgetKind.SunPath: SunPath(projection, now); break;
            // "hijri" is the month card's "main calendar" piece: on, the main calendar's month; off, the other's.
            case HomeWidgetKind.Calendar: Calendar(Show("hijri") == projection.MainCalendarIsHijri ? projection.HijriCalendar ?? projection.Calendar : projection.Calendar); break;
            case HomeWidgetKind.Occasions: Occasions(projection.Occasions); break;
            case HomeWidgetKind.Moon: Moon(projection.Moon); break;
        }
    }

    /// <summary>A message where the card would be (no prayer times yet).</summary>
    public void PaintMessage(string text) {
        var pad = Dp(16);
        Paragraph(text, pad, Width - pad, pad, 14, _palette.Muted, maxLines: 5);
        Description = text;
    }

    // ---------- Text ----------

    private enum Align { Start, End, Center }

    private Paint TextPaint(string text, float sizeSp, AColor color, bool bold, bool mono = false) {
        var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.SubpixelText) { Color = color, TextSize = sizeSp * _sp };
        var arabic = text.Any(ch => ch is >= '؀' and <= 'ۿ');
        paint.SetTypeface(arabic ? Amiri(bold) : mono ? Typeface.Monospace : bold ? Typeface.DefaultBold : Typeface.Default);
        return paint;
    }

    private Typeface? Amiri(bool bold) => _context.Resources!.GetFont(bold ? Resource.Font.amiri_bold : Resource.Font.amiri_regular);

    /// <summary>One line of text in [left, right] at <paramref name="top"/>, shortened with "…" to fit. Returns its height.</summary>
    private float Line(string? text, float left, float right, float top, float sizeSp, AColor color, bool bold = false, Align align = Align.Start, bool mono = false) {
        if (string.IsNullOrEmpty(text)) return 0;
        using var paint = TextPaint(text, sizeSp, color, bold, mono);
        var room = Math.Max(1, right - left);
        var value = global::Android.Text.TextUtils.EllipsizeFormatted(new Java.Lang.String(text), new global::Android.Text.TextPaint(paint), room, global::Android.Text.TextUtils.TruncateAt.End)?.ToString() ?? text;
        var width = paint.MeasureText(value);
        var metrics = paint.GetFontMetrics()!;
        var x = align switch {
            Align.Center => left + (room - width) / 2,
            Align.Start => _rtl ? right - width : left,
            _ => _rtl ? left : right - width
        };
        _canvas.DrawText(value, x, top - metrics.Ascent, paint);
        return metrics.Descent - metrics.Ascent;
    }

    /// <summary>
    /// The first of <paramref name="texts"/> that fits <paramref name="room"/> at the largest size from
    /// <paramref name="sizeSp"/> down to <paramref name="minSp"/>; if none fits, the last text at the smallest size
    /// (Line then shortens it). Small widgets keep whole prayer names instead of "الف…".
    /// </summary>
    private (string Text, float SizeSp) Fit(float room, float sizeSp, float minSp, bool bold, params string[] texts) {
        foreach (var text in texts) {
            for (var size = sizeSp; size >= minSp; size -= 0.5f) {
                if (Measure(text, size, bold) <= room) return (text, size);
            }
        }
        return (texts[^1], minSp);
    }

    private float Measure(string text, float sizeSp, bool bold = false, bool mono = false) {
        using var paint = TextPaint(text, sizeSp, _palette.Foreground, bold, mono);
        return paint.MeasureText(text);
    }

    private float LineHeight(string text, float sizeSp, bool bold = false) {
        using var paint = TextPaint(text, sizeSp, _palette.Foreground, bold);
        var metrics = paint.GetFontMetrics()!;
        return metrics.Descent - metrics.Ascent;
    }

    /// <summary>Text over several lines (up to <paramref name="maxLines"/>). Returns its height.</summary>
    private float Paragraph(string? text, float left, float right, float top, float sizeSp, AColor color, bool bold = false, int maxLines = 2) {
        if (string.IsNullOrEmpty(text)) return 0;
        using var paint = TextPaint(text, sizeSp, color, bold);
        var layout = global::Android.Text.StaticLayout.Builder.Obtain(text, 0, text.Length, new global::Android.Text.TextPaint(paint), (int)Math.Max(1, right - left))!
            .SetMaxLines(maxLines)!
            .SetEllipsize(global::Android.Text.TextUtils.TruncateAt.End)!
            .SetAlignment(global::Android.Text.Layout.Alignment.AlignNormal!)!
            .SetTextDirection(_rtl ? global::Android.Text.TextDirectionHeuristics.Rtl! : global::Android.Text.TextDirectionHeuristics.Ltr!)!
            .Build()!;
        _canvas.Save();
        _canvas.Translate(left, top);
        layout.Draw(_canvas);
        _canvas.Restore();
        return layout.Height;
    }

    /// <summary>The header row of the tracker cards: the card's name at the start, a value at the end.</summary>
    private float Header(string? label, string? end, float pad, AColor? endColor = null, bool endBold = false) {
        var top = pad;
        var endWidth = string.IsNullOrEmpty(end) ? 0 : Measure(end, 12, endBold) + Dp(8);
        var height = 0f;
        if (!string.IsNullOrEmpty(end)) height = Line(end, pad, Width - pad, top, 12, endColor ?? _palette.Muted, endBold, Align.End);
        if (!string.IsNullOrEmpty(label)) {
            height = Math.Max(height, Line(label, _rtl ? pad + endWidth : pad, _rtl ? Width - pad : Width - pad - endWidth, top, 12, _palette.Muted));
        }
        return height == 0 ? 0 : height + Dp(8);
    }

    private string Label(string key) => LocalizationManager.Translate(key);

    private bool Empty(WidgetQadaData? qada, string labelKey) {
        if (qada is { HasData: true }) return false;
        var pad = Dp(16);
        var top = pad + Line(Label(labelKey), pad, Width - pad, pad, 12, _palette.Muted) + Dp(8);
        Paragraph(qada?.EmptyText ?? Label("qadaWidgetEmpty"), pad, Width - pad, top, 14, _palette.Muted, maxLines: 4);
        Description = Label(labelKey);
        return true;
    }

    // ---------- Qada: record taps ----------

    private void QadaTap(WidgetQadaData? qada) {
        if (Empty(qada, "homeWidget_qadaTap")) return;
        var pad = Dp(12);
        var label = Label("homeWidget_qadaTap");
        var top = pad + (Show("header") ? Header(label, qada!.PrayedToday, pad) : 0);
        var roomy = HeightDp >= 120 || WidthDp >= 250;
        var items = qada!.Prayers.Select(prayer => (Id: prayer.Id, Prayer: (WidgetQadaPrayer?)prayer)).ToList();
        if (roomy && Show("fullDay") && items.Count < 6) items.Add(("fullDay", null));
        items = items.Take(6).ToList();
        TapsTop = (int)top;
        TapsInset = (int)pad;
        var rows = items.Count > 3 ? 2 : 1;
        var gap = Dp(6);
        var cellWidth = (Width - 2 * pad) / 3f;
        var cellHeight = (Height - top - pad) / 2f; // the overlay always has two rows
        for (var index = 0; index < items.Count; index++) {
            var row = index / 3;
            var column = index % 3;
            var visualColumn = _rtl ? 2 - column : column;
            Taps[row * 3 + visualColumn] = items[index].Id;
            if (rows == 1) Taps[3 + visualColumn] = items[index].Id; // one row of buttons spans both rows of zones
            var left = pad + visualColumn * cellWidth + gap / 2;
            var cellTop = top + row * cellHeight + gap / 2;
            var rect = new RectF(left, cellTop, left + cellWidth - gap, cellTop + (rows == 1 ? cellHeight * 2 : cellHeight) - gap);
            var (id, prayer) = items[index];
            using var paint = new Paint(PaintFlags.AntiAlias);
            if (prayer is null) {
                paint.Color = _palette.Accent;
                _canvas.DrawRoundRect(rect, Dp(12), Dp(12), paint);
                var (text, textSize) = Fit(rect.Width() - Dp(8), 12, 9, true, $"✓ {qada.FullDayLabel}", qada.FullDayLabel, "✓");
                Line(text, rect.Left + Dp(4), rect.Right - Dp(4), rect.CenterY() - LineHeight(text, textSize, true) / 2, textSize, _palette.OnAccent, true, Align.Center);
                continue;
            }
            var done = prayer.Planned > 0 && prayer.PrayedToday >= prayer.Planned;
            paint.SetStyle(global::Android.Graphics.Paint.Style.Stroke);
            paint.StrokeWidth = Dp(1);
            paint.Color = done ? AColor.Argb(128, _palette.Accent.R, _palette.Accent.G, _palette.Accent.B) : _palette.Border;
            _canvas.DrawRoundRect(rect, Dp(12), Dp(12), paint);
            var (name, nameSize) = Fit(rect.Width() - Dp(8), 12, 9, true, $"+ {prayer.Name}", prayer.Name);
            var counts = roomy && Show("counts");
            var count = prayer.Planned > 0 ? $"{prayer.PrayedToday}/{prayer.Planned}" : prayer.PrayedToday.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var nameHeight = LineHeight(name, nameSize, true);
            var block = nameHeight + (counts ? LineHeight(count, 12) : 0);
            var y = rect.CenterY() - block / 2;
            Line(name, rect.Left + Dp(4), rect.Right - Dp(4), y, nameSize, done ? _palette.Accent : _palette.Foreground, true, Align.Center);
            if (counts) Line(count, rect.Left + Dp(4), rect.Right - Dp(4), y + nameHeight, 12, _palette.Muted, align: Align.Center);
        }
        Description = $"{label}. {qada.PrayedToday}";
    }

    // ---------- Qada: remaining ----------

    private void QadaRemaining(WidgetQadaData? qada) {
        if (Empty(qada, "homeWidget_qadaRemaining")) return;
        var pad = Dp(16);
        var label = Label("homeWidget_qadaRemaining");
        if (Show("label")) Line(label, pad, Width - pad, pad, 12, _palette.Muted);
        var size = qada!.Finished ? 16f : WidthDp >= 300 ? 30 : WidthDp >= 200 ? 24 : 18;
        var height = LineHeight(qada.Headline, size, true) * 2;
        var top = Math.Max(pad + Dp(20), (Height - height) / 2);
        Paragraph(qada.Headline, pad, Width - pad, top, size, qada.Finished ? _palette.Accent : _palette.Foreground, true);
        if (Show("summary")) {
            var line = WidthDp >= 160 && qada.PrayedTotal.Length > 0 ? $"{qada.PrayedTotal} · {qada.PrayedThisWeek}" : qada.PrayedThisWeek;
            var lineHeight = LineHeight(line, 12);
            Line(line, pad, Width - pad, Height - pad - lineHeight, 12, _palette.Muted);
        }
        Description = $"{label}. {qada.Headline}";
    }

    // ---------- Qada: by prayer ----------

    private void QadaByPrayer(WidgetQadaData? qada) {
        if (Empty(qada, "homeWidget_qadaByPrayer")) return;
        var pad = Dp(12);
        var label = Label("homeWidget_qadaByPrayer");
        var top = pad + (Show("label") ? Header(label, null, pad) : 0);
        var bars = !qada!.Quiet && Show("bars");
        var rows = qada.Prayers;
        var slot = (Height - top - pad) / Math.Max(1, rows.Count);
        using var track = new Paint(PaintFlags.AntiAlias) { Color = _palette.Track };
        using var fill = new Paint(PaintFlags.AntiAlias) { Color = _palette.Accent };
        foreach (var prayer in rows) {
            var owed = prayer.Owed ?? 0;
            var value = qada.Quiet ? prayer.Prayed.ToString(System.Globalization.CultureInfo.InvariantCulture) : $"{prayer.Prayed} / {owed}";
            var textHeight = LineHeight(prayer.Name, 12);
            var block = textHeight + (bars ? Dp(6) : 0);
            var y = top + (slot - block) / 2;
            var valueWidth = Measure(value, 12) + Dp(8);
            Line(value, pad, Width - pad, y, 12, _palette.Muted, align: Align.End);
            Line(prayer.Name, _rtl ? pad + valueWidth : pad, _rtl ? Width - pad : Width - pad - valueWidth, y, 12, _palette.Foreground);
            if (bars) {
                var barTop = y + textHeight + Dp(2);
                _canvas.DrawRoundRect(new RectF(pad, barTop, Width - pad, barTop + Dp(4)), Dp(2), Dp(2), track);
                var share = owed > 0 ? Math.Min(prayer.Prayed, owed) / (float)owed : prayer.Prayed > 0 ? 1 : 0;
                if (share > 0) {
                    var length = (Width - 2 * pad) * share;
                    var rect = _rtl ? new RectF(Width - pad - length, barTop, Width - pad, barTop + Dp(4)) : new RectF(pad, barTop, pad + length, barTop + Dp(4));
                    _canvas.DrawRoundRect(rect, Dp(2), Dp(2), fill);
                }
            }
            top += slot;
        }
        Description = label;
    }

    // ---------- Qada: today's plan ----------

    private void QadaPlan(WidgetQadaData? qada) {
        if (Empty(qada, "homeWidget_qadaPlan")) return;
        var pad = Dp(12);
        var label = Label("homeWidget_qadaPlan");
        var total = Show("total") && qada!.PlanProgress.Length > 0 ? qada.PlanProgress : null;
        var top = pad + (Show("label") || total != null ? Header(Show("label") ? label : null, total, pad, qada!.PlanComplete ? _palette.Accent : _palette.Foreground, true) : 0);
        if (qada!.PlanState != "active") {
            Paragraph(qada.PlanMessage, pad, Width - pad, top, 14, qada.PlanState == "finished" ? _palette.Accent : _palette.Muted, qada.PlanState == "finished", maxLines: 4);
            Description = $"{label}. {qada.PlanMessage}";
            return;
        }
        var rows = qada.Prayers.Where(prayer => prayer.Planned > 0).ToList();
        var slot = (Height - top - pad) / Math.Max(1, rows.Count);
        foreach (var prayer in rows) {
            var done = prayer.PrayedToday >= prayer.Planned;
            var value = done ? $"{prayer.Planned} ✓" : $"{Math.Min(Math.Max(prayer.PrayedToday, 0), prayer.Planned)} / {prayer.Planned}";
            var height = LineHeight(prayer.Name, 14);
            var y = top + (slot - height) / 2;
            var valueWidth = Measure(value, 12, done) + Dp(8);
            Line(value, pad, Width - pad, y + Dp(1), 12, done ? _palette.Accent : _palette.Muted, done, Align.End);
            Line(prayer.Name, _rtl ? pad + valueWidth : pad, _rtl ? Width - pad : Width - pad - valueWidth, y, 14, _palette.Foreground);
            top += slot;
        }
        Description = $"{label}. {qada.PlanProgress}";
    }

    // ---------- Qada: activity ----------

    private void QadaActivity(WidgetQadaData? qada) {
        if (Empty(qada, "homeWidget_qadaActivity")) return;
        var pad = Dp(12);
        var label = Label("homeWidget_qadaActivity");
        var top = pad + (Show("label") || Show("week") ? Header(Show("label") ? label : null, Show("week") ? qada!.PrayedThisWeek : null, pad) : 0);
        var from = DateTime.ParseExact(qada!.ActivityFrom, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var lead = ((int)from.DayOfWeek + 6) % 7;
        var cells = Enumerable.Repeat<int?>(null, lead).Concat(qada.Activity.Select(count => (int?)count)).ToList();
        var weeks = WidthDp >= 250 ? 26 : 13;
        var totalWeeks = (cells.Count + 6) / 7;
        var tail = cells.Skip(Math.Max(0, totalWeeks - weeks) * 7).ToList();
        var shown = (tail.Count + 6) / 7;
        var max = Math.Max(1, qada.Activity.DefaultIfEmpty(0).Max());
        var gap = Dp(2);
        var cellWidth = (Width - 2 * pad - (shown - 1) * gap) / shown;
        var cellHeight = (Height - top - pad - 6 * gap) / 7;
        int[] alphas = [0, 64, 115, 179, 255];
        using var paint = new Paint(PaintFlags.AntiAlias);
        for (var index = 0; index < tail.Count; index++) {
            if (tail[index] is not { } count) continue;
            var level = count <= 0 ? 0 : Math.Min(4, (int)Math.Ceiling(count * 4.0 / max));
            paint.Color = level == 0 ? _palette.Track : AColor.Argb(alphas[level], _palette.Accent.R, _palette.Accent.G, _palette.Accent.B);
            var week = index / 7;
            var column = _rtl ? shown - 1 - week : week;
            var x = pad + column * (cellWidth + gap);
            var y = top + index % 7 * (cellHeight + gap);
            _canvas.DrawRoundRect(new RectF(x, y, x + cellWidth, y + cellHeight), Dp(2), Dp(2), paint);
        }
        Description = $"{label}. {qada.PrayedThisWeek}";
    }

    // ---------- Ruler ----------

    private void Ruler(WidgetProjection projection, long now) {
        var pad = Dp(16);
        var top = pad;
        var rows = projection.PrayerRows.Where(row => row.TargetUnixMilliseconds > 0).ToList();
        if (Show("prayer")) top += Line($"{projection.NextPrayerName} · {projection.NextPrayerTime}", pad, Width - pad, top, 12, _palette.Muted) + Dp(4);
        if (Show("countdown") && projection.NextPrayerAtUnixMilliseconds > now) {
            var size = Math.Clamp(WidthDp * 0.15f, 24f, 56f);
            size = Math.Min(size, Math.Max(20f, (HeightDp - 90) * 0.8f));
            Countdown = (_rtl ? Width - pad : pad, top, size, _palette.Foreground, false, _rtl);
            top += LineHeight("0:00:00", size) + Dp(8);
        }
        if (rows.Count < 2) return;
        var labels = HeightDp - top / _d >= 70;
        var lineY = labels ? top + (Height - top - pad - Dp(36)) / 2 : top + (Height - top - pad) / 2;
        var step = (Width - 2 * pad) / rows.Count;
        float X(int index) => _rtl ? Width - pad - step * (index + 0.5f) : pad + step * (index + 0.5f);
        var nextIndex = rows.FindIndex(row => row.IsNext);
        using var paint = new Paint(PaintFlags.AntiAlias) { StrokeWidth = Dp(3), StrokeCap = global::Android.Graphics.Paint.Cap.Round };
        paint.Color = _palette.Track;
        _canvas.DrawLine(X(0), lineY, X(rows.Count - 1), lineY, paint);
        var reached = X(0);
        if (nextIndex > 0) {
            var previous = rows[nextIndex - 1].TargetUnixMilliseconds;
            var next = rows[nextIndex].TargetUnixMilliseconds;
            var share = next > previous ? Math.Clamp((now - previous) / (float)(next - previous), 0, 1) : 0;
            reached = X(nextIndex - 1) + (_rtl ? -1 : 1) * share * step;
        } else if (nextIndex < 0) reached = X(rows.Count - 1);
        paint.Color = _palette.Accent;
        _canvas.DrawLine(X(0), lineY, reached, lineY, paint);
        for (var index = 0; index < rows.Count; index++) {
            var isNext = index == nextIndex;
            var past = nextIndex < 0 || index < nextIndex;
            paint.SetStyle(isNext ? global::Android.Graphics.Paint.Style.Stroke : global::Android.Graphics.Paint.Style.Fill);
            paint.Color = isNext || past ? _palette.Accent : _palette.Muted;
            _canvas.DrawCircle(X(index), lineY, Dp(isNext ? 6 : 4), paint);
            if (!labels) continue;
            var color = isNext ? _palette.Accent : _palette.Muted;
            var left = X(index) - step / 2;
            var nameTop = lineY + Dp(10);
            var nameHeight = Line(rows[index].Name, left, left + step, nameTop, 11, color, isNext, Align.Center);
            Line(rows[index].Time, left, left + step, nameTop + nameHeight, 11, isNext ? _palette.Accent : _palette.Foreground, isNext, Align.Center);
        }
        Description = $"{projection.NextPrayerName} {projection.NextPrayerTime}";
    }

    // ---------- Sun path ----------

    private void SunPath(WidgetProjection projection, long now) {
        var pad = Dp(16);
        var top = pad;
        var sunColor = AColor.ParseColor("#F0A44C");
        var headerHeight = 0f;
        if (Show("countdown") && projection.NextPrayerAtUnixMilliseconds > now) {
            // The pill; the live countdown sits on it.
            var width = Measure("0:00:00", 12, true) + Dp(20);
            var height = LineHeight("0:00:00", 12, true) + Dp(8);
            var left = _rtl ? pad : Width - pad - width;
            using var pill = new Paint(PaintFlags.AntiAlias) { Color = AColor.Argb(38, 0xF0, 0xA4, 0x4C) };
            _canvas.DrawRoundRect(new RectF(left, top, left + width, top + height), height / 2, height / 2, pill);
            Countdown = (_rtl ? left + Dp(10) : left + width - Dp(10), top + Dp(4), 12, AColor.ParseColor("#FCD34D"), true, !_rtl);
            headerHeight = height;
        }
        if (Show("next")) {
            var reserve = headerHeight > 0 ? Measure("0:00:00", 12, true) + Dp(28) : 0;
            var left = _rtl ? pad + reserve : pad;
            var right = _rtl ? Width - pad : Width - pad - reserve;
            var labelHeight = Line(Label("homeWidget_sunPath"), left, right, top, 12, _palette.Muted);
            var name = projection.NextPrayerName;
            var nameWidth = Measure(name, 18, true) + Dp(6);
            var y = top + labelHeight;
            var nameHeight = Line(name, left, right, y, 18, _palette.Foreground, true);
            Line(projection.NextPrayerTime, _rtl ? left : left + nameWidth, _rtl ? right - nameWidth : right, y, 18, sunColor, true);
            headerHeight = Math.Max(headerHeight, labelHeight + nameHeight);
        }
        top += headerHeight > 0 ? headerHeight + Dp(8) : 0;
        var sunrise = projection.PrayerRows.FirstOrDefault(row => string.Equals(row.Id, "Sunrise", StringComparison.OrdinalIgnoreCase));
        var maghrib = projection.PrayerRows.FirstOrDefault(row => string.Equals(row.Id, "Maghrib", StringComparison.OrdinalIgnoreCase));
        if (sunrise is null || maghrib is null || maghrib.TargetUnixMilliseconds <= sunrise.TargetUnixMilliseconds) return;
        var horizon = Height - pad - Dp(4);
        var cx = Width / 2f;
        var rx = Width / 2f - pad - Dp(8);
        var ry = Math.Max(Dp(20), horizon - top - Dp(14));
        (float X, float Y) Point(long at) {
            var t = Math.Clamp((at - sunrise.TargetUnixMilliseconds) / (double)(maghrib.TargetUnixMilliseconds - sunrise.TargetUnixMilliseconds), 0, 1);
            var angle = Math.PI * t;
            return ((float)(_rtl ? cx + rx * Math.Cos(angle) : cx - rx * Math.Cos(angle)), (float)(horizon - ry * Math.Sin(angle)));
        }
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetStyle(global::Android.Graphics.Paint.Style.Stroke);
        paint.StrokeWidth = Dp(1);
        paint.Color = _palette.Border;
        _canvas.DrawLine(pad, horizon, Width - pad, horizon, paint);
        var oval = new RectF(cx - rx, horizon - ry, cx + rx, horizon + ry);
        paint.StrokeWidth = Dp(1.5f);
        paint.Color = AColor.Argb(102, _palette.Muted.R, _palette.Muted.G, _palette.Muted.B);
        paint.SetPathEffect(new DashPathEffect([Dp(3), Dp(4)], 0));
        _canvas.DrawArc(oval, 180, 180, false, paint);
        paint.SetPathEffect(null);
        var isDay = now >= sunrise.TargetUnixMilliseconds && now <= maghrib.TargetUnixMilliseconds;
        if (isDay) {
            var t = (now - sunrise.TargetUnixMilliseconds) / (float)(maghrib.TargetUnixMilliseconds - sunrise.TargetUnixMilliseconds);
            paint.StrokeWidth = Dp(2.5f);
            paint.StrokeCap = global::Android.Graphics.Paint.Cap.Round;
            paint.Color = sunColor;
            _canvas.DrawArc(oval, _rtl ? 360 : 180, (_rtl ? -180 : 180) * t, false, paint);
        }
        foreach (var row in projection.PrayerRows.Where(row => row.TargetUnixMilliseconds >= sunrise.TargetUnixMilliseconds && row.TargetUnixMilliseconds <= maghrib.TargetUnixMilliseconds)) {
            var (x, y) = Point(row.TargetUnixMilliseconds);
            paint.SetStyle(row.IsNext ? global::Android.Graphics.Paint.Style.Stroke : global::Android.Graphics.Paint.Style.Fill);
            paint.StrokeWidth = Dp(2);
            paint.Color = row.IsNext ? sunColor : _palette.Foreground;
            _canvas.DrawCircle(x, y, Dp(row.IsNext ? 5 : 3.5f), paint);
        }
        if (isDay) {
            var (x, y) = Point(now);
            paint.SetStyle(global::Android.Graphics.Paint.Style.Stroke);
            paint.StrokeWidth = Dp(1.5f);
            paint.Color = AColor.Argb(77, 0xF0, 0xA4, 0x4C);
            _canvas.DrawCircle(x, y, Dp(11), paint);
            paint.SetStyle(global::Android.Graphics.Paint.Style.Fill);
            paint.Color = sunColor;
            _canvas.DrawCircle(x, y, Dp(7), paint);
        }
        Description = $"{Label("homeWidget_sunPath")}. {projection.NextPrayerName} {projection.NextPrayerTime}";
    }

    // ---------- Calendar ----------

    private void Calendar(WidgetCalendarData? calendar) {
        if (calendar is null || calendar.Days.Count == 0) return;
        var pad = Dp(16);
        var hijriWidth = Show("other") ? Math.Min(Measure(calendar.HijriTitle, 12) + Dp(8), (Width - 2 * pad) / 2) : 0;
        if (Show("other")) Line(calendar.HijriTitle, pad, Width - pad, pad + Dp(2), 12, _palette.Muted, align: Align.End);
        var titleHeight = Line(calendar.MonthTitle, _rtl ? pad + hijriWidth : pad, _rtl ? Width - pad : Width - pad - hijriWidth, pad, 14, _palette.Foreground, true);
        var top = pad + titleHeight + Dp(6);
        var cells = new List<WidgetCalendarDay?>();
        cells.AddRange(Enumerable.Repeat<WidgetCalendarDay?>(null, calendar.Leading));
        cells.AddRange(calendar.Days);
        while (cells.Count % 7 != 0) cells.Add(null);
        var rows = cells.Count / 7 + (Show("weekdays") ? 1 : 0);
        var cellWidth = (Width - 2 * pad) / 7;
        var cellHeight = (Height - top - pad) / rows;
        float Column(int index) => _rtl ? Width - pad - cellWidth * (index + 1) : pad + cellWidth * index;
        var size = Math.Clamp(cellHeight / _sp * 0.5f, 9f, 13f);
        var row = 0;
        if (Show("weekdays")) {
            // Full names when every one of them fits its column, else the short ones.
            var full = calendar.WeekdaysLong.Count == 7 && calendar.WeekdaysLong.All(name => Measure(name, size) + Dp(4) <= cellWidth);
            var names = full ? calendar.WeekdaysLong : calendar.Weekdays;
            for (var index = 0; index < 7; index++) {
                var name = names.ElementAtOrDefault(index) ?? "";
                Line(name, Column(index), Column(index) + cellWidth, top + (cellHeight - LineHeight(name, size, true)) / 2, size, index == 5 ? _palette.Accent : _palette.Muted, true, Align.Center);
            }
            row = 1;
        }
        using var circle = new Paint(PaintFlags.AntiAlias) { Color = _palette.Accent };

        for (var index = 0; index < cells.Count; index++) {
            if (cells[index] is not { } day) continue;
            var left = Column(index % 7);
            var y = top + (row + index / 7) * cellHeight;
            var text = day.Day.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var textHeight = LineHeight(text, size, day.IsToday);
            if (day.IsToday) {
                var radius = Math.Min(cellWidth, cellHeight) / 2 - Dp(1);
                _canvas.DrawCircle(left + cellWidth / 2, y + cellHeight / 2, radius, circle);
            }
            Line(text, left, left + cellWidth, y + (cellHeight - textHeight) / 2, size,
                day.IsToday ? _palette.OnAccent : day.IsOccasion ? OccasionColor(day.Kind) : _palette.Foreground, day.IsToday, Align.Center);
        }
        Description = $"{calendar.MonthTitle}. {calendar.HijriTitle}";
    }

    // ---------- Occasions ----------

    /// <summary>The next occasions as the in-app card draws them: a colored mark, the name, the date and how far away.</summary>
    private void Occasions(WidgetOccasionsData? occasions) {
        if (occasions is null) return;
        var pad = Dp(16);
        var top = pad + Line(occasions.Title, pad, Width - pad, pad, 12, _palette.Muted, true) + Dp(8);
        using var mark = new Paint(PaintFlags.AntiAlias);
        foreach (var item in occasions.Items) {
            var date = Show("other") ? $"{item.Date} · {item.OtherDate}" : item.Date;
            var rowHeight = LineHeight(item.Label, 14, true) + Dp(2) + LineHeight(date, 11);
            if (top + rowHeight > Height - pad) break;
            mark.Color = OccasionColor(item.Kind);
            var markX = _rtl ? Width - pad - Dp(3) : pad;
            _canvas.DrawRoundRect(markX, top + Dp(2), markX + Dp(3), top + rowHeight - Dp(2), Dp(2), Dp(2), mark);
            var left = _rtl ? pad : pad + Dp(10);
            var right = _rtl ? Width - pad - Dp(10) : Width - pad;
            var whenWidth = Show("when") ? Math.Min(Measure(item.When, 11, true) + Dp(8), (right - left) / 3) : 0;
            if (Show("when")) Line(item.When, left, right, top + Dp(1), 11, item.DaysAway <= 1 ? _palette.Accent : _palette.Muted, true, Align.End);
            var nameHeight = Line(item.Label, _rtl ? left + whenWidth : left, _rtl ? right : right - whenWidth, top, 14, _palette.Foreground, true);
            Line(date, left, right, top + nameHeight + Dp(2), 11, _palette.Muted);
            top += rowHeight + Dp(10);
        }
        Description = string.Join(". ", occasions.Items.Take(3).Select(item => $"{item.Label}, {item.Date}"));
    }

    /// <summary>The occasion colors of the in-app calendar (calendar.tsx OCCASION_TONE): gold eids, violet nights, green births, muted remembrance.</summary>
    private AColor OccasionColor(string kind) => kind switch {
        "eid" => AColor.ParseColor("#FBBF24"),
        "night" => AColor.ParseColor("#A78BFA"),
        "birth" => AColor.ParseColor("#34D399"),
        "remembrance" => _palette.Muted,
        _ => AColor.ParseColor("#38BDF8")
    };

    // ---------- Moon ----------

    private void Moon(WidgetMoonData? moon) {
        if (moon is null) return;
        var pad = Dp(16);
        var big = WidthDp >= 150 && HeightDp >= 150;
        var wide = WidthDp >= 200;
        var upcoming = Show("upcoming") ? moon.Upcoming : [];
        var bottom = big && upcoming.Count > 0 ? Dp(64) : 0;
        var areaTop = pad;
        var areaHeight = Height - 2 * pad - bottom;
        var side = Math.Min(big ? Dp(96) : wide ? Dp(64) : Dp(56), Math.Min(areaHeight * (wide ? 1 : 0.6f), Width - 2 * pad));
        var nameSize = big ? 20f : 14f;
        var nameHeight = LineHeight(moon.Name, nameSize, true);
        var detail = Show("illumination") ? moon.Illuminated : "";
        var detailHeight = detail.Length > 0 ? LineHeight(detail, 12) : 0;
        if (!wide) {
            // Stacked and centred: the moon, its name, how much is lit.
            var block = side + Dp(4) + nameHeight + detailHeight;
            var y = areaTop + Math.Max(0, (areaHeight - block) / 2);
            DrawMoon(Width / 2f, y + side / 2, side / 2, moon);
            y += side + Dp(4);
            Line(moon.Name, pad, Width - pad, y, nameSize, _palette.Foreground, true, Align.Center);
            Line(detail, pad, Width - pad, y + nameHeight, 12, _palette.Muted, align: Align.Center);
        } else {
            var cy = areaTop + areaHeight / 2;
            var moonX = _rtl ? Width - pad - side / 2 : pad + side / 2;
            DrawMoon(moonX, cy, side / 2, moon);
            var textLeft = _rtl ? pad : pad + side + Dp(12);
            var textRight = _rtl ? Width - pad - side - Dp(12) : Width - pad;
            var eventsWidth = 0f;
            if (!big && upcoming.Count > 0) {
                // Next full and new moon at the end, as on Home.
                var pairs = upcoming.Where(item => item.Key is "full" or "new").ToList();
                eventsWidth = pairs.Select(item => Measure($"{item.Name}  {item.Date}", 12)).DefaultIfEmpty(0).Max() + Dp(8);
                var lineHeight = LineHeight("8", 12);
                var y = cy - pairs.Count * lineHeight / 2;
                foreach (var item in pairs) {
                    var dateWidth = Measure(item.Date, 12, true);
                    Line(item.Date, pad, Width - pad, y, 12, _palette.Foreground, true, Align.End);
                    Line(item.Name, _rtl ? pad + dateWidth + Dp(6) : textRight - eventsWidth, _rtl ? textLeft + eventsWidth : Width - pad - dateWidth - Dp(6), y, 12, _palette.Muted, align: Align.End);
                    y += lineHeight;
                }
            }
            var textTop = cy - (nameHeight + detailHeight) / 2;
            Line(moon.Name, _rtl ? textLeft + eventsWidth : textLeft, _rtl ? textRight : textRight - eventsWidth, textTop, nameSize, _palette.Foreground, true);
            Line(detail, _rtl ? textLeft + eventsWidth : textLeft, _rtl ? textRight : textRight - eventsWidth, textTop + nameHeight, 12, _palette.Muted);
        }
        if (big && upcoming.Count > 0) {
            using var divider = new Paint { Color = _palette.Border, StrokeWidth = Dp(1) };
            var lineY = Height - pad - bottom + Dp(6);
            _canvas.DrawLine(pad, lineY, Width - pad, lineY, divider);
            var columnWidth = (Width - 2 * pad) / 4;
            for (var index = 0; index < upcoming.Count && index < 4; index++) {
                var item = upcoming[index];
                var left = _rtl ? Width - pad - columnWidth * (index + 1) : pad + columnWidth * index;
                var y = lineY + Dp(8);
                var icon = new WidgetMoonData {
                    Illumination = item.Key == "new" ? 0 : item.Key == "full" ? 1 : 0.5,
                    Phase = item.Key is "firstQuarter" or "new" ? 0.25 : 0.75,
                    Southern = moon.Southern
                };
                DrawMoon(left + columnWidth / 2, y + Dp(10), Dp(10), icon);
                y += Dp(23);
                var nameH = Line(item.Name, left, left + columnWidth, y, 10, _palette.Muted, align: Align.Center);
                Line(item.Date, left, left + columnWidth, y + nameH, 10, _palette.Foreground, true, Align.Center);
            }
        }
        Description = $"{moon.Name}. {moon.Illuminated}";
    }

    /// <summary>The disc: dark part in the card's track color, the lit part light, as Home's MoonMark.</summary>
    private void DrawMoon(float cx, float cy, float radius, WidgetMoonData moon) {
        using var paint = new Paint(PaintFlags.AntiAlias) { Color = _palette.Track };
        _canvas.DrawCircle(cx, cy, radius, paint);
        var illumination = Math.Clamp(moon.Illumination, 0, 1);
        if (illumination <= 0.005) return;
        var litRight = (moon.Phase < 0.5) != moon.Southern;
        using var path = new global::Android.Graphics.Path();
        // Outer half (the lit limb), then back along the terminator: an ellipse of half-width k·r.
        var k = (float)(1 - 2 * illumination);
        var steps = 48;
        for (var step = 0; step <= steps; step++) {
            var angle = -Math.PI / 2 + Math.PI * step / steps;
            var x = (float)(radius * Math.Cos(angle)) * (litRight ? 1 : -1);
            var y = (float)(radius * Math.Sin(angle));
            if (step == 0) path.MoveTo(cx + x, cy + y); else path.LineTo(cx + x, cy + y);
        }
        for (var step = steps; step >= 0; step--) {
            var angle = -Math.PI / 2 + Math.PI * step / steps;
            var x = k * (float)(radius * Math.Cos(angle)) * (litRight ? 1 : -1);
            var y = (float)(radius * Math.Sin(angle));
            path.LineTo(cx + x, cy + y);
        }
        path.Close();
        paint.Color = _palette.Dark ? AColor.ParseColor("#F4F2EA") : AColor.ParseColor("#F0C96A");
        _canvas.DrawPath(path, paint);
    }
}
#endif
