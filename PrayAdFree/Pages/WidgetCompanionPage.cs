using MauiWebber;
using Pray_Ad_Free.Services;

namespace Pray_Ad_Free.Pages;

#if WINDOWS && PRAY_WIDGETS
public sealed class WidgetCompanionPage : MauiWebberPage {
    public WidgetCompanionPage(MauiWebberUpdater updater, WebAppRpcHandler handler, IMauiWebberLogger logger)
        : base(updater, handler, logger, "/widget-companion") {
        Title = "Prayer Companion Widget";
        _ = handler.PreloadAsync();
    }
}
#endif
