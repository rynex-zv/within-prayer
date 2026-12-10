using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WithinPrayer.Core.Services;

/// <summary>
/// Label tables (<see cref="WebCatalog.Labels"/>, ~33 KB per language) are immutable, cached instances that many
/// projections embed (shell, Qibla, Tasbih, onboarding). Serializing them again on every call dominated the bridge
/// cost, above all in interpreted WebAssembly (a Qibla tap re-serialized 33 KB). The JSON of each instance is made
/// once and copied afterwards. The output is byte-for-byte what the serializer would write.
/// </summary>
public sealed class CachedLabelsJsonConverter : JsonConverter<IReadOnlyDictionary<string, string>> {
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<string, string>, byte[]> Cache = new();

    public override IReadOnlyDictionary<string, string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(ref reader);

    public override void Write(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> value, JsonSerializerOptions options) {
        // Only shared catalog instances are cached; any other dictionary is written normally.
        if (!IsSharedLabelTable(value)) {
            writer.WriteStartObject();
            foreach (var (key, text) in value) writer.WriteString(key, text);
            writer.WriteEndObject();
            return;
        }
        var json = Cache.GetValue(value, table => {
            using var stream = new MemoryStream();
            using (var inner = new Utf8JsonWriter(stream)) {
                inner.WriteStartObject();
                foreach (var (key, text) in table) inner.WriteString(key, text);
                inner.WriteEndObject();
            }
            return stream.ToArray();
        });
        writer.WriteRawValue(json, skipInputValidation: true);
    }

    private static bool IsSharedLabelTable(IReadOnlyDictionary<string, string> value) {
        foreach (var language in WebCatalog.Languages) {
            if (ReferenceEquals(WebCatalog.Labels(language.Code), value)) return true;
        }
        return false;
    }
}
