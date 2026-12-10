using System.Globalization;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Services;

public static class LocalizationManager {
    public static string CurrentLanguage { get; private set; } = "en";
    public static event EventHandler? LanguageChanged;

    public static void EnsureInitialized(string? language) => SetLanguage(language);

    public static Task InitializeAsync(string? language) {
        SetLanguage(language);
        return Task.CompletedTask;
    }

    public static void SetLanguage(string? language) {
        var requested = ResolveLanguage(language);
        if (string.Equals(CurrentLanguage, requested, StringComparison.Ordinal)) {
            ApplyCulture(requested);
            return;
        }

        CurrentLanguage = requested;
        ApplyCulture(requested);
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The interface sent new labels for the current language: native surfaces redraw their texts.</summary>
    public static void NotifyLabelsChanged() => LanguageChanged?.Invoke(null, EventArgs.Empty);

    public static string Translate(string key) => WebCatalog.Translate(CurrentLanguage, key);

    public static string TranslatePrayer(PrayerId prayer) => Translate($"prayer_{prayer}");

    private static string ResolveLanguage(string? language) {
        if (string.IsNullOrWhiteSpace(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase)) {
            var device = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return WebCatalog.IsSupportedLanguage(device) ? device : "en";
        }

        return WebCatalog.NormalizeLanguage(language.Trim().ToLowerInvariant());
    }

    private static void ApplyCulture(string language) {
        CultureInfo culture;
        try { culture = CultureInfo.GetCultureInfo(language); } catch (CultureNotFoundException) { return; }
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }
}
