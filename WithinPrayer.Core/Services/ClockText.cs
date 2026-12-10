using System.Globalization;

namespace WithinPrayer.Core.Services;

/// <summary>
/// The 12-hour clock in the app's language: "4:27 م" in Arabic, "4:27 PM" in English. The morning/evening markers are
/// interface texts (clockAm/clockPm, sent with app.setLabels), never the device culture's, so every screen, widget and
/// notification shows the same marker.
/// </summary>
public static class ClockText {
    public static string TwelveHour(DateTime value, string? language, bool seconds = false) {
        var clock = value.ToString(seconds ? "h:mm:ss" : "h:mm", CultureInfo.InvariantCulture);
        return $"{clock} {Marker(language, value.Hour < 12)}";
    }

    private static string Marker(string? language, bool morning) {
        var key = morning ? "clockAm" : "clockPm";
        var text = string.IsNullOrWhiteSpace(language) ? key : WebCatalog.Translate(language, key);
        if (string.IsNullOrWhiteSpace(text) || text == key) return morning ? "AM" : "PM";
        return text;
    }
}
