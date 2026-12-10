using WithinPrayer.Core.Models;

namespace WithinPrayer.Tests.Widgets;

public sealed class WindowsWidgetStartupRegistrationTests {
    [Theory]
    [InlineData("--widget-companion", true)]
    [InlineData("  --widget-companion  ", true)]
    [InlineData("--background", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void CompanionLaunchArgumentIsParsedExactly(string? arguments, bool expected) =>
        Assert.Equal(expected, WidgetCompanionLaunch.IsRequested(arguments));
}
