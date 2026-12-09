using System.Text.Json;
using System.Diagnostics;
using Microsoft.Maui.Devices.Sensors;
#if ANDROID
using AndroidWebView = Android.Webkit.WebView;
using Java.Interop;
#endif
#if WINDOWS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
#endif

namespace MauiWebber;

public class MauiWebberPage : ContentPage {
    private const string LocalContentHost = "app.prayadfree.local";
    private const string RpcScheme = "mauiwebber";
    private const string RpcHost = "rpc";
    private const string RpcSentinelHost = "mauiwebber.local";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Lets the host add converters for its own types (e.g. cached label tables) before the first page serializes.
    /// Must be called at startup: options become read-only after first use.
    /// </summary>
    public static void AddJsonConverter(System.Text.Json.Serialization.JsonConverter converter) => JsonOptions.Converters.Add(converter);

    private readonly WebView _webView = new();
    private readonly MauiWebberUpdater _updater;
    private readonly IMauiWebberRpcHandler _rpcHandler;
    private readonly IMauiWebberLogger _logger;
    private readonly string? _initialRoute;
    private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
    private bool Tracing => _updater.Options.AppendJsLog;
    private bool _loaded;
    private bool _navigationHealthy;
    private string? _displayedBundleIdentity;
    private int _updateCheckRunning;
    private DateTime _lastUpdateCheckUtc;
    private bool _firstTodaySnapshotLogged;
    private int _shakeCount;
    private DateTimeOffset _shakeSequenceStartedAt;
    private DateTimeOffset _lastShakeAt;
#if ANDROID
    private AndroidMauiWebberBridge? _androidBridge;
    // Direct response channel (API 23+): replies are posted as messages instead of being parsed and run as script
    // with evaluateJavascript on the UI thread. Used only after the page confirms the port; until then, and on older
    // Android versions, responses keep using evaluateJavascript.
    private Android.Webkit.WebMessagePort? _androidPort;
    private volatile bool _androidPortReady;
#endif
#if WINDOWS
    private CoreWebView2? _windowsCoreWebView2;
    private WebView2? _windowsLayoutView;
#endif

    public MauiWebberPage(
        MauiWebberUpdater updater,
        IMauiWebberRpcHandler rpcHandler,
        IMauiWebberLogger? logger = null,
        string? initialRoute = null) {
        _updater = updater;
        _rpcHandler = rpcHandler;
        _logger = logger ?? NullMauiWebberLogger.Instance;
        _initialRoute = initialRoute;
        Content = _webView;
        // React/ARIA remains the accessibility authority. On Windows the
        // visible MAUI WebView2 host is used directly so the user sees the
        // same DOM that receives native bridge calls.
        _webView.HandlerChanged += OnWebViewHandlerChanged;
        _webView.Navigating += OnNavigating;
        _webView.Navigated += OnNavigated;
        MauiWebberEventHub.Published += OnApplicationEvent;
        MauiWebberEventHub.SensorPublished += OnSensorEvent;
        Unloaded += OnPageUnloaded;
    }

    private void OnPageUnloaded(object? sender, EventArgs e) {
        _logger.Log("Page.Unloaded", $"ms={_stopwatch.ElapsedMilliseconds}");
        MauiWebberEventHub.Published -= OnApplicationEvent;
        MauiWebberEventHub.SensorPublished -= OnSensorEvent;
#if WINDOWS
        if (_windowsCoreWebView2 != null) {
            _windowsCoreWebView2.WebMessageReceived -= OnWindowsWebMessageReceived;
            _windowsCoreWebView2.NavigationCompleted -= OnWindowsNavigationCompleted;
        }
        _windowsCoreWebView2 = null;
        _windowsLayoutView = null;
#endif
    }

    private object? _pendingSensorSample;
    private int _sensorDispatchActive;

    // The sample script the page has not answered yet, once it is past the time limit. Android keeps a reference for every
    // script that has not answered: sending on regardless (one more each second while the app sat in the background on
    // the Qibla page) filled its table of 51,200 after some hours and the process was killed, and the backlog made the
    // page slow when it came back. So nothing more is sent until this one answers or the page reloads.
    private Task? _sensorStalled;

    private void OnSensorEvent(object? sender, object value) {
        Volatile.Write(ref _pendingSensorSample, value);
        if (Volatile.Read(ref _sensorStalled) is { IsCompleted: false }) return;
        if (Interlocked.CompareExchange(ref _sensorDispatchActive, 1, 0) != 0) return;
        _ = DrainSensorSamplesAsync();
    }

    // A script whose page reloads before it answers never completes. Without a limit the single-flight flag stayed
    // set for the life of the process, every later sample was dropped and the Qibla page reported "no compass".
    private static readonly TimeSpan SensorDispatchTimeout = TimeSpan.FromSeconds(1);
    private bool _sensorTimeoutLogged;

    private async Task DrainSensorSamplesAsync() {
        try {
            while (Interlocked.Exchange(ref _pendingSensorSample, null) is { } sample) {
                var json = JsonSerializer.Serialize(sample, JsonOptions);
                var script = $"window.dispatchEvent(new CustomEvent('mauiwebber:sensor',{{detail:{json}}}));";
                var send = MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync(script));
                try {
                    await send.WaitAsync(SensorDispatchTimeout).ConfigureAwait(false);
                } catch (TimeoutException) {
                    // The page is not answering (hidden, busy or reloading): wait for this script, or for a reload,
                    // before sending another; never pile scripts up. Log once, not at sensor rate.
                    Volatile.Write(ref _sensorStalled, send);
                    _ = send.ContinueWith(_ => ResumeSensorDispatch(send), TaskScheduler.Default);
                    if (!_sensorTimeoutLogged) {
                        _sensorTimeoutLogged = true;
                        _logger.Log("MauiWebber.SensorDispatch", "timeout; waiting for the page before sending more");
                    }
                    return;
                }
            }
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.SensorDispatch");
        } finally {
            Volatile.Write(ref _sensorDispatchActive, 0);
            if (Volatile.Read(ref _sensorStalled) is not { IsCompleted: false }
                && Volatile.Read(ref _pendingSensorSample) != null && Interlocked.CompareExchange(ref _sensorDispatchActive, 1, 0) == 0) {
                _ = DrainSensorSamplesAsync();
            }
        }
    }

    /// <summary>Sends the newest sample again once the stalled script answered, or the page reloaded (expected = null).</summary>
    private void ResumeSensorDispatch(Task? expected) {
        if (expected is not null && Interlocked.CompareExchange(ref _sensorStalled, null, expected) != expected) return;
        if (expected is null) Volatile.Write(ref _sensorStalled, null);
        if (Volatile.Read(ref _pendingSensorSample) != null && Interlocked.CompareExchange(ref _sensorDispatchActive, 1, 0) == 0) {
            _ = DrainSensorSamplesAsync();
        }
    }

    private void OnApplicationEvent(object? sender, object value) {
        _ = PublishApplicationEventAsync(value);
    }

    private async Task PublishApplicationEventAsync(object value) {
        try {
            var json = JsonSerializer.Serialize(value, JsonOptions);
            if (Tracing) _logger.Log("ApplicationEvent.Dispatch", $"ms={_stopwatch.ElapsedMilliseconds};payload={json}");
            var script = $"window.dispatchEvent(new CustomEvent('mauiwebber:app-event',{{detail:{json}}}));";
            await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync(script)).ConfigureAwait(false);
            if (Tracing) _logger.Log("ApplicationEvent.Delivered", $"ms={_stopwatch.ElapsedMilliseconds}");
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.PublishApplicationEvent");
        }
    }

    public Task<bool> TryHandleBackNavigationAsync() {
        return DispatchNavigationCommandAsync("back");
    }

    public Task<bool> TryHandleForwardNavigationAsync() {
        return DispatchNavigationCommandAsync("forward");
    }

    public async Task<bool> NavigateToRouteAsync(string route, TimeSpan? timeout = null) {
        if (string.IsNullOrWhiteSpace(route)) return false;
        var deadlineUtc = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(12));
        var routeJson = JsonSerializer.Serialize(route.StartsWith('/') ? route : $"/{route}", JsonOptions);
        while (DateTime.UtcNow < deadlineUtc) {
            if (_loaded) {
                try {
                    var result = await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync($$"""
                        (function(){
                          if (!window.prayerCompanion || typeof window.prayerCompanion.navigate !== 'function') return 'false';
                          window.prayerCompanion.navigate({{routeJson}});
                          return 'true';
                        })();
                        """)).ConfigureAwait(false);
                    if (IsJavaScriptTrue(result)) {
                        _logger.Log("RouteNavigation", $"route={route};handled=true");
                        return true;
                    }
                } catch (Exception ex) {
                    _logger.LogException(ex, "MauiWebber.RouteNavigation");
                }
            }
            await Task.Delay(100).ConfigureAwait(false);
        }
        _logger.Log("RouteNavigation", $"route={route};handled=false;reason=timeout");
        return false;
    }

    protected override bool OnBackButtonPressed() {
        _ = TryHandleBackNavigationAsync();
        return true;
    }

    private void OnWebViewHandlerChanged(object? sender, EventArgs e) {
#if ANDROID
        if (_webView.Handler?.PlatformView is AndroidWebView androidWebView) {
            // Chromium paints white until the page draws. Transparent lets the window background (the app's light or
            // dark) show through, so there is no white flash at start.
            androidWebView.SetBackgroundColor(global::Android.Graphics.Color.Transparent);
            AndroidWebView.SetWebContentsDebuggingEnabled(true);
            androidWebView.Settings.JavaScriptEnabled = true;
            androidWebView.Settings.AllowFileAccess = true;
            androidWebView.Settings.AllowContentAccess = true;
#pragma warning disable CA1416
            androidWebView.Settings.AllowFileAccessFromFileURLs = true;
            androidWebView.Settings.AllowUniversalAccessFromFileURLs = true;
#pragma warning restore CA1416
            _androidBridge ??= new AndroidMauiWebberBridge(this);
            androidWebView.AddJavascriptInterface(_androidBridge, "mauiWebberNative");
        }
#endif
#if WINDOWS
        if (_webView.Handler?.PlatformView is WebView2 windowsWebView) {
            _windowsLayoutView = windowsWebView;
            windowsWebView.Opacity = 1;
            windowsWebView.IsHitTestVisible = true;
            windowsWebView.IsTabStop = true;
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(windowsWebView, "Within Prayer web content");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetAccessibilityView(
                windowsWebView,
                Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Content);
        }
#endif
    }

#if WINDOWS
    private async Task EnsureWindowsWebViewAsync() {
        if (_windowsCoreWebView2 != null) {
            return;
        }

        var windowsWebView = _windowsLayoutView
            ?? throw new InvalidOperationException("Windows WebView2 handler did not initialize; refusing insecure file: navigation.");
        Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", MauiWebber.MauiWebberWebView2.BrowserArguments());
        await windowsWebView.EnsureCoreWebView2Async();
        _windowsCoreWebView2 = windowsWebView.CoreWebView2
            ?? throw new InvalidOperationException("Windows CoreWebView2 did not initialize; refusing insecure file: navigation.");
        _windowsCoreWebView2.WebMessageReceived += OnWindowsWebMessageReceived;
        _windowsCoreWebView2.NavigationCompleted += OnWindowsNavigationCompleted;
        EnableWindowsWebMessages(_windowsCoreWebView2);
        windowsWebView.Focus(FocusState.Programmatic);
        _logger.Log("WebView2.VisibleHost.Attached", $"ms={_stopwatch.ElapsedMilliseconds}");
    }

    private void EnableWindowsWebMessages(CoreWebView2 coreWebView2) {
        coreWebView2.Settings.IsWebMessageEnabled = true;
        coreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
        _logger.Log("WebView2.MessageHandler.Attached", $"ms={_stopwatch.ElapsedMilliseconds}");
    }

    private async void OnWindowsWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args) {
        try {
            var message = args.TryGetWebMessageAsString();
            if (Tracing) _logger.Log("WebView2.MessageReceived", $"ms={_stopwatch.ElapsedMilliseconds};length={message?.Length ?? 0}");
            if (!string.IsNullOrWhiteSpace(message)) {
                await HandleRpcJsonAsync(message).ConfigureAwait(false);
            }
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.WebView2.MessageReceived");
        }
    }

    private async void OnWindowsNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args) {
        var url = sender.Source;
        _logger.Log("WebView.Navigated", $"ms={_stopwatch.ElapsedMilliseconds};success={args.IsSuccess};status={args.WebErrorStatus};url={url}");
        await HandleNavigationCompletedAsync(args.IsSuccess, url).ConfigureAwait(false);
    }

#endif

    protected override async void OnAppearing() {
        base.OnAppearing();
        StartShakeDetection();
        if (_loaded) {
            _ = CheckAndApplyFullUpdateAsync();
            return;
        }

        _loaded = true;
        try {
            var startupFile = await _updater.ResolveStartupFileAsync().ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(async () => {
#if ANDROID
            // Android blocks private file:// navigation until the platform
            // WebView has its file-access settings. Setting Source before
            // HandlerChanged races the first load of a downloaded bundle.
            for (var attempt = 0; attempt < 80 && _webView.Handler?.PlatformView is not AndroidWebView; attempt++) {
                await Task.Delay(25).ConfigureAwait(true);
            }
            if (_webView.Handler?.PlatformView is not AndroidWebView) {
                throw new InvalidOperationException("Android WebView handler did not initialize before local update navigation.");
            }
            OnWebViewHandlerChanged(_webView, EventArgs.Empty);
#endif
#if WINDOWS
            for (var attempt = 0; attempt < 80 && _windowsLayoutView == null; attempt++) {
                if (_webView.Handler?.PlatformView is WebView2 windowsWebView) {
                    _windowsLayoutView = windowsWebView;
                } else {
                    await Task.Delay(25).ConfigureAwait(true);
                }
            }
            if (_windowsLayoutView == null) {
                throw new InvalidOperationException("Windows WebView2 handler did not initialize; refusing insecure file: navigation.");
            }
            await EnsureWindowsWebViewAsync();
            var sourceUrl = BuildSourceUrl(startupFile);
            _windowsCoreWebView2!.Navigate(sourceUrl);
            _logger.Log("WebView.SourceSet", $"ms={_stopwatch.ElapsedMilliseconds};url={sourceUrl}");
#else
#if ANDROID
            var androidView = (AndroidWebView)_webView.Handler!.PlatformView!;
            var androidSource = BuildSourceUrl(startupFile);
            androidView.LoadUrl(androidSource);
            _displayedBundleIdentity = _updater.InstalledBundleIdentity;
            _logger.Log("WebView.SourceSet", $"ms={_stopwatch.ElapsedMilliseconds};url={androidSource};fileAccess={androidView.Settings.AllowFileAccess}");
#else
            _webView.Source = new UrlWebViewSource {
                Url = BuildSourceUrl(startupFile)
            };
            _logger.Log("WebView.SourceSet", $"ms={_stopwatch.ElapsedMilliseconds};url={((UrlWebViewSource)_webView.Source).Url}");
#endif
#endif
            });
            _ = CheckAndApplyFullUpdateAsync();
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.Startup");
            _logger.Log("WebView.ReleaseBlocker", $"reason=startup-failed;error={ex.Message}");
        }
    }

    // Full releases apply automatically; optional subversions are offered only in About.
    private async Task CheckAndApplyFullUpdateAsync() {
        if (DateTime.UtcNow - _lastUpdateCheckUtc < TimeSpan.FromMinutes(5)
            || Interlocked.CompareExchange(ref _updateCheckRunning, 1, 0) != 0) return;
        _lastUpdateCheckUtc = DateTime.UtcNow;
        try {
            var result = await _updater.CheckForUpdatesAsync().ConfigureAwait(false);
            if (!string.Equals(result.Status, "updated", StringComparison.Ordinal)) return;
            await MainThread.InvokeOnMainThreadAsync(async () => {
                if (!result.Automatic) {
                    var snapshot = JsonSerializer.Serialize(new {
                        status = "ready", currentVersion = "", latestVersion = result.Version,
                        availableVersion = result.Version, required = false, error = ""
                    });
                    await EvaluateJavaScriptAsync($"window.__prayNativeWebUpdate={snapshot};window.dispatchEvent(new Event('pray:native-web-update'));");
                    return;
                }
                var activated = await _updater.PullRemoteAndActivateAsync().ConfigureAwait(true);
                if (!string.IsNullOrWhiteSpace(activated.StartupFile))
                    SetWebViewSource(activated.StartupFile, "WebView.FullUpdateActivated");
                else
                    _logger.Log("UpdateApply.Fail", activated.Error ?? "No active startup file.");
            });
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.FullUpdate");
        } finally {
            Interlocked.Exchange(ref _updateCheckRunning, 0);
        }
    }

    protected override void OnDisappearing() {
        StopShakeDetection();
        base.OnDisappearing();
    }

    private bool _shakeDetectionStarted;

    private void StartShakeDetection() {
        if (_shakeDetectionStarted)
            return;

        var accelerometer = Accelerometer.Default;

        if (!accelerometer.IsSupported) {
            _logger.LogInformation(
                "Accelerometer is not supported on this device/platform." );

            return;
        }

        if (accelerometer.IsMonitoring)
            return;

        try {
            accelerometer.ReadingChanged += OnAccelerometerReadingChanged;
            accelerometer.Start( SensorSpeed.Game );

            _shakeDetectionStarted = true;
        } catch (FeatureNotSupportedException ex) {
            accelerometer.ReadingChanged -= OnAccelerometerReadingChanged;

            _logger.LogException(
                ex ,
                "MauiWebber.Shake.NotSupported" );
        } catch (Exception ex) {
            accelerometer.ReadingChanged -= OnAccelerometerReadingChanged;

            _logger.LogException(
                ex ,
                "MauiWebber.Shake.Start" );
        }
    }
    private void StopShakeDetection() {
        var accelerometer = Accelerometer.Default;

        try {
            if (_shakeDetectionStarted && accelerometer.IsMonitoring)
                accelerometer.Stop();
        } catch (Exception ex) {
            _logger.LogException(
                ex ,
                "MauiWebber.Shake.Stop" );
        } finally {
            accelerometer.ReadingChanged -= OnAccelerometerReadingChanged;

            _shakeDetectionStarted = false;
            _shakeCount = 0;
            _lastShakeAt = default;
            _shakeSequenceStartedAt = default;
        }
    }
    private void OnAccelerometerReadingChanged(
    object? sender ,
    AccelerometerChangedEventArgs e ) {
        var acceleration = e.Reading.Acceleration;

        if (acceleration.Length() < 2.25f)
            return;

        var now = DateTimeOffset.UtcNow;

        if ((now - _lastShakeAt).TotalMilliseconds < 400)
            return;

        if (_shakeSequenceStartedAt == default ||
            (now - _shakeSequenceStartedAt).TotalSeconds > 12) {
            _shakeSequenceStartedAt = now;
            _shakeCount = 0;
        }

        _lastShakeAt = now;
        _shakeCount++;

        if (_shakeCount < 5)
            return;

        _shakeCount = 0;
        _shakeSequenceStartedAt = default;

        Dispatcher.Dispatch( () =>
        {
            _ = DispatchShakeUnlockAsync();
        } );
    }

    private async Task DispatchShakeUnlockAsync() {
        try {
            await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync(
                "window.dispatchEvent(new Event('prayercompanion:shake-unlock'));"
            )).ConfigureAwait(false);
            _logger.Log("Shake.Unlock", "count=5");
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.Shake.Unlock");
        }
    }

    private async void OnNavigated(object? sender, WebNavigatedEventArgs e) {
        _logger.Log("WebView.Navigated", $"ms={_stopwatch.ElapsedMilliseconds};result={e.Result};url={e.Url}");
        // A reloaded page never answers the old page's scripts: the compass relay starts afresh.
        ResumeSensorDispatch(null);
        await HandleNavigationCompletedAsync(e.Result == WebNavigationResult.Success, e.Url).ConfigureAwait(false);
    }

    private async Task HandleNavigationCompletedAsync(bool succeeded, string url) {
        _navigationHealthy = false;
        if (succeeded) _displayedBundleIdentity = _updater.InstalledBundleIdentity;
        if (succeeded) {
            try {
                _logger.Log("Bridge.Inject.Start", $"ms={_stopwatch.ElapsedMilliseconds}");
                await InjectBridgeAsync().ConfigureAwait(false);
#if ANDROID
                await MainThread.InvokeOnMainThreadAsync(EstablishAndroidChannel).ConfigureAwait(false);
#endif
                await NavigateToInitialRouteAsync().ConfigureAwait(false);
                _logger.Log("Bridge.Inject.End", $"ms={_stopwatch.ElapsedMilliseconds}");
                var diagnostics = await MainThread.InvokeOnMainThreadAsync(() =>
                    EvaluateJavaScriptAsync("""
                        (function(){
                          var app = document.getElementById('app');
                          return JSON.stringify({
                            title: document.title,
                            bodyTextLength: (document.body && document.body.innerText || '').length,
                            appHtmlLength: (app && app.innerHTML || '').length,
                            scripts: document.scripts.length
                          });
                        })();
                        """)).ConfigureAwait(false);
                _logger.Log("Bridge.PageDiagnostics", $"ms={_stopwatch.ElapsedMilliseconds};result={diagnostics}");
                if (await WaitForReactRootAsync().ConfigureAwait(false)) {
                    _navigationHealthy = true;
                    await CaptureWindowsVisualEvidenceAsync().ConfigureAwait(false);
                    _logger.Log("WebView.RuntimeHealthy", $"ms={_stopwatch.ElapsedMilliseconds};url={url}");
                    return;
                }

                _logger.Log("WebView.RuntimeUnhealthy", $"ms={_stopwatch.ElapsedMilliseconds};url={url}");
            } catch (Exception ex) {
                _logger.LogException(ex, "MauiWebber.Bridge.Inject");
            }

            _logger.Log("WebView.ReleaseBlocker", $"reason=runtime-unhealthy;url={url}");
            return;
        }

        _logger.Log("WebView.ReleaseBlocker", $"reason=navigation-failed;url={url}");
    }

    private async Task<bool> WaitForReactRootAsync() {
        for (var attempt = 1; attempt <= 12; attempt++) {
            const string script = """
                    (function(){
                      var app = document.getElementById('app');
                      return !!(app && app.childElementCount > 0 && app.innerHTML.length > 20);
                    })();
                    """;
            var result = await MainThread.InvokeOnMainThreadAsync(async () => {
#if WINDOWS
                if (_windowsCoreWebView2 != null) {
                    return await _windowsCoreWebView2.ExecuteScriptAsync(script);
                }
#endif
                return await _webView.EvaluateJavaScriptAsync(script);
            }).ConfigureAwait(false);
            if (string.Equals(result?.Trim().Trim('"'), "true", StringComparison.OrdinalIgnoreCase)) {
                return true;
            }

            await Task.Delay(250).ConfigureAwait(false);
        }

        return false;
    }

    private async void OnNavigating(object? sender, WebNavigatingEventArgs e) {
        if (!e.Url.StartsWith($"{RpcScheme}://", StringComparison.OrdinalIgnoreCase)) {
            _logger.Log("WebView.Navigating", $"ms={_stopwatch.ElapsedMilliseconds};url={e.Url}");
        }

        if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) || !IsRpcUri(uri)) {
            return;
        }

        e.Cancel = true;
        await HandleRpcAsync(uri).ConfigureAwait(false);
    }

    private static bool IsRpcUri(Uri uri) {
        if (string.Equals(uri.Scheme, RpcScheme, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(uri.Host, RpcHost, StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(uri.Host, RpcSentinelHost, StringComparison.OrdinalIgnoreCase) &&
               uri.AbsolutePath.StartsWith("/rpc/", StringComparison.OrdinalIgnoreCase);
    }

    private async Task HandleRpcAsync(Uri uri) {
        try {
            var path = uri.AbsolutePath;
            var encoded = string.Equals(uri.Host, RpcSentinelHost, StringComparison.OrdinalIgnoreCase)
                ? path["/rpc/".Length..]
                : path.TrimStart('/');
            var json = Uri.UnescapeDataString(encoded);
            await HandleRpcJsonAsync(json).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.Rpc.Uri");
        }
    }

    private async Task HandleRpcJsonAsync(string json) {
        MauiWebberRpcRequest? request = null;
        try {
            request = JsonSerializer.Deserialize<MauiWebberRpcRequest>(json, JsonOptions);
            if (request == null || string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Method)) {
                return;
            }

            await HandleRpcRequestAsync(request).ConfigureAwait(false);
        } catch (Exception ex) {
            _logger.LogException(ex, $"MauiWebber.Rpc.{request?.Method ?? "unknown"}");
            if (request?.Id != null) {
                await ResolveAsync(request.Id, new MauiWebberRpcResponse { Ok = false, Error = ex.Message }).ConfigureAwait(false);
            }
        }
    }

#if ANDROID
    private void EstablishAndroidChannel() {
        try {
            _androidPortReady = false;
            _androidPort?.Close();
            _androidPort = null;
            if (!OperatingSystem.IsAndroidVersionAtLeast(23) || _webView.Handler?.PlatformView is not AndroidWebView webView) return;
            var ports = webView.CreateWebMessageChannel();
            _androidPort = ports[0];
            _androidPort.SetWebMessageCallback(new AndroidPortCallback(this));
            // The page is a file:// document (origin "null"), so the target origin is the "*" wildcard.
            webView.PostWebMessage(new Android.Webkit.WebMessage("mauiwebber:port", [ports[1]]), Android.Net.Uri.Parse("*")!);
            _logger.Log("AndroidBridge.Port.Offered", $"ms={_stopwatch.ElapsedMilliseconds}");
        } catch (Exception ex) {
            _androidPortReady = false;
            _logger.LogException(ex, "MauiWebber.AndroidBridge.Port");
        }
    }

    private sealed class AndroidPortCallback(MauiWebberPage page) : Android.Webkit.WebMessagePort.WebMessageCallback {
        public override void OnMessage(Android.Webkit.WebMessagePort? port, Android.Webkit.WebMessage? message) {
            var data = message?.Data;
            if (string.Equals(data, "mauiwebber:port-ready", StringComparison.Ordinal)) {
                page._androidPortReady = true;
                page._logger.Log("AndroidBridge.Port.Ready", $"ms={page._stopwatch.ElapsedMilliseconds}");
                return;
            }
            // Requests may also arrive on the port.
            if (!string.IsNullOrWhiteSpace(data)) _ = page.HandleRpcJsonAsync(data);
        }
    }

    private sealed class AndroidMauiWebberBridge : Java.Lang.Object {
        private readonly MauiWebberPage _page;

        public AndroidMauiWebberBridge(MauiWebberPage page) {
            _page = page;
        }

        [Android.Webkit.JavascriptInterface]
        [Export("postMessage")]
        public void PostMessage(string json) {
            if (_page.Tracing) _page._logger.Log("AndroidBridge.MessageReceived", $"length={json?.Length ?? 0}");
            _ = _page.HandleRpcJsonAsync(json ?? string.Empty);
        }
    }
#endif

    private async Task HandleRpcRequestAsync(MauiWebberRpcRequest request) {
        if (string.Equals(request.Method, "mauiWebber.trace", StringComparison.Ordinal)) {
            _logger.Log("JsTrace", $"ms={_stopwatch.ElapsedMilliseconds};payload={request.Payload}");
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.clearSiteData", StringComparison.Ordinal)) {
            await ClearNativeSiteDataAsync().ConfigureAwait(false);
            await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                Ok = true,
                Data = new { cleared = true }
            }).ConfigureAwait(false);
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.pullRemote", StringComparison.Ordinal)) {
            var result = await _updater.PullRemoteAndActivateAsync(CancellationToken.None).ConfigureAwait(false);
            // ToSourceUrl remaps a WebView2 virtual host and must run on its
            // owning UI thread, even while preparing the RPC response.
            var sourceUrl = string.IsNullOrWhiteSpace(result.StartupFile) ? null
                : await MainThread.InvokeOnMainThreadAsync(() => ToSourceUrl(result.StartupFile)).ConfigureAwait(false);
            await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                Ok = !string.Equals(result.Status, "error", StringComparison.Ordinal),
                Data = new {
                    source = "remote",
                    status = result.Status,
                    version = result.Version,
                    lastPulledVersion = result.Version,
                    url = sourceUrl
                },
                Error = result.Error
            }).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(result.StartupFile)) {
                await MainThread.InvokeOnMainThreadAsync(async () => {
                    await Task.Delay(250).ConfigureAwait(true);
                    SetWebViewSource(result.StartupFile, "WebView.RemoteSourceSet");
                }).ConfigureAwait(false);
            }
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.getRemoteUrl", StringComparison.Ordinal)) {
            await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                Ok = true,
                Data = new {
                    url = _updater.RemoteBaseUrl.AbsoluteUri,
                    manifestUrl = _updater.ManifestUrl.AbsoluteUri,
                    isCustom = _updater.IsCustomRemoteBaseUrl,
                    keepAfterAppUpdate = _updater.KeepRemoteAfterAppUpdate
                }
            }).ConfigureAwait(false);
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.setRemoteUrl", StringComparison.Ordinal)) {
            try {
                string? rawUrl = null;
                if (request.Payload.ValueKind == JsonValueKind.Object &&
                    request.Payload.TryGetProperty("url", out var urlElement) &&
                    urlElement.ValueKind == JsonValueKind.String) {
                    rawUrl = urlElement.GetString();
                }

                var normalized = _updater.SetRemoteBaseUrl(rawUrl);
                await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                    Ok = true,
                    Data = new {
                        url = normalized.AbsoluteUri,
                        manifestUrl = _updater.ManifestUrl.AbsoluteUri,
                        isCustom = _updater.IsCustomRemoteBaseUrl,
                        keepAfterAppUpdate = _updater.KeepRemoteAfterAppUpdate
                    }
                }).ConfigureAwait(false);
            } catch (Exception ex) {
                await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                    Ok = false,
                    Error = ex.Message
                }).ConfigureAwait(false);
            }
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.setKeepAfterAppUpdate", StringComparison.Ordinal)) {
            var keep = request.Payload.ValueKind == JsonValueKind.Object &&
                       request.Payload.TryGetProperty("keep", out var keepElement) &&
                       keepElement.ValueKind == JsonValueKind.True;
            _updater.KeepRemoteAfterAppUpdate = keep;
            await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                Ok = true,
                Data = new {
                    isCustom = _updater.IsCustomRemoteBaseUrl,
                    keepAfterAppUpdate = _updater.KeepRemoteAfterAppUpdate
                }
            }).ConfigureAwait(false);
            return;
        }

        if (string.Equals(request.Method, "mauiWebber.useEmbedded", StringComparison.Ordinal)) {
            _updater.UseEmbeddedOnNextStartup();
            var startupFile = await _updater.ResolveStartupFileAsync().ConfigureAwait(false);
            var embeddedUrl = await MainThread.InvokeOnMainThreadAsync(() => ToSourceUrl(startupFile)).ConfigureAwait(false);
            await ResolveAsync(request.Id, new MauiWebberRpcResponse {
                Ok = true,
                Data = new {
                    source = "embedded",
                    url = embeddedUrl
                }
            }).ConfigureAwait(false);
            await MainThread.InvokeOnMainThreadAsync(async () => {
                await Task.Delay(250).ConfigureAwait(true);
                SetWebViewSource(startupFile, "WebView.EmbeddedSourceSet");
            }).ConfigureAwait(false);
            return;
        }

        var rpcStarted = _stopwatch.ElapsedMilliseconds;
        var isFirstTodaySnapshot = false;
        if (string.Equals(request.Method, "today.getSnapshot", StringComparison.Ordinal) && !_firstTodaySnapshotLogged) {
            _firstTodaySnapshotLogged = true;
            isFirstTodaySnapshot = true;
            _logger.Log("Today.GetSnapshot.First.Start", $"ms={rpcStarted}");
        }

        var data = await _rpcHandler.HandleAsync(request.Method, request.Payload, CancellationToken.None).ConfigureAwait(false);
        var rpcElapsed = _stopwatch.ElapsedMilliseconds - rpcStarted;
        if (Tracing) _logger.Log("Rpc.Handled", $"method={request.Method};ms={rpcElapsed}");
        if (rpcElapsed > 300 && !IsInteractiveOperation(request.Method)) {
            _logger.Log("Rpc.BudgetExceeded", $"method={request.Method};ms={rpcElapsed};budgetMs=300");
        }
        if (isFirstTodaySnapshot) {
            _logger.Log("Today.GetSnapshot.First.End", $"ms={_stopwatch.ElapsedMilliseconds};elapsed={rpcElapsed}");
        }
        await ResolveAsync(request.Id, new MauiWebberRpcResponse { Ok = true, Data = data, HostMs = rpcElapsed }).ConfigureAwait(false);
    }

    private static bool IsInteractiveOperation(string method) =>
        method.StartsWith("permissions.", StringComparison.Ordinal) ||
        method.StartsWith("location.", StringComparison.Ordinal) ||
        method.StartsWith("adhan.sound.", StringComparison.Ordinal) ||
        method.StartsWith("external.", StringComparison.Ordinal) ||
        method is "mauiWebber.pullRemote" or "mauiWebber.clearSiteData";

    private void SetWebViewSource(string startupFile, string logName) {
        if (_navigationHealthy && string.Equals(_displayedBundleIdentity, _updater.InstalledBundleIdentity, StringComparison.Ordinal)) {
            _logger.Log("WebView.NavigationSkipped", $"same_version={_displayedBundleIdentity}");
            return;
        }
        _navigationHealthy = false;
        _displayedBundleIdentity = _updater.InstalledBundleIdentity;
#if WINDOWS
        if (_windowsCoreWebView2 == null) {
            throw new InvalidOperationException("Windows WebView2 is unavailable; refusing navigation fallback.");
        }
        var sourceUrl = ToSourceUrl(startupFile);
        _windowsCoreWebView2.Navigate(sourceUrl);
        _logger.Log(logName, $"ms={_stopwatch.ElapsedMilliseconds};url={sourceUrl}");
#elif ANDROID
        if (_webView.Handler?.PlatformView is not AndroidWebView androidView)
            throw new InvalidOperationException("Android WebView is not ready for update activation.");
        OnWebViewHandlerChanged(_webView, EventArgs.Empty);
        var sourceUrl = ToSourceUrl(startupFile);
        androidView.LoadUrl(sourceUrl);
        _logger.Log(logName, $"ms={_stopwatch.ElapsedMilliseconds};url={sourceUrl}");
#else
        _webView.Source = new UrlWebViewSource {
            Url = ToSourceUrl(startupFile)
        };
        _logger.Log(logName, $"ms={_stopwatch.ElapsedMilliseconds};url={((UrlWebViewSource)_webView.Source).Url}");
#endif
    }

    private async Task ClearNativeSiteDataAsync() {
#if ANDROID
        await MainThread.InvokeOnMainThreadAsync(() => {
            if (_webView.Handler?.PlatformView is AndroidWebView androidWebView) {
                androidWebView.ClearCache(true);
                androidWebView.ClearHistory();
            }
        }).ConfigureAwait(false);
#elif WINDOWS
        await MainThread.InvokeOnMainThreadAsync(async () => {
            if (_windowsCoreWebView2 != null) {
                await _windowsCoreWebView2.Profile.ClearBrowsingDataAsync(
                    CoreWebView2BrowsingDataKinds.DiskCache);
            }
        }).ConfigureAwait(false);
#elif IOS || MACCATALYST
        // Cache Storage and service workers are cleared by the web client. Do not
        // invoke broad website-data deletion because it removes authoritative storage.
        await Task.CompletedTask;
#else
        await Task.CompletedTask;
#endif
        _logger.Log("WebView.SiteDataCleared", "reconstructable-cache-only");
    }

    private string ToSourceUrl(string startupFile) {
#if WINDOWS
        if (Uri.TryCreate(startupFile, UriKind.Absolute, out var absolute) && absolute.IsFile &&
            _windowsCoreWebView2 != null) {
            var directory = Path.GetDirectoryName(absolute.LocalPath) ?? throw new InvalidOperationException("Web bundle directory is missing.");
            _windowsCoreWebView2.SetVirtualHostNameToFolderMapping(
                LocalContentHost,
                directory,
                CoreWebView2HostResourceAccessKind.Allow);
            return $"https://{LocalContentHost}/{Uri.EscapeDataString(Path.GetFileName(absolute.LocalPath))}";
        }
#endif
        return Uri.TryCreate(startupFile, UriKind.Absolute, out var uri)
            ? uri.AbsoluteUri
            : new Uri(startupFile).AbsoluteUri;
    }

    private string BuildSourceUrl(string startupFile) {
        var source = ToSourceUrl(startupFile);
        var initialRoute = EffectiveInitialRoute();
        if (string.IsNullOrWhiteSpace(initialRoute)) {
            return source;
        }

        var builder = new UriBuilder(source) { Fragment = initialRoute.TrimStart('#') };
        return builder.Uri.AbsoluteUri;
    }

    private async Task NavigateToInitialRouteAsync() {
        var initialRoute = EffectiveInitialRoute();
        if (string.IsNullOrWhiteSpace(initialRoute)) {
            return;
        }

        var routeJson = JsonSerializer.Serialize(initialRoute, JsonOptions);
        await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync($$"""
            (function(){
              if (window.prayerCompanion && typeof window.prayerCompanion.navigate === 'function') {
                window.prayerCompanion.navigate({{routeJson}});
              }
            })();
            """)).ConfigureAwait(false);
    }

    private string? EffectiveInitialRoute() =>
        _initialRoute ?? Environment.GetEnvironmentVariable("PRAY_VISUAL_ROUTE");

    private async Task CaptureWindowsVisualEvidenceAsync() {
#if WINDOWS
        var path = Environment.GetEnvironmentVariable("PRAY_VISUAL_CAPTURE_PATH");
        if (string.IsNullOrWhiteSpace(path) || _windowsCoreWebView2 == null) return;
        // Let route transitions, fonts, and entry animations settle before the
        // diagnostic capture. This code only runs when the explicit visual QA
        // environment variable is present.
        await Task.Delay(1500).ConfigureAwait(false);
        await MainThread.InvokeOnMainThreadAsync(async () => {
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await _windowsCoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            stream.Seek(0);
            using var reader = new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)stream.Size);
            var bytes = new byte[stream.Size];
            reader.ReadBytes(bytes);
            await File.WriteAllBytesAsync(path, bytes);
        }).ConfigureAwait(false);
        _logger.Log("WebView.VisualEvidence.Captured", $"path={path};ms={_stopwatch.ElapsedMilliseconds}");
#else
        await Task.CompletedTask;
#endif
    }

    private async Task<string?> EvaluateJavaScriptAsync(string script) {
#if WINDOWS
        if (_windowsCoreWebView2 == null) {
            throw new InvalidOperationException("Windows WebView2 is unavailable; refusing script fallback.");
        }

        return await _windowsCoreWebView2.ExecuteScriptAsync(script);
#else
        return await _webView.EvaluateJavaScriptAsync(script);
#endif
    }

    private Task InjectBridgeAsync() {
        var appendJsLog = _updater.Options.AppendJsLog ? "true" : "false";
        var script = $$"""
            (function(){
              const appendJSlog = {{appendJsLog}};

              function installJsLogListener() {
                if (!appendJSlog || window.__mauiWebberJsLogAttached) return;
                window.__mauiWebberJsLogAttached = true;

                function normalizeArg(arg) {
                  if (arg instanceof Error) {
                    return { name: arg.name, message: arg.message, stack: arg.stack };
                  }
                  if (typeof arg === 'string' || typeof arg === 'number' || typeof arg === 'boolean' || arg == null) {
                    return arg;
                  }
                  try {
                    return JSON.parse(JSON.stringify(arg));
                  } catch (_) {
                    try { return String(arg); } catch (_) { return '[unserializable]'; }
                  }
                }

                function append(level, args) {
                  try {
                    if (!window.mauiWebber || typeof window.mauiWebber.call !== 'function') return;
                    window.mauiWebber.call('mauiWebber.trace', {
                      name: 'console.' + level,
                      level: level,
                      args: Array.prototype.slice.call(args || []).map(normalizeArg),
                      location: String(window.location && window.location.href || ''),
                      at: performance.now()
                    });
                  } catch (_) {
                  }
                }

                ['debug', 'log', 'info', 'warn', 'error'].forEach(function(level) {
                  var original = console[level];
                  console[level] = function() {
                    if (typeof original === 'function') {
                      original.apply(console, arguments);
                    }
                    append(level, arguments);
                  };
                });

                window.addEventListener('error', function(event) {
                  append('error', [{
                    message: event.message,
                    source: event.filename,
                    line: event.lineno,
                    column: event.colno,
                    error: normalizeArg(event.error)
                  }]);
                });

                window.addEventListener('unhandledrejection', function(event) {
                  append('error', [{
                    message: 'Unhandled promise rejection',
                    reason: normalizeArg(event.reason)
                  }]);
                });
              }

              function dispatchNavigation(direction) {
                var event = new CustomEvent('mauiwebber:navigation', {
                  cancelable: true,
                  detail: { direction: direction, handled: false }
                });
                window.dispatchEvent(event);
                return event.defaultPrevented || event.detail.handled === true;
              }

              function browserCanGo(direction) {
                if (direction === 'back') return window.history.length > 1;
                return false;
              }

              function browserGo(direction) {
                if (direction === 'back' && browserCanGo(direction)) {
                  window.history.back();
                  return true;
                }
                if (direction === 'forward') {
                  window.history.forward();
                  return true;
                }
                return false;
              }

              function runNavigation(direction) {
                var nav = window.mauiWebber && window.mauiWebber.navigation;
                var handler = nav && nav[direction];
                // The page keeps its own history: when it says there is nothing to go back to, the app closes (never
                // history.back(), which would land on the WebView's first entry, about:blank, a white screen).
                if (typeof handler === 'function') return handler() === true;
                if (dispatchNavigation(direction)) return true;
                return browserGo(direction);
              }

              if (window.mauiWebber) {
                if (window.chrome && window.chrome.webview && typeof window.chrome.webview.addEventListener === 'function' && !window.mauiWebber.__nativeResponseListener) {
                  window.mauiWebber.__nativeResponseListener = function(message) {
                    var data = message && message.data;
                    if (typeof data === 'string') {
                      try { data = JSON.parse(data); } catch (_) { return; }
                    }

                    if (!data || data.__mauiWebberResponse !== true || !window.mauiWebber.__resolve) return;
                    window.__lastNativeResponse = data;
                    window.mauiWebber.__resolve(data.id, data.response);
                  };
                  window.chrome.webview.addEventListener('message', window.mauiWebber.__nativeResponseListener);
                }
                window.mauiWebber.__navigate = runNavigation;
                installJsLogListener();
                return;
              }
              const callbacks = {};
              function receiveResponse(message) {
                var data = message && message.data;
                if (typeof data === 'string') {
                  try { data = JSON.parse(data); } catch (_) { return; }
                }

                if (!data || data.__mauiWebberResponse !== true) return;
                window.__lastNativeResponse = data;
                window.mauiWebber.__resolve(data.id, data.response);
              }

              if (window.chrome && window.chrome.webview && typeof window.chrome.webview.addEventListener === 'function') {
                window.chrome.webview.addEventListener('message', receiveResponse);
              }

              function sendMessage(request) {
                if (window.mauiWebberNative && typeof window.mauiWebberNative.postMessage === 'function') {
                  window.mauiWebberNative.postMessage(decodeURIComponent(request));
                  return;
                }

                if (window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === 'function') {
                  window.chrome.webview.postMessage(decodeURIComponent(request));
                  return;
                }

                var frame = document.createElement('iframe');
                frame.style.display = 'none';
                frame.src = 'https://mauiwebber.local/rpc/' + request;
                document.documentElement.appendChild(frame);
                setTimeout(function() {
                  if (frame.parentNode) frame.parentNode.removeChild(frame);
                }, 1000);
              }

              window.__prayBridgeTrace = appendJSlog;
              function traceBridgeResolve(id, found, pendingBefore, pendingAfter) {
                if (!appendJSlog || (typeof id === 'string' && id.indexOf('trace-') === 0)) return;
                var payload = {
                  id: 'trace-' + Date.now().toString(36) + Math.random().toString(36).slice(2),
                  method: 'mauiWebber.trace',
                  payload: {
                    name: 'bridge.resolve',
                    id: id,
                    found: found,
                    pendingBefore: pendingBefore,
                    pendingAfter: pendingAfter,
                    at: performance.now()
                  }
                };
                sendMessage(encodeURIComponent(JSON.stringify(payload)));
              }

              window.mauiWebber = {
                call: function(method, payload) {
                  const id = Date.now().toString(36) + Math.random().toString(36).slice(2);
                  const request = encodeURIComponent(JSON.stringify({ id, method, payload: payload || {} }));
                  if (method === 'mauiWebber.trace') {
                    sendMessage(request);
                    return Promise.resolve({ ok: true, data: { accepted: true } });
                  }
                  return new Promise(function(resolve) {
                    callbacks[id] = resolve;
                    sendMessage(request);
                  });
                },
                __resolve: function(id, response) {
                  const pendingBefore = Object.keys(callbacks).length;
                  const callback = callbacks[id];
                  if (!callback) {
                    traceBridgeResolve(id, false, pendingBefore, Object.keys(callbacks).length);
                    return;
                  }
                  delete callbacks[id];
                  traceBridgeResolve(id, true, pendingBefore, Object.keys(callbacks).length);
                  callback(response);
                },
                __drain: function() {
                  return '[]';
                },
                __debugPending: function() {
                  return Object.keys(callbacks);
                },
                __navigate: runNavigation,
                navigation: null
              };
              installJsLogListener();
              window.dispatchEvent(new CustomEvent('mauiwebber:ready'));
              setTimeout(function(){
                window.mauiWebber.call('mauiWebber.trace', { name: 'bridgeReady', performanceNow: performance.now() });
              }, 0);
            })();
            """;
        return EvaluateJavaScriptAsync(script);
    }

    private async Task<bool> DispatchNavigationCommandAsync(string direction) {
        if (!_loaded) {
            return false;
        }

        try {
            var command = JsonSerializer.Serialize(direction);
            var script = $$"""
                (function(){
                  var direction = {{command}};
                  if (!window.mauiWebber || typeof window.mauiWebber.__navigate !== 'function') {
                    return 'false';
                  }

                  return window.mauiWebber.__navigate(direction) === true ? 'true' : 'false';
                })();
                """;

            var result = await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync(script)).ConfigureAwait(false);
            var handled = IsJavaScriptTrue(result);
            _logger.Log("NavigationCommand", $"direction={direction};handled={handled};result={result}");
            return handled;
        } catch (Exception ex) {
            _logger.LogException(ex, $"MauiWebber.Navigation.{direction}");
            return false;
        }
    }

    private static bool IsJavaScriptTrue(string? value) {
        if (string.IsNullOrWhiteSpace(value)) {
            return false;
        }

        var normalized = value.Trim().Trim('"');
        return string.Equals(normalized, "true", StringComparison.OrdinalIgnoreCase);
    }

    private async Task ResolveAsync(string id, MauiWebberRpcResponse response) {
        var started = _stopwatch.ElapsedMilliseconds;
        if (Tracing) _logger.Log("Resolve.Start", $"id={id};ok={response.Ok};ms={started}");
        // No global lock: each response is matched by id, and posting already runs on the UI thread in order.
        // The former single-slot gate made every response wait for the previous one's full round trip.
        try {
#if WINDOWS
            var envelope = new {
                __mauiWebberResponse = true,
                id,
                response
            };
            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            var posted = await MainThread.InvokeOnMainThreadAsync(() => {
                if (_windowsCoreWebView2 != null) {
                    _windowsCoreWebView2.PostWebMessageAsJson(json);
                    return true;
                }

                return false;
            }).ConfigureAwait(false);
            if (!posted) {
                var script = $"window.mauiWebber&&window.mauiWebber.__resolve({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(response, JsonOptions)});";
                await MainThread.InvokeOnMainThreadAsync(() => {
                    return EvaluateJavaScriptAsync(script);
                }).ConfigureAwait(false);
            }
#else
#if ANDROID
            if (_androidPortReady && _androidPort is { } port) {
                var json = JsonSerializer.Serialize(new { __mauiWebberResponse = true, id, response }, JsonOptions);
                var sent = await MainThread.InvokeOnMainThreadAsync(() => {
                    try {
                        port.PostMessage(new Android.Webkit.WebMessage(json));
                        return true;
                    } catch (Exception ex) {
                        _androidPortReady = false; // fall back to script delivery for this and later replies
                        _logger.LogException(ex, "MauiWebber.AndroidBridge.PortPost");
                        return false;
                    }
                }).ConfigureAwait(false);
                if (sent) {
                    if (Tracing) _logger.Log("Resolve.End", $"id={id};via=port;elapsed={_stopwatch.ElapsedMilliseconds - started}");
                    return;
                }
            }
#endif
            var script = $"window.mauiWebber&&window.mauiWebber.__resolve({JsonSerializer.Serialize(id)}, {JsonSerializer.Serialize(response, JsonOptions)});";
            await MainThread.InvokeOnMainThreadAsync(() => EvaluateJavaScriptAsync(script)).ConfigureAwait(false);
#endif
            if (Tracing) _logger.Log("Resolve.End", $"id={id};elapsed={_stopwatch.ElapsedMilliseconds - started}");
        } catch (Exception ex) {
            _logger.LogException(ex, "MauiWebber.Resolve");
            throw;
        }
    }
}
