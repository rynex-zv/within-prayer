using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public static class LocalizationBootstrapper {
    public static void EnsureInitialized(string? preferredLanguage = null) {
        var language = ResolvePreferredLanguage(preferredLanguage);
        StartupTiming.Mark("Settings read");
        _ = WithinPrayer.Core.Services.WebCatalog.Languages;
        StartupTiming.Mark("Interface languages read");
        LocalizationManager.EnsureInitialized(language);
    }

    private static string? ResolvePreferredLanguage(string? preferredLanguage) {
        if (!string.IsNullOrWhiteSpace(preferredLanguage)) {
            return preferredLanguage;
        }

        try {
            var settings = new SettingsService(new FileSettingsStore(AutomationRuntime.SettingsPath)).Load();
            return settings.Language;
        } catch {
            return preferredLanguage;
        }
    }
}
