namespace WithinPrayer.Core.Models;

public sealed class SunAngleSettings {
    public double Fajr { get; init; } = 18d;
    public double Isha { get; init; } = 17d;

    /// <summary>
    /// Isha as a fixed number of minutes after Maghrib, the way many mosques
    /// announce it ("Isha is 90 minutes after Maghrib"). 0 = use the Isha angle.
    /// </summary>
    public int IshaMinutesAfterMaghrib { get; init; }

    public const int MaxIshaMinutesAfterMaghrib = 300;
}
