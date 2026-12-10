using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Localization;

// The alarm screen's built-in texts are adhkar and duas. The interface's language files are the only list:
// every "AlarmReminder_<Id>" key is one entry, and every language must have the same entries.
public sealed class AlarmAdhkarCatalogTests {
    private static IReadOnlyList<string> Ids(string language) =>
        InterfaceLabelsForTests.Load(language).Keys
            .Where(key => key.StartsWith(WebCatalog.AlarmReminderPrefix, StringComparison.Ordinal))
            .Select(key => key[WebCatalog.AlarmReminderPrefix.Length..])
            .ToArray();

    [Fact]
    public void EveryLanguage_HasTheSameTwentyAdhkar() {
        var english = Ids("en");
        Assert.Equal(20, english.Count);
        Assert.Equal(20, english.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var (language, _, _) in InterfaceLabelsForTests.Languages) {
            var labels = InterfaceLabelsForTests.Load(language);
            Assert.Equal(english, Ids(language));
            Assert.All(english, id => Assert.False(string.IsNullOrWhiteSpace(labels[WebCatalog.AlarmReminderPrefix + id]), $"{language}: {id} is empty"));
        }
    }

    [Fact]
    public void Program_ReadsTheAdhkarListFromTheInterfaceLabels() {
        Assert.Equal(Ids("ar"), WebCatalog.BuiltInAlarmReminderIds("ar"));
        Assert.Equal("اللهم أعنّي على ذكرك وشكرك وحسن عبادتك.", WebCatalog.AlarmReminderText("ar", "HelpDhikr"));
    }

    // The user wants plain Arabic text: no tanween marks and no source references such as "(البخاري)".
    [Fact]
    public void ArabicAdhkar_AreArabicText_WithoutTanweenOrSources() {
        var labels = InterfaceLabelsForTests.Load("ar");
        foreach (var id in Ids("ar")) {
            var text = labels[WebCatalog.AlarmReminderPrefix + id];
            Assert.Contains(text, ch => ch >= '؀' && ch <= 'ۿ');
            Assert.DoesNotContain("Ø", text, StringComparison.Ordinal);
            Assert.DoesNotContain(text, ch => ch is >= 'ً' and <= 'ٍ');
            Assert.DoesNotMatch(@"\)[.،]?\s*$", text);
        }
    }

    [Fact]
    public void SameVersion_IsNotStoredAgain() {
        var options = InterfaceLabelsForTests.Languages.Select(item => new WithinPrayer.Core.Models.WebLanguageOption(item.Code, item.Name, item.Direction)).ToArray();
        Assert.False(InterfaceLabelStore.Apply(InterfaceLabelStore.Version, options, new Dictionary<string, IReadOnlyDictionary<string, string>> { ["en"] = new Dictionary<string, string>() }));
        Assert.Equal("Prayer alarm", WebCatalog.Translate("en", "AlarmScreenTitle"));
    }

    // The program's own basics are only used for a key the interface's languages lack.
    [Fact]
    public void BuiltInBasics_FillOnlyMissingKeys() {
        Assert.Equal("في رحب الصلاة", InterfaceLabelStore.BuiltInText("ar", "appShortTitle"));
        Assert.Equal("Fajr", InterfaceLabelStore.BuiltInText("tr", "prayer_Fajr"));
        Assert.Null(InterfaceLabelStore.BuiltInText("en", "NoSuchKey_ForTest"));
        Assert.Equal(InterfaceLabelsForTests.Load("tr")["prayer_Fajr"], WebCatalog.Translate("tr", "prayer_Fajr"));
    }

    [Fact]
    public void MissingKey_ShowsTheKey_AndNeverThrows() {
        Assert.Equal("NoSuchKey_ForTest", WebCatalog.Translate("ar", "NoSuchKey_ForTest"));
    }
}
