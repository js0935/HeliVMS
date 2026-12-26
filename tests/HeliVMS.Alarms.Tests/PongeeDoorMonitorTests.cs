using System.Text;
using HeliVMS.Devices.Pongee;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// Pongee 門禁輪詢器（§84）：<c>&lt;05&gt;DOaa</c> 讀到記錄就寫 <c>door_events</c>（保留 raw）、
/// <c>T&lt;04&gt;00</c> 就換下一道門、失敗只記日誌並退避。沒有實機，全部用假 transport 餵序列。
/// </summary>
public class PongeeDoorMonitorTests : IDisposable
{
    private sealed class FakeTransport : IPongeeTransport
    {
        private readonly Queue<Func<string>> _responses = new();

        public List<string> Requests { get; } = [];

        public void Enqueue(string line) => _responses.Enqueue(() => line);

        public void EnqueueFailure(Exception error) => _responses.Enqueue(() => throw error);

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Requests.Add(Encoding.ASCII.GetString(request));
            if (_responses.Count == 0)
            {
                return Task.FromResult("T\u000400");
            }

            var next = _responses.Dequeue();
            try
            {
                return Task.FromResult(next());
            }
            catch (Exception ex)
            {
                return Task.FromException<string>(ex);
            }
        }

        public void Dispose()
        {
        }
    }

    private sealed class BlockingTransport : IPongeeTransport
    {
        private readonly TaskCompletionSource<string> _reply = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => _reply.Task;

        public void Release(string line) => _reply.TrySetResult(line);

        public void Dispose()
        {
        }
    }

    private sealed class TrackingTransport : IPongeeTransport
    {
        public bool Disposed { get; private set; }

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromResult("T\u000400");

        public void Dispose() => Disposed = true;
    }

    private sealed class FixedParser(PongeeRecord record) : IPongeeRecordParser
    {
        public PongeeRecord Parse(string raw) => record;
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly DoorEventRepository _events;

    public PongeeDoorMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-pongee-monitor-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    private static AccessDevice Device(long id = 1) =>
        new(id, "一樓門禁", "pongee_tcp", "192.168.1.50", 4001, 500, 2000, true);

    private static AccessDoor Door(long id, int address, string direction = "In", bool enabled = true) =>
        new(id, 1, address, $"門{address}", direction, enabled);

    [Fact]
    public async Task 輪詢讀到刷卡記錄會寫進door_events並保留原始字串()
    {
        var transport = new FakeTransport();
        transport.Enqueue("REC-0001");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 3)], transport, _events);

        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(1, inserted);
        var row = _events.Query(new DoorEventQuery(DeviceId: 1)).Single();
        Assert.Equal("REC-0001", row.CardId);
        Assert.Equal("REC-0001", row.Raw);
        Assert.Equal("In", row.Direction);
        Assert.False(row.Granted);
        Assert.Equal("unparsed", row.Reason);
        Assert.Equal(new[] { "\u0005DO03", "\u0005DO03" }, transport.Requests);
    }

    [Fact]
    public async Task 無資料回應後會改問下一道門()
    {
        var transport = new FakeTransport();
        transport.Enqueue("T\u000400");
        transport.Enqueue("REC-0002");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1), Door(2, 2)], transport, _events);

        await monitor.PollOnceAsync();

        Assert.Equal(new[] { "\u0005DO01", "\u0005DO02", "\u0005DO02" }, transport.Requests);
    }

    [Fact]
    public async Task 同一筆重送在去重窗內只寫一筆()
    {
        var transport = new FakeTransport();
        transport.Enqueue("REC-DUP");
        transport.Enqueue("REC-DUP");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1)], transport, _events);

        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(1, inserted);
        Assert.Single(_events.Query(new DoorEventQuery(DeviceId: 1)));
    }

    [Fact]
    public async Task 讀取失敗會記下錯誤並退避跳過後續週期()
    {
        var logs = new List<string>();
        var transport = new FakeTransport();
        transport.EnqueueFailure(new TimeoutException("沒有回應"));
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1)], transport, _events, log: logs.Add);

        Assert.Equal(0, await monitor.PollOnceAsync());
        Assert.Contains(logs, l => l.Contains("讀取失敗"));
        var afterFailure = transport.Requests.Count;

        Assert.Equal(0, await monitor.PollOnceAsync());
        Assert.Equal(afterFailure, transport.Requests.Count);

        await monitor.PollOnceAsync();
        Assert.True(transport.Requests.Count > afterFailure);
    }

    [Fact]
    public async Task 未知狀態回應會記日誌並停止該門的輪詢()
    {
        var logs = new List<string>();
        var transport = new FakeTransport();
        transport.Enqueue("T\u000712");
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1)], transport, _events, log: logs.Add);

        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(0, inserted);
        Assert.Equal(new[] { "\u0005DO01" }, transport.Requests);
        Assert.Contains(logs, l => l.Contains("回應非刷卡記錄"));
    }

    [Fact]
    public async Task 輪詢進行中呼叫Dispose不會讓輪詢擲例外()
    {
        var transport = new BlockingTransport();
        var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1)], transport, _events);
        var polling = monitor.PollOnceAsync();
        await Task.Delay(50);

        monitor.Dispose();
        transport.Release("T\u000400");

        Assert.Equal(0, await polling);
    }

    [Fact]
    public void Dispose會釋放傳輸()
    {
        var transport = new TrackingTransport();
        var monitor = new PongeeDoorMonitor(Device(), [Door(1, 1)], transport, _events);

        monitor.Dispose();

        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task 注入記錄解析器時reason會是解析結果()
    {
        var transport = new FakeTransport();
        transport.Enqueue("ABCDEFG695L");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(
            Device(),
            [Door(1, 3)],
            transport,
            _events,
            parser: new PongeeRecordParser());

        await monitor.PollOnceAsync();

        var row = _events.Query(new DoorEventQuery(DeviceId: 1)).Single();
        Assert.Equal(PongeeRecordParser.ReasonOk, row.Reason);
        Assert.Equal("ABCDEFG695L", row.Raw);
    }

    [Fact]
    public async Task 注入記錄解析器但找不到標記時reason為no_marker()
    {
        var transport = new FakeTransport();
        transport.Enqueue("ABCDEFGXYZ");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(
            Device(),
            [Door(1, 3)],
            transport,
            _events,
            parser: new PongeeRecordParser());

        await monitor.PollOnceAsync();

        var row = _events.Query(new DoorEventQuery(DeviceId: 1)).Single();
        Assert.Equal(PongeeRecordParser.ReasonNoMarker, row.Reason);
        Assert.Equal("ABCDEFGXYZ", row.Raw);
    }

    [Fact]
    public async Task 刷卡事件新增時會引發EventInserted且去重不重複引發()
    {
        var raised = new List<DoorEvent>();
        var transport = new FakeTransport();
        transport.Enqueue("REC-0001");
        transport.Enqueue("T\u000400");
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 3)], transport, _events);
        monitor.EventInserted += (_, e) => raised.Add(e);

        await monitor.PollOnceAsync();

        var first = Assert.Single(raised);
        Assert.Equal("REC-0001", first.CardId);
        Assert.Equal("REC-0001", first.Raw);
        Assert.Equal(1, first.DeviceId);
        Assert.Equal(1, first.DoorId);
        Assert.Equal("In", first.Direction);
        Assert.True(first.Id > 0);

        // 去重窗內的重送不會再引發事件（不重複截圖／書籤）。
        transport.Enqueue("REC-0001");
        transport.Enqueue("T\u000400");
        await monitor.PollOnceAsync();
        Assert.Single(raised);

        // 無資料回應不會引發事件。
        transport.Enqueue("T\u000400");
        await monitor.PollOnceAsync();
        Assert.Single(raised);
    }

    [Fact]
    public async Task 停用的門不會被輪詢()
    {
        var transport = new FakeTransport();
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 5, enabled: false)], transport, _events);

        await monitor.PollOnceAsync();

        Assert.Empty(transport.Requests);
    }

    [Fact]
    public async Task 解析器給的方向與放行會寫進事件()
    {
        var transport = new FakeTransport();
        transport.Enqueue("RAW-OUT");
        transport.Enqueue("T\u000400");
        var parser = new FixedParser(new PongeeRecord("RAW-OUT", "C-77", "Out", true, "ok", true));
        using var monitor = new PongeeDoorMonitor(Device(), [Door(1, 4)], transport, _events, parser);

        await monitor.PollOnceAsync();

        var row = _events.Query(new DoorEventQuery(DeviceId: 1)).Single();
        Assert.Equal("C-77", row.CardId);
        Assert.Equal("Out", row.Direction);
        Assert.True(row.Granted);
        Assert.Equal("ok", row.Reason);
        Assert.Equal("RAW-OUT", row.Raw);
    }
}
