using System.Runtime.CompilerServices;
using System.Text.Json;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Localization;

// The program has no language files of its own: the web interface sends them (app.setLabels). Tests do the same
// with the interface's own files, in memory only, so they never touch the installed app's saved labels.
internal static class InterfaceLabelsForTests {
    public static readonly (string Code, string Name, string Direction)[] Languages = [
        ("en", "English", "ltr"), ("ar", "العربية", "rtl"), ("fr", "Français", "ltr"), ("tr", "Türkçe", "ltr"), ("es", "Español", "ltr"), ("id", "Bahasa Indonesia", "ltr")
    ];

    public static string Directory => Path.Combine(RepoRoot(), "Pray.web", "src", "i18n");

    public static Dictionary<string, string> Load(string language) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Directory, $"{language}.json")))!;

    [ModuleInitializer]
    internal static void SendInterfaceLabels() {
        InterfaceLabelStore.UseFile(null);
        var options = Languages.Select(item => new WebLanguageOption(item.Code, item.Name, item.Direction)).ToArray();
        InterfaceLabelStore.Apply("tests", options, Languages.ToDictionary(item => item.Code, item => (IReadOnlyDictionary<string, string>)Load(item.Code)));
    }

    private static string RepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
