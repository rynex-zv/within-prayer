using System.Security.Cryptography;
using System.Text;
using WithinPrayer.Core.Models;

namespace WithinPrayer.Core.Services;

public sealed class PrayerTimesService {
    public const int CacheSchemaVersion = 3;
    public const int CalculationVersion = 6; // 6: complete country conventions and corrected MY/CA parameters
    private readonly IPrayerTimesClient _client;
    private readonly PrayerTimesCache _cache;

    public PrayerTimesService(IPrayerTimesClient client, PrayerTimesCache cache) {
        _client = client;
        _cache = cache;
    }

    public async Task<PrayerMonth> GetMonthAsync(AppSettings settings, int year, int month, CancellationToken cancellationToken) {
        var cacheKey = BuildCacheKey(settings, year, month);
        PrayerMonth? cached = null;
        try {
            cached = await _cache.TryReadAsync(cacheKey, cancellationToken).ConfigureAwait(false);
        } catch {
        }

        if (cached != null && cached.FetchedOnUtc.Date == DateTime.UtcNow.Date) {
            return cached;
        }

        var fresh = await _client.GetMonthAsync(settings, year, month, cancellationToken).ConfigureAwait(false);
        try {
            await _cache.WriteAsync(cacheKey, fresh, cancellationToken).ConfigureAwait(false);
        } catch {
        }
        return fresh;
    }

    public static string BuildCacheKey(AppSettings settings, int year, int month) {
        var method = settings.Method == CalculationMethod.Auto
            ? MethodResolver.ResolveRequired(settings.Location.CountryCode, settings.Location.TimeZoneId)
            : settings.Method;
        var raw = string.Join('|',
            $"schema:{CacheSchemaVersion}",
            $"calculation:{CalculationVersion}",
            $"engine:{WebPrayerMonthFactory.EngineId}",
            $"period:{year:D4}-{month:D2}",
            $"latitude:{settings.Location.Latitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}",
            $"longitude:{settings.Location.Longitude.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}",
            $"timezone:{settings.Location.TimeZoneId}",
            $"method:{method}",
            $"madhhab:{settings.Madhhab}",
            $"highLatitude:{settings.HighLatitudeRule}",
            $"offsets:{OffsetsKey(settings.Offsets)}",
            $"sunAngles:{SunAnglesKey(settings.SunAngles)}");
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes)[..16].ToLowerInvariant();
    }

    private static string OffsetsKey(PrayerOffsets offsets) {
        return $"{offsets.Imsak},{offsets.Fajr},{offsets.Sunrise},{offsets.Dhuhr},{offsets.Asr},{offsets.Maghrib},{offsets.Isha}";
    }

    private static string SunAnglesKey(SunAngleSettings sunAngles) {
        return $"{sunAngles.Fajr.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},{sunAngles.Isha.ToString("R", System.Globalization.CultureInfo.InvariantCulture)},{sunAngles.IshaMinutesAfterMaghrib}";
    }
}
