namespace WithinPrayer.Core.Models;

public sealed class SunAngleSettings {
    public double Fajr { get; init; } = 18d;
    public double Isha { get; init; } = 17d;

    /// <summary>
    /// Isha as a fixed number of minutes after Maghrib, the way many mosques
    /// announce it ("Isha is 90 minutes after Maghrib"). 0 = use the Isha angle.
    /// </summary>
    public int IshaMinutesAfterMaghrib { get; init; }

    // Limits, so no value can be typed that no scholar would accept.
    //
    // Fajr / Isha angles: the range the recognized calculation bodies use.
    // Lowest is 12° (UOIF, France) for both; highest Fajr is 20° (Singapore,
    // Kemenag), highest Isha 18° (Karachi, JAKIM, Singapore).
    public const double MinFajrAngle = 12d;
    public const double MaxFajrAngle = 20d;
    public const double MinIshaAngle = 12d;
    public const double MaxIshaAngle = 18d;

    // Isha begins when the twilight (shafaq) has gone: Maghrib lasts "as long
    // as the twilight has not disappeared" (Muslim 612; the hadith of Jibril,
    // Abu Dawud 393 / Tirmidhi 149). The quickest it can go anywhere is at the
    // equator: the sun reaches 12° below the horizon about 45 minutes after
    // sunset. Latest: the Prophet ﷺ prayed Isha when the moon of the third
    // night set (an-Nu'man ibn Bashir, Abu Dawud 419 / Tirmidhi 165), about
    // two to two and a half hours after sunset.
    public const int MinIshaMinutesAfterMaghrib = 45;
    public const int MaxIshaMinutesAfterMaghrib = 150;

    /// <summary>The same settings with every value inside its limits (0 minutes stays "by angle").</summary>
    public SunAngleSettings Clamped() => new() {
        Fajr = Math.Clamp(Fajr, MinFajrAngle, MaxFajrAngle),
        Isha = Math.Clamp(Isha, MinIshaAngle, MaxIshaAngle),
        IshaMinutesAfterMaghrib = IshaMinutesAfterMaghrib <= 0
            ? 0
            : Math.Clamp(IshaMinutesAfterMaghrib, MinIshaMinutesAfterMaghrib, MaxIshaMinutesAfterMaghrib)
    };
}
