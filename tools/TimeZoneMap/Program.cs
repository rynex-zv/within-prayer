// Builds the light time-zone map the apps ship (WithinPrayer.Core/Resources/Geo/timezones.bin) from the full
// GeoTimeZone border data, which then stays out of the apps (it is 25 MB).
//
// The world is cut into 1° cells. A cell whose sample points all have the same clock (the same UTC offset and
// daylight-saving dates, by NodaTime's tz database) is stored as one zone. A cell where the clock differs is cut in
// four, again and again, down to 1/128° (~0.9 km). Zones that only differ in name (Amsterdam and Berlin) never cause
// a cut, and the sea (Etc/GMT±N) is ignored, so coastlines cost nothing. Cell edges are sampled densely (a border
// strip must cross an edge) and every catalogue city is a sample point,
// so a city is never on the wrong side. Accuracy against the full data: WithinPrayer.Tests TimeZoneMapAccuracyTests.
//
// Run from the repository root:  dotnet run -c Release --project tools/TimeZoneMap
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using GeoTimeZone;
using NodaTime;

const int MaxDepth = 7;
const int TopSamples = 9;
const int Samples = 5;

var root = FindRepoRoot();
var output = Path.Combine(root, "WithinPrayer.Core", "Resources", "Geo", "timezones.bin");
var cities = LoadCities(Path.Combine(root, "WithinPrayer.Core", "Resources", "Geo", "starter.json"));
var citiesByCell = cities.GroupBy(c => CellIndex(c.Lat, c.Lon)).ToDictionary(g => g.Key, g => g.ToList());
var signatures = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);

var started = DateTime.UtcNow;

// GeoTimeZone serialises its lookups (one core, whatever the thread count), so the rows are split over one process
// per core. A worker writes its rows' trees to a temp file; the main process reads them back and encodes the map.
if (args is ["--worker", var workerText, var countText, var workerOutput]) {
    int worker = int.Parse(workerText), workers = int.Parse(countText);
    using var text = new StreamWriter(workerOutput);
    for (var row = worker; row < 180; row += workers) {
        text.WriteLine($"R{row}");
        for (var col = 0; col < 360; col++) {
            var inCell = citiesByCell.TryGetValue(row * 360 + col, out var list) ? list : [];
            WriteTree(text, Build(row - 90.0, col - 180.0, 1.0, 0, inCell));
        }
    }
    return;
}

var workerCount = Environment.ProcessorCount;
var temp = Directory.CreateTempSubdirectory("timezone-map-");
var processes = Enumerable.Range(0, workerCount).Select(worker => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
    Environment.ProcessPath!, ["--worker", worker.ToString(), workerCount.ToString(), Path.Combine(temp.FullName, $"{worker}.txt")]) {
    UseShellExecute = false
})!).ToList();
foreach (var process in processes) {
    process.WaitForExit();
    if (process.ExitCode != 0) throw new InvalidOperationException($"A worker failed (exit {process.ExitCode}).");
}
var rows = new Node[180][];
foreach (var file in Directory.GetFiles(temp.FullName)) {
    using var reader = new StreamReader(file);
    while (reader.ReadLine() is { } line) {
        var row = int.Parse(line.AsSpan(1));
        rows[row] = Enumerable.Range(0, 360).Select(_ => ReadTree(reader)).ToArray();
    }
}
temp.Delete(true);
if (rows.Any(r => r == null)) throw new InvalidOperationException("A worker left rows out.");

var zones = rows.SelectMany(r => r).SelectMany(Leaves).Where(z => z != null).Select(z => z!).Distinct(StringComparer.Ordinal)
    .OrderBy(z => z, StringComparer.Ordinal).ToList();
var zoneIndex = zones.Select((z, i) => (z, i)).ToDictionary(p => p.z, p => p.i + 1, StringComparer.Ordinal);

var stream = new MemoryStream();
var rowOffsets = new uint[180];
long leaves = 0, splits = 0;
for (var row = 0; row < 180; row++) {
    rowOffsets[row] = (uint)stream.Length;
    foreach (var cell in rows[row]) Encode(cell);
}

using (var file = File.Create(output))
using (var writer = new BinaryWriter(file)) {
    writer.Write("PTZ1"u8.ToArray());
    writer.Write((byte)MaxDepth);
    writer.Write((ushort)zones.Count);
    foreach (var zone in zones) {
        var bytes = Encoding.ASCII.GetBytes(zone);
        writer.Write((byte)bytes.Length);
        writer.Write(bytes);
    }
    foreach (var offset in rowOffsets) writer.Write(offset);
    writer.Write(stream.ToArray());
}

Console.WriteLine($"{output}");
Console.WriteLine($"{new FileInfo(output).Length / 1024.0:F0} KB, {zones.Count} zones, {leaves} leaves, {splits} splits, " +
                  $"{cities.Count} cities, {(DateTime.UtcNow - started).TotalSeconds:F0} s");

void Encode(Node node) {
    if (node.Children == null) {
        leaves++;
        WriteVarint(node.Zone == null ? 0u : (uint)zoneIndex[node.Zone] << 1);
        return;
    }
    splits++;
    WriteVarint(1);
    foreach (var child in node.Children) Encode(child);
}

void WriteVarint(uint value) {
    while (value >= 0x80) {
        stream.WriteByte((byte)(value | 0x80));
        value >>= 7;
    }
    stream.WriteByte((byte)value);
}

Node Build(double lat0, double lon0, double size, int depth, List<(double Lat, double Lon)> inCell) {
    var n = depth == 0 ? TopSamples : Samples;
    var found = new List<string>();
    for (var i = 0; i < n; i++)
        for (var j = 0; j < n; j++)
            if (Zone(lat0 + size * (i + 0.5) / n, lon0 + size * (j + 0.5) / n) is { } id) found.Add(id);
    // A border strip that enters a cell has to cross one of its edges, so the edges are sampled densely (~3.5 km at
    // the top level): this catches narrow strips the grid above steps over.
    var edge = depth == 0 ? 32 : depth <= 2 ? 16 : 8;
    var inset = size * 1e-4;
    for (var k = 0; k <= edge; k++) {
        var t = size * k / edge;
        foreach (var (lat, lon) in new[] { (lat0 + inset, lon0 + t), (lat0 + size - inset, lon0 + t), (lat0 + t, lon0 + inset), (lat0 + t, lon0 + size - inset) })
            if (Zone(lat, lon) is { } id) found.Add(id);
    }
    foreach (var city in inCell)
        if (Zone(city.Lat, city.Lon) is { } id) found.Add(id);

    if (found.Count == 0) return new Node(null, null);
    var classes = found.GroupBy(Signature).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
    if (classes.Count == 1 || depth == MaxDepth) {
        var zone = classes[0].GroupBy(z => z, StringComparer.Ordinal).OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
        return new Node(zone, null);
    }

    var half = size / 2;
    // Children in the order the reader expects: south-west, south-east, north-west, north-east.
    var corners = new[] { (lat0, lon0), (lat0, lon0 + half), (lat0 + half, lon0), (lat0 + half, lon0 + half) };
    return new Node(null, corners.Select(c => Build(c.Item1, c.Item2, half, depth + 1,
        inCell.Where(p => p.Lat >= c.Item1 && p.Lat < c.Item1 + half && p.Lon >= c.Item2 && p.Lon < c.Item2 + half).ToList())).ToArray());
}

static string? Zone(double lat, double lon) {
    var id = TimeZoneLookup.GetTimeZone(Math.Clamp(lat, -89.9999, 89.9999), Math.Clamp(lon, -179.9999, 179.9999)).Result;
    return id.StartsWith("Etc/", StringComparison.Ordinal) ? null : id;
}

// Two zones with the same signature show the same clock at every moment from 2024 to 2035.
string Signature(string id) => signatures.GetOrAdd(id, key => {
    var zone = DateTimeZoneProviders.Tzdb.GetZoneOrNull(key);
    if (zone == null) return "?" + key;
    var text = new StringBuilder();
    for (var instant = Instant.FromUtc(2024, 1, 1, 0, 0); instant < Instant.FromUtc(2036, 1, 1, 0, 0); instant += Duration.FromHours(6))
        text.Append(zone.GetUtcOffset(instant).Seconds).Append(',');
    return text.ToString();
});

// One line per node, depth first: "S" splits into the next four nodes, "L" + zone is a leaf ("L" alone is the sea).
static void WriteTree(TextWriter text, Node node) {
    if (node.Children == null) {
        text.WriteLine("L" + node.Zone);
        return;
    }
    text.WriteLine("S");
    foreach (var child in node.Children) WriteTree(text, child);
}

static Node ReadTree(TextReader reader) {
    var line = reader.ReadLine() ?? throw new InvalidDataException("Worker output ended early.");
    if (line == "S") return new Node(null, [ReadTree(reader), ReadTree(reader), ReadTree(reader), ReadTree(reader)]);
    return new Node(line.Length > 1 ? line[1..] : null, null);
}

static IEnumerable<string?> Leaves(Node node) => node.Children == null ? [node.Zone] : node.Children.SelectMany(Leaves);

static int CellIndex(double lat, double lon) =>
    Math.Clamp((int)Math.Floor(lat + 90), 0, 179) * 360 + Math.Clamp((int)Math.Floor(lon + 180), 0, 359);

static List<(double Lat, double Lon)> LoadCities(string path) {
    using var document = JsonDocument.Parse(File.ReadAllText(path));
    return document.RootElement.GetProperty("rows").EnumerateArray()
        .Select(row => (row[4].GetDouble(), row[5].GetDouble())).ToList();
}

static string FindRepoRoot() {
    for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "WithinPrayer.slnx"))) return dir.FullName;
    throw new InvalidOperationException("Run from inside the repository.");
}

sealed record Node(string? Zone, Node[]? Children);
