#if ANDROID
using Android.App;
using Android.Appwidget;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;
using WithinPrayer.Services;
using AColor = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace WithinPrayer.Platforms.Android;

/// <summary>The home-screen widgets, one per in-app Home widget.</summary>
internal enum HomeWidgetKind { NextPrayer, Times, HijriDate, Fasting, Tasbih, Qada, Qibla, QadaTap, QadaRemaining, QadaByPrayer, QadaPlan, QadaActivity, Ruler, SunPath, Calendar, Moon, Occasions }

/// <summary>
/// Draws the Android home and lock-screen widgets the way the in-app Home draws its widgets (HomeWidgets.tsx): the same
/// card, type sizes, spacing and colors, in the app's theme, accent and language. Layouts come from
/// tools/generate-android-widget-layouts.mjs; an "_ar" layout is the Arabic (Amiri, right-to-left) version.
/// </summary>
internal static class AndroidHomeWidgetRenderer {
    private const int WideWidthDp = 260;
    private static readonly int[] RowIds = [Resource.Id.hw_row_1, Resource.Id.hw_row_2, Resource.Id.hw_row_3, Resource.Id.hw_row_4, Resource.Id.hw_row_5, Resource.Id.hw_row_6];
    private static readonly int[] RowNameIds = [Resource.Id.hw_row_1_name, Resource.Id.hw_row_2_name, Resource.Id.hw_row_3_name, Resource.Id.hw_row_4_name, Resource.Id.hw_row_5_name, Resource.Id.hw_row_6_name];
    private static readonly int[] RowTimeIds = [Resource.Id.hw_row_1_time, Resource.Id.hw_row_2_time, Resource.Id.hw_row_3_time, Resource.Id.hw_row_4_time, Resource.Id.hw_row_5_time, Resource.Id.hw_row_6_time];

    /// <summary>The app's palette (Pray.web/src/styles.css), as the phone shows it.</summary>
    internal sealed record Palette(bool Dark, AColor Foreground, AColor Muted, AColor Accent, AColor OnAccent, AColor Track, AColor Border) {
        public AColor Card { get; init; } = Dark ? AColor.ParseColor("#062128") : AColor.White;
    }

    /// <summary>A custom widget's own colors ("#AARRGGBB" from Core), in place of the app theme.</summary>
    private static Palette CustomPalette(WidgetStyle style) {
        var foreground = ParseArgb(style.PrimaryTextColor);
        var accent = ParseArgb(style.AccentColor);
        var card = ParseArgb(style.BackgroundColor);
        var light = (0.2126 * accent.R + 0.7152 * accent.G + 0.0722 * accent.B) / 255 > 0.55;
        AColor Fade(AColor color, int alpha) => AColor.Argb(alpha, color.R, color.G, color.B);
        return new Palette(Luminance(card) < 0.5, foreground, Fade(foreground, 166), accent, light ? AColor.ParseColor("#081E24") : AColor.White, Fade(foreground, 38), Fade(foreground, 38)) { Card = card };
    }

    private static double Luminance(AColor color) => (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255;

    private static AColor ParseArgb(string value) {
        var hex = (value ?? "").TrimStart('#');
        return uint.TryParse(hex.Length == 6 ? "FF" + hex : hex, System.Globalization.NumberStyles.HexNumber, null, out var argb)
            ? new AColor(unchecked((int)argb))
            : AColor.White;
    }

    /// <summary>Home card for each widget template (a custom widget is a Home card with pieces switched off).</summary>
    internal static HomeWidgetKind KindFor(WidgetTemplateKind template) => template switch {
        WidgetTemplateKind.NextPrayer => HomeWidgetKind.NextPrayer,
        WidgetTemplateKind.DailyPrayer => HomeWidgetKind.Times,
        WidgetTemplateKind.DateAndPrayer => HomeWidgetKind.HijriDate,
        WidgetTemplateKind.Fasting => HomeWidgetKind.Fasting,
        WidgetTemplateKind.Tasbih => HomeWidgetKind.Tasbih,
        WidgetTemplateKind.Qada => HomeWidgetKind.Qada,
        WidgetTemplateKind.QadaTap => HomeWidgetKind.QadaTap,
        WidgetTemplateKind.QadaRemaining => HomeWidgetKind.QadaRemaining,
        WidgetTemplateKind.QadaByPrayer => HomeWidgetKind.QadaByPrayer,
        WidgetTemplateKind.QadaPlan => HomeWidgetKind.QadaPlan,
        WidgetTemplateKind.QadaActivity => HomeWidgetKind.QadaActivity,
        WidgetTemplateKind.Ruler => HomeWidgetKind.Ruler,
        WidgetTemplateKind.SunPath => HomeWidgetKind.SunPath,
        WidgetTemplateKind.CalendarMonth => HomeWidgetKind.Calendar,
        WidgetTemplateKind.MoonPhase => HomeWidgetKind.Moon,
        WidgetTemplateKind.Occasions => HomeWidgetKind.Occasions,
        _ => HomeWidgetKind.Qibla
    };

    /// <summary>Cards drawn whole as one picture (<see cref="AndroidCardPainter"/>).</summary>
    internal static bool IsPicture(HomeWidgetKind kind) => kind >= HomeWidgetKind.QadaTap;

    /// <summary>Cards that need today's prayer times (the others work without a location).</summary>
    internal static bool NeedsPrayerTimes(HomeWidgetKind kind) =>
        kind is HomeWidgetKind.NextPrayer or HomeWidgetKind.Times or HomeWidgetKind.HijriDate or HomeWidgetKind.Fasting
            or HomeWidgetKind.Qibla or HomeWidgetKind.Ruler or HomeWidgetKind.SunPath;

    public static Palette ResolvePalette(Context context, AppSettings settings) {
        var dark = settings.ThemeMode switch {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => ((context.Resources?.Configuration?.UiMode ?? UiMode.NightNo) & UiMode.NightMask) == UiMode.NightYes
        };
        var accent = AppShellService.AccentName(settings.AccentIndex) switch {
            "amber" => dark ? "#EFA831" : "#C66D00",
            "blue" => dark ? "#65A7FA" : "#026FD7",
            "green" => dark ? "#67BB6B" : "#33903C",
            "rose" => dark ? "#FC7182" : "#D63053",
            _ => dark ? "#27B892" : "#00906F"
        };
        var onAccent = dark ? "#0B1A1F" : AppShellService.AccentName(settings.AccentIndex) == "amber" ? "#2A1C05" : "#FFFFFF";
        return dark
            ? new Palette(true, AColor.ParseColor("#F4F2EA"), AColor.ParseColor("#91A2A7"), AColor.ParseColor(accent), AColor.ParseColor(onAccent), AColor.ParseColor("#12272E"), AColor.ParseColor("#1C3138"))
            : new Palette(false, AColor.ParseColor("#081E24"), AColor.ParseColor("#51686F"), AColor.ParseColor(accent), AColor.ParseColor(onAccent), AColor.ParseColor("#E6EEF1"), AColor.ParseColor("#DAE7EC"));
    }

    /// <param name="custom">A widget the user made (pieces left out, own colors); null draws the card as on Home.</param>
    public static void Update(Context context, AppWidgetManager manager, int id, HomeWidgetKind kind, WidgetProjection projection, AppSettings settings, WidgetProfile? custom = null) {
        try {
            manager.UpdateAppWidget(id, Build(context, manager.GetAppWidgetOptions(id), id, kind, projection, settings, custom));
        } catch (Exception exception) {
            global::Android.Util.Log.Error("WithinPrayer.Widget", $"{kind} {id}: {exception}");
        }
    }

    /// <summary>The widget as it will look at the given size, for the launcher's "Add to Home screen?" prompt.</summary>
    public static RemoteViews Preview(Context context, HomeWidgetKind kind, WidgetProjection projection, AppSettings settings, WidgetProfile? custom, int widthDp, int heightDp) {
        var options = new Bundle();
        options.PutInt(AppWidgetManager.OptionAppwidgetMinWidth, widthDp);
        options.PutInt(AppWidgetManager.OptionAppwidgetMaxWidth, widthDp);
        options.PutInt(AppWidgetManager.OptionAppwidgetMinHeight, heightDp);
        options.PutInt(AppWidgetManager.OptionAppwidgetMaxHeight, heightDp);
        return Build(context, options, 0, kind, projection, settings, custom);
    }

    private static RemoteViews Build(Context context, Bundle? options, int id, HomeWidgetKind kind, WidgetProjection projection, AppSettings settings, WidgetProfile? custom) {
        var minWidth = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth, 0) ?? 0;
        var maxWidth = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxWidth, minWidth) ?? minWidth;
        var minHeight = options?.GetInt(AppWidgetManager.OptionAppwidgetMinHeight, 0) ?? 0;
        var maxHeight = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight, minHeight) ?? minHeight;
        // Portrait launchers report the real width as the minimum and the real height as the maximum.
        var width = minWidth > 0 ? minWidth : maxWidth;
        var height = maxHeight > 0 ? maxHeight : minHeight;
        var wide = width >= WideWidthDp;
        var arabic = projection.IsRtl || projection.Language == "ar";
        if (IsLockScreen(options)) return BuildLock(context, options, id, kind, projection, arabic);
        var palette = custom is { Style.FollowAppTheme: false } ? CustomPalette(custom.Style) : ResolvePalette(context, settings);
        var hidden = custom?.Hidden ?? [];
        if (IsPicture(kind)) return BuildPicture(context, id, kind, projection, palette, custom, width > 0 ? width : 180, height > 0 ? height : 180, arabic);

        var layout = kind switch {
            HomeWidgetKind.NextPrayer => arabic ? Resource.Layout.hw_next_ar : Resource.Layout.hw_next,
            HomeWidgetKind.Times when width > height && height > 0 => arabic ? Resource.Layout.hw_times_wide_ar : Resource.Layout.hw_times_wide,
            HomeWidgetKind.Times => arabic ? Resource.Layout.hw_times_ar : Resource.Layout.hw_times,
            HomeWidgetKind.HijriDate => arabic ? Resource.Layout.hw_date_ar : Resource.Layout.hw_date,
            HomeWidgetKind.Fasting when width >= 300 => arabic ? Resource.Layout.hw_fasting_wide_ar : Resource.Layout.hw_fasting_wide,
            HomeWidgetKind.Fasting => arabic ? Resource.Layout.hw_fasting_ar : Resource.Layout.hw_fasting,
            HomeWidgetKind.Tasbih => arabic ? Resource.Layout.hw_tasbih_ar : Resource.Layout.hw_tasbih,
            HomeWidgetKind.Qada => arabic ? Resource.Layout.hw_qada_ar : Resource.Layout.hw_qada,
            _ when wide => arabic ? Resource.Layout.hw_qibla_wide_ar : Resource.Layout.hw_qibla_wide,
            _ => arabic ? Resource.Layout.hw_qibla_ar : Resource.Layout.hw_qibla
        };
        var views = new RemoteViews(context.PackageName, layout);
        views.SetInt(Resource.Id.hw_root, "setBackgroundResource", palette.Dark ? Resource.Drawable.hw_card_dark : Resource.Drawable.hw_card_light);
        var opacity = Math.Clamp(custom?.Style.BackgroundOpacity ?? 100, 0, 100);
        if (custom != null && (opacity < 100 || !custom.Style.FollowAppTheme) && OperatingSystem.IsAndroidVersionAtLeast(31)) {
            // Tinting the card keeps its rounded shape; the alpha is the widget's background strength.
            var card = AColor.Argb(opacity * 255 / 100, palette.Card.R, palette.Card.G, palette.Card.B);
            views.SetColorStateList(Resource.Id.hw_root, "setBackgroundTintList", ColorStateList.ValueOf(card));
        }

        var density = context.Resources?.DisplayMetrics?.Density ?? 2f;
        var ink = new Ink(context, views, arabic, (int)(Math.Max(110, width > 0 ? width : 180) * density) - (int)(32 * density));
        var ready = projection.Status == "ready" || kind is HomeWidgetKind.Tasbih or HomeWidgetKind.Qada;
        switch (kind) {
            case HomeWidgetKind.NextPrayer: BindNextPrayer(ink, views, projection, palette, wide); break;
            case HomeWidgetKind.Times: BindTimes(ink, views, projection, palette, hidden); break;
            case HomeWidgetKind.HijriDate: BindDate(ink, projection, palette, wide); break;
            case HomeWidgetKind.Fasting: BindFasting(ink, views, projection, palette, width >= 300); break;
            case HomeWidgetKind.Tasbih: BindTasbih(ink, projection, palette); break;
            case HomeWidgetKind.Qada: BindQada(context, ink, views, projection, palette, wide, id); break;
            case HomeWidgetKind.Qibla: BindQibla(context, ink, views, projection, palette, hidden); break;
        }
        if (!ready) BindError(ink, views, kind, projection, palette);
        else HidePieces(views, kind, hidden);

        var tap = kind switch {
            HomeWidgetKind.Tasbih => TasbihIncrement(context, id),
            HomeWidgetKind.Qada => OpenRoute(context, "/qada", id, 1),
            HomeWidgetKind.Qibla => OpenRoute(context, "/qibla", id, 1),
            _ => OpenRoute(context, "/", id, 1)
        };
        views.SetOnClickPendingIntent(Resource.Id.hw_root, tap);
        return views;
    }

    private static readonly int[] TapIds = [Resource.Id.hw_tap_1, Resource.Id.hw_tap_2, Resource.Id.hw_tap_3, Resource.Id.hw_tap_4, Resource.Id.hw_tap_5, Resource.Id.hw_tap_6];

    /// <summary>
    /// A card drawn as one picture at the widget's size, with a live countdown over it (ruler, sun path) and, on the
    /// qada "record" card, tap zones lined up with the drawn buttons.
    /// </summary>
    private static RemoteViews BuildPicture(Context context, int id, HomeWidgetKind kind, WidgetProjection projection, Palette palette, WidgetProfile? custom, int widthDp, int heightDp, bool arabic) {
        var views = new RemoteViews(context.PackageName, Resource.Layout.hw_picture);
        views.SetInt(Resource.Id.hw_root, "setBackgroundResource", palette.Dark ? Resource.Drawable.hw_card_dark : Resource.Drawable.hw_card_light);
        var opacity = Math.Clamp(custom?.Style.BackgroundOpacity ?? 100, 0, 100);
        if (custom != null && (opacity < 100 || !custom.Style.FollowAppTheme) && OperatingSystem.IsAndroidVersionAtLeast(31)) {
            var card = AColor.Argb(opacity * 255 / 100, palette.Card.R, palette.Card.G, palette.Card.B);
            views.SetColorStateList(Resource.Id.hw_root, "setBackgroundTintList", ColorStateList.ValueOf(card));
        }
        var density = context.Resources?.DisplayMetrics?.Density ?? 2f;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var needsTimes = NeedsPrayerTimes(kind) && projection.Status != "ready";
        var painter = new AndroidCardPainter(context, (int)(Math.Max(100, widthDp) * density), (int)(Math.Max(100, heightDp) * density), palette, arabic, custom?.Hidden ?? []);
        if (!needsTimes) painter.Paint(kind, projection, now);
        views.SetImageViewBitmap(Resource.Id.hw_image, painter.Bitmap);
        views.SetContentDescription(Resource.Id.hw_image, needsTimes ? projection.Error : painter.Description);
        if (needsTimes) {
            // No prayer times (no location yet): say so on the card instead of a blank picture.
            views.SetViewVisibility(Resource.Id.hw_chrono_left, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.hw_chrono_right, ViewStates.Gone);
            views.SetViewVisibility(Resource.Id.hw_taps, ViewStates.Gone);
            var message = new AndroidCardPainter(context, painter.Width, painter.Height, palette, arabic, []);
            message.PaintMessage(string.IsNullOrWhiteSpace(projection.Error) ? "—" : projection.Error);
            views.SetImageViewBitmap(Resource.Id.hw_image, message.Bitmap);
            views.SetOnClickPendingIntent(Resource.Id.hw_root, OpenRoute(context, "/", id, 1));
            return views;
        }

        views.SetViewVisibility(Resource.Id.hw_chrono_left, ViewStates.Gone);
        views.SetViewVisibility(Resource.Id.hw_chrono_right, ViewStates.Gone);
        if (painter.Countdown is { } countdown && projection.NextPrayerAtUnixMilliseconds > now && OperatingSystem.IsAndroidVersionAtLeast(31)) {
            var chrono = countdown.AnchorRight ? Resource.Id.hw_chrono_right : Resource.Id.hw_chrono_left;
            views.SetChronometer(chrono, SystemClock.ElapsedRealtime() + (projection.NextPrayerAtUnixMilliseconds - now), null, true);
            views.SetChronometerCountDown(chrono, true);
            views.SetTextColor(chrono, countdown.Color);
            views.SetTextViewTextSize(chrono, (int)global::Android.Util.ComplexUnitType.Sp, countdown.SizeSp);
            views.SetViewLayoutMargin(chrono, (int)RemoteViewsMargin.Top, countdown.Y, (int)global::Android.Util.ComplexUnitType.Px);
            views.SetViewLayoutMargin(chrono, countdown.AnchorRight ? (int)RemoteViewsMargin.Right : (int)RemoteViewsMargin.Left,
                countdown.AnchorRight ? painter.Width - countdown.X : countdown.X, (int)global::Android.Util.ComplexUnitType.Px);
            views.SetViewVisibility(chrono, ViewStates.Visible);
        }

        var taps = kind == HomeWidgetKind.QadaTap && painter.Taps.Any(item => item != null);
        views.SetViewVisibility(Resource.Id.hw_taps, taps ? ViewStates.Visible : ViewStates.Gone);
        if (taps) {
            views.SetViewPadding(Resource.Id.hw_taps, painter.TapsInset, painter.TapsTop, painter.TapsInset, painter.TapsInset);
            for (var zone = 0; zone < TapIds.Length; zone++) {
                var what = painter.Taps[zone];
                if (what is null) continue;
                views.SetOnClickPendingIntent(TapIds[zone], QadaRecord(context, id, zone, what));
            }
        }
        var route = kind switch {
            >= HomeWidgetKind.QadaTap and <= HomeWidgetKind.QadaActivity => "/qada",
            HomeWidgetKind.Calendar or HomeWidgetKind.Occasions => "/calendar",
            _ => "/"
        };
        views.SetOnClickPendingIntent(Resource.Id.hw_root, OpenRoute(context, route, id, 1));
        return views;
    }

    private static PendingIntent QadaRecord(Context context, int id, int zone, string what) {
        var intent = new Intent(context, typeof(QadaWidgetProvider));
        intent.SetAction(QadaWidgetProvider.ActionRecord);
        intent.PutExtra(QadaWidgetProvider.ExtraRecord, what);
        intent.PutExtra(AppWidgetManager.ExtraAppwidgetId, id);
        return PendingIntent.GetBroadcast(context, 60_000 + (id * 8) + zone, intent, Flags())!;
    }

    /// <summary>Samsung's lock screen (and standard keyguard hosts) place the widget there, not on a home screen.</summary>
    private static bool IsLockScreen(Bundle? options) {
        if (options == null) return false;
        var category = options.GetInt(AppWidgetManager.OptionAppwidgetHostCategory, 1);
        return (category & (int)AppWidgetCategory.Keyguard) != 0 || category == 8192 || options.GetInt("semHostType", 1) == 2;
    }

    /// <summary>
    /// Lock-screen version (Samsung's lock screen, standard keyguard hosts): no card, white text over the wallpaper.
    /// The slot is small (about 128x57dp), so the whole widget is drawn as one picture at the slot's exact size, text
    /// shrinking to fit; only the live countdown is a Chronometer (layout hw_lock / hw_lock_rtl).
    /// </summary>
    private static RemoteViews BuildLock(Context context, Bundle? options, int id, HomeWidgetKind kind, WidgetProjection projection, bool arabic) {
        var views = new RemoteViews(context.PackageName, arabic ? Resource.Layout.hw_lock_rtl : Resource.Layout.hw_lock);
        var (widthDp, heightDp) = LockSlot(options);
        var tiny = widthDp < 90;
        var muted = AColor.Argb(179, 255, 255, 255);
        var palette = new Palette(true, AColor.White, muted, AColor.White, AColor.Black, AColor.Argb(77, 255, 255, 255), AColor.Argb(140, 255, 255, 255));

        LockText? a = null, b = null, c = null, d = null;
        var showTimer = false;
        var dial = -1;
        static LockText T(string? value, bool clock = false, bool amiri = false) => new(value ?? "", clock, amiri);
        var ready = projection.Status == "ready" || kind is HomeWidgetKind.Tasbih or HomeWidgetKind.Qada;
        if (!ready) {
            a = T(string.IsNullOrWhiteSpace(projection.Error) ? "—" : projection.Error);
        } else switch (kind) {
            case HomeWidgetKind.NextPrayer:
                if (tiny) { a = T(projection.NextPrayerTime, clock: true); c = T(projection.NextPrayerName); }
                else { a = T(projection.NextPrayerName); b = T(projection.NextPrayerTime, clock: true); c = T(LocalizationManager.Translate("nextPrayer")); showTimer = true; }
                break;
            case HomeWidgetKind.Times: {
                var rows = projection.PrayerRows;
                var nextIndex = Math.Max(0, rows.ToList().FindIndex(row => row.IsNext));
                var next = rows.ElementAtOrDefault(nextIndex);
                var following = rows.Count > 0 ? rows[(nextIndex + 1) % rows.Count] : null;
                if (tiny) { a = T(next?.Time, clock: true); c = T(next?.Name); }
                else { a = T(next?.Name); b = T(next?.Time, clock: true); c = T(following?.Name); d = T(following?.Time, clock: true); }
                break;
            }
            case HomeWidgetKind.HijriDate:
                a = T(projection.HijriDate, amiri: true);
                c = T(projection.GregorianDate);
                break;
            case HomeWidgetKind.Fasting: {
                var iftarNext = projection.FastingTargetName == LocalizationManager.Translate("iftar");
                if (tiny) { a = T(iftarNext ? projection.IftarTime : projection.ImsakTime, clock: true); c = T(LocalizationManager.Translate(iftarNext ? "iftar" : "imsak")); }
                else { a = T(LocalizationManager.Translate("imsak")); b = T(projection.ImsakTime, clock: true); c = T(LocalizationManager.Translate("iftar")); d = T(projection.IftarTime, clock: true); }
                break;
            }
            case HomeWidgetKind.Tasbih: {
                var count = projection.TasbihCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var progress = projection.TasbihTarget > 0 ? $"{projection.TasbihCount} / {projection.TasbihTarget}" : "";
                if (tiny) { a = T(count, clock: true); c = T(progress, clock: true); }
                else { a = T(projection.TasbihText, amiri: true); b = T(count, clock: true); c = T(progress, clock: true); }
                break;
            }
            case HomeWidgetKind.Qada: {
                var hasData = !string.IsNullOrEmpty(projection.QadaToday);
                if (tiny) { a = T(hasData ? projection.QadaToday : "—", clock: true); c = T(LocalizationManager.Translate("qadaTitle")); }
                else { a = T(LocalizationManager.Translate("qadaTitle")); b = hasData ? T(projection.QadaToday, clock: true) : null; c = T(hasData ? projection.QadaTodayLabel : LocalizationManager.Translate("qadaWidgetEmpty")); }
                break;
            }
            case >= HomeWidgetKind.QadaTap:
                a = T(LocalizationManager.Translate(kind switch {
                    HomeWidgetKind.QadaTap => "homeWidget_qadaTap",
                    HomeWidgetKind.QadaRemaining => "homeWidget_qadaRemaining",
                    HomeWidgetKind.QadaByPrayer => "homeWidget_qadaByPrayer",
                    HomeWidgetKind.QadaPlan => "homeWidget_qadaPlan",
                    HomeWidgetKind.QadaActivity => "homeWidget_qadaActivity",
                    HomeWidgetKind.Ruler => "homeWidget_ruler",
                    HomeWidgetKind.SunPath => "homeWidget_sunPath",
                    HomeWidgetKind.Calendar => "homeWidget_calendarMonth",
                    HomeWidgetKind.Occasions => "homeWidget_occasions",
                    _ => "homeWidget_moonPhase"
                }));
                c = T(kind is HomeWidgetKind.Ruler or HomeWidgetKind.SunPath ? projection.NextPrayerName : kind == HomeWidgetKind.Moon ? projection.Moon?.Name : kind == HomeWidgetKind.Calendar ? projection.Calendar?.MonthTitle : kind == HomeWidgetKind.Occasions ? projection.Occasions?.Items.FirstOrDefault()?.Label : projection.Qada?.PrayedToday);
                break;
            default:
                a = T($"{projection.QiblaBearingDegrees}°", clock: true);
                c = T(LocalizationManager.Translate(QiblaProjection.DirectionKey(projection.QiblaBearingDegrees)));
                if (!tiny) dial = projection.QiblaBearingDegrees;
                break;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        showTimer &= projection.NextPrayerAtUnixMilliseconds > now;
        var picture = DrawLock(context, widthDp, heightDp, arabic, tiny, a, b, c, d, showTimer, dial, palette, projection.Sky);
        views.SetImageViewBitmap(Resource.Id.hw_image, picture);
        views.SetContentDescription(Resource.Id.hw_image, string.Join(" ", new[] { a, b, c, d }.Where(item => item is { Value.Length: > 0 }).Select(item => item!.Value)));
        if (showTimer) {
            views.SetChronometer(Resource.Id.hw_lock_timer, SystemClock.ElapsedRealtime() + (projection.NextPrayerAtUnixMilliseconds - now), null, true);
            if (OperatingSystem.IsAndroidVersionAtLeast(24)) views.SetChronometerCountDown(Resource.Id.hw_lock_timer, true);
            views.SetViewVisibility(Resource.Id.hw_lock_timer, ViewStates.Visible);
        } else views.SetViewVisibility(Resource.Id.hw_lock_timer, ViewStates.Gone);

        views.SetOnClickPendingIntent(Resource.Id.hw_root, kind switch {
            HomeWidgetKind.Tasbih => TasbihIncrement(context, id),
            HomeWidgetKind.Qada => OpenRoute(context, "/qada", id, 1),
            HomeWidgetKind.Qibla => OpenRoute(context, "/qibla", id, 1),
            _ => OpenRoute(context, "/", id, 1)
        });
        return views;
    }

    private sealed record LockText(string Value, bool Clock, bool Amiri);

    /// <summary>The slot the lock screen gives the widget, in dp (Samsung reports it only in appWidgetSizes).</summary>
    private static (float Width, float Height) LockSlot(Bundle? options) {
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && options?.GetParcelableArrayList(AppWidgetManager.OptionAppwidgetSizes) is { Count: > 0 } sizes
            && sizes[0] is global::Android.Util.SizeF size && size.Width > 0 && size.Height > 0) {
            return (size.Width, size.Height);
        }
        var width = options?.GetInt(AppWidgetManager.OptionAppwidgetMinWidth, 0) ?? 0;
        var height = options?.GetInt(AppWidgetManager.OptionAppwidgetMaxHeight, 0) ?? 0;
        if (width > 0 && height > 0) return (width, height);
        return options?.GetInt("semWidgetSize", 2) == 1 ? (57f, 57f) : (128f, 57f);
    }

    /// <summary>
    /// Two rows — [a ... b] over [c ... d|countdown] — or, in a 1x1 slot, a over c centred. Sizes start at 15/12sp and
    /// shrink until both rows fit; the start text is shortened with "…" so the end value always shows in full.
    /// </summary>
    private static Bitmap DrawLock(Context context, float widthDp, float heightDp, bool rtl, bool tiny, LockText? a, LockText? b, LockText? c, LockText? d, bool timer, int dial, Palette palette, WidgetSkyData? sky = null) {
        var resources = context.Resources!;
        var density = resources.DisplayMetrics?.Density ?? 2f;
        var scaled = resources.DisplayMetrics?.ScaledDensity ?? density;
        var width = Math.Max(1, (int)Math.Round(widthDp * density));
        var height = Math.Max(1, (int)Math.Round(heightDp * density));
        var bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        float padX = (tiny ? 4 : 12) * density, padY = 7 * density, gap = 2 * density;

        float left = padX, right = width - padX;
        if (dial >= 0) {
            var side = height - (2 * padY);
            using var compass = DrawCompass(context, dial, palette, sky, []);
            var x = rtl ? right - side : left;
            canvas.DrawBitmap(compass, null, new RectF(x, padY, x + side, padY + side), null);
            if (rtl) right -= side + (8 * density); else left += side + (8 * density);
        }

        using var main = LockPaint(palette.Foreground);
        using var small = LockPaint(palette.Muted);
        var mainSp = tiny ? 16f : 15f;
        var smallSp = tiny ? 11f : 12f;
        var hasSecond = c is { Value.Length: > 0 } || d is { Value.Length: > 0 } || timer;
        float LineHeight(Paint paint, LockText? text) {
            if (text is not { Value.Length: > 0 }) return 0;
            Style(context, ReferenceEquals(paint, main), paint, text);
            var metrics = paint.GetFontMetrics()!;
            return metrics.Descent - metrics.Ascent;
        }
        float RowHeight(Paint paint, float sp, LockText? x, LockText? y) {
            paint.TextSize = sp * scaled;
            return Math.Max(LineHeight(paint, x), LineHeight(paint, y));
        }
        // Shrink both sizes together until the rows fit the slot.
        for (var step = 0; step < 12; step++) {
            var total = RowHeight(main, mainSp, a, b) + (hasSecond ? gap + RowHeight(small, smallSp, c, d) : 0);
            if (total <= height - (2 * padY) || mainSp <= 9) break;
            mainSp -= 1; smallSp = Math.Max(8, smallSp - 0.8f);
        }
        var firstHeight = RowHeight(main, mainSp, a, b);
        var secondHeight = hasSecond ? RowHeight(small, smallSp, c, d) : 0;
        var contentHeight = firstHeight + (hasSecond ? gap + secondHeight : 0);
        var top = Math.Max(padY * 0.5f, (height - contentHeight) / 2f);

        var timerWidth = 0f;
        if (timer) {
            small.TextSize = 12 * scaled;
            small.SetTypeface(Typeface.Default);
            timerWidth = small.MeasureText("0:00:00") + (6 * density);
            small.TextSize = smallSp * scaled;
        }

        void Row(Paint paint, LockText? start, LockText? end, float rowTop, float rowHeight, float reserveEnd) {
            var endWidth = reserveEnd;
            if (end is { Value.Length: > 0 }) {
                Style(context, ReferenceEquals(paint, main), paint, end);
                endWidth = paint.MeasureText(end.Value);
                DrawText(paint, end.Value, rtl ? left : right - endWidth, rowTop, rowHeight);
                endWidth += 6 * density;
            }
            if (start is not { Value.Length: > 0 }) return;
            Style(context, ReferenceEquals(paint, main), paint, start);
            var room = Math.Max(1, right - left - endWidth);
            var value = global::Android.Text.TextUtils.EllipsizeFormatted(new Java.Lang.String(start.Value), new global::Android.Text.TextPaint(paint), room, global::Android.Text.TextUtils.TruncateAt.End)?.ToString() ?? start.Value;
            var textWidth = paint.MeasureText(value);
            DrawText(paint, value, rtl ? right - textWidth : left, rowTop, rowHeight);
        }
        void Centered(Paint paint, LockText? text, float rowTop, float rowHeight) {
            if (text is not { Value.Length: > 0 }) return;
            Style(context, ReferenceEquals(paint, main), paint, text);
            var room = right - left;
            var value = global::Android.Text.TextUtils.EllipsizeFormatted(new Java.Lang.String(text.Value), new global::Android.Text.TextPaint(paint), room, global::Android.Text.TextUtils.TruncateAt.End)?.ToString() ?? text.Value;
            DrawText(paint, value, left + ((room - paint.MeasureText(value)) / 2f), rowTop, rowHeight);
        }
        void DrawText(Paint paint, string value, float x, float rowTop, float rowHeight) {
            var metrics = paint.GetFontMetrics()!;
            var baseline = rowTop + ((rowHeight - (metrics.Descent - metrics.Ascent)) / 2f) - metrics.Ascent;
            canvas.DrawText(value, x, baseline, paint);
        }

        main.TextSize = mainSp * scaled;
        small.TextSize = smallSp * scaled;
        if (tiny) {
            Centered(main, a, top, firstHeight);
            if (hasSecond) Centered(small, c, top + firstHeight + gap, secondHeight);
        } else {
            Row(main, a, b, top, firstHeight, 0);
            if (hasSecond) Row(small, c, d, top + firstHeight + gap, secondHeight, timer ? timerWidth : 0);
        }
        return bitmap;
    }

    private static Paint LockPaint(AColor color) => new(PaintFlags.AntiAlias | PaintFlags.SubpixelText) { Color = color };

    /// <summary>Clocks and numbers use the system font (as Home's tabular clocks); Arabic words use Amiri.</summary>
    private static void Style(Context context, bool bold, Paint paint, LockText text) {
        var arabicText = text.Amiri || (!text.Clock && text.Value.Any(ch => ch is >= '؀' and <= 'ۿ'));
        paint.SetTypeface(arabicText ? Ink.Amiri(context, bold) : bold ? Typeface.DefaultBold : Typeface.Default);
    }

    private static void BindNextPrayer(Ink ink, RemoteViews views, WidgetProjection projection, Palette palette, bool wide) {
        ink.Set(Resource.Id.hw_label, LocalizationManager.Translate("nextPrayer"), palette.Muted, 12);
        ink.Set(Resource.Id.hw_title, projection.NextPrayerName, palette.Foreground, wide ? 36 : 24, bold: true);
        ink.Set(Resource.Id.hw_time, projection.NextPrayerTime, palette.Accent, wide ? 30 : 20, bold: true);
        views.SetTextColor(Resource.Id.hw_countdown, palette.Accent);

        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var next = projection.NextPrayerAtUnixMilliseconds;
        if (next > now) {
            views.SetChronometer(Resource.Id.hw_countdown, SystemClock.ElapsedRealtime() + (next - now), null, true);
            if (OperatingSystem.IsAndroidVersionAtLeast(24)) views.SetChronometerCountDown(Resource.Id.hw_countdown, true);
            views.SetViewVisibility(Resource.Id.hw_countdown, ViewStates.Visible);
        } else views.SetViewVisibility(Resource.Id.hw_countdown, ViewStates.Gone);

        views.SetProgressBar(Resource.Id.hw_progress, 1000, PrayerProgress(projection, now), false);
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) {
            views.SetColorStateList(Resource.Id.hw_progress, "setProgressTintList", ColorStateList.ValueOf(palette.Accent));
            views.SetColorStateList(Resource.Id.hw_progress, "setProgressBackgroundTintList", ColorStateList.ValueOf(palette.Track));
        }
    }

    /// <summary>Home's progress rule (todayTime.ts calculatePrayerProgress), in thousandths.</summary>
    internal static int PrayerProgress(WidgetProjection projection, long now) {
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
        return (int)Math.Clamp((now - previous) * 1000 / (next - previous), 0, 1000);
    }

    private static void BindTimes(Ink ink, RemoteViews views, WidgetProjection projection, Palette palette, IReadOnlyList<string> hidden) {
        var rows = projection.PrayerRows.Where(row => !hidden.Contains("sunrise") || !string.Equals(row.Id, "sunrise", StringComparison.OrdinalIgnoreCase)).ToList();
        var highlight = !hidden.Contains("highlight");
        for (var index = 0; index < RowIds.Length; index++) {
            var row = rows.ElementAtOrDefault(index);
            // A left-out row (sunrise) frees its space for the others.
            views.SetViewVisibility(RowIds[index], row != null ? ViewStates.Visible : index < projection.PrayerRows.Count ? ViewStates.Gone : ViewStates.Invisible);
            if (row == null) continue;
            var isNext = row.IsNext && highlight;
            var color = isNext ? palette.Accent : palette.Foreground;
            ink.Set(RowNameIds[index], row.Name, color, 14, bold: isNext);
            ink.Set(RowTimeIds[index], row.Time, color, 16, bold: isNext);
            views.SetContentDescription(RowIds[index], $"{row.Name} {row.Time}");
            var pill = AColor.Argb(38, palette.Accent.R, palette.Accent.G, palette.Accent.B); // bg-primary/15
            if (isNext && OperatingSystem.IsAndroidVersionAtLeast(31)) {
                views.SetInt(RowIds[index], "setBackgroundResource", Resource.Drawable.hw_pill);
                views.SetColorStateList(RowIds[index], "setBackgroundTintList", ColorStateList.ValueOf(pill));
            } else views.SetInt(RowIds[index], "setBackgroundColor", isNext ? pill.ToArgb() : AColor.Transparent.ToArgb());
        }
    }

    /// <summary>Leaves out the pieces a custom widget switched off (names as in Core's WidgetPieces).</summary>
    private static void HidePieces(RemoteViews views, HomeWidgetKind kind, IReadOnlyList<string> hidden) {
        if (hidden.Count == 0) return;
        void Gone(string piece, params int[] ids) {
            if (!hidden.Contains(piece)) return;
            foreach (var viewId in ids) views.SetViewVisibility(viewId, ViewStates.Gone);
        }
        switch (kind) {
            case HomeWidgetKind.NextPrayer:
                Gone("label", Resource.Id.hw_label); Gone("countdown", Resource.Id.hw_countdown);
                Gone("time", Resource.Id.hw_time); Gone("progress", Resource.Id.hw_progress);
                break;
            case HomeWidgetKind.HijriDate:
                Gone("gregorian", Resource.Id.hw_label); Gone("location", Resource.Id.hw_caption);
                break;
            case HomeWidgetKind.Fasting:
                Gone("imsak", Resource.Id.hw_imsak, Resource.Id.hw_divider); Gone("iftar", Resource.Id.hw_iftar, Resource.Id.hw_divider);
                break;
            case HomeWidgetKind.Tasbih:
                Gone("phrase", Resource.Id.hw_label); Gone("progress", Resource.Id.hw_caption);
                break;
            case HomeWidgetKind.Qada:
                Gone("label", Resource.Id.hw_label); Gone("caption", Resource.Id.hw_caption); Gone("button", Resource.Id.hw_action);
                break;
            case HomeWidgetKind.Qibla:
                Gone("dial", Resource.Id.hw_image); Gone("degrees", Resource.Id.hw_title); Gone("direction", Resource.Id.hw_label);
                break;
        }
    }

    private static void BindDate(Ink ink, WidgetProjection projection, Palette palette, bool wide) {
        ink.Set(Resource.Id.hw_label, projection.GregorianDate, palette.Muted, 12);
        ink.Set(Resource.Id.hw_title, projection.HijriDate, palette.Foreground, wide ? 30 : 20, bold: true, lines: 2, amiri: true);
        ink.Set(Resource.Id.hw_caption, projection.LocationTitle, palette.Muted, 12);
    }

    private static void BindFasting(Ink ink, RemoteViews views, WidgetProjection projection, Palette palette, bool wide) {
        var iftarNext = projection.FastingTargetName == LocalizationManager.Translate("iftar");
        ink.Set(Resource.Id.hw_imsak_label, LocalizationManager.Translate("imsak"), palette.Muted, 12);
        ink.Set(Resource.Id.hw_iftar_label, LocalizationManager.Translate("iftar"), palette.Muted, 12);
        ink.Set(Resource.Id.hw_imsak_time, projection.ImsakTime, iftarNext ? palette.Foreground : palette.Accent, wide ? 30 : 20, bold: true);
        ink.Set(Resource.Id.hw_iftar_time, projection.IftarTime, iftarNext ? palette.Accent : palette.Foreground, wide ? 30 : 20, bold: true);
        views.SetInt(Resource.Id.hw_divider, "setBackgroundColor", palette.Border.ToArgb());
    }

    private static void BindTasbih(Ink ink, WidgetProjection projection, Palette palette) {
        ink.Set(Resource.Id.hw_label, string.IsNullOrEmpty(projection.TasbihText) ? projection.Error : projection.TasbihText, palette.Accent, 18, amiri: true);
        ink.Set(Resource.Id.hw_title, projection.TasbihCount.ToString(System.Globalization.CultureInfo.InvariantCulture), palette.Foreground, 48, bold: true);
        ink.Set(Resource.Id.hw_caption, projection.TasbihTarget > 0 ? $"{projection.TasbihCount} / {projection.TasbihTarget}" : "", palette.Muted, 12);
    }

    private static void BindQada(Context context, Ink ink, RemoteViews views, WidgetProjection projection, Palette palette, bool wide, int id) {
        var hasData = !string.IsNullOrEmpty(projection.QadaToday);
        var complete = projection.QadaToday.Contains('✓');
        ink.Set(Resource.Id.hw_label, LocalizationManager.Translate("qadaTitle"), palette.Muted, 12);
        views.SetViewVisibility(Resource.Id.hw_title, hasData ? ViewStates.Visible : ViewStates.Gone);
        ink.Set(Resource.Id.hw_title, projection.QadaToday, complete ? palette.Accent : palette.Foreground, 30, bold: true);
        ink.Set(Resource.Id.hw_caption, hasData ? projection.QadaTodayLabel : LocalizationManager.Translate("qadaWidgetEmpty"), palette.Muted, 12);
        // As on Home: nothing is recorded from the widget; the button opens a guided session.
        var showButton = hasData && !complete && wide;
        views.SetViewVisibility(Resource.Id.hw_action, showButton ? ViewStates.Visible : ViewStates.Gone);
        ink.Set(Resource.Id.hw_action, LocalizationManager.Translate("qadaSessionStart"), palette.OnAccent, 12, bold: true);
        if (OperatingSystem.IsAndroidVersionAtLeast(31)) views.SetColorStateList(Resource.Id.hw_action, "setBackgroundTintList", ColorStateList.ValueOf(palette.Accent));
        views.SetOnClickPendingIntent(Resource.Id.hw_action, OpenRoute(context, "/qada/session", id, 2));
    }

    private static void BindQibla(Context context, Ink ink, RemoteViews views, WidgetProjection projection, Palette palette, IReadOnlyCollection<string> hidden) {
        var bearing = projection.QiblaBearingDegrees;
        ink.Set(Resource.Id.hw_title, $"{bearing}°", palette.Foreground, 30, bold: true);
        ink.Set(Resource.Id.hw_label, LocalizationManager.Translate(QiblaProjection.DirectionKey(bearing)), palette.Accent, 14, bold: true);
        views.SetImageViewBitmap(Resource.Id.hw_image, DrawCompass(context, bearing, palette, projection.Sky, hidden));
    }

    private static void BindError(Ink ink, RemoteViews views, HomeWidgetKind kind, WidgetProjection projection, Palette palette) {
        // Keep the card; say what is missing where the main value goes.
        var text = string.IsNullOrWhiteSpace(projection.Error) ? "—" : projection.Error;
        var target = kind switch {
            HomeWidgetKind.Times => Resource.Id.hw_row_1_name,
            HomeWidgetKind.Fasting => Resource.Id.hw_imsak_label,
            _ => Resource.Id.hw_title
        };
        if (kind == HomeWidgetKind.Times) views.SetViewVisibility(Resource.Id.hw_row_1, ViewStates.Visible);
        ink.Set(target, text, palette.Muted, 14, lines: 2);
    }

    /// <summary>
    /// Writes widget text. Launchers ignore custom fonts in widgets, so in Arabic the text is drawn here in Amiri (the
    /// app's Arabic font) and shown as an image; other languages use the layout's TextViews and the system font.
    /// </summary>
    private sealed class Ink(Context context, RemoteViews views, bool arabic, int maxWidthPx) {
        private static Typeface? _regular;
        private static Typeface? _bold;

        public void Set(int id, string? text, AColor color, float sizeSp, bool bold = false, int lines = 1, bool amiri = false) {
            text ??= "";
            if (!arabic) {
                views.SetTextViewText(id, text);
                views.SetTextColor(id, color);
                views.SetTextViewTextSize(id, (int)global::Android.Util.ComplexUnitType.Sp, sizeSp);
                return;
            }
            views.SetImageViewBitmap(id, Draw(text, color, sizeSp, bold, lines));
            views.SetContentDescription(id, text);
        }

        public static Typeface? Amiri(Context context, bool bold) {
            var resources = context.Resources!;
            _regular ??= resources.GetFont(Resource.Font.amiri_regular);
            _bold ??= resources.GetFont(Resource.Font.amiri_bold);
            return bold ? _bold : _regular;
        }

        private Bitmap Draw(string text, AColor color, float sizeSp, bool bold, int lines) {
            if (text.Length == 0) return Bitmap.CreateBitmap(1, 1, Bitmap.Config.Argb8888!)!;
            var resources = context.Resources!;
            _regular ??= resources.GetFont(Resource.Font.amiri_regular);
            _bold ??= resources.GetFont(Resource.Font.amiri_bold);
            using var paint = new global::Android.Text.TextPaint(PaintFlags.AntiAlias) {
                Color = color,
                TextSize = global::Android.Util.TypedValue.ApplyDimension(global::Android.Util.ComplexUnitType.Sp, sizeSp, resources.DisplayMetrics)
            };
            paint.SetTypeface(bold ? _bold : _regular);
            var width = Math.Max(1, Math.Min(maxWidthPx, (int)Math.Ceiling(global::Android.Text.Layout.GetDesiredWidth(text, paint))));
            var layout = global::Android.Text.StaticLayout.Builder.Obtain(text, 0, text.Length, paint, width)!
                .SetMaxLines(lines)!
                .SetEllipsize(global::Android.Text.TextUtils.TruncateAt.End)!
                .SetIncludePad(true)!
                .Build()!;
            var bitmap = Bitmap.CreateBitmap(width, Math.Max(1, layout.Height), Bitmap.Config.Argb8888!)!;
            using var canvas = new Canvas(bitmap);
            layout.Draw(canvas);
            return bitmap;
        }
    }

    /// <summary>
    /// The Home Qibla dial (viewBox 120): ring, N, needle with a square head, center dot, and, as on the Qibla page, the
    /// sun, moon and a pole's shadow at their directions from north while they are useful (pieces "sun", "moon", "shadow").
    /// </summary>
    private static Bitmap DrawCompass(Context context, int bearing, Palette palette, WidgetSkyData? sky, IReadOnlyCollection<string> hidden) {
        var density = context.Resources?.DisplayMetrics?.Density ?? 2f;
        var size = (int)Math.Round(120 * density);
        var bitmap = Bitmap.CreateBitmap(size, size, Bitmap.Config.Argb8888!)!;
        using var canvas = new Canvas(bitmap);
        canvas.Scale(size / 120f, size / 120f);
        using var paint = new Paint(PaintFlags.AntiAlias);
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 2;
        paint.Color = palette.Border;
        canvas.DrawCircle(60, 60, 54, paint);

        paint.SetStyle(Paint.Style.Fill);
        paint.Color = palette.Muted;
        paint.TextSize = 11;
        paint.TextAlign = Paint.Align.Center;
        canvas.DrawText("N", 60, 17, paint);

        static (float X, float Y) At(double azimuth, double radius) {
            var a = azimuth * Math.PI / 180;
            return ((float)(60 + radius * Math.Sin(a)), (float)(60 - radius * Math.Cos(a)));
        }
        if (sky?.ShadowAzimuth is { } shadow && !hidden.Contains("shadow")) {
            using var dashed = new Paint(PaintFlags.AntiAlias) { Color = palette.Muted, StrokeWidth = 4, StrokeCap = Paint.Cap.Round };
            dashed.SetStyle(Paint.Style.Stroke);
            dashed.SetPathEffect(new DashPathEffect([7, 5], 0));
            var (x, y) = At(shadow, Math.Clamp(sky.ShadowLength / 3, 0.25, 1) * 46);
            canvas.DrawLine(60, 60, x, y, dashed);
        }

        var angle = bearing * Math.PI / 180;
        var tipX = (float)(60 + 44 * Math.Sin(angle));
        var tipY = (float)(60 - 44 * Math.Cos(angle));
        paint.SetStyle(Paint.Style.Stroke);
        paint.StrokeWidth = 3;
        paint.StrokeCap = Paint.Cap.Round;
        paint.Color = palette.Accent;
        canvas.DrawLine(60, 60, tipX, tipY, paint);

        paint.SetStyle(Paint.Style.Fill);
        canvas.Save();
        canvas.Rotate(bearing, tipX, tipY);
        canvas.DrawRoundRect(new RectF(tipX - 6, tipY - 6, tipX + 6, tipY + 6), 2, 2, paint);
        canvas.Restore();

        paint.Color = palette.Foreground;
        canvas.DrawCircle(60, 60, 4, paint);

        if (sky?.SunAzimuth is { } sun && !hidden.Contains("sun")) {
            var (x, y) = At(sun, 54);
            using var rays = new Paint(PaintFlags.AntiAlias) { Color = AColor.ParseColor("#F5B301"), StrokeWidth = 1.8f, StrokeCap = Paint.Cap.Round };
            rays.SetStyle(Paint.Style.Stroke);
            for (var ray = 0; ray < 8; ray++) {
                var a = ray * Math.PI / 4;
                canvas.DrawLine(x + (float)Math.Sin(a) * 6.5f, y - (float)Math.Cos(a) * 6.5f, x + (float)Math.Sin(a) * 10f, y - (float)Math.Cos(a) * 10f, rays);
            }
            paint.Color = AColor.ParseColor("#FCC419");
            canvas.DrawCircle(x, y, 5, paint);
        }
        if (sky?.MoonAzimuth is { } moon && !hidden.Contains("moon")) {
            var (x, y) = At(moon, 54);
            DrawMoon(canvas, x, y, 8, sky.MoonIllumination, sky.MoonWaxing != sky.Southern);
        }
        return bitmap;
    }

    /// <summary>The moon as it looks now (SkyGuideIcons.tsx MoonMark): dark disc, lit limb and terminator.</summary>
    private static void DrawMoon(Canvas canvas, float cx, float cy, float r, double illumination, bool litOnRight) {
        using var paint = new Paint(PaintFlags.AntiAlias) { Color = AColor.ParseColor("#3B4A5A") };
        canvas.DrawCircle(cx, cy, r + 1, paint);
        var k = Math.Clamp(illumination, 0, 1);
        var rx = (float)Math.Abs(1 - 2 * k) * r;
        using var path = new global::Android.Graphics.Path();
        // Lit half on the right (top → bottom), terminator back to the top: bulging out past half, in before.
        path.AddArc(new RectF(cx - r, cy - r, cx + r, cy + r), -90, 180);
        path.ArcTo(new RectF(cx - rx, cy - r, cx + rx, cy + r), 90, k < 0.5 ? -180 : 180);
        path.Close();
        canvas.Save();
        if (!litOnRight) canvas.Scale(-1, 1, cx, cy);
        paint.Color = AColor.ParseColor("#EEF2F7");
        canvas.DrawPath(path, paint);
        canvas.Restore();
    }

    internal const string RouteExtra = "com.rynex.withinprayer.widget.ROUTE";

    private static PendingIntent OpenRoute(Context context, string route, int id, int slot) {
        var intent = new Intent(context, typeof(MainActivity));
        intent.SetAction($"com.rynex.withinprayer.widget.OPEN:{route}");
        intent.PutExtra(RouteExtra, route);
        intent.AddFlags(ActivityFlags.NewTask | ActivityFlags.SingleTop);
        return PendingIntent.GetActivity(context, 50_000 + (id * 4) + slot, intent, Flags())!;
    }

    private static PendingIntent TasbihIncrement(Context context, int id) {
        var intent = new Intent(context, typeof(TasbihWidgetProvider));
        intent.SetAction(TasbihWidgetProvider.ActionIncrement);
        intent.PutExtra(AppWidgetManager.ExtraAppwidgetId, id);
        return PendingIntent.GetBroadcast(context, (id * 10) + 1, intent, Flags())!;
    }

    private static PendingIntentFlags Flags() => PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable;
}
#endif
