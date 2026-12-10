using System.Globalization;
using System.Reflection;

namespace WithinPrayer.Core.Services;

/// <summary>Magnetic field at a point, in nanotesla (north, east, down) plus declination/inclination in degrees.</summary>
public readonly record struct GeomagneticField(
    double NorthNt,
    double EastNt,
    double DownNt,
    double DeclinationDegrees,
    double InclinationDegrees,
    bool WithinModelValidity);

/// <summary>
/// NOAA World Magnetic Model evaluated from a standard <c>WMM.COF</c> coefficient file. The file is embedded
/// in Core (Resources/Geomagnetic/WMM.COF) so every platform converts magnetic compass headings to true north
/// with the same numbers and fully offline. Replacing the file moves the app to a new model release
/// (e.g. WMM2030) without code changes: epoch, name and degree are read from the file.
/// Algorithm: NOAA Technical Report "The US/UK World Magnetic Model for 2025–2030", section 1.2.
/// </summary>
public sealed class WorldMagneticModel {
    public const string EmbeddedResourceName = "WithinPrayer.Core.Resources.Geomagnetic.WMM.COF";
    private const double WgsSemiMajorAxisKm = 6378.137;
    private const double WgsFlattening = 1 / 298.257223563;
    private const double GeomagneticReferenceRadiusKm = 6371.2;
    private const double ValidityYears = 5;

    private static readonly Lazy<WorldMagneticModel> EmbeddedModel = new(LoadEmbedded, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly double[,] _g;
    private readonly double[,] _h;
    private readonly double[,] _gDot;
    private readonly double[,] _hDot;
    private readonly double[,] _schmidt;

    private WorldMagneticModel(string name, double epoch, string releaseDate, int degree, double[,] g, double[,] h, double[,] gDot, double[,] hDot) {
        Name = name;
        Epoch = epoch;
        ReleaseDate = releaseDate;
        Degree = degree;
        _g = g;
        _h = h;
        _gDot = gDot;
        _hDot = hDot;
        _schmidt = BuildSchmidtFactors(degree);
    }

    /// <summary>The model embedded in Core (currently WMM-2025).</summary>
    public static WorldMagneticModel Current => EmbeddedModel.Value;

    public string Name { get; }
    public double Epoch { get; }
    public string ReleaseDate { get; }
    public int Degree { get; }
    public double ValidUntil => Epoch + ValidityYears;

    public static WorldMagneticModel Load(TextReader reader) {
        var header = reader.ReadLine() ?? throw new InvalidDataException("WMM coefficient file is empty.");
        var headerParts = header.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (headerParts.Length < 2) throw new InvalidDataException($"Invalid WMM header: '{header}'.");
        var epoch = double.Parse(headerParts[0], CultureInfo.InvariantCulture);
        var name = headerParts[1];
        var releaseDate = headerParts.Length > 2 ? headerParts[2] : "";

        var rows = new List<(int N, int M, double G, double H, double GDot, double HDot)>();
        string? line;
        while ((line = reader.ReadLine()) != null) {
            var trimmed = line.Trim();
            if (trimmed.Length == 0) continue;
            if (trimmed.StartsWith("9999", StringComparison.Ordinal)) break;
            var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 6) throw new InvalidDataException($"Invalid WMM coefficient row: '{line}'.");
            rows.Add((
                int.Parse(parts[0], CultureInfo.InvariantCulture),
                int.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
                double.Parse(parts[3], CultureInfo.InvariantCulture),
                double.Parse(parts[4], CultureInfo.InvariantCulture),
                double.Parse(parts[5], CultureInfo.InvariantCulture)));
        }

        if (rows.Count == 0) throw new InvalidDataException("WMM coefficient file contains no coefficients.");
        var degree = rows.Max(row => row.N);
        var g = new double[degree + 1, degree + 1];
        var h = new double[degree + 1, degree + 1];
        var gDot = new double[degree + 1, degree + 1];
        var hDot = new double[degree + 1, degree + 1];
        foreach (var row in rows) {
            if (row.M > row.N || row.N < 1) throw new InvalidDataException($"Invalid WMM degree/order {row.N}/{row.M}.");
            g[row.N, row.M] = row.G;
            h[row.N, row.M] = row.H;
            gDot[row.N, row.M] = row.GDot;
            hDot[row.N, row.M] = row.HDot;
        }

        return new WorldMagneticModel(name, epoch, releaseDate, degree, g, h, gDot, hDot);
    }

    /// <summary>Magnetic declination (degrees, east positive) for a location on the WGS84 ellipsoid.</summary>
    public double Declination(double latitude, double longitude, DateTime utc, double altitudeKm = 0) =>
        Calculate(latitude, longitude, altitudeKm, ToDecimalYear(utc)).DeclinationDegrees;

    /// <summary>Evaluates the model at a geodetic position (degrees, km above the WGS84 ellipsoid) and decimal year.</summary>
    public GeomagneticField Calculate(double latitude, double longitude, double altitudeKm, double decimalYear) {
        if (!double.IsFinite(latitude) || Math.Abs(latitude) > 90) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (!double.IsFinite(longitude) || Math.Abs(longitude) > 360) throw new ArgumentOutOfRangeException(nameof(longitude));

        // Geodetic → geocentric spherical coordinates (WMM report eq. 7).
        var phi = DegreesToRadians(latitude);
        var lambda = DegreesToRadians(longitude);
        var e2 = WgsFlattening * (2 - WgsFlattening);
        var sinPhi = Math.Sin(phi);
        var cosPhi = Math.Cos(phi);
        var rc = WgsSemiMajorAxisKm / Math.Sqrt(1 - (e2 * sinPhi * sinPhi));
        var p = (rc + altitudeKm) * cosPhi;
        var z = ((rc * (1 - e2)) + altitudeKm) * sinPhi;
        var r = Math.Sqrt((p * p) + (z * z));
        var phiPrime = Math.Asin(z / r);

        // Schmidt semi-normalized associated Legendre functions of sin(φ') and their φ' derivatives,
        // computed via the Gauss-normalized recursion in colatitude θ = π/2 − φ'.
        var cosTheta = Math.Sin(phiPrime);
        var sinTheta = Math.Cos(phiPrime);
        var n = Degree;
        var pnm = new double[n + 1, n + 1];
        var dpnm = new double[n + 1, n + 1];
        pnm[0, 0] = 1;
        for (var degree = 1; degree <= n; degree++) {
            for (var order = 0; order <= degree; order++) {
                if (degree == order) {
                    pnm[degree, order] = sinTheta * pnm[degree - 1, order - 1];
                    dpnm[degree, order] = (sinTheta * dpnm[degree - 1, order - 1]) + (cosTheta * pnm[degree - 1, order - 1]);
                } else if (degree == 1) {
                    pnm[degree, order] = cosTheta * pnm[degree - 1, order];
                    dpnm[degree, order] = (cosTheta * dpnm[degree - 1, order]) - (sinTheta * pnm[degree - 1, order]);
                } else {
                    var k = (((degree - 1) * (degree - 1)) - (order * order)) / (double)(((2 * degree) - 1) * ((2 * degree) - 3));
                    var twoBack = degree - 2 >= order ? pnm[degree - 2, order] : 0;
                    var twoBackDerivative = degree - 2 >= order ? dpnm[degree - 2, order] : 0;
                    pnm[degree, order] = (cosTheta * pnm[degree - 1, order]) - (k * twoBack);
                    dpnm[degree, order] = (cosTheta * dpnm[degree - 1, order]) - (sinTheta * pnm[degree - 1, order]) - (k * twoBackDerivative);
                }
            }
        }

        var dt = decimalYear - Epoch;
        double xPrime = 0, yPrime = 0, zPrime = 0;
        var ratio = GeomagneticReferenceRadiusKm / r;
        var ratioPower = ratio * ratio;
        for (var degree = 1; degree <= n; degree++) {
            ratioPower *= ratio; // (a/r)^(n+2)
            for (var order = 0; order <= degree; order++) {
                var gnm = (_g[degree, order] + (dt * _gDot[degree, order])) * _schmidt[degree, order];
                var hnm = (_h[degree, order] + (dt * _hDot[degree, order])) * _schmidt[degree, order];
                var cosML = Math.Cos(order * lambda);
                var sinML = Math.Sin(order * lambda);
                var combined = (gnm * cosML) + (hnm * sinML);
                // dP/dφ' = −dP/dθ
                xPrime += ratioPower * combined * dpnm[degree, order];
                yPrime += ratioPower * order * ((gnm * sinML) - (hnm * cosML)) * pnm[degree, order];
                zPrime -= (degree + 1) * ratioPower * combined * pnm[degree, order];
            }
        }

        var cosPhiPrime = Math.Cos(phiPrime);
        yPrime = Math.Abs(cosPhiPrime) < 1e-10 ? 0 : yPrime / cosPhiPrime;

        // Rotate from geocentric to geodetic frame (WMM report eq. 17).
        var delta = phiPrime - phi;
        var north = (xPrime * Math.Cos(delta)) - (zPrime * Math.Sin(delta));
        var east = yPrime;
        var down = (xPrime * Math.Sin(delta)) + (zPrime * Math.Cos(delta));
        var horizontal = Math.Sqrt((north * north) + (east * east));
        var declination = RadiansToDegrees(Math.Atan2(east, north));
        var inclination = RadiansToDegrees(Math.Atan2(down, horizontal));
        var valid = decimalYear >= Epoch && decimalYear <= ValidUntil;
        return new GeomagneticField(north, east, down, declination, inclination, valid);
    }

    public static double ToDecimalYear(DateTime utc) {
        var value = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc;
        var start = new DateTime(value.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var daysInYear = DateTime.IsLeapYear(value.Year) ? 366d : 365d;
        return value.Year + ((value - start).TotalDays / daysInYear);
    }

    private static double[,] BuildSchmidtFactors(int degree) {
        // Converts Schmidt semi-normalized Gauss coefficients to the Gauss normalization used by the recursion.
        var factors = new double[degree + 1, degree + 1];
        factors[0, 0] = 1;
        for (var n = 1; n <= degree; n++) {
            factors[n, 0] = factors[n - 1, 0] * ((2 * n) - 1) / n;
            for (var m = 1; m <= n; m++) {
                var deltaM1 = m == 1 ? 2 : 1;
                factors[n, m] = factors[n, m - 1] * Math.Sqrt((n - m + 1) * deltaM1 / (double)(n + m));
            }
        }
        return factors;
    }

    private static WorldMagneticModel LoadEmbedded() {
        var assembly = typeof(WorldMagneticModel).GetTypeInfo().Assembly;
        using var stream = assembly.GetManifestResourceStream(EmbeddedResourceName)
            ?? throw new InvalidOperationException($"Embedded geomagnetic model '{EmbeddedResourceName}' is missing.");
        using var reader = new StreamReader(stream);
        return Load(reader);
    }

    private static double DegreesToRadians(double degrees) => degrees * Math.PI / 180.0;
    private static double RadiansToDegrees(double radians) => radians * 180.0 / Math.PI;
}
