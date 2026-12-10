using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public sealed record WindowsWidgetCompanionState(
    bool Supported,
    bool IsOpen,
    WidgetCompanionSettings Settings,
    string? Error = null);

public interface IWindowsWidgetCompanionService {
    WindowsWidgetCompanionState GetState();
    Task<WindowsWidgetCompanionState> OpenAsync(CancellationToken cancellationToken = default);
    Task<WindowsWidgetCompanionState> CloseAsync(CancellationToken cancellationToken = default);
    Task<WindowsWidgetCompanionState> ApplySettingsAsync(WidgetCompanionSettings settings, CancellationToken cancellationToken = default);
    Task<bool> BeginDragAsync(CancellationToken cancellationToken = default);
}

public sealed class NullWindowsWidgetCompanionService(WidgetProfileService profiles) : IWindowsWidgetCompanionService {
    public WindowsWidgetCompanionState GetState() => new(false, false, profiles.Snapshot().Companion, "Windows Companion is unavailable on this platform.");
    public Task<WindowsWidgetCompanionState> OpenAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetState());
    public Task<WindowsWidgetCompanionState> CloseAsync(CancellationToken cancellationToken = default) => Task.FromResult(GetState());
    public Task<WindowsWidgetCompanionState> ApplySettingsAsync(WidgetCompanionSettings settings, CancellationToken cancellationToken = default) => Task.FromResult(GetState());
    public Task<bool> BeginDragAsync(CancellationToken cancellationToken = default) => Task.FromResult(false);
}

#if WINDOWS && PRAY_WIDGETS
public sealed class WindowsWidgetCompanionService(
    IServiceProvider services,
    WidgetProfileService profiles,
    IAppLogger logger) : IWindowsWidgetCompanionService {
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtCaption = 2;
    private readonly object _sync = new();
    private Window? _window;
    private Microsoft.UI.Windowing.AppWindow? _appWindow;
    private IntPtr _windowHandle;
    private CancellationTokenSource? _positionSaveCts;

    public WindowsWidgetCompanionState GetState() {
        lock (_sync) return new(true, _window != null, profiles.RefreshFromStorage().Companion);
    }

    public Task<WindowsWidgetCompanionState> OpenAsync(CancellationToken cancellationToken = default) =>
        MainThread.InvokeOnMainThreadAsync(() => {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_sync) {
                if (_window != null) {
                    Activate();
                    return GetState();
                }
                var page = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<Pages.WidgetCompanionPage>(services);
                var window = new Window(page) { Title = "Within Prayer Widget" };
                window.HandlerChanged += OnWindowHandlerChanged;
                window.Destroying += OnWindowDestroying;
                _window = window;
                Application.Current?.OpenWindow(window);
                logger.LogEvent("WidgetCompanion.Open", $"family={profiles.Snapshot().Companion.Family}");
                return GetState();
            }
        });

    public Task<WindowsWidgetCompanionState> CloseAsync(CancellationToken cancellationToken = default) =>
        MainThread.InvokeOnMainThreadAsync(() => {
            cancellationToken.ThrowIfCancellationRequested();
            Window? window;
            lock (_sync) window = _window;
            if (window != null) Application.Current?.CloseWindow(window);
            ClearWindow(window);
            logger.LogEvent("WidgetCompanion.Close", "html-or-settings");
            return GetState();
        });

    public Task<WindowsWidgetCompanionState> ApplySettingsAsync(WidgetCompanionSettings settings, CancellationToken cancellationToken = default) =>
        MainThread.InvokeOnMainThreadAsync(() => {
            cancellationToken.ThrowIfCancellationRequested();
            ResizeAndPosition(settings);
            return GetState();
        });

    public Task<bool> BeginDragAsync(CancellationToken cancellationToken = default) =>
        MainThread.InvokeOnMainThreadAsync(() => {
            cancellationToken.ThrowIfCancellationRequested();
            IntPtr handle;
            lock (_sync) handle = _windowHandle;
            if (handle == IntPtr.Zero) return false;
            ReleaseCapture();
            _ = SendMessage(handle, WmNcLButtonDown, new IntPtr(HtCaption), IntPtr.Zero);
            return true;
        });

    private void OnWindowHandlerChanged(object? sender, EventArgs args) {
        if (sender is not Window window || window.Handler?.PlatformView is not Microsoft.UI.Xaml.Window nativeWindow) return;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(nativeWindow);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(handle);
        var appWindow = Microsoft.UI.Windowing.AppWindow.GetFromWindowId(windowId);
        if (appWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter) {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
        }
        lock (_sync) {
            _windowHandle = handle;
            _appWindow = appWindow;
        }
        appWindow.Changed += OnAppWindowChanged;
        ResizeAndPosition(profiles.RefreshFromStorage().Companion);
        nativeWindow.Activate();
        logger.LogEvent("WidgetCompanion.WindowReady", $"handle={handle}");
    }

    private void OnWindowDestroying(object? sender, EventArgs args) => ClearWindow(sender as Window);

    private void ClearWindow(Window? expected) {
        lock (_sync) {
            if (expected != null && !ReferenceEquals(_window, expected)) return;
            if (_appWindow != null) _appWindow.Changed -= OnAppWindowChanged;
            _positionSaveCts?.Cancel();
            _positionSaveCts?.Dispose();
            _positionSaveCts = null;
            _window = null;
            _appWindow = null;
            _windowHandle = IntPtr.Zero;
        }
    }

    private void OnAppWindowChanged(Microsoft.UI.Windowing.AppWindow sender, Microsoft.UI.Windowing.AppWindowChangedEventArgs args) {
        if (!args.DidPositionChange) return;
        CancellationTokenSource current;
        lock (_sync) {
            _positionSaveCts?.Cancel();
            _positionSaveCts?.Dispose();
            _positionSaveCts = current = new CancellationTokenSource();
        }
        _ = SavePositionAfterDragAsync(sender.Position, current.Token);
    }

    private async Task SavePositionAfterDragAsync(Windows.Graphics.PointInt32 position, CancellationToken cancellationToken) {
        try {
            await Task.Delay(500, cancellationToken).ConfigureAwait(false);
            var current = profiles.RefreshFromStorage();
            profiles.UpdateCompanion(new WidgetCompanionSettingsPatch {
                ExpectedRevision = current.Revision,
                Left = position.X,
                Top = position.Y
            });
            logger.LogEvent("WidgetCompanion.PositionSaved", $"left={position.X};top={position.Y}");
        } catch (OperationCanceledException) {
        } catch (Exception ex) {
            logger.LogException(ex, "WidgetCompanion.SavePosition");
        }
    }

    private void Activate() {
        IntPtr handle;
        lock (_sync) handle = _windowHandle;
        if (handle != IntPtr.Zero) _ = SetForegroundWindow(handle);
    }

    private void ResizeAndPosition(WidgetCompanionSettings settings) {
        Microsoft.UI.Windowing.AppWindow? appWindow;
        lock (_sync) appWindow = _appWindow;
        if (appWindow == null) return;
        var size = settings.Family switch {
            WidgetFamily.Compact => new Windows.Graphics.SizeInt32(360, 180),
            WidgetFamily.Large => new Windows.Graphics.SizeInt32(520, 520),
            WidgetFamily.Schedule => new Windows.Graphics.SizeInt32(460, 620),
            _ => new Windows.Graphics.SizeInt32(420, 300)
        };
        appWindow.Resize(size);
        if (settings.Left.HasValue && settings.Top.HasValue) {
            appWindow.Move(new Windows.Graphics.PointInt32(settings.Left.Value, settings.Top.Value));
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
#endif
