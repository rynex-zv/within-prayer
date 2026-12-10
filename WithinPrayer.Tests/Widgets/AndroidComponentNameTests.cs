using System.Text.RegularExpressions;

namespace WithinPrayer.Tests.Widgets;

/// <summary>
/// Android finds widgets, alarm receivers and the launcher activity by their Java class name. Without an explicit
/// Name that name is a hash of the C# namespace, so renaming a namespace silently gives every component a new name:
/// Android then deletes every widget the person placed (lock screen included) and scheduled alarms point nowhere.
/// The names were pinned to their pre-rebrand values (PrayAdFree -> WithinPrayer) and must never change.
/// </summary>
public sealed partial class AndroidComponentNameTests {
    [Fact]
    public void Every_android_component_has_a_fixed_java_name() {
        var folder = Path.Combine(FindRepoRoot(), "WithinPrayer", "Platforms", "Android");
        var unnamed = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.cs")) {
            var source = File.ReadAllText(file);
            foreach (Match match in ComponentAttribute().Matches(source)) {
                if (!match.Groups["args"].Value.Contains("Name = \"", StringComparison.Ordinal)) {
                    unnamed.Add($"{Path.GetFileName(file)}: {match.Value.Split('\n')[0].Trim()}");
                }
            }
        }
        Assert.True(unnamed.Count == 0, "Android components without a fixed Name:\n" + string.Join("\n", unnamed));
    }

    [Theory]
    [InlineData("PrayerDataWidgetProviders.cs", "crc6492f02da8c7ab2ff8.PrayerTimesWidgetProvider")]
    [InlineData("QadaWidgetProvider.cs", "crc6492f02da8c7ab2ff8.QadaHomeWidgetProvider")]
    [InlineData("TasbihWidgetProvider.cs", "crc6492f02da8c7ab2ff8.TasbihWidgetProvider")]
    [InlineData("AndroidAdhanAlarmReceiver.cs", "crc6492f02da8c7ab2ff8.AndroidAdhanAlarmReceiver")]
    [InlineData("MainActivity.cs", "crc641e120a183c1ca61e.MainActivity")]
    public void Pre_rebrand_java_names_are_kept(string file, string javaName) {
        var source = File.ReadAllText(Path.Combine(FindRepoRoot(), "WithinPrayer", "Platforms", "Android", file));
        Assert.Contains($"Name = \"{javaName}\"", source, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\[(?:BroadcastReceiver|Activity|Service|Application)(?<args>\([^\]]*\))?\]", RegexOptions.Singleline)]
    private static partial Regex ComponentAttribute();

    private static string FindRepoRoot() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }
}
