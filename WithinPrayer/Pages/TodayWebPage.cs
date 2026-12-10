using MauiWebber;
using WithinPrayer.Services;

namespace WithinPrayer.Pages;

public sealed class TodayWebPage : MauiWebberPage {
    public TodayWebPage(MauiWebberUpdater updater, WebAppRpcHandler handler, IMauiWebberLogger logger)
        : base(updater, handler, logger) {
        StartupTiming.Mark("Web page created");
        Title = LocalizationManager.Translate("AppTitle");
        // The page style (ContentPage: SkyTop/DarkSkyTop, the old native theme) is a different color from the app
        // background, and showed as a "wink" between the start screen and the web page. Transparent keeps the window's
        // start color (the app background, light or dark) on screen until the web page draws the same color.
        BackgroundColor = Colors.Transparent;
        _ = handler.PreloadAsync();
    }
}
