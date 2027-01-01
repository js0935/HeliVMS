using System.Text;
using HeliVMS.Devices.Pongee;
using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §442 IO→門禁接線：DI 狀態注入（模擬 Modbus 不可用）餵門狀態機、出口按鈕開門、
/// 門磁開關／門未關／防拆事件進觸發引擎、火警 DI 觸發緊急全開、active_low，
/// 以及 PongeeDoorMonitor 寫入後發佈到事件匯流排。
/// </summary>
public sealed class AccessDoorIoMonitorTests : IDisposable
{
    private static readonly DateTime T0 = new(2027, 1, 2, 11, 0, 0, DateTimeKind.Utc);

    private sealed class FakeTransport : IPongeeTransport
    {
        private readonly Queue<string> _responses = new();

        public void Enqueue(string line) => _responses.Enqueue(line);

        public Task<string> ExchangeAsync(byte[] request, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromResult(_responses.Count == 0 ? "T\u000400" : _responses.Dequeue());

        public void Dispose()
        {
        }
    }

    private sealed class FixedParser(PongeeRecord record) : IPongeeRecordParser
    {
        public PongeeRecord Parse(string raw) => record;
    }

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDoorIoRepository _links;
    private readonly AccessIoTriggerRepository _triggers;
    private readonly IoRepository _io;
    private readonly IoPortRepository _ports;
    private readonly List<long> _opened = [];
    private readonly List<string> _logs = [];
    private long _doorId;
    private int _nextIndex = 1;

    public AccessDoorIoMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-doorio-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _links = new AccessDoorIoRepository(_store);
        _triggers = new AccessIoTriggerRepository(_store);
        _io = new IoRepository(_store);
        _ports = new IoPortRepository(_store);
        _doorId = CreateDoor();
    }

    public void Dispose()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch
        {
            // 暫存檔刪不掉不影響測試結果。
        }
    }

    private long CreateDoor(string name = "大門")
    {
        var device = new AccessDeviceRepository(_store).Add("控制器", "127.0.0.1");
        return new AccessDoorRepository(_store).Add(device, _nextIndex++, name);
    }

    private (int ChannelId, int PortId) CreateDiPort(string name = "DI")
    {
        var deviceId = _io.AddDevice("模組", "127.0.0.1");
        var channelId = _io.AddChannel(deviceId, "DI", _nextIndex++, name);
        IoPortMirror.Sync(_io, _ports);
        var port = _ports.FindByIoChannel(channelId);
        Assert.NotNull(port);
        return (channelId, (int)port!.Id);
    }

    private int CreateDoChannel(string name = "DO")
    {
        var deviceId = _io.AddDevice("模組", "127.0.0.1");
        return _io.AddChannel(deviceId, "DO", _nextIndex++, name);
    }

    private AccessIoTriggerEngine CreateEngine()
        => new(_store, (_, _) => Task.FromResult(true), log: _logs.Add);

    private AccessDoorIoMonitor CreateMonitor(
        AccessIoTriggerEngine? engine = null,
        AccessEmergencyService? emergency = null,
        int heldSeconds = AccessDoorIoStateMachine.DefaultHeldSeconds,
        int tamperWindowSeconds = AccessDoorIoStateMachine.DefaultTamperWindowSeconds)
        => new(
            _store,
            (doorId, _) =>
            {
                _opened.Add(doorId);
                return Task.FromResult(true);
            },
            engine,
            emergency,
            _logs.Add,
            heldSeconds,
            tamperWindowSeconds);

    private static Dictionary<int, bool> Di(params (int PortId, bool Value)[] states)
        => states.ToDictionary(s => s.PortId, s => s.Value);

    [Fact]
    public async Task 出口按鈕DI上升沿會呼叫開門而下降沿不會()
    {
        var (channelId, exitPort) = CreateDiPort("出口按鈕");
        _links.Set(_doorId, "exit_button", exitPort, channelId);
        using var monitor = CreateMonitor();

        await monitor.PollAsync(Di((exitPort, false)), T0);
        Assert.Empty(_opened);

        var pressed = await monitor.PollAsync(Di((exitPort, true)), T0.AddSeconds(1));
        Assert.Equal(new[] { _doorId }, _opened.ToArray());
        Assert.Contains(pressed, e => e.Type == DoorIoEventType.ExitButton);

        await monitor.PollAsync(Di((exitPort, false)), T0.AddSeconds(2));
        Assert.Single(_opened);
        await monitor.PollAsync(Di((exitPort, true)), T0.AddSeconds(3));
        Assert.Equal(2, _opened.Count);
    }

    [Fact]
    public async Task 門磁DI上升沿與下降沿會發出門開與門關事件並送進觸發引擎()
    {
        var (channelId, sensorPort) = CreateDiPort("門磁");
        var doChannel = CreateDoChannel();
        _links.Set(_doorId, "door_sensor", sensorPort, channelId);
        _triggers.Add("門開亮燈", _doorId, "door_open", "pulse", null, doChannel, pulseSeconds: 1);
        _triggers.Add("門關熄燈", _doorId, "door_closed", "off", null, doChannel);
        using var engine = CreateEngine();
        using var monitor = CreateMonitor(engine);

        var opened = await monitor.PollAsync(Di((sensorPort, true)), T0);
        Assert.Contains(opened, e => e.Type == DoorIoEventType.DoorOpen);
        Assert.Equal(1, engine.PendingCount);

        var closed = await monitor.PollAsync(Di((sensorPort, false)), T0.AddSeconds(5));
        Assert.Contains(closed, e => e.Type == DoorIoEventType.DoorClosed);
        Assert.Equal(2, engine.PendingCount);
    }

    [Fact]
    public async Task 門開超過門檻只發一次門未關事件()
    {
        var (channelId, sensorPort) = CreateDiPort("門磁");
        var doChannel = CreateDoChannel();
        _links.Set(_doorId, "door_sensor", sensorPort, channelId);
        _triggers.Add("門未關警報", _doorId, "door_held", "pulse", null, doChannel, pulseSeconds: 2);
        using var engine = CreateEngine();
        using var monitor = CreateMonitor(engine, heldSeconds: 60);

        await monitor.PollAsync(Di((sensorPort, true)), T0);
        var before = await monitor.PollAsync(Di((sensorPort, true)), T0.AddSeconds(59));
        Assert.DoesNotContain(before, e => e.Type == DoorIoEventType.DoorHeld);

        var atThreshold = await monitor.PollAsync(Di((sensorPort, true)), T0.AddSeconds(60));
        Assert.Single(atThreshold, e => e.Type == DoorIoEventType.DoorHeld);
        Assert.Equal(60, atThreshold.First(e => e.Type == DoorIoEventType.DoorHeld).OpenSeconds);

        var later = await monitor.PollAsync(Di((sensorPort, true)), T0.AddSeconds(75));
        Assert.DoesNotContain(later, e => e.Type == DoorIoEventType.DoorHeld);
    }

    [Fact]
    public async Task 未經授權開門會產生tamper而先按出口按鈕不算()
    {
        var (channelId, sensorPort) = CreateDiPort("門磁");
        var (exitChannel, exitPort) = CreateDiPort("出口按鈕");
        _links.Set(_doorId, "door_sensor", sensorPort, channelId);
        _links.Set(_doorId, "exit_button", exitPort, exitChannel);

        using (var unauth = CreateMonitor())
        {
            var events = await unauth.PollAsync(Di((sensorPort, true)), T0);
            Assert.Contains(events, e => e.Type == DoorIoEventType.Tamper);
        }

        var door2 = CreateDoor("側門");
        var (sensor2Channel, sensor2Port) = CreateDiPort("側門門磁");
        var (exit2Channel, exit2Port) = CreateDiPort("側門按鈕");
        _links.Set(door2, "door_sensor", sensor2Port, sensor2Channel);
        _links.Set(door2, "exit_button", exit2Port, exit2Channel);

        using var authorized = CreateMonitor();
        await authorized.PollAsync(Di((exit2Port, true)), T0);
        var opened = await authorized.PollAsync(Di((exit2Port, false), (sensor2Port, true)), T0.AddSeconds(2));
        Assert.Contains(opened, e => e.Type == DoorIoEventType.DoorOpen && e.DoorId == door2);
        Assert.DoesNotContain(opened, e => e.Type == DoorIoEventType.Tamper);
    }

    [Fact]
    public async Task activeLow的門磁在DI下降沿才算門開()
    {
        var (channelId, sensorPort) = CreateDiPort("NC 門磁");
        _links.Set(_doorId, "door_sensor", sensorPort, channelId, activeLow: true);
        using var monitor = CreateMonitor();

        var idle = await monitor.PollAsync(Di((sensorPort, true)), T0);
        Assert.Empty(idle);

        var opened = await monitor.PollAsync(Di((sensorPort, false)), T0.AddSeconds(1));
        Assert.Contains(opened, e => e.Type == DoorIoEventType.DoorOpen);

        var closed = await monitor.PollAsync(Di((sensorPort, true)), T0.AddSeconds(3));
        Assert.Contains(closed, e => e.Type == DoorIoEventType.DoorClosed);
        Assert.Equal(2, closed.First(e => e.Type == DoorIoEventType.DoorClosed).OpenSeconds);
    }

    [Fact]
    public async Task 火警DI上升沿會觸發緊急全開()
    {
        var door2 = CreateDoor("側門");
        var (channelId, firePort) = CreateDiPort("火警 DI");
        _triggers.Add("火警全開", null, "emergency", "on", firePort, channelId, cardMatch: "all");
        var emergency = new AccessEmergencyService(
            _store,
            (doorId, _) =>
            {
                _opened.Add(doorId);
                return Task.FromResult(true);
            });
        using var monitor = CreateMonitor(emergency: emergency);

        await monitor.PollAsync(Di((firePort, false)), T0);
        Assert.Empty(_opened);

        await monitor.PollAsync(Di((firePort, true)), T0.AddSeconds(1));
        Assert.Contains(_doorId, _opened);
        Assert.Contains(door2, _opened);
        Assert.Single(emergency.ListActive());

        // 持續為 true 不會重複觸發（邊緣偵測）：緊急全開只被呼叫一次。
        await monitor.PollAsync(Di((firePort, true)), T0.AddSeconds(2));
        Assert.Equal(2, _opened.Count);
        Assert.Single(_logs, line => line.Contains("火警 DI", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 重新載入會讀到新增的門接點()
    {
        using var monitor = CreateMonitor();
        Assert.Equal(0, monitor.DoorCount);

        var (channelId, sensorPort) = CreateDiPort("門磁");
        _links.Set(_doorId, "door_sensor", sensorPort, channelId);
        monitor.Reload();

        Assert.Equal(1, monitor.DoorCount);
        var events = await monitor.PollAsync(Di((sensorPort, true)), T0);
        Assert.Contains(events, e => e.Type == DoorIoEventType.DoorOpen);
    }

    [Fact]
    public async Task 沒有注入開門委派時出口按鈕只記日誌不會丟例外()
    {
        var (channelId, exitPort) = CreateDiPort("出口按鈕");
        _links.Set(_doorId, "exit_button", exitPort, channelId);
        using var monitor = new AccessDoorIoMonitor(_store, log: _logs.Add);

        var events = await monitor.PollAsync(Di((exitPort, true)), T0);

        Assert.Contains(events, e => e.Type == DoorIoEventType.ExitButton);
        Assert.Contains(_logs, line => line.Contains("沒有注入開門委派", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PongeeDoorMonitor寫入事件後會發佈到事件匯流排()
    {
        var device = new AccessDevice(1, "一樓門禁", "pongee_tcp", "192.168.1.50", 4001, 500, 2000, true);
        var door = new AccessDoor(_doorId, 1, 1, "大門", "In", true);
        var transport = new FakeTransport();
        transport.Enqueue("REC-0001");
        var parser = new FixedParser(new PongeeRecord("REC-0001", "A100", "In", true, "ok", true));
        var bus = new DoorEventBus();
        var published = new List<DoorEvent>();
        using var subscription = bus.Subscribe(published.Add);

        using var monitor = new PongeeDoorMonitor(
            device,
            new[] { door },
            transport,
            new DoorEventRepository(_store),
            parser: parser,
            bus: bus);
        var inserted = await monitor.PollOnceAsync();

        Assert.Equal(1, inserted);
        var evt = Assert.Single(published);
        Assert.Equal((int)_doorId, evt.DoorId);
        Assert.Equal("A100", evt.CardId);
        Assert.True(evt.Granted);
    }
}
