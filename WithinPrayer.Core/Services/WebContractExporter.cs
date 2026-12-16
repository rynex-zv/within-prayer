using WithinPrayer.Core.Models;
using WithinPrayer.Core.Contracts;

namespace WithinPrayer.Core.Services;

public static class WebContractExporter {
    public const int SchemaVersion = 7;

    public static object Export() {
        return new {
            schemaVersion = SchemaVersion,
            contractVersion = AppProtocol.ContractVersion,
            persistenceSchemaVersion = AppProtocol.PersistenceSchemaVersion,
            generatedFrom = "WithinPrayer.Core",
            rpcMethods = RpcMethods,
            rpcContracts = RpcContracts.Select(item => new {
                item.Name,
                kind = char.ToLowerInvariant(item.Kind.ToString()[0]) + item.Kind.ToString()[1..],
                item.Domain
            })
        };
    }

    public static IReadOnlyList<string> RpcMethods { get; } = new[] {
        "app.getShellSnapshot",
        "app.bootstrap",
        "app.getLocalization",
        "app.getLanguageObject",
        "app.setLanguage",
        "app.setLabels",
        "app.setTheme",
        "app.close",
        "today.getSnapshot",
        "today.refresh",
        "calendar.getSnapshot",
        "calendar.setMonth",
        "calendar.today",
        "calendar.nextMonth",
        "calendar.previousMonth",
        "qibla.getSnapshot",
        "qibla.startSensor",
        "qibla.stopSensor",
        "qibla.updateHeading",
        "qibla.setHeadingMode",
        "qibla.adjustManualHeading",
        "qibla.commitManualHeading",
        "qibla.setDisplayMode",
        "qibla.setVisualFilter",
        "qibla.setSkyGuides",
        "tasbih.getSnapshot",
        "tasbih.increment",
        "tasbih.reset",
        "tasbih.selectPreset",
        "tasbih.addPreset",
        "tasbih.updatePreset",
        "tasbih.removePreset",
        "tasbih.addItem",
        "tasbih.updateItem",
        "tasbih.moveItem",
        "tasbih.removeItem",
        "qada.getSnapshot",
        "qada.getHistory",
        "qada.preview",
        "qada.addSegment",
        "qada.updateSegment",
        "qada.removeSegment",
        "qada.addManual",
        "qada.importBalance",
        "qada.setMargin",
        "qada.setOwed",
        "qada.pray",
        "qada.prayFullDay",
        "qada.undo",
        "qada.revert",
        "qada.setPreferences",
        "qada.setPlan",
        "qada.export",
        "qada.previewBackup",
        "qada.importBackup",
        "qada.setReminders",
        "home.getSnapshot",
        "home.export",
        "home.import",
        "home.setMode",
        "home.addWidget",
        "home.moveWidget",
        "home.swapWidgets",
        "home.resizeWidget",
        "home.removeWidget",
        "home.copyLayout",
        "home.reset",
        "alarm.getSnapshot",
        "alerts.getUpcoming",
        "alarm.snooze",
        "alarm.stop",
        "alarm.test",
        "notification.test",
        "notification.testQada",
        "permissions.request",
        "permissions.requestAll",
        "location.refresh",
        "location.reverseGeocode",
        "geo.initialize",
        "geo.getSnapshot",
        "geo.loadCountry",
        "geo.search",
        "geo.cancelSearch",
        "geo.transport",
        "adhan.sound.addCustom",
        "adhan.sound.preview",
        "adhan.sound.stopPreview",
        "adhan.sound.removeCustom",
        "adhan.sound.download",
        "adhan.sound.removeDownload",
        "external.openEmail",
        "external.call",
        "external.openUrl",
        "external.reportIssue",
        "appUpdate.getStoreStatus",
        "appUpdate.openStore",
        "wallpaper.getState",
        "wallpaper.apply",
        "wallpaper.pickImage",
        "wallpaper.clearImage",
        "wallpaper.setOptions",
        "wallpaper.getPreview",
        "settings.getSnapshot",
        "settings.update",
        "widgets.getCatalog",
        "widgets.getProfiles",
        "widgets.createProfile",
        "widgets.updateProfile",
        "widgets.duplicateProfile",
        "widgets.deleteProfile",
        "widgets.getPreview",
        "widgets.getInstalledInstances",
        "widgets.assignProfile",
        "widgets.pin",
        "widgets.companion.getState",
        "widgets.companion.updateSettings",
        "widgets.companion.open",
        "widgets.companion.close",
        "widgets.companion.beginDrag",
        "onboarding.getSnapshot",
        "onboarding.complete",
        "automation.writeReports",
        "diagnostics.takeNativeCrashes",
        "mauiWebber.getRemoteUrl",
        "mauiWebber.trace",
        "mauiWebber.setRemoteUrl",
        "mauiWebber.setKeepAfterAppUpdate",
        "mauiWebber.clearSiteData",
        "mauiWebber.pullRemote",
        "mauiWebber.useEmbedded"
    };

    public static IReadOnlyList<RpcContract> RpcContracts { get; } = RpcMethods
        .Select(name => new RpcContract(name, Classify(name), name.Split('.')[0]))
        .ToArray();

    public static RpcOperationKind Classify(string name) => name switch {
        "app.bootstrap" or "app.getShellSnapshot" or "app.getLocalization" or "app.getLanguageObject" or
        "today.getSnapshot" or "calendar.getSnapshot" or "qibla.getSnapshot" or
        // Sensor lifecycle changes no saved state. As commands they emitted "qibla changed" events that invalidated
        // the Qibla projection, which stopped and restarted the sensor in an endless loop on native hosts.
        "qibla.startSensor" or "qibla.stopSensor" or
        "tasbih.getSnapshot" or "qada.getSnapshot" or "qada.getHistory" or "qada.preview" or "qada.export" or "qada.previewBackup" or "home.getSnapshot" or "home.export" or "alarm.getSnapshot" or "alerts.getUpcoming" or "settings.getSnapshot" or
        "widgets.getCatalog" or "widgets.getProfiles" or "widgets.getPreview" or "widgets.getInstalledInstances" or "widgets.companion.getState" or
        "onboarding.getSnapshot" or "mauiWebber.getRemoteUrl" or "appUpdate.getStoreStatus" or
        "geo.initialize" or "geo.getSnapshot" or "geo.loadCountry" or "geo.search" or "geo.cancelSearch" or "geo.transport" or
        "wallpaper.getState" or "wallpaper.getPreview" => RpcOperationKind.Query,
        // Opening the wallpaper screen and the picture picker leave the app, like the file pickers above.
        "wallpaper.apply" or "wallpaper.pickImage" => RpcOperationKind.PlatformOperation,
        "app.close" or "alarm.test" or "notification.test" or "notification.testQada" or
        "permissions.request" or "permissions.requestAll" or
        "location.refresh" or "location.reverseGeocode" or
        "adhan.sound.addCustom" or "adhan.sound.preview" or "adhan.sound.stopPreview" or "adhan.sound.removeCustom" or
        "adhan.sound.download" or "adhan.sound.removeDownload" or
        "external.openEmail" or "external.call" or "external.openUrl" or "external.reportIssue" or
        "automation.writeReports" or "diagnostics.takeNativeCrashes" or "mauiWebber.trace" or "mauiWebber.pullRemote" or "mauiWebber.useEmbedded" or "mauiWebber.clearSiteData" => RpcOperationKind.PlatformOperation,
        _ => RpcOperationKind.Command
    };
}
