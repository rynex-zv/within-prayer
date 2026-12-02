namespace MauiWebber;

/// <summary>Browser arguments for the Windows WebView2 host.</summary>
public static class MauiWebberWebView2 {
    /// <summary>
    /// Accessibility tree is always forced (UI automation relies on it). In Debug builds only, setting
    /// PRAY_WEBVIEW2_DEBUG_PORT exposes the Chrome DevTools Protocol on that localhost port so end-to-end tests
    /// can drive the real Windows app. Release builds never open a debugging port.
    /// </summary>
    public static string BrowserArguments() {
        const string arguments = "--force-renderer-accessibility";
#if DEBUG
        var port = Environment.GetEnvironmentVariable("PRAY_WEBVIEW2_DEBUG_PORT");
        if (int.TryParse(port, out var number) && number is > 1024 and < 65536) {
            return $"{arguments} --remote-debugging-port={number}";
        }
#endif
        return arguments;
    }
}
