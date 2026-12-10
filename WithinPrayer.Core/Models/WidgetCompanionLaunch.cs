namespace WithinPrayer.Core.Models;

public static class WidgetCompanionLaunch {
    public const string Argument = "--widget-companion";

    public static bool IsRequested(string? arguments) => !string.IsNullOrWhiteSpace(arguments) &&
        arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(value => string.Equals(value, Argument, StringComparison.OrdinalIgnoreCase));
}
