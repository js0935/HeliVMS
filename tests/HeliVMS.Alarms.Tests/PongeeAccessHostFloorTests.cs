using HeliVMS.Devices.Pongee;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 樓層權限接進實際刷卡流程（§276）：門綁了樓層群組且群組有對應樓層時，刷卡事件若卡號在群組樓層
/// 沒有任何通行權限，補寫一筆 floor-not-permitted 拒絕事件＋事件中心事件（access_floor_denied）並通知。
/// </summary>
public sealed class PongeeAccessHostFloorTests : IDisposable
{
    private sealed class FixedParser(PongeeRecord record) : IPongeeRecordParser
    {
        public PongeeRecord Parse(string raw) => record;
    }

    private sealed class SequenceTransport(params string[] lines) : IPongeeTransport
    {
        private readonly Queue<string> _lines = new(lines);

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromResult(_lines.Count > 0 ? _lines.Dequeue() : "T\u000400");

        public void Dispose()
        {
        }
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessElevatorRepository _elevators;
    private readonly AccessElevatorRelayRepository _elevatorRelays;
    private readonly AccessCardFloorRepository _cardFloors;
    private readonly DoorEventRepository _events;

    public PongeeAccessHostFloorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-host-floor-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _elevators = new AccessElevatorRepository(_store);
        _elevatorRelays = new AccessElevatorRelayRepository(_store);
        _cardFloors = new AccessCardFloorRepository(_store);
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private long SeedDoor(string elevatorNo, int[] groupRelays)
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 3, "前門");
        _elevators.AddElevator(elevatorNo, "一樓梯");
        Assert.True(_elevators.SetDoorElevator(doorId, elevatorNo));
        _elevatorRelays.ReplaceForElevator(elevatorNo, groupRelays);
        return doorId;
    }

    [Fact]
    public async Task 無群組樓層權限時補寫拒絕事件與事件中心並通知()
    {
        var doorId = SeedDoor("E1", [3, 5]);
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
            recordParser: new PongeeRecordParser(),
            notifications: notifications);
        host.RefreshAndStart();

        await host.GetMonitor(1)!.PollOnceAsync();

        var rows = _events.Query(new DoorEventQuery(DoorId: (int)doorId));
        Assert.Equal(2, rows.Count);
        var denied = Assert.Single(rows, r => r.Reason == AccessDecision.CodeFloorNotPermitted);
        Assert.False(denied.Granted);
        Assert.Equal("ABCDEFG695L", denied.CardId);

        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        var floorEvent = Assert.Single(events, e => e.EventType == EventTaxonomy.AccessFloorDenied);
        Assert.Equal(0, floorEvent.ChannelId);
        Assert.Contains($"kind=floor;doorId={doorId};name=前門;cardNo=ABCDEFG695L;group=E1", floorEvent.Detail);
        Assert.Equal(3, notifications.PendingCount);
    }

    [Fact]
    public async Task 卡有群組內任一樓層權限時不寫拒絕事件()
    {
        var doorId = SeedDoor("E1", [3, 5]);
        _cardFloors.Set("ABCDEFG695L", 5, enabled: true);
        using var notifications = new NotificationService(_store, interval: TimeSpan.FromMinutes(10));
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
            recordParser: new PongeeRecordParser(),
            notifications: notifications);
        host.RefreshAndStart();

        await host.GetMonitor(1)!.PollOnceAsync();

        var rows = _events.Query(new DoorEventQuery(DoorId: (int)doorId));
        Assert.Single(rows);
        Assert.DoesNotContain(rows, r => r.Reason == AccessDecision.CodeFloorNotPermitted);
        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        Assert.DoesNotContain(events, e => e.EventType == EventTaxonomy.AccessFloorDenied);
        Assert.Equal(2, notifications.PendingCount);
    }

    [Fact]
    public async Task 門沒綁樓層群組或群組沒對應樓層時不檢查樓層()
    {
        // 情況一：門沒綁樓層群組。
        var deviceId = _devices.Add("二樓門禁", "192.168.1.51");
        var doorId = _doors.Add(deviceId, 1, "後門");
        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
                   recordParser: new PongeeRecordParser()))
        {
            host.RefreshAndStart();
            await host.GetMonitor(deviceId)!.PollOnceAsync();
        }

        Assert.Single(_events.Query(new DoorEventQuery(DoorId: (int)doorId)));
        Assert.DoesNotContain(
            _events.Query(new DoorEventQuery(DoorId: (int)doorId)),
            r => r.Reason == AccessDecision.CodeFloorNotPermitted);

        // 情況二：門綁了群組但群組沒有對應樓層。
        var secondDevice = _devices.Add("三樓門禁", "192.168.1.52");
        var secondDoor = _doors.Add(secondDevice, 2, "側門");
        _elevators.AddElevator("E2", "二樓梯");
        _elevators.SetDoorElevator(secondDoor, "E2");
        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
                   recordParser: new PongeeRecordParser()))
        {
            host.RefreshAndStart();
            await host.GetMonitor(secondDevice)!.PollOnceAsync();
        }

        Assert.Single(_events.Query(new DoorEventQuery(DoorId: (int)secondDoor)));
        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        Assert.DoesNotContain(events, e => e.EventType == EventTaxonomy.AccessFloorDenied);
    }

    [Fact]
    public async Task 樓層群組沒設繼電器時刷卡不擋樓層()
    {
        var doorId = SeedDoor("E3", []);
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
            recordParser: new PongeeRecordParser());
        host.RefreshAndStart();

        await host.GetMonitor(1)!.PollOnceAsync();

        Assert.DoesNotContain(
            _events.Query(new DoorEventQuery(DoorId: (int)doorId)),
            r => r.Reason == AccessDecision.CodeFloorNotPermitted);
    }

    [Fact]
    public async Task 刷卡事件的門已被刪除時不擋樓層()
    {
        var doorId = SeedDoor("E1", [3, 5]);
        using var host = new PongeeAccessHost(
            _store,
            (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
            recordParser: new PongeeRecordParser());
        host.RefreshAndStart();
        _store.Execute("PRAGMA foreign_keys=OFF;");
        try
        {
            _doors.Delete(doorId);
        }
        finally
        {
            _store.Execute("PRAGMA foreign_keys=ON;");
        }

        await host.GetMonitor(1)!.PollOnceAsync();

        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        Assert.DoesNotContain(events, e => e.EventType == EventTaxonomy.AccessFloorDenied);
    }

    [Fact]
    public async Task 樓層權限不足時會寫日誌且樓層檢查例外只記日誌不影響事件()
    {
        var doorId = SeedDoor("E1", [3, 5]);
        var logs = new List<string>();
        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("ABCDEFG695L", "T\u000400"),
                   recordParser: new PongeeRecordParser())
               {
                   Log = logs.Add,
               })
        {
            host.RefreshAndStart();
            await host.GetMonitor(1)!.PollOnceAsync();
        }

        Assert.Contains(logs, l => l.Contains("樓層權限不足"));
        Assert.Contains(
            _events.Query(new DoorEventQuery(DoorId: (int)doorId)),
            r => r.Reason == AccessDecision.CodeFloorNotPermitted);

        // 事件表被移除時樓層檢查會丟例外：只記日誌，前面的事件仍已寫入。
        _store.Execute("DROP TABLE alarm_events;");
        var failedLogs = new List<string>();
        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("HIJKLMN695M", "T\u000400"),
                   recordParser: new PongeeRecordParser())
               {
                   Log = failedLogs.Add,
               })
        {
            host.RefreshAndStart();
            await host.GetMonitor(1)!.PollOnceAsync();
        }

        Assert.Contains(failedLogs, l => l.Contains("樓層權限檢查例外"));
        Assert.Contains(
            _events.Query(new DoorEventQuery(DoorId: (int)doorId)),
            r => r.Reason == AccessDecision.CodeFloorNotPermitted);
    }

    [Fact]
    public async Task 非刷卡或無卡號事件不檢查樓層()
    {
        var doorId = SeedDoor("E1", [3, 5]);
        var deviceId = _doors.Get(doorId)!.DeviceId;
        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("ANY", "T\u000400"),
                   recordParser: new FixedParser(new PongeeRecord(
                       "ANY", "ABCDEFG695L", string.Empty, false, "denied", true))))
        {
            host.RefreshAndStart();
            await host.GetMonitor(deviceId)!.PollOnceAsync();
        }

        using (var host = new PongeeAccessHost(
                   _store,
                   (_, _) => new SequenceTransport("ANY", "T\u000400"),
                   recordParser: new FixedParser(new PongeeRecord(
                       "ANY", string.Empty, string.Empty, true, PongeeRecordParser.ReasonOk, true))))
        {
            host.RefreshAndStart();
            await host.GetMonitor(deviceId)!.PollOnceAsync();
        }

        Assert.DoesNotContain(
            _events.Query(new DoorEventQuery(DoorId: (int)doorId)),
            r => r.Reason == AccessDecision.CodeFloorNotPermitted);
        var events = new AlarmEventRepository(_store).ListByRange(
            null,
            DateTime.UtcNow.AddMinutes(-5),
            DateTime.UtcNow.AddMinutes(5));
        Assert.DoesNotContain(events, e => e.EventType == EventTaxonomy.AccessFloorDenied);
    }
}
