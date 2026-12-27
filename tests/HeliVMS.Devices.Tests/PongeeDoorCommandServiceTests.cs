using System.Text;
using HeliVMS.Devices.Pongee;

namespace HeliVMS.Devices.Tests;

/// <summary>
/// 遠端開門（§85）：<c>&lt;06&gt;DOaa</c> 送出去，只有 <c>T&lt;06&gt;00</c> 才算成功；
/// 停用的門／控制器連封包都不該送。失敗一律回結果、不丟例外（API 要轉成明確狀態碼）。
/// </summary>
public class PongeeDoorCommandServiceTests
{
    private sealed class StubTransport(string? line, Exception? error) : IPongeeTransport
    {
        public List<string> Requests { get; } = [];

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Requests.Add(Encoding.ASCII.GetString(request));
            return error is null ? Task.FromResult(line!) : Task.FromException<string>(error);
        }

        public void Dispose()
        {
        }
    }

    private static PongeeDoorTarget Door(bool enabled = true, int address = 12) =>
        new(7, "前門", enabled, 3, address);

    private static PongeeDeviceEndpoint Device(bool enabled = true) =>
        new(3, "一樓門禁", enabled, "192.168.1.50", 4001, 2000);

    private static (PongeeDoorCommandService Service, StubTransport Transport) Build(
        string? line = null,
        Exception? error = null,
        bool doorEnabled = true,
        bool deviceEnabled = true)
    {
        var transport = new StubTransport(line, error);
        var service = new PongeeDoorCommandService(
            id => id == 7 ? Door(doorEnabled) : null,
            id => id == 3 ? Device(deviceEnabled) : null,
            (_, _) => transport);
        return (service, transport);
    }

    [Fact]
    public async Task 開門成功只在控制器回T06時算成功()
    {
        var (service, transport) = Build("T\u000612");

        var result = await service.OpenDoorAsync(7);

        Assert.True(result.Opened);
        Assert.Equal(PongeeDoorOpenOutcome.Opened, result.Outcome);
        Assert.Equal(new[] { "\u0006DO12" }, transport.Requests);
    }

    [Fact]
    public async Task 開門結果會帶出門的開門時間()
    {
        // §148：結果帶回門的開門時間，API／UI 才能顯示「將於 N 秒後復歸」。
        var transport = new StubTransport("T\u000612", null);
        var service = new PongeeDoorCommandService(
            id => id == 7 ? new PongeeDoorTarget(7, "前門", true, 3, 12, 30) : null,
            id => id == 3 ? Device() : null,
            (_, _) => transport);

        var result = await service.OpenDoorAsync(7);

        Assert.True(result.Opened);
        Assert.Equal(30, result.OpenSeconds);
    }

    [Fact]
    public async Task 找不到門時開門時間為零()
    {
        var (service, _) = Build();

        var result = await service.OpenDoorAsync(999);

        Assert.Equal(PongeeDoorOpenOutcome.DoorNotFound, result.Outcome);
        Assert.Equal(0, result.OpenSeconds);
    }

    [Fact]
    public async Task 控制器回無資料不算開門成功()
    {
        var (service, _) = Build("T\u000400");

        var result = await service.OpenDoorAsync(7);

        Assert.False(result.Opened);
        Assert.Equal(PongeeDoorOpenOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public async Task 控制器回未知狀態不算開門成功()
    {
        var (service, _) = Build("T\u000712");

        var result = await service.OpenDoorAsync(7);

        Assert.False(result.Opened);
        Assert.Equal(PongeeDoorOpenOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public async Task 找不到門回報找不到而不是丟例外()
    {
        var (service, _) = Build("T\u000600");

        var result = await service.OpenDoorAsync(999);

        Assert.Equal(PongeeDoorOpenOutcome.DoorNotFound, result.Outcome);
    }

    [Fact]
    public async Task 門停用時不會送出任何封包()
    {
        var transport = new StubTransport("T\u000600", null);
        var service = new PongeeDoorCommandService(
            _ => Door(enabled: false),
            _ => Device(),
            (_, _) => throw new InvalidOperationException("停用的門不該建立傳輸"));

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.DoorDisabled, result.Outcome);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task 控制器停用時不會送出任何封包()
    {
        var service = new PongeeDoorCommandService(
            _ => Door(),
            _ => Device(enabled: false),
            (_, _) => throw new InvalidOperationException("停用的控制器不該建立傳輸"));

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.DeviceDisabled, result.Outcome);
    }

    [Fact]
    public async Task 控制器逾時回報逾時()
    {
        var (service, _) = Build(error: new TimeoutException("沒有回應"));

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.Timeout, result.Outcome);
    }

    [Fact]
    public async Task 控制器斷線回報離線()
    {
        var (service, _) = Build(error: new IOException("連線被關閉"));

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.Offline, result.Outcome);
    }

    [Fact]
    public async Task 互鎖阻擋時不送封包並回明確結果()
    {
        var transport = new StubTransport("T\u000612", null);
        var created = 0;
        var service = new PongeeDoorCommandService(
            id => id == 7 ? new PongeeDoorTarget(7, "前門", true, 3, 12, 5) : null,
            id => id == 3 ? Device() : null,
            (_, _) => { created++; return transport; },
            interlockCheck: _ => new PongeeInterlockBlock(9, "後門", 12));

        var result = await service.OpenDoorAsync(7);

        Assert.False(result.Opened);
        Assert.Equal(PongeeDoorOpenOutcome.InterlockBlocked, result.Outcome);
        Assert.Equal(5, result.OpenSeconds);
        Assert.Contains("後門", result.Message);
        Assert.Contains("12", result.Message);
        Assert.Equal(0, created);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task 開門成功才記錄開門狀態()
    {
        var opened = new List<(long DoorId, DateTime At, int Seconds)>();
        var at = new DateTime(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
        var service = new PongeeDoorCommandService(
            id => id == 7 ? new PongeeDoorTarget(7, "前門", true, 3, 12, 30) : null,
            id => id == 3 ? Device() : null,
            (_, _) => new StubTransport("T\u000612", null),
            interlockCheck: _ => null,
            onOpened: (id, t, seconds) => opened.Add((id, t, seconds)),
            clock: () => at);

        var result = await service.OpenDoorAsync(7);

        Assert.True(result.Opened);
        var record = Assert.Single(opened);
        Assert.Equal(7, record.DoorId);
        Assert.Equal(at, record.At);
        Assert.Equal(30, record.Seconds);
    }

    [Fact]
    public async Task 開門被拒時不記錄開門狀態()
    {
        var opened = new List<(long, DateTime, int)>();
        var service = new PongeeDoorCommandService(
            id => id == 7 ? Door() : null,
            id => id == 3 ? Device() : null,
            (_, _) => new StubTransport("T\u000400", null),
            onOpened: (id, t, seconds) => opened.Add((id, t, seconds)));

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.Rejected, result.Outcome);
        Assert.Empty(opened);
    }

    [Fact]
    public async Task 門位址超出範圍時不送封包並回門不存在()
    {
        var transport = new StubTransport("T\u000612", null);
        var service = new PongeeDoorCommandService(
            id => id == 7 ? new PongeeDoorTarget(7, "前門", true, 3, 100, 30) : null,
            id => id == 3 ? Device() : null,
            (_, _) => transport);

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.DoorNotFound, result.Outcome);
        Assert.Contains("位址 100", result.Message);
        Assert.Equal(30, result.OpenSeconds);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task 找不到所屬控制器時不送封包並回裝置不存在()
    {
        var transport = new StubTransport("T\u000612", null);
        var service = new PongeeDoorCommandService(
            id => id == 7 ? Door() : null,
            _ => null,
            (_, _) => transport);

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.DeviceNotFound, result.Outcome);
        Assert.Contains("找不到門「前門」所屬的控制器", result.Message);
        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task 控制器回應空白內容時回拒絕()
    {
        var (service, _) = Build(string.Empty);

        var result = await service.OpenDoorAsync(7);

        Assert.Equal(PongeeDoorOpenOutcome.Rejected, result.Outcome);
        Assert.Contains("沒有回應內容", result.Message);
    }

    [Fact]
    public async Task 已取消的權杖會把取消例外往外拋()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var (service, _) = Build(error: new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.OpenDoorAsync(7, cts.Token));
    }
}
