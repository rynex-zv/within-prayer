#if ANDROID
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Service.Wallpaper;
using Android.Views;
using WithinPrayer.Core.Models;
using WithinPrayer.Services;
using AColor = Android.Graphics.Color;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace WithinPrayer.Platforms.Android;

/// <summary>
/// "Next prayer" live wallpaper: the lock screen of phones that take no app widgets there (Samsung before One UI 6,
/// most older Android) shows the next prayer, its countdown and today's times, drawn over the user's own picture or
/// a calm default. Once the phone is unlocked the home screen shows only the picture, so app icons stay clear.
/// Redraws once a minute while visible and nothing while the screen is off.
/// </summary>
[Service(Name = "com.rynex.withinprayer.PrayerWallpaperService", Label = "@string/hw_wallpaper_label",
    Permission = "android.permission.BIND_WALLPAPER", Exported = true)]
[IntentFilter(["android.service.wallpaper.WallpaperService"])]
[MetaData("android.service.wallpaper", Resource = "@xml/prayer_wallpaper")]
public sealed class PrayerWallpaperService : WallpaperService {
    public override Engine OnCreateEngine() => new PrayerEngine(this);

    private sealed class PrayerEngine(PrayerWallpaperService service) : PrayerWallpaperEngineBase(service) {
        private readonly Handler _handler = new(Looper.MainLooper!);
        private readonly Context _context = service;
        private BroadcastReceiver? _screen;
        private bool _visible;
        private int _width, _height;
        private WidgetProjection? _projection;
        private long _loadedAt;
        private bool _loading;
        private Bitmap? _picture;
        // The minute timer, removable on its own: clearing the whole queue would also drop a finishing load's
        // message, leaving _loading set for good and the times (and the "next" prayer) frozen.
        private Java.Lang.Runnable? _tick;
        private Java.Lang.Runnable _minuteTick => _tick ??= new Java.Lang.Runnable(() => Refresh(reload: false));
        private long _pictureStamp = -1;

        public override void OnCreate(ISurfaceHolder? surfaceHolder) {
            base.OnCreate(surfaceHolder);
            SetTouchEventsEnabled(false);
            _screen = new ScreenReceiver(this);
            var filter = new IntentFilter();
            filter.AddAction(Intent.ActionScreenOn);
            filter.AddAction(Intent.ActionScreenOff);
            filter.AddAction(Intent.ActionUserPresent);
            filter.AddAction(Intent.ActionTimeChanged);
            filter.AddAction(Intent.ActionTimezoneChanged);
            _context.RegisterReceiver(_screen, filter);
            LiveWallpaper.Changed += OnChanged;
        }

        public override void OnDestroy() {
            LiveWallpaper.Changed -= OnChanged;
            _handler.RemoveCallbacksAndMessages(null);
            if (_screen != null) {
                try { _context.UnregisterReceiver(_screen); } catch (Java.Lang.IllegalArgumentException) { }
                _screen = null;
            }
            _picture?.Recycle();
            _picture = null;
            base.OnDestroy();
        }

        public override void OnVisibilityChanged(bool visible) {
            _visible = visible;
            _handler.RemoveCallbacks(_minuteTick);
            if (visible) Refresh(reload: false);
        }

        public override void OnSurfaceChanged(ISurfaceHolder? holder, Format format, int width, int height) {
            base.OnSurfaceChanged(holder, format, width, height);
            _width = width;
            _height = height;
            Draw();
        }

        // The system asks for a frame (preview screens, after a relayout): draw what we have.
        public override void OnSurfaceRedrawNeeded(ISurfaceHolder? holder) {
            base.OnSurfaceRedrawNeeded(holder);
            Draw();
        }

        public override void OnSurfaceDestroyed(ISurfaceHolder? holder) {
            _visible = false;
            _handler.RemoveCallbacks(_minuteTick);
            base.OnSurfaceDestroyed(holder);
        }

        private void OnChanged() => _handler.Post(() => Refresh(reload: true));

        internal void OnScreenEvent() {
            if (_visible) Refresh(reload: false);
        }

        /// <summary>
        /// Draws now and, only while the lock screen shows, wakes again at the next minute. Battery: with the screen
        /// off the wallpaper is not visible and nothing runs; unlocked, the home screen is the still picture, drawn
        /// once, with no timer. Times are read again only when a prayer passes or every 30 minutes.
        /// </summary>
        private void Refresh(bool reload) {
            _handler.RemoveCallbacks(_minuteTick); // one minute timer at most, whatever woke us; a finishing load stays queued
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var locked = Locked();
            var stale = _projection == null
                || (_projection.NextPrayerAtUnixMilliseconds > 0 && now >= _projection.NextPrayerAtUnixMilliseconds)
                || now - _loadedAt > (long)TimeSpan.FromMinutes(30).TotalMilliseconds;
            if ((reload || (stale && locked)) && !_loading) Load();
            Draw();
            if (!_visible || !locked) return;
            var untilMinute = 60_000 - (now % 60_000) + 250;
            _handler.PostDelayed(_minuteTick, untilMinute);
        }

        private void Load() {
            // Opened from the editor, the editor has just built the same prayer data: show it at once.
            if (_projection == null && LiveWallpaper.FreshProjection() is { } fresh) {
                _projection = fresh;
                _loadedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            }
            _loading = true;
            _ = Task.Run(async () => {
                WidgetProjection? projection = null;
                try {
                    // A load that does not finish (seen while the app's own screens load the same data) must not leave
                    // the wallpaper empty: give up after a few seconds; the next refresh tries again.
                    var loading = AndroidWidgetEnvironment.LoadPrayerDataAsync(_context, DateTime.Now);
                    if (await Task.WhenAny(loading, Task.Delay(4000)).ConfigureAwait(false) == loading) {
                        projection = (await loading.ConfigureAwait(false))?.Projection;
                    } else {
                        global::Android.Util.Log.Warn("PrayWallpaper", "Prayer data took too long; showing what we have.");
                        projection = LiveWallpaper.FreshProjection();
                    }
                } catch (Exception exception) {
                    global::Android.Util.Log.Error("PrayWallpaper", $"Load failed: {exception}");
                }
                _handler.Post(() => {
                    _loading = false;
                    if (projection != null) {
                        _projection = projection;
                        _loadedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    }
                    Draw();
                });
            });
        }

        private bool Locked() {
            if (IsPreview) return true;
            // Samsung's picker does not always flag its preview: while this is not the wallpaper in use,
            // it can only be a preview, so show the clock there too.
            if (!LiveWallpaper.IsActive(_context)) return true;
            return _context.GetSystemService(Context.KeyguardService) is KeyguardManager keyguard && keyguard.IsKeyguardLocked;
        }

        private void Draw() {
            var holder = SurfaceHolder;
            if (holder == null || _width <= 0 || _height <= 0) return;
            Canvas? canvas = null;
            try {
                canvas = holder.LockCanvas();
                if (canvas == null) {
                    // Surface busy (relayout): try again shortly, or the times wait for the next minute.
                    if (_visible) _handler.PostDelayed(Draw, 120);
                    return;
                }
                DrawBackground(canvas);
                if (Locked() && _projection != null) {
                    LiveWallpaper.DrawOverlay(_context, canvas, _width, _height, _projection, LiveWallpaper.Options,
                        _context.Resources?.DisplayMetrics?.Density ?? 3f);
                }
            } catch (Exception exception) {
                global::Android.Util.Log.Error("PrayWallpaper", $"Draw failed: {exception}");
            } finally {
                if (canvas != null) {
                    try { holder.UnlockCanvasAndPost(canvas); } catch (Java.Lang.IllegalStateException) { }
                }
            }
        }

        private void DrawBackground(Canvas canvas) {
            var stamp = LiveWallpaper.PictureStamp();
            if (stamp != _pictureStamp) {
                _picture?.Recycle();
                _picture = stamp > 0 ? LiveWallpaper.LoadPicture(_width, _height) : null;
                _pictureStamp = stamp;
            }
            LiveWallpaper.DrawBackground(canvas, _width, _height, _picture);
        }
    }

    private sealed class ScreenReceiver(PrayerEngine engine) : BroadcastReceiver {
        public override void OnReceive(Context? context, Intent? intent) => engine.OnScreenEvent();
    }
}

/// <summary>
/// Binding for Platforms/Android/Java/PrayerWallpaperEngineBase.java, the Java engine base that passes the service as
/// the enclosing instance of WallpaperService.Engine (the wrapper generator cannot). Only its constructor is new.
/// </summary>
[global::Android.Runtime.Register("com/rynex/withinprayer/PrayerWallpaperEngineBase", DoNotGenerateAcw = true)]
public class PrayerWallpaperEngineBase : WallpaperService.Engine {
    private const string ConstructorSignature = "(Landroid/service/wallpaper/WallpaperService;)V";

    protected PrayerWallpaperEngineBase(IntPtr handle, global::Android.Runtime.JniHandleOwnership transfer) : base(handle, transfer) { }

    [global::Android.Runtime.Register(".ctor", ConstructorSignature, "")]
    public PrayerWallpaperEngineBase(WallpaperService service) : base(IntPtr.Zero, global::Android.Runtime.JniHandleOwnership.DoNotTransfer) {
        if (Handle != IntPtr.Zero) return;
        var arguments = new[] { new global::Android.Runtime.JValue(service) };
        SetHandle(global::Android.Runtime.JNIEnv.StartCreateInstance(GetType(), ConstructorSignature, arguments),
            global::Android.Runtime.JniHandleOwnership.TransferLocalRef);
        global::Android.Runtime.JNIEnv.FinishCreateInstance(Handle, ConstructorSignature, arguments);
    }
}

#endif
