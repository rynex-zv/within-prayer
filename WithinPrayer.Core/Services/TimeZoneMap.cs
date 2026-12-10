namespace WithinPrayer.Core.Services;

/// <summary>
/// Time zone of a coordinate from the bundled light map (Resources/Geo/timezones.bin, ~3 MB, built by
/// tools/TimeZoneMap from the full GeoTimeZone border data). 1° cells, cut in four down to ~0.9 km only where the clock
/// changes; zones that differ only in name share cells, and the sea returns null. Accuracy against the full data is
/// checked by TimeZoneMapAccuracyTests.
/// </summary>
public static class TimeZoneMap {
    private sealed record Map(byte[] Data, string[] Zones, uint[] RowOffsets, int StreamStart);

    private static readonly Lazy<Map> Loaded = new(Load);

    public static string? Lookup(double latitude, double longitude) {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude)) return null;
        var map = Loaded.Value;
        var data = map.Data;
        var row = Math.Clamp((int)Math.Floor(latitude + 90), 0, 179);
        var col = Math.Clamp((int)Math.Floor(longitude + 180), 0, 359);
        var position = map.StreamStart + (int)map.RowOffsets[row];
        for (var i = 0; i < col; i++) position = Skip(data, position);

        double lat0 = row - 90, lon0 = col - 180, size = 1;
        while (true) {
            var value = ReadVarint(data, ref position);
            if (value != 1) {
                var index = (int)(value >> 1);
                return index == 0 ? null : map.Zones[index - 1];
            }
            size /= 2;
            var north = latitude >= lat0 + size;
            var east = longitude >= lon0 + size;
            if (north) lat0 += size;
            if (east) lon0 += size;
            // Children are stored south-west, south-east, north-west, north-east.
            for (var skip = (north ? 2 : 0) + (east ? 1 : 0); skip > 0; skip--) position = Skip(data, position);
        }
    }

    private static int Skip(byte[] data, int position) {
        var pending = 1;
        while (pending > 0) {
            pending--;
            if (ReadVarint(data, ref position) == 1) pending += 4;
        }
        return position;
    }

    private static uint ReadVarint(byte[] data, ref int position) {
        uint value = 0;
        var shift = 0;
        while (true) {
            var b = data[position++];
            value |= (uint)(b & 0x7F) << shift;
            if (b < 0x80) return value;
            shift += 7;
        }
    }

    private static Map Load() {
        using var stream = typeof(TimeZoneMap).Assembly.GetManifestResourceStream("WithinPrayer.Core.Resources.Geo.timezones.bin")
            ?? throw new InvalidOperationException("Bundled time zone map is missing.");
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        if (data[0] != 'P' || data[1] != 'T' || data[2] != 'Z' || data[3] != '1') throw new InvalidOperationException("Unknown time zone map format.");
        var position = 5;
        var count = data[position] | data[position + 1] << 8;
        position += 2;
        var zones = new string[count];
        for (var i = 0; i < count; i++) {
            var length = data[position++];
            zones[i] = System.Text.Encoding.ASCII.GetString(data, position, length);
            position += length;
        }
        var offsets = new uint[180];
        for (var i = 0; i < 180; i++, position += 4) offsets[i] = BitConverter.ToUInt32(data, position);
        return new Map(data, zones, offsets, position);
    }
}
