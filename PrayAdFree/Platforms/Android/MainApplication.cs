using Android.App;
using Android.Runtime;
using Pray_Ad_Free.Services;

namespace Pray_Ad_Free {
    [Application]
    public class MainApplication : MauiApplication {
        public MainApplication( IntPtr handle , JniHandleOwnership ownership )
            : base( handle , ownership ) {
        }

        public override void OnCreate() {
            StartupTiming.Mark("Process ready");
            WarmUpWebView();
            base.OnCreate();
        }

        protected override MauiApp CreateMauiApp() => MauiProgram.CreateMauiApp();

        // Loading Chromium (the WebView library) took ~300 ms on the UI thread when the page was first built. Asking
        // for the default user agent loads it on a background thread while MAUI starts, so the page finds it ready.
        private void WarmUpWebView() {
            var context = ApplicationContext;
            if (context == null) return;
            _ = Task.Run(() => {
                try {
                    _ = Android.Webkit.WebSettings.GetDefaultUserAgent(context);
                    StartupTiming.Mark("WebView library loaded");
                } catch (Exception exception) {
                    Android.Util.Log.Warn("PrayStartup", $"WebView warm-up failed: {exception.Message}");
                }
            });
        }
    }
}
