using MauiWebber;
using WithinPrayer.Services;

namespace WithinPrayer.Pages;

#if WINDOWS && PRAY_WIDGETS
public sealed class WidgetCompanionPage : MauiWebberPage {
    public WidgetCompanionPage(MauiWebberUpdater updater, WebAppRpcHandler handler, IMauiWebberLogger logger)
        : base(updater, handler, logger, "/widget-companion") {
        Title = "Within Prayer Widget";
        _ = handler.PreloadAsync();
    }
}
#endif
