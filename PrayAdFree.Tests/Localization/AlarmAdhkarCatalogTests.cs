using System.Text.Json;
using PrayAdFree.Core.Services;

namespace PrayAdFree.Tests.Localization;

// The alarm screen's built-in texts are adhkar and duas, and each one must exist in every language file:
// a missing key would fall back to another language on the alarm screen.
public sealed class AlarmAdhkarCatalogTests {
    private static readonly string[] Languages = ["en", "ar", "fr", "tr", "es"];

    [Fact]
    public void EveryBuiltInAlarmReminder_HasOwnTextInEveryLanguage() {
        Assert.NotEmpty(WebCatalog.BuiltInAlarmReminderIds);
        foreach (var language in Languages) {
            var labels = Load(language);
            foreach (var id in WebCatalog.BuiltInAlarmReminderIds) {
                var key = $"AlarmReminder_{id}";
                Assert.True(labels.TryGetValue(key, out var text) && !string.IsNullOrWhiteSpace(text), $"{language}.json is missing {key}");
            }
        }
    }

    [Fact]
    public void ArabicAlarmReminders_AreArabicText() {
        var labels = Load("ar");
        foreach (var id in WebCatalog.BuiltInAlarmReminderIds) {
            var text = labels[$"AlarmReminder_{id}"];
            Assert.Contains(text, ch => ch >= '؀' && ch <= 'ۿ');
            Assert.DoesNotContain("Ø", text, StringComparison.Ordinal);
        }
    }

    private static Dictionary<string, string> Load(string language) {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var path = Path.Combine(repoRoot, "PrayAdFree", "Resources", "Raw", "i18n", $"{language}.json");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
    }
}
