using System.Globalization;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Services;

public static class TimeFormatHelper {
    public static string FormatTime(DateTime time, ClockFormat format, string? language = null) {
        var culture = CultureInfo.CurrentCulture;
        return format switch {
            ClockFormat.TwelveHour => WithinPrayer.Core.Services.ClockText.TwelveHour(time, language),
            ClockFormat.TwentyFourHour => time.ToString("HH:mm", culture),
            _ => time.ToString("t", culture)
        };
    }
}
