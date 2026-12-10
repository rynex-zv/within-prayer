using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The parts of each Home card a custom widget can switch off. Every platform renders the Home card and hides the
/// pieces listed in <see cref="WidgetProfile.Hidden"/>; a card always keeps at least one main piece.
/// </summary>
public static class WidgetPieces {
    public static IReadOnlyDictionary<WidgetTemplateKind, string[]> ByTemplate { get; } = new Dictionary<WidgetTemplateKind, string[]> {
        [WidgetTemplateKind.NextPrayer] = ["label", "countdown", "time", "progress"],
        [WidgetTemplateKind.DailyPrayer] = ["sunrise", "highlight"],
        [WidgetTemplateKind.DateAndPrayer] = ["gregorian", "location"],
        [WidgetTemplateKind.Fasting] = ["imsak", "iftar"],
        [WidgetTemplateKind.Tasbih] = ["phrase", "progress"],
        [WidgetTemplateKind.Qada] = ["label", "caption", "button"],
        [WidgetTemplateKind.QiblaBearing] = ["dial", "degrees", "direction", "sun", "moon", "shadow"],
        [WidgetTemplateKind.QadaTap] = ["header", "counts", "fullDay"],
        [WidgetTemplateKind.QadaRemaining] = ["label", "summary"],
        [WidgetTemplateKind.QadaByPrayer] = ["label", "bars"],
        [WidgetTemplateKind.QadaPlan] = ["label", "total"],
        [WidgetTemplateKind.QadaActivity] = ["label", "week"],
        [WidgetTemplateKind.Ruler] = ["prayer", "countdown"],
        [WidgetTemplateKind.SunPath] = ["next", "countdown"],
        // "hijri" (shown as "main calendar"): the main calendar's month (off: the other one); "other": the other calendar's months as a subtitle.
        [WidgetTemplateKind.CalendarMonth] = ["hijri", "other", "weekdays"],
        [WidgetTemplateKind.MoonPhase] = ["illumination", "upcoming"],
        // The next occasions: "other" adds their date in the other calendar, "when" how far away they are.
        [WidgetTemplateKind.Occasions] = ["other", "when"],
    };

    /// <summary>Groups where hiding every piece would leave an empty card.</summary>
    private static readonly IReadOnlyDictionary<WidgetTemplateKind, string[]> KeepOne = new Dictionary<WidgetTemplateKind, string[]> {
        [WidgetTemplateKind.Fasting] = ["imsak", "iftar"],
        [WidgetTemplateKind.QiblaBearing] = ["dial", "degrees", "direction"],
    };

    public static void Validate(WidgetTemplateKind template, IReadOnlyCollection<string> hidden) {
        var pieces = ByTemplate[template];
        if (hidden.Except(pieces, StringComparer.Ordinal).Any()) throw new ArgumentException("Widget hides an unknown piece.");
        if (KeepOne.TryGetValue(template, out var group) && group.All(hidden.Contains)) throw new ArgumentException("Widget must keep at least one piece.");
    }
}
