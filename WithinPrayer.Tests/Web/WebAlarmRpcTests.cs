using System.Text.Json;
using WithinPrayer.Core.Services;

namespace WithinPrayer.Tests.Web;

public sealed class WebAlarmRpcTests {
    [Fact]
    public void ContractExportsAlarmMethods() {
        Assert.Contains("alarm.getSnapshot", WebContractExporter.RpcMethods);
        Assert.Contains("alarm.snooze", WebContractExporter.RpcMethods);
        Assert.Contains("alarm.stop", WebContractExporter.RpcMethods);
    }

    [Theory]
    [InlineData("alarm.getSnapshot")]
    [InlineData("alarm.snooze")]
    [InlineData("alarm.stop")]
    public void StandaloneWebReturnsInactiveAlarmSnapshot(string method) {
        using var payload = JsonDocument.Parse("{}");
        var result = new WebCoreRpcDispatcher().Dispatch(method, payload.RootElement);
        var snapshot = JsonSerializer.SerializeToElement(result);

        Assert.False(snapshot.GetProperty("isActive").GetBoolean());
        Assert.False(snapshot.GetProperty("canSnooze").GetBoolean());
        // The alarm page's texts come from the interface's own language file, not from the snapshot.
        Assert.False(snapshot.TryGetProperty("labels", out _));
    }
}
