using HeliVMS.Devices.Pongee;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 門禁的 DO 橋接（§88）：<c>io_ports.terminal_token</c>＝<c>access-door:{id}</c> 的 DO 埠
/// 送開門命令；放開（logicalOn=false）不重送；沒綁定或開門失敗只記原因不丟例外；
/// 路由器要把這種埠送到門禁寫入器，而不是 Modbus 線圈或攝影機繼電器。
/// </summary>
public class PongeeIoOutputWriterTests : IDisposable
{
    private sealed class ProbeWriter(Action<(long PortId, bool On)> onWrite) : IIoOutputWriter
    {
        public Task WriteAsync(long outputPortId, bool logicalOn, CancellationToken cancellationToken = default)
        {
            onWrite((outputPortId, logicalOn));
            return Task.CompletedTask;
        }
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly IoPortRepository _ports;
    private readonly List<long> _opened = [];
    private readonly List<string> _failures = [];

    public PongeeIoOutputWriterTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-io-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _ports = new IoPortRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private long AddDoorPort(long doorId) =>
        _ports.Add(
            0,
            IoPortKind.Do,
            1,
            "前門開門",
            IoPolarity.NormallyOpen,
            terminalToken: PongeeIoOutputWriter.TokenFor(doorId));

    private PongeeIoOutputWriter Writer(PongeeDoorOpenOutcome outcome = PongeeDoorOpenOutcome.Opened) =>
        new(
            _ports,
            (doorId, _) =>
            {
                _opened.Add(doorId);
                return Task.FromResult(new PongeeDoorOpenResult(outcome, "test"));
            },
            _failures.Add);

    [Fact]
    public void 綁定門的DO埠可以查到門的開門時間()
    {
        // §147：規則沒設 output_seconds 時，脈衝秒數由門的開門時間提供。
        var doorPort = AddDoorPort(12);
        var otherPort = _ports.Add(0, IoPortKind.Do, 2, "一般繼電器", IoPolarity.NormallyOpen);
        var writer = new PongeeIoOutputWriter(
            _ports,
            (doorId, _) => Task.FromResult(new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Opened, "test")),
            _failures.Add,
            doorId => doorId == 12 ? 30 : null);

        Assert.Equal(30, writer.OpenSecondsFor(doorPort));
        Assert.Null(writer.OpenSecondsFor(otherPort));
        Assert.Null(writer.OpenSecondsFor(999_999));
    }

    [Fact]
    public void 沒有注入開門時間查詢時綁定埠回空()
    {
        var doorPort = AddDoorPort(12);
        var writer = Writer();

        Assert.Null(writer.OpenSecondsFor(doorPort));
    }

    [Fact]
    public async Task 綁定access_door的DO埠會把開門命令送到對應的門()
    {
        var portId = AddDoorPort(12);
        var writer = Writer();

        await writer.WriteAsync(portId, true);

        Assert.Equal(new long[] { 12 }, _opened);
        Assert.Null(writer.LastError);
    }

    [Fact]
    public async Task logicalOn為false時不會送開門命令()
    {
        var portId = AddDoorPort(12);
        var writer = Writer();

        await writer.WriteAsync(portId, false);

        Assert.Empty(_opened);
        Assert.Null(writer.LastError);
    }

    [Fact]
    public async Task 沒有綁定門禁的埠會記下失敗原因而不是丟例外()
    {
        var portId = _ports.Add(0, IoPortKind.Do, 2, "未綁定", IoPolarity.NormallyOpen);
        var writer = Writer();

        await writer.WriteAsync(portId, true);

        Assert.Empty(_opened);
        Assert.NotNull(writer.LastError);
        Assert.Contains("access-door", writer.LastError!);
        Assert.Contains(_failures, f => f.Contains("access-door"));
    }

    [Fact]
    public async Task 開門失敗會記下原因()
    {
        var portId = AddDoorPort(12);
        var writer = Writer(PongeeDoorOpenOutcome.Timeout);

        await writer.WriteAsync(portId, true);

        Assert.Equal(new long[] { 12 }, _opened);
        Assert.Contains("Timeout", writer.LastError!);
    }

    [Fact]
    public async Task 路由會把門禁埠送到門禁寫入器而不是Modbus或攝影機()
    {
        var portId = AddDoorPort(12);
        var cameraWrites = new List<(long PortId, bool On)>();
        var modbusWrites = new List<(long PortId, bool On)>();
        var accessWrites = new List<(long PortId, bool On)>();
        var router = new RoutingIoOutputWriter(
            _ports,
            new ProbeWriter(w => cameraWrites.Add(w)),
            new ProbeWriter(w => modbusWrites.Add(w)),
            new ProbeWriter(w => accessWrites.Add(w)));

        await router.WriteAsync(portId, true);

        Assert.Equal(new[] { (portId, true) }, accessWrites);
        Assert.Empty(cameraWrites);
        Assert.Empty(modbusWrites);
    }

    [Fact]
    public void 解析門禁綁定字串只接受前綴與正整數門號()
    {
        Assert.True(PongeeIoOutputWriter.TryParseDoorId("access-door:12", out var id));
        Assert.Equal(12, id);
        Assert.True(PongeeIoOutputWriter.TryParseDoorId(" ACCESS-DOOR:7 ", out var upper));
        Assert.Equal(7, upper);
        Assert.False(PongeeIoOutputWriter.TryParseDoorId(null, out _));
        Assert.False(PongeeIoOutputWriter.TryParseDoorId("   ", out _));
        Assert.False(PongeeIoOutputWriter.TryParseDoorId("relay:12", out _));
        Assert.False(PongeeIoOutputWriter.TryParseDoorId("access-door:0", out _));
        Assert.False(PongeeIoOutputWriter.TryParseDoorId("access-door:abc", out _));
    }

    [Fact]
    public async Task 不存在的輸出埠與非DO埠都會記下失敗原因()
    {
        var diPort = _ports.Add(0, IoPortKind.Di, 3, "輸入端子", IoPolarity.NormallyOpen);
        var writer = Writer();

        await writer.WriteAsync(999_999, true);
        Assert.Contains("找不到輸出埠", writer.LastError!);

        await writer.WriteAsync(diPort, true);
        Assert.Contains("不是 DO 埠", writer.LastError!);
        Assert.Empty(_opened);
    }

    [Fact]
    public async Task 開門動作丟例外時會記下原因而不是丟出去()
    {
        var portId = AddDoorPort(12);
        var writer = new PongeeIoOutputWriter(
            _ports,
            (_, _) => throw new IOException("控制器斷線"),
            _failures.Add);

        await writer.WriteAsync(portId, true);

        Assert.Contains("控制器斷線", writer.LastError!);
        Assert.Contains(_failures, f => f.Contains("控制器斷線"));
    }

    [Fact]
    public async Task 呼叫端取消會被視為取消而不是記成開門失敗()
    {
        var portId = AddDoorPort(12);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var writer = new PongeeIoOutputWriter(
            _ports,
            (_, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(new PongeeDoorOpenResult(PongeeDoorOpenOutcome.Opened, "test"));
            },
            _failures.Add);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.WriteAsync(portId, true, cts.Token));

        Assert.Null(writer.LastError);
        Assert.Empty(_failures);
    }

}
