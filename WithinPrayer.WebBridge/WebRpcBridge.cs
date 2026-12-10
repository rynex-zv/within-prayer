using System.Runtime.InteropServices.JavaScript;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using System.Text.Json;
using WithinPrayer.Core.Services;

namespace WithinPrayer.WebBridge;

public static partial class WebRpcBridge {
    // Shared label tables are serialized once per language and copied afterwards (see CachedLabelsJsonConverter).
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new CachedLabelsJsonConverter() } };
    [JSExport]
    [SupportedOSPlatform("browser")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The WASM connector serializes Core RPC envelopes after preserving WithinPrayer.Core as a trimmer root.")]
    public static string Call(string method, string payloadJson) {
        return CallWithState("", method, payloadJson);
    }

    [JSExport]
    [SupportedOSPlatform("browser")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The deterministic WASM connector serializes its explicit execution envelope.")]
    public static string CallWithState(string stateJson, string method, string payloadJson) {
        try {
            using var payloadDocument = JsonDocument.Parse(string.IsNullOrWhiteSpace(payloadJson) ? "{}" : payloadJson);
            var result = WebCoreExecutionEngine.Execute(stateJson, method, payloadDocument.RootElement);
            // An unchanged state is not sent back: the host keeps its copy, and the response stays small.
            return JsonSerializer.Serialize(new { ok = true, data = result.Data, events = result.Events, state = result.StateChanged ? result.State : null }, JsonOptions);
        } catch (Exception ex) {
            return JsonSerializer.Serialize(new { ok = false, error = WebRpcErrorFormatter.Clean(ex.Message) }, JsonOptions);
        }
    }
}
