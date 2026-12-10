using System.Text.Json;
using System.Text.RegularExpressions;
using WithinPrayer.Core.Models;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Notifications;

// The nine built-in adhans: one shipped with every app (Default), eight downloaded from the website. Core's catalog,
// the real files and the browser's own list must agree, or a download fails its size check or 404s.
public sealed class AdhanDownloadCatalogTests {
    private static string Root() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static string Bundled => Path.Combine(Root(), "WithinPrayer", "Resources", "Raw", "AdhanBuiltIn");
    private static string Downloads => Path.Combine(Root(), "Pray.web", "adhan-downloads");

    [Fact]
    public void EveryRecordingIsOnTheWebsiteWithItsCatalogSize_AndOnlyDefaultShipsWithTheApps() {
        var catalog = PrayerAlertPlatform.SharedBuiltinCatalog;
        Assert.Equal(9, catalog.Count);
        foreach (var sound in catalog) {
            var bundled = sound.Key == PrayerAlertPlatform.BundledBuiltinKey;
            var path = Path.Combine(bundled ? Bundled : Downloads, sound.FileName);
            Assert.True(File.Exists(path), $"{sound.FileName} is missing from {(bundled ? "AdhanBuiltIn" : "adhan-downloads")}.");
            Assert.Equal(sound.Bytes, new FileInfo(path).Length);
        }
        Assert.Equal(new[] { "adhan_builtin_01.m4a" }, Directory.GetFiles(Bundled).Select(Path.GetFileName));
        Assert.Equal(8, Directory.GetFiles(Downloads).Length);
    }

    [Fact]
    public void TheBrowserListMatchesCore() {
        var source = File.ReadAllText(Path.Combine(Root(), "Pray.web", "src", "native", "browserAdhanSounds.ts"));
        var web = Regex.Matches(source, """(adhan_builtin_\d\d): \{ file: "([^"]+)", bytes: (\d+) \}""")
            .ToDictionary(match => match.Groups[1].Value, match => (File: match.Groups[2].Value, Bytes: long.Parse(match.Groups[3].Value)));
        Assert.Equal(9, web.Count);
        foreach (var sound in PrayerAlertPlatform.SharedBuiltinCatalog) Assert.Equal((sound.FileName, sound.Bytes), web[sound.Key]);
        Assert.Contains($"BUNDLED_WEB_ADHAN = \"{PrayerAlertPlatform.BundledBuiltinKey}\"", source);
        var manifest = File.ReadAllText(Path.Combine(Root(), "Pray.web", "scripts", "generate-manifest.mjs"));
        Assert.Contains("'adhan/adhan_builtin_01.m4a'", manifest);
    }

    [Fact]
    public void ThePickersOfferTheSameAudioFiles() {
        var source = File.ReadAllText(Path.Combine(Root(), "Pray.web", "src", "native", "browserAdhanSounds.ts"));
        var accept = Regex.Match(source, "input.accept = \"audio/\\*,([^\"]+)\"").Groups[1].Value.Split(',');
        Assert.Equal(AudioFileTypeDetector.PickerExtensions, accept);
    }

    [Fact]
    public void AppsAskToDownloadWhatIsNotOnTheDevice_AndCanRemoveOnlyDownloads() {
        var onDevice = new HashSet<string> { "adhan_builtin_01", "adhan_builtin_05" };
        var platform = new PrayerAlertPlatform("android", PrayerAlertPlatform.SharedBuiltinCatalog, _ => true, onDevice.Contains);
        var service = new PrayerAlertSettingsService(new MemorySettings(), platform);
        var sounds = JsonSerializer.SerializeToElement(service.Snapshot("adhan", "en")).GetProperty("sounds")
            .EnumerateArray().ToDictionary(item => item.GetProperty("id").GetString()!);

        Assert.False(sounds["adhan_builtin_01"].GetProperty("needsDownload").GetBoolean());
        Assert.False(sounds["adhan_builtin_01"].GetProperty("isDownloaded").GetBoolean());
        Assert.True(sounds["adhan_builtin_05"].GetProperty("isDownloaded").GetBoolean());
        Assert.True(sounds["adhan_builtin_03"].GetProperty("needsDownload").GetBoolean());
        Assert.Equal(489872, sounds["adhan_builtin_03"].GetProperty("downloadBytes").GetInt64());
        Assert.False(sounds["adhan_builtin_03"].GetProperty("canPreview").GetBoolean());

        // The browser keeps its own downloads, so Core reports nothing to download there.
        var browser = new PrayerAlertSettingsService(new MemorySettings(), PrayerAlertPlatform.Browser);
        Assert.All(JsonSerializer.SerializeToElement(browser.Snapshot("adhan", "en")).GetProperty("sounds").EnumerateArray(),
            item => Assert.False(item.GetProperty("needsDownload").GetBoolean()));
    }

    private sealed class MemorySettings : ISettingsRepository {
        public event EventHandler? Committed { add { } remove { } }
        private AppSettings _settings = new();
        public AppSettings Load() => _settings;
        public void Save(AppSettings settings) => _settings = settings;
    }
}
