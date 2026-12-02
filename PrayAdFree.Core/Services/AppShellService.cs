using System.Globalization;
using System.Text.Json;
using PrayAdFree.Core.Models;

namespace PrayAdFree.Core.Services;

/// <summary>
/// App shell, language, theme and onboarding for every platform, over the shared <see cref="AppSettings"/>.
/// Platform side effects (native window theme, MAUI localization manager) are applied by the host after the
/// call; every rule and every response shape lives here.
/// </summary>
public sealed class AppShellService {
    public const int DefaultTextSize = 100;

    // Native's persisted accent indices (kept so existing native installs keep their colour).
    private static readonly IReadOnlyDictionary<string, int> AccentIndices = new Dictionary<string, int>(StringComparer.Ordinal) {
        ["amber"] = 0,
        ["blue"] = 4,
        ["green"] = 5,
        ["teal"] = 6,
        ["rose"] = 12
    };

    private readonly ISettingsRepository _settings;
    private readonly Func<string?> _deviceLanguage;

    /// <param name="deviceLanguage">The device/browser UI language, used when the user has not chosen one ("auto").</param>
    public AppShellService(ISettingsRepository settings, Func<string?> deviceLanguage) {
        _settings = settings;
        _deviceLanguage = deviceLanguage;
    }

    public string Language() => ResolveLanguage(_settings.Load().Language);

    public string ResolveLanguage(string? language) => ResolveLanguage(language, _deviceLanguage());

    /// <summary>The effective UI language on every surface (app, previews, home-screen and Windows widgets).</summary>
    public static string ResolveLanguage(string? language, string? deviceLanguage) {
        if (!string.IsNullOrWhiteSpace(language) && !string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase)) {
            return WebCatalog.NormalizeLanguage(language);
        }
        var device = (deviceLanguage ?? "").Trim();
        var code = device.Length >= 2 ? device[..2].ToLowerInvariant() : "";
        return WebCatalog.IsSupportedLanguage(code) ? code : "en";
    }

    public static string AccentName(int index) =>
        AccentIndices.FirstOrDefault(pair => pair.Value == index).Key ?? "teal";

    public static int AccentIndex(string? name) =>
        name is not null && AccentIndices.TryGetValue(name, out var index)
            ? index
            : throw new ArgumentException($"Unsupported accent: '{name ?? "<missing>"}'.", nameof(name));

    public static string ThemeName(ThemeMode mode) => mode switch {
        ThemeMode.Dark => "dark",
        ThemeMode.Light => "light",
        _ => "system"
    };

    public static ThemeMode ParseTheme(string? value) => WebCatalog.NormalizeTheme(value) switch {
        "dark" => ThemeMode.Dark,
        "light" => ThemeMode.Light,
        _ => ThemeMode.Auto
    };

    /// <summary>Stored 0 means "never set" (older native installs).</summary>
    public static int TextSize(AppSettings settings) =>
        settings.TextScale == 0 ? DefaultTextSize : Math.Clamp(settings.TextScale, 75, 150);

    public object LanguageObject(string? language) {
        var code = ResolveLanguage(language);
        return new {
            code,
            direction = WebCatalog.IsRtl(code) ? "rtl" : "ltr",
            labels = WebCatalog.Labels(code),
            updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
        };
    }

    public object Shell() {
        var settings = _settings.Load();
        var language = ResolveLanguage(settings.Language);
        return new {
            route = "/",
            language,
            isRtl = WebCatalog.IsRtl(language),
            languageObject = LanguageObject(language),
            languages = WebCatalog.Languages.Select(item => new { code = item.Code, name = item.Name, direction = item.Direction }).ToArray(),
            themeMode = ThemeName(settings.ThemeMode),
            accentColor = AccentName(settings.AccentIndex),
            textSize = TextSize(settings),
            tabs = WebCatalog.LocalizedShellTabs(language),
            labels = WebCatalog.Labels(language),
            onboardingCompleted = settings.OnboardingCompleted
        };
    }

    public object ThemeSection() {
        var settings = _settings.Load();
        var language = ResolveLanguage(settings.Language);
        return new {
            language,
            themeMode = ThemeName(settings.ThemeMode),
            accentColor = AccentName(settings.AccentIndex),
            textSize = TextSize(settings),
            diagnostics = new {
                bridgeReady = true,
                lastSync = DateTime.Now.ToString("t", CultureInfo.GetCultureInfo(language))
            },
            languages = WebCatalog.Languages.Select(item => new { code = item.Code, name = item.Name }).ToArray(),
            accentColors = WebCatalog.AccentColors
        };
    }

    /// <summary>Onboarding for every platform; only the permission list is supplied by the host.</summary>
    public object Onboarding(object permissions, object location) {
        var settings = _settings.Load();
        var language = ResolveLanguage(settings.Language);
        string T(string key) => WebCatalog.Translate(language, key);
        return new {
            language,
            isRtl = WebCatalog.IsRtl(language),
            languages = WebCatalog.Languages.Select(item => new { code = item.Code, name = item.Name }).ToArray(),
            steps = new[] { T("language"), T("PermissionsTitle"), T("Location") },
            step = "location",
            title = T("OnboardingLocationTitle"),
            subtitle = T("OnboardingManualLocationHint"),
            labels = WebCatalog.Labels(language),
            permissions,
            location,
            completed = settings.OnboardingCompleted
        };
    }

    public object SetLanguage(string? language) {
        var code = WebCatalog.NormalizeLanguage(language);
        Save(settings => settings with { Language = code, LanguageSelected = true });
        return new { ok = true, languageObject = LanguageObject(code) };
    }

    public object SetTheme(string? theme) {
        var mode = ParseTheme(theme);
        Save(settings => settings with { ThemeMode = mode });
        return new { ok = true };
    }

    public object CompleteOnboarding() {
        Save(settings => settings with { OnboardingCompleted = true });
        return new { ok = true };
    }

    /// <summary>`settings.update` for section "theme": one validated field at a time.</summary>
    public object UpdateThemeField(string field, JsonElement value) {
        switch (field) {
            case "language": {
                var code = WebCatalog.NormalizeLanguage(RequiredString(value));
                Save(settings => settings with { Language = code, LanguageSelected = true });
                return new { ok = true, section = "theme", field, value = code, languageObject = LanguageObject(code) };
            }
            case "themeMode": {
                var name = WebCatalog.NormalizeTheme(RequiredString(value));
                Save(settings => settings with { ThemeMode = ParseTheme(name) });
                return new { ok = true, section = "theme", field, value = name };
            }
            case "accentColor": {
                var name = WebCatalog.NormalizeAccent(RequiredString(value));
                Save(settings => settings with { AccentIndex = AccentIndex(name) });
                return new { ok = true, section = "theme", field, value = name };
            }
            case "textSize": {
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var size)) {
                    throw new ArgumentException("Theme textSize requires an integer value.", "value");
                }
                var clamped = WebCatalog.ClampTextSize(size);
                Save(settings => settings with { TextScale = clamped });
                return new { ok = true, section = "theme", field, value = clamped };
            }
            default:
                throw new ArgumentException($"Unknown theme field '{field}'.", nameof(field));
        }
    }

    private void Save(Func<AppSettings, AppSettings> change) => _settings.Save(change(_settings.Load()));

    private static string RequiredString(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new ArgumentException("A string value is required.", "value");
}
