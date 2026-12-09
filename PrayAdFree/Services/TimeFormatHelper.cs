using System.Globalization;
using PrayAdFree.Core.Models;

namespace Pray_Ad_Free.Services;

public static class TimeFormatHelper {
    public static string FormatTime(DateTime time, ClockFormat format, string? language = null) {
        var culture = CultureInfo.CurrentCulture;
        return format switch {
            ClockFormat.TwelveHour => PrayAdFree.Core.Services.ClockText.TwelveHour(time, language),
            ClockFormat.TwentyFourHour => time.ToString("HH:mm", culture),
            _ => time.ToString("t", culture)
        };
    }
}
