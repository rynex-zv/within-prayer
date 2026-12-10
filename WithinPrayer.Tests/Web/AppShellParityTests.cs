using System.Text.Json;
using System.Text.Json.Nodes;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

/// <summary>App shell, language, theme and onboarding are one Core domain on every platform.</summary>
public sealed class AppShellParityTests {
    private static JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);

    // Timestamps and the "last sync" clock differ between runs, not between platforms.
    private static string Canonical(object? value) {
        var node = JsonSerializer.SerializeToNode(value);
        Strip(node);
        return node?.ToJsonString() ?? "null";

        static void Strip(JsonNode? current) {
            if (current is JsonObject obj) {
                obj.Remove("updatedAt");
                obj.Remove("lastSync");
                foreach (var child in obj.Select(pair => pair.Value).ToList()) Strip(child);
            } else if (current is JsonArray array) {
                foreach (var child in array) Strip(child);
            }
        }
    }

    private static readonly (string Method, object Payload)[] Script = [
        ("app.getShellSnapshot", new { }),
        ("app.getLanguageObject", new { language = "ar" }),
        ("settings.update", new { section = "theme", field = "language", value = "ar" }),
        ("settings.update", new { section = "theme", field = "themeMode", value = "dark" }),
        ("settings.update", new { section = "theme", field = "accentColor", value = "rose" }),
        ("settings.update", new { section = "theme", field = "textSize", value = 120 }),
        ("settings.getSnapshot", new { section = "theme" }),
        ("app.setTheme", new { theme = "light" }),
        ("onboarding.complete", new { }),
        ("app.getShellSnapshot", new { }),
    ];

    [Fact]
    public void Browser_and_native_paths_produce_identical_results_for_the_same_script() {
        string? state = null;
        var browser = new List<string>();
        foreach (var (method, payload) in Script) {
            var body = JsonSerializer.SerializeToNode(payload)!.AsObject();
            body["_platform"] = new JsonObject { ["timeZoneId"] = "Europe/Amsterdam", ["language"] = "en-US" };
            var result = WebCoreExecutionEngine.Execute(state, method, JsonSerializer.SerializeToElement(body));
            state = result.State;
            browser.Add(Canonical(result.Data));
        }

        // Native routing (NativeAppBackend): the same service over the native settings repository.
        var shell = new AppShellService(new SettingsService(new InMemorySettingsStore()), () => "en");
        var native = Script.Select(step => Canonical(Native(shell, step.Method, Json(step.Payload)))).ToList();

        Assert.Equal(browser, native);
    }

    private static object Native(AppShellService shell, string method, JsonElement payload) => method switch {
        "app.getShellSnapshot" => shell.Shell(),
        "app.getLanguageObject" => shell.LanguageObject(CorePayload.String(payload, "language")),
        "app.setTheme" => shell.SetTheme(CorePayload.String(payload, "theme")),
        "onboarding.complete" => shell.CompleteOnboarding(),
        "settings.getSnapshot" => shell.ThemeSection(),
        "settings.update" => shell.UpdateThemeField(CorePayload.String(payload, "field")!, payload.GetProperty("value")),
        _ => throw new ArgumentException(method)
    };

    [Fact]
    public void New_installs_look_the_same_everywhere() {
        var shell = JsonSerializer.SerializeToElement(new AppShellService(new SettingsService(new InMemorySettingsStore()), () => "en").Shell());
        Assert.Equal("teal", shell.GetProperty("accentColor").GetString());
        Assert.Equal(100, shell.GetProperty("textSize").GetInt32());
        Assert.Equal("system", shell.GetProperty("themeMode").GetString());
    }

    [Fact]
    public void Existing_native_installs_keep_their_accent() {
        var settings = new SettingsService(new InMemorySettingsStore());
        settings.Save(new AppSettings { AccentIndex = 0 });
        Assert.Equal("amber", JsonSerializer.SerializeToElement(new AppShellService(settings, () => "en").Shell()).GetProperty("accentColor").GetString());
    }

    [Theory]
    [InlineData("ar-SA", "ar")]
    [InlineData("ar", "ar")]
    [InlineData("en-GB", "en")]
    [InlineData("fr-FR", "fr")]
    [InlineData("nl-NL", "en")]
    [InlineData(null, "en")]
    public void Auto_language_follows_the_device_with_one_rule(string? device, string expected) {
        Assert.Equal(expected, new AppShellService(new SettingsService(new InMemorySettingsStore()), () => device).Language());
    }

    [Fact]
    public void Legacy_browser_theme_is_migrated() {
        var legacy = WebState.Default();
        legacy.Language = "ar";
        legacy.ThemeMode = "dark";
        legacy.AccentColor = "rose";
        legacy.TextSize = 120;
        legacy.OnboardingCompleted = true;
        var settings = WebStateMigration.ToAppSettings(legacy);
        Assert.Equal("ar", settings.Language);
        Assert.Equal(ThemeMode.Dark, settings.ThemeMode);
        Assert.Equal("rose", AppShellService.AccentName(settings.AccentIndex));
        Assert.Equal(120, settings.TextScale);
        Assert.True(settings.OnboardingCompleted);
    }

    [Fact]
    public void Browsers_that_ran_the_tasbih_version_migrate_theme_once_and_keep_their_tasbih_count() {
        // Envelope as written by the previous release: Settings present (Tasbih migrated), no MigrationLevel.
        var legacy = WebState.Default();
        legacy.AccentColor = "blue";
        legacy.OnboardingCompleted = true;
        var previous = new WebExecutionState(legacy, new AppRevision(0, new Dictionary<string, long>(), 0),
            new AppSettings { Tasbih = TasbihDefaults.BuildDefaults() with { Count = 7 } });
        var json = JsonSerializer.Serialize(previous).Replace(",\"MigrationLevel\":0", "");

        var result = WebCoreExecutionEngine.Execute(json, "app.getShellSnapshot", Json(new { }));
        var shell = JsonSerializer.SerializeToElement(result.Data);
        Assert.Equal("blue", shell.GetProperty("accentColor").GetString());
        Assert.True(shell.GetProperty("onboardingCompleted").GetBoolean());

        var tasbih = JsonSerializer.SerializeToElement(WebCoreExecutionEngine.Execute(result.State, "tasbih.getSnapshot", Json(new { })).Data);
        Assert.Equal(7, tasbih.GetProperty("count").GetInt32());

        // Running again does not re-apply the migration over newer choices.
        var changed = WebCoreExecutionEngine.Execute(result.State, "settings.update", Json(new { section = "theme", field = "accentColor", value = "green" }));
        var again = JsonSerializer.SerializeToElement(WebCoreExecutionEngine.Execute(changed.State, "app.getShellSnapshot", Json(new { })).Data);
        Assert.Equal("green", again.GetProperty("accentColor").GetString());
    }

    [Fact]
    public void Both_backends_route_shell_and_theme_to_the_core_service() {
        var root = FindRepoRoot();
        var web = File.ReadAllText(Path.Combine(root, "WithinPrayer.Core", "Services", "WebCoreRpcDispatcher.cs"));
        var native = File.ReadAllText(Path.Combine(root, "WithinPrayer", "Services", "WebAppRpcHandler.cs"));
        foreach (var source in new[] { web, native }) {
            Assert.Contains("_shell.Shell()", source, StringComparison.Ordinal);
            Assert.Contains("_shell.UpdateThemeField(", source, StringComparison.Ordinal);
            Assert.Contains("_shell.CompleteOnboarding()", source, StringComparison.Ordinal);
        }
        Assert.DoesNotContain("_state.AccentColor", web, StringComparison.Ordinal);
        Assert.DoesNotContain("AccentToIndex", native, StringComparison.Ordinal);
    }

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
