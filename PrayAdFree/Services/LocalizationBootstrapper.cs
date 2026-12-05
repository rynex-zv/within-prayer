using PrayAdFree.Core.Services;

namespace Pray_Ad_Free.Services;

public static class LocalizationBootstrapper {
    public static void EnsureInitialized(string? preferredLanguage = null) {
        LocalizationManager.EnsureInitialized(ResolvePreferredLanguage(preferredLanguage));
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
