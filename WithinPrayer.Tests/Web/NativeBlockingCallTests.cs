namespace WithinPrayer.Tests.Web;

/// <summary>Main-thread entry points must not block on async work, and release logs stay off the Desktop.</summary>
public sealed class NativeBlockingCallTests {
    private static string Root() {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "WithinPrayer.slnx"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found.");
    }

    [Theory]
    [InlineData("Platforms", "Android", "TasbihWidgetProvider.cs")]
    [InlineData("Services", "AdhanPlaybackService.cs")]
    public void No_sync_over_async_on_receivers_and_notification_builders(params string[] path) {
        var source = File.ReadAllText(Path.Combine([Root(), "WithinPrayer", .. path]));
        Assert.DoesNotContain(".GetAwaiter().GetResult()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Tasbih_widget_receiver_works_in_the_background() {
        var source = File.ReadAllText(Path.Combine(Root(), "WithinPrayer", "Platforms", "Android", "TasbihWidgetProvider.cs"));
        Assert.Contains("GoAsync()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_debug_builds_log_to_the_desktop() {
        var services = Path.Combine(Root(), "WithinPrayer", "Services");
        foreach (var name in new[] { "AppLogger.cs", "WindowsStartupSafety.cs" }) {
            Assert.DoesNotContain("DesktopDirectory", File.ReadAllText(Path.Combine(services, name)), StringComparison.Ordinal);
        }
        var location = File.ReadAllText(Path.Combine(services, "AppLogLocation.cs"));
        Assert.Contains("#if DEBUG", location, StringComparison.Ordinal);
        Assert.Contains("LocalApplicationData", location, StringComparison.Ordinal);
    }
}
