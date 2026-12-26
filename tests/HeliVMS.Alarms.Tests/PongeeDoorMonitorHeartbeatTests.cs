using HeliVMS.Devices.Pongee;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// Pongee 門禁輪詢的控制器／刷卡機心跳（§154）：輪詢成功或失敗怎麼變成在線／離線狀態、
/// 轉換時才寫稽核（不是每輪都寫）、恢復時清掉失敗次數與錯誤、未知回應與空白回應的分野。
/// </summary>
public sealed class PongeeDoorMonitorHeartbeatTests : IDisposable
{
    private sealed class ScriptedTransport : IPongeeTransport
    {
        public Func<string> Reply { get; set; } = () => "T\u000400";

        public int Calls { get; private set; }

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            Calls++;
            try
            {
                return Task.FromResult(Reply());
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

    private static readonly DateTime T0 = new(2026, 12, 26, 8, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly DoorEventRepository _events;
    private readonly AccessHeartbeatRepository _heartbeats;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;

    public PongeeDoorMonitorHeartbeatTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-pongee-hb-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
        _heartbeats = new AccessHeartbeatRepository(_store);
        _audit = new AuditLogRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static AccessDevice Device(long id = 1) =>
        new(id, "一樓門禁", "pongee_tcp", "192.168.1.50", 4001, 500, 2000, true);

    private static AccessDoor Door(long id, int address, bool enabled = true) =>
        new(id, 1, address, $"門{address}", "In", enabled);

    private PongeeDoorMonitor Monitor(
        IPongeeTransport transport,
        IReadOnlyList<AccessDoor>? doors = null,
        int missedThreshold = AccessHeartbeatPolicy.DefaultMissedThreshold,
        DateTime? now = null)
        => new(
            Device(),
            doors ?? [Door(1, 1)],
            transport,
            _events,
            heartbeats: _heartbeats,
            audit: _audit,
            missedThreshold: missedThreshold,
            clock: () => now ?? T0);

    private IReadOnlyList<AuditLogEntry> HeartbeatAudits(string action) =>
        _audit.List(new AuditLogQuery { Action = action });

    [Fact]
    public async Task 正常無資料回應會把控制器與刷卡機都標記在線且不寫稽核()
    {
        var transport = new ScriptedTransport();
        using var monitor = Monitor(transport);

        await monitor.PollOnceAsync();

        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.True(device.Online);
        Assert.Equal(0, device.Missed);
        Assert.Equal(T0, device.LastOkUtc);
        Assert.Equal(T0, device.LastAttemptUtc);
        Assert.Null(device.LastError);

        var door = _heartbeats.Get(AccessHeartbeatKind.Door, 1)!;
        Assert.True(door.Online);
        Assert.Equal(0, door.Missed);
        Assert.Equal(T0, door.LastOkUtc);

        // 第一次看到這台控制器與刷卡機＝各一筆上線稽核（只寫一次，不是每輪）。
        Assert.Equal(2, HeartbeatAudits("access.heartbeat.online").Count);
        Assert.Empty(HeartbeatAudits("access.heartbeat.offline"));
    }

    [Fact]
    public async Task 連續失敗達門檻才離線且只寫一次離線稽核()
    {
        var transport = new ScriptedTransport();
        using var monitor = Monitor(transport, missedThreshold: 3);
        await monitor.PollOnceAsync();
        Assert.True(_heartbeats.Get(AccessHeartbeatKind.Device, 1)!.Online);

        // 先成功在線，再開始逾時。
        transport.Reply = () => throw new TimeoutException("沒有回應");

        // 第一次失敗：仍在線（未達門檻 3），失敗次數 1。
        await monitor.PollOnceAsync();
        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.True(device.Online);
        Assert.Equal(1, device.Missed);
        Assert.Equal("沒有回應", device.LastError);

        // 退避跳過一輪，再失敗（missed=2），再跳過兩輪，再失敗（missed=3 → 離線）。
        for (var i = 0; i < 5; i++)
        {
            await monitor.PollOnceAsync();
        }

        device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.False(device.Online);
        Assert.Equal(3, device.Missed);
        Assert.Equal(T0, device.ChangedUtc);

        var door = _heartbeats.Get(AccessHeartbeatKind.Door, 1)!;
        Assert.False(door.Online);
        Assert.Equal(3, door.Missed);

        // 控制器與刷卡機各一筆離線稽核（不是每輪都寫）。
        Assert.Equal(2, HeartbeatAudits("access.heartbeat.offline").Count);

        // 再失敗幾次也不會重複寫稽核（轉換只發生一次）。
        for (var i = 0; i < 6; i++)
        {
            await monitor.PollOnceAsync();
        }

        Assert.Equal(2, HeartbeatAudits("access.heartbeat.offline").Count);
    }

    [Fact]
    public async Task 離線後恢復會寫上線稽核並清空失敗次數與錯誤()
    {
        var transport = new ScriptedTransport { Reply = () => throw new TimeoutException("沒有回應") };
        using var monitor = Monitor(transport, missedThreshold: 1);
        await monitor.PollOnceAsync();
        Assert.False(_heartbeats.Get(AccessHeartbeatKind.Device, 1)!.Online);

        Assert.Equal(2, HeartbeatAudits("access.heartbeat.offline").Count);
        Assert.Empty(HeartbeatAudits("access.heartbeat.online"));

        transport.Reply = () => "T\u000400";
        // 第一次呼叫會被退避跳過（失敗後 _skipRemaining=1），第二次才真的輪詢。
        await monitor.PollOnceAsync();
        await monitor.PollOnceAsync();

        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.True(device.Online);
        Assert.Equal(0, device.Missed);
        Assert.Null(device.LastError);
        Assert.Equal(T0, device.LastOkUtc);

        Assert.Equal(2, HeartbeatAudits("access.heartbeat.offline").Count);
        Assert.Equal(2, HeartbeatAudits("access.heartbeat.online").Count);
    }

    [Fact]
    public async Task 未知回應只讓刷卡機失敗控制器仍算在線()
    {
        var transport = new ScriptedTransport { Reply = () => "T\u000712" };
        using var monitor = Monitor(transport, missedThreshold: 3);

        await monitor.PollOnceAsync();

        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.True(device.Online);

        var door = _heartbeats.Get(AccessHeartbeatKind.Door, 1)!;
        Assert.False(door.Online);
        Assert.Equal(1, door.Missed);
        Assert.Contains("未知回應", door.LastError);
    }

    [Fact]
    public async Task 空白回應會讓控制器與刷卡機都記失敗()
    {
        var transport = new ScriptedTransport { Reply = () => string.Empty };
        using var monitor = Monitor(transport, missedThreshold: 3);

        await monitor.PollOnceAsync();

        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.False(device.Online);
        Assert.Equal(1, device.Missed);
        Assert.Equal("控制器沒有回應", device.LastError);

        var door = _heartbeats.Get(AccessHeartbeatKind.Door, 1)!;
        Assert.False(door.Online);
        Assert.Equal(1, door.Missed);
        Assert.Equal("控制器回應空白", door.LastError);
    }

    [Fact]
    public async Task 心跳離線會寫入事件中心事件並送通知()
    {
        var sent = new List<AlarmEventRecord>();
        var transport = new ScriptedTransport { Reply = () => throw new TimeoutException("沒有回應") };
        using var monitor = new PongeeDoorMonitor(
            Device(),
            [Door(1, 1)],
            transport,
            _events,
            heartbeats: _heartbeats,
            audit: _audit,
            missedThreshold: 1,
            clock: () => T0,
            alarmEvents: _alarmEvents,
            notify: sent.Add);

        await monitor.PollOnceAsync();

        var rows = _alarmEvents.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(1));
        Assert.Equal(2, rows.Count);
        var device = rows.Single(r => r.EventType == AccessHeartbeatAlarm.DeviceOffline);
        Assert.Equal(0, device.ChannelId);
        Assert.Contains("kind=device", device.Detail);
        Assert.Contains("id=1", device.Detail);
        Assert.Contains("name=", device.Detail);
        Assert.Contains("一樓門禁", device.Detail);
        Assert.Contains("state=offline", device.Detail);
        Assert.Contains("error=沒有回應", device.Detail);
        var door = rows.Single(r => r.EventType == AccessHeartbeatAlarm.DoorOffline);
        Assert.Contains("kind=door", door.Detail);

        Assert.Equal(2, sent.Count);
        Assert.All(sent, r => Assert.True(r.Id > 0));
        Assert.Contains(sent, r => r.EventType == AccessHeartbeatAlarm.DeviceOffline && r.Id == device.Id);
        Assert.Contains(sent, r => r.EventType == AccessHeartbeatAlarm.DoorOffline && r.Id == door.Id);
    }

    [Fact]
    public async Task 心跳恢復會寫入上線事件並送通知且不再重複()
    {
        var sent = new List<AlarmEventRecord>();
        var transport = new ScriptedTransport { Reply = () => throw new TimeoutException("沒有回應") };
        using var monitor = new PongeeDoorMonitor(
            Device(),
            [Door(1, 1)],
            transport,
            _events,
            heartbeats: _heartbeats,
            audit: _audit,
            missedThreshold: 1,
            clock: () => T0,
            alarmEvents: _alarmEvents,
            notify: sent.Add);
        await monitor.PollOnceAsync();
        Assert.Equal(2, sent.Count);

        transport.Reply = () => "T\u000400";
        // 第一次呼叫被退避跳過，第二次才真的輪詢。
        await monitor.PollOnceAsync();
        await monitor.PollOnceAsync();

        var rows = _alarmEvents.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(1));
        Assert.Equal(4, rows.Count);
        var deviceOnline = rows.Single(r => r.EventType == AccessHeartbeatAlarm.DeviceOnline);
        Assert.Contains("state=online", deviceOnline.Detail);
        Assert.DoesNotContain("error=", deviceOnline.Detail);
        Assert.Contains(rows, r => r.EventType == AccessHeartbeatAlarm.DoorOnline);
        Assert.Equal(4, sent.Count);
        Assert.Contains(sent, r => r.EventType == AccessHeartbeatAlarm.DeviceOnline && r.Id == deviceOnline.Id);

        // 後續成功輪詢不再產生事件或通知。
        await monitor.PollOnceAsync();
        Assert.Equal(4, _alarmEvents.ListByRange(null, T0.AddMinutes(-1), T0.AddMinutes(1)).Count);
        Assert.Equal(4, sent.Count);
    }

    [Fact]
    public async Task 通知回呼擲例外不會讓輪詢中斷且心跳仍記錄()
    {
        var logs = new List<string>();
        var transport = new ScriptedTransport { Reply = () => throw new TimeoutException("沒有回應") };
        using var monitor = new PongeeDoorMonitor(
            Device(),
            [Door(1, 1)],
            transport,
            _events,
            log: logs.Add,
            heartbeats: _heartbeats,
            audit: _audit,
            missedThreshold: 1,
            clock: () => T0,
            alarmEvents: _alarmEvents,
            notify: _ => throw new InvalidOperationException("通知平面掛了"));

        await monitor.PollOnceAsync();

        Assert.False(_heartbeats.Get(AccessHeartbeatKind.Device, 1)!.Online);
        Assert.Contains(logs, l => l.Contains("心跳事件寫入失敗"));
    }

    [Fact]
    public async Task 一道門有回應另一道門逾時時控制器仍算在線而該門記失敗()
    {
        var transport = new ScriptedTransport
        {
            Reply = () => throw new TimeoutException("沒有回應"),
        };
        // 位址 1 正常、位址 2 逾時：第一道門回應後，第二道門的例外不該把控制器判成離線。
        var calls = 0;
        transport.Reply = () =>
        {
            calls++;
            if (calls == 1)
            {
                return "T\u000400";
            }

            throw new TimeoutException("沒有回應");
        };

        using var monitor = Monitor(transport, doors: [Door(1, 1), Door(2, 2)], missedThreshold: 3);

        await monitor.PollOnceAsync();

        var device = _heartbeats.Get(AccessHeartbeatKind.Device, 1)!;
        Assert.True(device.Online);

        var door1 = _heartbeats.Get(AccessHeartbeatKind.Door, 1)!;
        Assert.True(door1.Online);

        var door2 = _heartbeats.Get(AccessHeartbeatKind.Door, 2)!;
        Assert.False(door2.Online);
        Assert.Equal(1, door2.Missed);
        Assert.Equal("沒有回應", door2.LastError);
    }
}
