using System.IO.Compression;

namespace WithinPrayer.Core.Services;

/// <summary>
/// A small drawing surface for widget pictures where the host cannot draw shapes itself (the Windows Widgets Board's
/// Adaptive Cards): filled shapes with smooth edges, no text, saved as a PNG data URL.
/// </summary>
public sealed class WidgetPicture {
    private readonly float[] _pixels; // premultiplied RGBA, 0-1

    public int Width { get; }
    public int Height { get; }

    public WidgetPicture(int width, int height) {
        Width = Math.Max(1, width);
        Height = Math.Max(1, height);
        _pixels = new float[Width * Height * 4];
    }

    public readonly record struct Color(byte R, byte G, byte B, byte A = 255) {
        public Color WithAlpha(double alpha) => this with { A = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255) };

        /// <summary>"#RRGGBB" or "#AARRGGBB".</summary>
        public static Color Parse(string value) {
            var hex = (value ?? "").TrimStart('#');
            if (hex.Length == 6) hex = "FF" + hex;
            if (hex.Length != 8 || !uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var argb)) return new Color(0, 0, 0);
            return new Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
        }
    }

    /// <summary>
    /// Paints every pixel inside the shape (tested at 4x4 points per pixel, for smooth edges), within the given box.
    /// </summary>
    public void Fill(Color color, double left, double top, double right, double bottom, Func<double, double, bool> inside) {
        var x0 = Math.Max(0, (int)Math.Floor(left));
        var y0 = Math.Max(0, (int)Math.Floor(top));
        var x1 = Math.Min(Width - 1, (int)Math.Ceiling(right));
        var y1 = Math.Min(Height - 1, (int)Math.Ceiling(bottom));
        var alpha = color.A / 255f;
        for (var y = y0; y <= y1; y++) {
            for (var x = x0; x <= x1; x++) {
                var hits = 0;
                for (var sy = 0; sy < 4; sy++) {
                    for (var sx = 0; sx < 4; sx++) {
                        if (inside(x + (sx + 0.5) / 4, y + (sy + 0.5) / 4)) hits++;
                    }
                }
                if (hits == 0) continue;
                var a = alpha * hits / 16f;
                var index = (y * Width + x) * 4;
                var keep = 1 - a;
                _pixels[index] = color.R / 255f * a + _pixels[index] * keep;
                _pixels[index + 1] = color.G / 255f * a + _pixels[index + 1] * keep;
                _pixels[index + 2] = color.B / 255f * a + _pixels[index + 2] * keep;
                _pixels[index + 3] = a + _pixels[index + 3] * keep;
            }
        }
    }

    public void Rect(Color color, double x, double y, double width, double height, double radius = 0) {
        var r = Math.Min(radius, Math.Min(width, height) / 2);
        Fill(color, x, y, x + width, y + height, (px, py) => {
            if (px < x || px > x + width || py < y || py > y + height) return false;
            if (r <= 0) return true;
            var cx = Math.Clamp(px, x + r, x + width - r);
            var cy = Math.Clamp(py, y + r, y + height - r);
            return (px - cx) * (px - cx) + (py - cy) * (py - cy) <= r * r;
        });
    }

    public void Circle(Color color, double cx, double cy, double radius) =>
        Fill(color, cx - radius, cy - radius, cx + radius, cy + radius, (x, y) => (x - cx) * (x - cx) + (y - cy) * (y - cy) <= radius * radius);

    public void Ring(Color color, double cx, double cy, double radius, double thickness) {
        var outer = radius + thickness / 2;
        var inner = Math.Max(0, radius - thickness / 2);
        Fill(color, cx - outer, cy - outer, cx + outer, cy + outer, (x, y) => {
            var d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
            return d <= outer * outer && d >= inner * inner;
        });
    }

    public void Line(Color color, double x1, double y1, double x2, double y2, double thickness) {
        var half = thickness / 2;
        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = dx * dx + dy * dy;
        Fill(color, Math.Min(x1, x2) - half, Math.Min(y1, y2) - half, Math.Max(x1, x2) + half, Math.Max(y1, y2) + half, (x, y) => {
            var t = length == 0 ? 0 : Math.Clamp(((x - x1) * dx + (y - y1) * dy) / length, 0, 1);
            var px = x1 + t * dx - x;
            var py = y1 + t * dy - y;
            return px * px + py * py <= half * half;
        });
    }

    /// <summary>
    /// Part of an ellipse's outline from angle <paramref name="from"/> to <paramref name="to"/> (radians, 0 = right,
    /// growing towards the top), drawn as dashes when <paramref name="dash"/> is above zero.
    /// </summary>
    public void Arc(Color color, double cx, double cy, double rx, double ry, double from, double to, double thickness, double dash = 0) {
        var steps = Math.Max(8, (int)(Math.Abs(to - from) * Math.Max(rx, ry) / 3));
        var previous = (X: cx + rx * Math.Cos(from), Y: cy - ry * Math.Sin(from));
        var travelled = 0.0;
        for (var step = 1; step <= steps; step++) {
            var angle = from + (to - from) * step / steps;
            var point = (X: cx + rx * Math.Cos(angle), Y: cy - ry * Math.Sin(angle));
            var segment = Math.Sqrt((point.X - previous.X) * (point.X - previous.X) + (point.Y - previous.Y) * (point.Y - previous.Y));
            if (dash <= 0 || (int)(travelled / dash) % 2 == 0) Line(color, previous.X, previous.Y, point.X, point.Y, thickness);
            travelled += segment;
            previous = point;
        }
    }

    /// <summary>The moon as seen from the north: the lit part grows from the right while waxing (mirrored in the south).</summary>
    public void Moon(Color lit, Color dark, double cx, double cy, double radius, double illumination, bool waxing, bool southern) {
        Circle(dark, cx, cy, radius);
        var litRight = waxing != southern;
        // The terminator is an ellipse whose half-width runs from +r (new) through 0 (quarter) to -r (full).
        var k = 1 - 2 * Math.Clamp(illumination, 0, 1);
        Fill(lit, cx - radius, cy - radius, cx + radius, cy + radius, (x, y) => {
            var dx = x - cx;
            var dy = y - cy;
            if (dx * dx + dy * dy > radius * radius) return false;
            var edge = k * Math.Sqrt(Math.Max(0, radius * radius - dy * dy));
            return litRight ? dx >= edge : -dx >= edge;
        });
    }

    /// <summary>The picture as a PNG data URL ("data:image/png;base64,...").</summary>
    public string ToDataUrl() {
        var raw = new byte[Height * (Width * 4 + 1)];
        for (var y = 0; y < Height; y++) {
            var row = y * (Width * 4 + 1);
            raw[row] = 0;
            for (var x = 0; x < Width; x++) {
                var index = (y * Width + x) * 4;
                var a = _pixels[index + 3];
                var target = row + 1 + x * 4;
                if (a <= 0) continue;
                raw[target] = (byte)Math.Round(Math.Clamp(_pixels[index] / a, 0, 1) * 255);
                raw[target + 1] = (byte)Math.Round(Math.Clamp(_pixels[index + 1] / a, 0, 1) * 255);
                raw[target + 2] = (byte)Math.Round(Math.Clamp(_pixels[index + 2] / a, 0, 1) * 255);
                raw[target + 3] = (byte)Math.Round(Math.Clamp(a, 0, 1) * 255);
            }
        }
        using var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(output, "IHDR", [.. BigEndian((uint)Width), .. BigEndian((uint)Height), 8, 6, 0, 0, 0]);
        using (var compressed = new MemoryStream()) {
            using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
            Chunk(output, "IDAT", compressed.ToArray());
        }
        Chunk(output, "IEND", []);
        return "data:image/png;base64," + Convert.ToBase64String(output.ToArray());
    }

    private static void Chunk(Stream output, string type, byte[] data) {
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        output.Write(BigEndian((uint)data.Length));
        output.Write(typeBytes);
        output.Write(data);
        output.Write(BigEndian(Crc32([.. typeBytes, .. data])));
    }

    private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n => {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] data) {
        var crc = 0xFFFFFFFFu;
        foreach (var value in data) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }
}
