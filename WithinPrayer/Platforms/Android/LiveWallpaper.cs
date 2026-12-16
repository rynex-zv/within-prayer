#if ANDROID
using System.Text.Json;
using System.Text.Json.Serialization;
using Android.App;
using Android.Content;
using Android.Graphics;
using WithinPrayer.Core.Models;
using WithinPrayer.Services;
using AColor = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;
using PointF = Android.Graphics.PointF;

namespace WithinPrayer.Platforms.Android;

/// <summary>What the user chose in the wallpaper editor (Settings → Lock screen wallpaper).</summary>
internal sealed record WallpaperOptions {
    /// <summary>dial (hands, prayers on the rim), ring (digital time in a 24-hour prayer ring), digital, none.</summary>
    public string Clock { get; init; } = "dial";
    public bool NextPrayer { get; init; } = true;
    public bool Times { get; init; } = true;
    public bool Hijri { get; init; } = true;
    /// <summary>The numbers 1 to 12 inside the dial (both dial styles).</summary>
    public bool Numbers { get; init; }
    /// <summary>Dial only: a second, outer ring numbered 0 to 23 that carries the prayers; the 12-hour face sits inside it.</summary>
    public bool Ring24 { get; init; }
    /// <summary>Dial only: the 12-hour clock (face, numbers, hands). Off leaves the 24-hour prayer clock alone.</summary>
    public bool Face { get; init; } = true;
    /// <summary>
    /// Dial only: the rest of the day (now to midnight) is coloured on the ring, the prayers still to come today in
    /// colour and the ones that passed in white; at midnight everything is coloured again. Easy to read at a glance.
    /// </summary>
    public bool Remaining { get; init; }
    /// <summary>
    /// Behind the block: shade (the picture darkens softly so the clock reads on any image), card (a rounded
    /// see-through card, so it looks like a lock-screen widget) or none.
    /// </summary>
    public string Backdrop { get; init; } = "shade";
    /// <summary>Middle of the block, as a share of the screen height (the user drags it in the preview).</summary>
    public double Position { get; init; } = 0.6;
    public double Size { get; init; } = 1.0;
    /// <summary>The clock: rim, ticks, numbers, hands, prayer dots.</summary>
    public string Color { get; init; } = "#FFFFFF";
    /// <summary>The words and times: prayer names, the next prayer, the times row, the Hijri date.</summary>
    public string TextColor { get; init; } = "#FFFFFF";
    /// <summary>The highlight: prayer hand, the arc, the next prayer and the prayers still to come.</summary>
    public string Accent { get; init; } = "#F2C14E";

    public static readonly string[] Clocks = ["dial", "dial12", "ring", "digital", "none"];

    /// <summary>As the editor page reads it (camelCase, whatever the RPC serializer's naming).</summary>
    public static readonly string[] Backdrops = ["shade", "card", "none"];

    public object ToPayload() => new { clock = Clock, nextPrayer = NextPrayer, times = Times, hijri = Hijri, numbers = Numbers, ring24 = Ring24, face = Face, remaining = Remaining, backdrop = Backdrop, position = Position, size = Size, color = Color, textColor = TextColor, accent = Accent };

    private static string Hex(string? value, string fallback) =>
        System.Text.RegularExpressions.Regex.IsMatch(value ?? "", "^#[0-9A-Fa-f]{6}$") ? value!.ToUpperInvariant() : fallback;

    public WallpaperOptions Normalized() => this with {
        Clock = Clocks.Contains(Clock) ? Clock : "dial",
        Backdrop = Backdrops.Contains(Backdrop) ? Backdrop : "shade",
        Position = Math.Clamp(double.IsFinite(Position) ? Position : 0.6, 0.15, 0.9),
        Size = Math.Clamp(double.IsFinite(Size) ? Size : 1, 0.6, 1.5),
        Color = Hex(Color, "#FFFFFF"),
        TextColor = Hex(TextColor, "#FFFFFF"),
        Accent = Hex(Accent, "#F2C14E")
    };
}

/// <summary>
/// The live wallpaper's picture, options and drawing. One drawing serves the wallpaper itself and the editor's
/// preview (<see cref="RenderPreview"/>), so what the editor shows is what the lock screen shows.
/// </summary>
internal static class LiveWallpaper {
    /// <summary>Raised when the picture or options change, so a running wallpaper redraws at once.</summary>
    public static event Action? Changed;

    private static readonly JsonSerializerOptions Json = new() {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static string Folder => System.IO.Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "PrayAdFree");
    private static string PicturePath => System.IO.Path.Combine(Folder, "lock_wallpaper.jpg");
    private static string OptionsPath => System.IO.Path.Combine(Folder, "lock_wallpaper.json");

    public static bool HasPicture => File.Exists(PicturePath);

    internal static long PictureStamp() {
        try { return File.Exists(PicturePath) ? File.GetLastWriteTimeUtc(PicturePath).Ticks : 0; } catch (IOException) { return 0; }
    }

    public static void NotifyChanged() => Changed?.Invoke();

    // ---- Options ----

    private static WallpaperOptions? _options;

    public static WallpaperOptions Options {
        get {
            if (_options != null) return _options;
            try {
                if (File.Exists(OptionsPath)) _options = JsonSerializer.Deserialize<WallpaperOptions>(File.ReadAllText(OptionsPath), Json)?.Normalized();
            } catch (Exception exception) when (exception is IOException or JsonException) {
            }
            return _options ??= new WallpaperOptions();
        }
    }

    public static WallpaperOptions SaveOptions(WallpaperOptions options) {
        options = options.Normalized();
        Directory.CreateDirectory(Folder);
        var temporary = OptionsPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(options, Json));
        File.Move(temporary, OptionsPath, overwrite: true);
        _options = options;
        NotifyChanged();
        return options;
    }

    public static WallpaperOptions ReadOptions(JsonElement element) {
        try {
            return element.ValueKind == JsonValueKind.Object
                ? (element.Deserialize<WallpaperOptions>(Json) ?? Options).Normalized()
                : Options;
        } catch (JsonException) {
            return Options;
        }
    }

    // ---- System wallpaper ----

    /// <summary>Whether this app's wallpaper is the one the phone shows.</summary>
    public static bool IsActive(Context context) {
        try {
            var info = WallpaperManager.GetInstance(context)?.WallpaperInfo;
            return info?.PackageName == context.PackageName;
        } catch (Exception) {
            return false;
        }
    }

    /// <summary>Opens the system screen that previews this wallpaper with its "Set" button.</summary>
    public static bool OpenChooser(Activity activity) {
        var component = new ComponentName(activity, Java.Lang.Class.FromType(typeof(PrayerWallpaperService)));
        var direct = new Intent(WallpaperManager.ActionChangeLiveWallpaper);
        direct.PutExtra(WallpaperManager.ExtraLiveWallpaperComponent, component);
        foreach (var intent in new[] { direct, new Intent(WallpaperManager.ActionLiveWallpaperChooser) }) {
            try {
                activity.StartActivity(intent);
                return true;
            } catch (ActivityNotFoundException) {
            }
        }
        return false;
    }

    // ---- Picture ----

    /// <summary>Keeps a copy of the chosen picture, scaled down to the screen, for the wallpaper to draw.</summary>
    public static async Task<bool> SavePictureAsync(Context context, Stream source) {
        using var memory = new MemoryStream();
        await source.CopyToAsync(memory).ConfigureAwait(false);
        var bytes = memory.ToArray();
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, bounds);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return false;
        var metrics = context.Resources?.DisplayMetrics;
        var longest = Math.Max(metrics?.WidthPixels ?? 1440, metrics?.HeightPixels ?? 3040);
        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / (sample * 2) >= longest) sample *= 2;
        using var bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length, new BitmapFactory.Options { InSampleSize = sample });
        if (bitmap == null) return false;
        using var rotated = Rotate(bitmap, Orientation(bytes));
        Directory.CreateDirectory(Folder);
        var temporary = PicturePath + ".tmp";
        await using (var output = File.Create(temporary)) {
            rotated.Compress(Bitmap.CompressFormat.Jpeg!, 90, output);
        }
        File.Move(temporary, PicturePath, overwrite: true);
        _previewPicture?.Recycle();
        _previewPicture = null;
        NotifyChanged();
        return true;
    }

    public static void ClearPicture() {
        try { File.Delete(PicturePath); } catch (IOException) { }
        _previewPicture?.Recycle();
        _previewPicture = null;
        NotifyChanged();
    }

    private static int Orientation(byte[] bytes) {
        try {
            using var stream = new MemoryStream(bytes);
            var exif = new global::Android.Media.ExifInterface(stream);
            return exif.GetAttributeInt(global::Android.Media.ExifInterface.TagOrientation, 1) switch {
                6 => 90,
                3 => 180,
                8 => 270,
                _ => 0
            };
        } catch (Exception) {
            return 0;
        }
    }

    private static Bitmap Rotate(Bitmap bitmap, int degrees) {
        if (degrees == 0) return Bitmap.CreateBitmap(bitmap)!;
        using var matrix = new Matrix();
        matrix.PostRotate(degrees);
        return Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, matrix, true)!;
    }

    internal static Bitmap? LoadPicture(int width, int height) {
        try {
            var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeFile(PicturePath, bounds);
            var sample = 1;
            while (bounds.OutWidth / (sample * 2) >= width && bounds.OutHeight / (sample * 2) >= height) sample *= 2;
            return BitmapFactory.DecodeFile(PicturePath, new BitmapFactory.Options { InSampleSize = sample });
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>The picture filling the screen (cropped around the middle), or the default gradient.</summary>
    internal static void DrawBackground(Canvas canvas, int width, int height, Bitmap? picture) {
        if (picture is { IsRecycled: false }) {
            var scale = Math.Max(width / (float)picture.Width, height / (float)picture.Height);
            var w = picture.Width * scale;
            var h = picture.Height * scale;
            using var paint = new Paint(PaintFlags.FilterBitmap | PaintFlags.AntiAlias);
            canvas.DrawColor(AColor.Black);
            canvas.DrawBitmap(picture, null, new RectF((width - w) / 2f, (height - h) / 2f, (width + w) / 2f, (height + h) / 2f), paint);
            return;
        }
        // The app's night colours (the dark card #062128) as a quiet vertical gradient.
        using var fill = new Paint();
        using var shader = new LinearGradient(0, 0, 0, height,
            [AColor.ParseColor("#0D3440"), AColor.ParseColor("#062128"), AColor.ParseColor("#020D11")],
            [0f, 0.55f, 1f], Shader.TileMode.Clamp!);
        fill.SetShader(shader);
        canvas.DrawRect(0, 0, width, height, fill);
    }

    // ---- Editor preview ----

    private static Bitmap? _previewPicture;
    private static WidgetProjection? _previewProjection;

    /// <summary>The prayer data the editor just drew with, still current: the wallpaper can show it at once.</summary>
    internal static WidgetProjection? FreshProjection() {
        var projection = _previewProjection;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (projection == null || now - _previewLoadedAt > 10 * 60_000) return null;
        if (projection.NextPrayerAtUnixMilliseconds > 0 && now >= projection.NextPrayerAtUnixMilliseconds) return null;
        return projection;
    }
    private static long _previewLoadedAt;

    /// <summary>
    /// The lock screen as the wallpaper would draw it with these (not yet saved) options, as a JPEG data URL. Drawn
    /// at a share of the real screen so the editor gets it quickly; sizes scale with it, so it looks the same.
    /// </summary>
    public static async Task<object> RenderPreview(Context context, WallpaperOptions options, int maxWidth) {
        var metrics = context.Resources?.DisplayMetrics;
        int screenW = metrics?.WidthPixels ?? 1080, screenH = metrics?.HeightPixels ?? 2280;
        if (screenW > screenH) (screenW, screenH) = (screenH, screenW);
        var factor = Math.Min(1f, Math.Clamp(maxWidth, 240, 1080) / (float)screenW);
        int width = Math.Max(1, (int)(screenW * factor)), height = Math.Max(1, (int)(screenH * factor));

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (_previewProjection == null || now - _previewLoadedAt > 60_000
            || (_previewProjection.NextPrayerAtUnixMilliseconds > 0 && now >= _previewProjection.NextPrayerAtUnixMilliseconds)) {
            _previewProjection = (await AndroidWidgetEnvironment.LoadPrayerDataAsync(context, DateTime.Now).ConfigureAwait(false))?.Projection;
            _previewLoadedAt = now;
        }
        if (HasPicture && _previewPicture == null) _previewPicture = LoadPicture(width, height);

        using var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        using (var canvas = new Canvas(bitmap)) {
            DrawBackground(canvas, width, height, HasPicture ? _previewPicture : null);
            if (_previewProjection != null) DrawOverlay(context, canvas, width, height, _previewProjection, options, (metrics?.Density ?? 3f) * factor);
        }
        using var output = new MemoryStream();
        bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 85, output);
        return new {
            image = "data:image/jpeg;base64," + Convert.ToBase64String(output.ToArray()),
            width,
            height
        };
    }

    // ---- Drawing ----

    private static Typeface? _amiri, _amiriBold;

    private static Typeface Font(Context context, string text, bool bold, bool clock) {
        var arabic = !clock && text.Any(ch => ch is >= '؀' and <= 'ۿ');
        if (arabic && OperatingSystem.IsAndroidVersionAtLeast(26)) {
            try {
                _amiri ??= context.Resources!.GetFont(Resource.Font.amiri_regular);
                _amiriBold ??= context.Resources!.GetFont(Resource.Font.amiri_bold);
                if ((bold ? _amiriBold : _amiri) is { } font) return font;
            } catch (Exception) {
            }
        }
        return bold ? Typeface.DefaultBold! : Typeface.Default!;
    }

    private static AColor Fade(AColor color, int alpha) => AColor.Argb(alpha, color.R, color.G, color.B);

    /// <summary>
    /// The prayer clock and the pieces the user switched on, stacked and centred around options.Position: the clock,
    /// the next prayer with its time left, today's times (the next one bright) and the Hijri date.
    /// </summary>
    internal static void DrawOverlay(Context context, Canvas canvas, int width, int height, WidgetProjection projection, WallpaperOptions options, float density) {
        var scale = (float)options.Size;
        float Dp(float value) => value * density * scale;
        _clock = ReadClockMode(context);
        var color = AColor.ParseColor(options.Color);
        var ink = AColor.ParseColor(options.TextColor);
        var accent = AColor.ParseColor(options.Accent);
        var muted = Fade(ink, 205);
        var dim = Fade(ink, 150);
        projection = AsOfNow(projection, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var rtl = projection.IsRtl || projection.Language == "ar";
        var ready = projection.Status == "ready" && !string.IsNullOrEmpty(projection.NextPrayerName);
        var nowLocal = DateTime.Now;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        // Heights of the pieces, to centre the whole block on the chosen position.
        var clockHeight = options.Clock switch { "ring" => Dp(230), "dial" or "dial12" => Dp(280), "digital" => Dp(84), _ => 0f };
        var nextHeight = ready && options.NextPrayer ? Dp(56) : 0;
        var timesHeight = ready && options.Times && projection.PrayerRows.Count > 0 ? Dp(52) : 0;
        var hijriHeight = options.Hijri && !string.IsNullOrEmpty(projection.HijriDate) ? Dp(30) : 0;
        var gap = Dp(14);
        var parts = new[] { clockHeight, nextHeight, timesHeight, hijriHeight }.Where(item => item > 0).ToArray();
        var total = parts.Sum() + (gap * Math.Max(0, parts.Length - 1));
        if (!ready && total == 0) total = Dp(30);
        var top = Math.Clamp((float)(options.Position * height) - (total / 2f), Dp(8), Math.Max(Dp(8), height - total - Dp(8)));

        if (options.Backdrop == "card") {
            // A lock-screen widget look: rounded, see-through dark glass with a faint edge.
            var card = new RectF(Dp(12), top - Dp(18), width - Dp(12), top + total + Dp(18));
            using var glass = new Paint(PaintFlags.AntiAlias) { Color = AColor.Argb(96, 0, 0, 0) };
            canvas.DrawRoundRect(card, Dp(28), Dp(28), glass);
            using var edge = new Paint(PaintFlags.AntiAlias) { Color = AColor.Argb(40, 255, 255, 255), StrokeWidth = Math.Max(1, Dp(1)) };
            edge.SetStyle(Paint.Style.Stroke);
            canvas.DrawRoundRect(card, Dp(28), Dp(28), edge);
        } else if (options.Backdrop == "shade") {
            var pad = Dp(60);
            using var shade = new Paint();
            using var shader = new LinearGradient(0, top - pad, 0, top + total + pad,
                [AColor.Argb(0, 0, 0, 0), AColor.Argb(120, 0, 0, 0), AColor.Argb(120, 0, 0, 0), AColor.Argb(0, 0, 0, 0)],
                [0f, 0.25f, 0.75f, 1f], Shader.TileMode.Clamp!);
            shade.SetShader(shader);
            canvas.DrawRect(0, top - pad, width, top + total + pad, shade);
        }

        using var paint = new Paint(PaintFlags.AntiAlias | PaintFlags.SubpixelText);
        paint.SetShadowLayer(Dp(2.5f), 0, Dp(1), AColor.Argb(110, 0, 0, 0));
        paint.TextAlign = Paint.Align.Center!;
        var center = width / 2f;
        var margin = Dp(options.Backdrop == "card" ? 28 : 20);

        void Text(string value, float baseline, float sizeDp, AColor textColor, bool bold = false, bool clock = false, float x = -1, float room = -1) {
            if (string.IsNullOrEmpty(value)) return;
            paint.Color = textColor;
            paint.SetStyle(Paint.Style.Fill);
            paint.SetTypeface(Font(context, value, bold, clock));
            paint.TextSize = Dp(sizeDp);
            var limit = room > 0 ? room : width - (2 * margin);
            while (paint.MeasureText(value) > limit && paint.TextSize > Dp(7)) paint.TextSize -= Dp(0.5f);
            canvas.DrawText(value, x >= 0 ? x : center, baseline, paint);
        }

        if (!ready) {
            Text(string.IsNullOrWhiteSpace(projection.Error) ? "—" : projection.Error, top + Dp(20), 15, muted);
            return;
        }

        var y = top;
        if (clockHeight > 0) {
            var cy = y + (clockHeight / 2f);
            switch (options.Clock) {
                case "dial": DrawDial(context, canvas, paint, center, cy, Math.Min(Dp(92), (width / 2f) - margin - Dp(44)), Dp, color, ink, accent, projection, nowLocal, nowMs, twelve: false, numbers: options.Numbers, ring24: options.Ring24, face12: options.Face, remaining: options.Remaining); break;
                case "dial12": DrawDial(context, canvas, paint, center, cy, Math.Min(Dp(92), (width / 2f) - margin - Dp(44)), Dp, color, ink, accent, projection, nowLocal, nowMs, twelve: true, numbers: options.Numbers, ring24: false, face12: true, remaining: false); break;
                case "ring": DrawRing(context, canvas, paint, center, cy, Math.Min(Dp(108), (width / 2f) - margin), Dp, color, ink, accent, projection, nowLocal, nowMs, Text); break;
                default: Text(ClockText(context, nowLocal), y + Dp(70), 72, color, bold: true, clock: true); break;
            }
            y += clockHeight + gap;
        }

        if (nextHeight > 0) {
            var nextTime = projection.NextPrayerAtUnixMilliseconds > 0 ? TimeText(Local(projection.NextPrayerAtUnixMilliseconds)) : projection.NextPrayerTime;
            Text($"{projection.NextPrayerName}  {nextTime}", y + Dp(26), 26, ink, bold: true);
            var left = projection.NextPrayerAtUnixMilliseconds - nowMs;
            if (left > 0) {
                var span = TimeSpan.FromMilliseconds(left + 59_999); // whole minutes, rounded up
                Text($"− {(int)span.TotalHours}:{span.Minutes:00}", y + Dp(50), 16, muted, clock: true);
            }
            y += nextHeight + gap;
        }

        if (timesHeight > 0) {
            var rows = projection.PrayerRows;
            var column = (width - (2 * margin)) / rows.Count;
            for (var index = 0; index < rows.Count; index++) {
                var row = rows[index];
                var slot = rtl ? rows.Count - 1 - index : index;
                var x = margin + (column * slot) + (column / 2f);
                var rowColor = row.IsNext ? ink : dim;
                Text(row.Name, y + Dp(18), 13, rowColor, bold: row.IsNext, x: x, room: column - Dp(4));
                Text(RowTime(row), y + Dp(40), 14, rowColor, bold: row.IsNext, clock: true, x: x, room: column - Dp(4));
            }
            y += timesHeight + gap;
        }

        if (hijriHeight > 0) Text(projection.HijriDate, y + Dp(20), 14, dim);
    }

    private static string ClockText(Context context, DateTime now) => TimeText(now);

    // 12 or 24 hours as the app is set; "automatic" follows the phone. 12 hours carries the app's own markers
    // (clockAm/clockPm: ص / م in Arabic, AM / PM in English), like every other time in the app.
    private static (bool Twelve, string Language) _clock = (false, "en");

    private static (bool Twelve, string Language) ReadClockMode(Context context) {
        try {
            var settings = AndroidWidgetEnvironment.LoadSettings();
            var twelve = settings.ClockFormat switch {
                ClockFormat.TwelveHour => true,
                ClockFormat.TwentyFourHour => false,
                _ => !global::Android.Text.Format.DateFormat.Is24HourFormat(context)
            };
            var language = string.IsNullOrWhiteSpace(settings.Language) || settings.Language == "auto"
                ? Java.Util.Locale.Default.Language ?? "en"
                : settings.Language;
            return (twelve, language);
        } catch (Exception) {
            return (!global::Android.Text.Format.DateFormat.Is24HourFormat(context), "en");
        }
    }

    private static string TimeText(DateTime value) => _clock.Twelve
        ? WithinPrayer.Core.Services.ClockText.TwelveHour(value, _clock.Language)
        : value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

    private static string RowTime(WidgetPrayerRow row) =>
        row.TargetUnixMilliseconds > 0 ? TimeText(Local(row.TargetUnixMilliseconds)) : row.Time;

    /// <summary>
    /// The next prayer as of the clock, not as of when the times were read: data a minute or an hour old (a load still
    /// running, or one that failed) must never keep a prayer that has passed marked as the next one.
    /// </summary>
    internal static WidgetProjection AsOfNow(WidgetProjection projection, long nowMs) {
        if (projection.NextPrayerAtUnixMilliseconds <= 0 || nowMs < projection.NextPrayerAtUnixMilliseconds) return projection;
        var next = projection.PrayerRows
            .Where(row => IsPrayer(row) && row.TargetUnixMilliseconds > nowMs)
            .OrderBy(row => row.TargetUnixMilliseconds)
            .FirstOrDefault();
        return projection with {
            PrayerRows = projection.PrayerRows.Select(row => row with { IsNext = ReferenceEquals(row, next) }).ToList(),
            NextPrayerId = next?.Id ?? "",
            NextPrayerName = next?.Name ?? "",
            NextPrayerTime = next?.Time ?? "",
            NextPrayerAtUnixMilliseconds = next?.TargetUnixMilliseconds ?? 0,
        };
    }

    private static bool IsPrayer(WidgetPrayerRow row) => !string.Equals(row.Id, "sunrise", StringComparison.OrdinalIgnoreCase);

    private static bool IsNear(AColor a, AColor b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) < 90;

    private static DateTime Local(long unixMs) => DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;

    /// <summary>
    /// Analog clock: hour and minute hands, twelve ticks, each prayer a dot on the rim at its time (sunrise a ring),
    /// its name just inside; the next one bright, with an arc from now to it while it is less than 12 hours away.
    /// </summary>
    private static void DrawDial(Context context, Canvas canvas, Paint paint, float cx, float cy, float radius, Func<float, float> dp,
        AColor color, AColor ink, AColor accent, WidgetProjection projection, DateTime now, long nowMs, bool twelve, bool numbers, bool ring24, bool face12, bool remaining) {
        static float Angle12(DateTime time) => (float)(((time.Hour % 12) + (time.Minute / 60.0)) / 12.0 * 360.0);
        PointF On(float angle, float r) {
            var radians = (angle - 90) * Math.PI / 180;
            return new PointF(cx + (float)(r * Math.Cos(radians)), cy + (float)(r * Math.Sin(radians)));
        }

        // Without the 12-hour clock, the 24-hour ring is the scale the prayers sit on, so it always shows.
        face12 = face12 || twelve;
        ring24 = !twelve && (ring24 || !face12);
        var face = ring24 ? radius * 0.62f : radius;
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeCap = Paint.Cap.Round;
        paint.Color = Fade(color, 70);
        paint.StrokeWidth = dp(1.5f);
        canvas.DrawCircle(cx, cy, radius, paint);
        if (ring24) {
            // Outer ring: 0 to 23, midnight at the bottom and noon at the top, the same scale as the prayers on it.
            if (face12) canvas.DrawCircle(cx, cy, face, paint);
            var ringPaint = new Paint(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center, TextSize = dp(9.5f) };
            ringPaint.SetTypeface(Typeface.Create(Typeface.Default, TypefaceStyle.Normal));
            var ringMetrics = ringPaint.GetFontMetrics()!;
            for (var hour = 0; hour < 24; hour++) {
                var angle = ((hour + 12) % 24) * 15f;
                var tickOuter = On(angle, radius - dp(3));
                var tickInner = On(angle, radius - dp(hour % 6 == 0 ? 9 : 6));
                paint.Color = Fade(color, hour % 6 == 0 ? 200 : 110);
                paint.StrokeWidth = dp(hour % 6 == 0 ? 2.2f : 1.4f);
                canvas.DrawLine(tickInner.X, tickInner.Y, tickOuter.X, tickOuter.Y, paint);
                var place = On(angle, radius - dp(18));
                ringPaint.Color = Fade(color, hour % 6 == 0 ? 230 : 150);
                canvas.DrawText(hour.ToString(System.Globalization.CultureInfo.InvariantCulture), place.X,
                    place.Y - ((ringMetrics.Ascent + ringMetrics.Descent) / 2f), ringPaint);
            }
        }
        for (var hour = 0; hour < (face12 ? 12 : 0); hour++) {
            var outer = On(hour * 30, face - dp(ring24 ? 4 : 6));
            var inner = On(hour * 30, face - dp(ring24 ? (hour % 3 == 0 ? 11 : 8) : (hour % 3 == 0 ? 16 : 11)));
            paint.Color = Fade(color, hour % 3 == 0 ? 200 : 110);
            paint.StrokeWidth = dp(hour % 3 == 0 ? 3 : 1.8f);
            canvas.DrawLine(inner.X, inner.Y, outer.X, outer.Y, paint);
        }
        if (numbers && face12) {
            var numberPaint = new Paint(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center, TextSize = dp(ring24 ? 11 : 13), Color = Fade(color, 190) };
            numberPaint.SetTypeface(Typeface.Create(Typeface.Default, TypefaceStyle.Normal));
            var numberMetrics = numberPaint.GetFontMetrics()!;
            for (var hour = 1; hour <= 12; hour++) {
                var place = On(hour * 30, face - dp(ring24 ? 20 : 30));
                canvas.DrawText(hour.ToString(System.Globalization.CultureInfo.InvariantCulture), place.X,
                    place.Y - ((numberMetrics.Ascent + numberMetrics.Descent) / 2f), numberPaint);
            }
        }

        // Two dials, both a normal 12-hour clock:
        //  - dial: the prayers sit on the rim on a 24-hour scale (noon at the top, midnight at the bottom), and a thin
        //    prayer hand, like a seconds hand, points at now on that scale;
        //  - dial12: only the prayers of the next 12 hours, at the spot the hour hand will reach them.
        // Names and times sit outside the rim, so the face stays clear.
        // The thin accent arc runs from now to the next prayer: the time left.
        static float Angle24(DateTime time) => (float)(((time.Hour + (time.Minute / 60.0) + 12) % 24) / 24.0 * 360.0);
        const long Day = 86_400_000L, Half = 12 * 3_600_000L;
        var marks = projection.PrayerRows
            .Where(row => row.TargetUnixMilliseconds > 0)
            .Select(row => (Row: row, At: twelve && row.TargetUnixMilliseconds <= nowMs ? row.TargetUnixMilliseconds + Day : row.TargetUnixMilliseconds))
            .Where(item => !twelve || item.At - nowMs < Half)
            .ToList();
        var nextAt = twelve
            ? marks.Where(item => IsPrayer(item.Row) && item.At > nowMs).Select(item => item.At).DefaultIfEmpty(0).Min()
            : projection.PrayerRows.FirstOrDefault(row => row.IsNext)?.TargetUnixMilliseconds ?? 0;
        float MarkAngle(long at) => twelve ? Angle12(Local(at)) : Angle24(Local(at));
        var nowAngle = twelve ? Angle12(now) : Angle24(now);

        remaining = remaining && !twelve;
        if (remaining) {
            // The rest of the day, from now round to midnight at the bottom.
            var hoursLeft = 24.0 - (now.Hour + (now.Minute / 60.0));
            paint.SetStyle(Paint.Style.Stroke);
            paint.Color = accent;
            paint.StrokeWidth = dp(5);
            canvas.DrawArc(new RectF(cx - radius, cy - radius, cx + radius, cy + radius), nowAngle - 90, (float)(hoursLeft * 15.0), false, paint);
        } else if (nextAt > nowMs) {
            var sweep = (float)((nextAt - nowMs) / 3_600_000.0 * (twelve ? 30.0 : 15.0));
            paint.SetStyle(Paint.Style.Stroke);
            paint.Color = accent;
            paint.StrokeWidth = dp(3.5f);
            canvas.DrawArc(new RectF(cx - radius, cy - radius, cx + radius, cy + radius), nowAngle - 90, Math.Min(sweep, 359f), false, paint);
        }

        // Hands.
        if (face12) {
            paint.SetStyle(Paint.Style.Stroke);
            paint.Color = color;
            paint.StrokeWidth = dp(5);
            var hourTip = On(Angle12(now), face * (ring24 ? 0.55f : 0.5f));
            canvas.DrawLine(cx, cy, hourTip.X, hourTip.Y, paint);
            paint.StrokeWidth = dp(2.8f);
            var minuteTip = On(now.Minute * 6f, face * (ring24 ? 0.85f : 0.74f));
            canvas.DrawLine(cx, cy, minuteTip.X, minuteTip.Y, paint);
        }
        paint.SetStyle(Paint.Style.Stroke);
        if (!twelve) {
            // Prayer hand: thin like a seconds hand, a short tail, a small tip on the rim.
            var tip = On(nowAngle, radius);
            var tail = On(nowAngle + 180, radius * 0.15f);
            paint.Color = accent;
            paint.StrokeWidth = dp(1.6f);
            canvas.DrawLine(tail.X, tail.Y, tip.X, tip.Y, paint);
            paint.SetStyle(Paint.Style.Fill);
            canvas.DrawCircle(tip.X, tip.Y, dp(3.5f), paint);
        }
        paint.SetStyle(Paint.Style.Fill);
        paint.Color = twelve ? color : accent;
        canvas.DrawCircle(cx, cy, dp(4.5f), paint);

        // Marks on the rim and the names, drawn last so no hand covers them; a soft shadow keeps them readable on a picture.
        foreach (var (row, at) in marks) {
            var isNext = at == nextAt && IsPrayer(row);
            // Still to come today (until midnight): coloured, like the next one.
            var toCome = remaining && at > nowMs && Local(at).Date == now.Date;
            var lit = isNext || toCome;
            var angle = MarkAngle(at);
            var dot = On(angle, radius);
            paint.ClearShadowLayer();
            paint.Color = lit ? accent : color;
            if (IsPrayer(row)) {
                paint.SetStyle(Paint.Style.Fill);
                canvas.DrawCircle(dot.X, dot.Y, dp(isNext ? 5.5f : 3.5f), paint);
            } else {
                paint.SetStyle(Paint.Style.Stroke);
                paint.StrokeWidth = dp(1.6f);
                canvas.DrawCircle(dot.X, dot.Y, dp(3.5f), paint);
            }

            paint.SetStyle(Paint.Style.Fill);
            paint.SetShadowLayer(dp(3), 0, dp(1), AColor.Argb(220, 0, 0, 0));
            paint.Color = lit ? accent : Fade(ink, 215);
            paint.SetTypeface(Font(context, row.Name, isNext, clock: false));
            paint.TextSize = dp(isNext ? 14 : 12.5f);
            {
                // Outside the rim, clear of the clock face: the name, its time under it.
                var place = On(angle, radius + dp(30));
                canvas.DrawText(row.Name, place.X, place.Y - dp(2), paint);
                paint.SetTypeface(Typeface.Create(Typeface.Default, isNext ? TypefaceStyle.Bold : TypefaceStyle.Normal));
                paint.TextSize = dp(isNext ? 12.5f : 11);
                canvas.DrawText(RowTime(row), place.X, place.Y + dp(12), paint); // same text as the times row
            }
        }
        paint.ClearShadowLayer();
        paint.SetStyle(Paint.Style.Fill);
    }

    /// <summary>
    /// Digital time in the middle of a 24-hour ring (noon at the top, midnight at the bottom): each prayer a dot at its
    /// time with its name outside, the next one bright, and an arc from now to it.
    /// </summary>
    private static void DrawRing(Context context, Canvas canvas, Paint paint, float cx, float cy, float radius, Func<float, float> dp,
        AColor color, AColor ink, AColor accent, WidgetProjection projection, DateTime now, long nowMs,
        Action<string, float, float, AColor, bool, bool, float, float> text) {
        static float Angle24(DateTime time) => (float)((((time.Hour + (time.Minute / 60.0)) / 24.0 * 360.0) + 180) % 360);
        PointF On(float angle, float r) {
            var radians = (angle - 90) * Math.PI / 180;
            return new PointF(cx + (float)(r * Math.Cos(radians)), cy + (float)(r * Math.Sin(radians)));
        }

        var ring = radius * 0.78f;
        var bounds = new RectF(cx - ring, cy - ring, cx + ring, cy + ring);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeCap = Paint.Cap.Round;
        paint.Color = Fade(color, 60);
        paint.StrokeWidth = dp(6);
        canvas.DrawCircle(cx, cy, ring, paint);

        var next = projection.PrayerRows.FirstOrDefault(row => row.IsNext);
        if (next != null && next.TargetUnixMilliseconds > nowMs) {
            var sweep = (float)Math.Min(359, (next.TargetUnixMilliseconds - nowMs) / 3_600_000.0 * 15.0);
            paint.Color = accent;
            canvas.DrawArc(bounds, Angle24(now) - 90, sweep, false, paint);
        }

        foreach (var row in projection.PrayerRows) {
            if (row.TargetUnixMilliseconds <= 0) continue;
            var angle = Angle24(Local(row.TargetUnixMilliseconds));
            var dot = On(angle, ring);
            paint.SetStyle(Paint.Style.Fill);
            paint.Color = row.IsNext ? accent : Fade(color, IsPrayer(row) ? 190 : 120);
            canvas.DrawCircle(dot.X, dot.Y, dp(row.IsNext ? 8 : 5), paint);
            paint.Color = row.IsNext ? accent : Fade(ink, 200);
            var label = On(angle, ring + dp(24));
            paint.SetTypeface(Font(context, row.Name, row.IsNext, clock: false));
            paint.TextSize = dp(row.IsNext ? 13 : 11);
            var metrics = paint.GetFontMetrics()!;
            canvas.DrawText(row.Name, label.X, label.Y - ((metrics.Ascent + metrics.Descent) / 2f), paint);
        }

        text(ClockText(context, now), cy + dp(18), 52, ink, true, true, cx, ring * 1.6f);
    }
}
#endif
