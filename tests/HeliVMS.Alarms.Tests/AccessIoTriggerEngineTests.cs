using HeliVMS.Shared;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// §441 門禁事件 → DO 觸發引擎（接線層）：以假寫入器模擬 Modbus（Modbus 實機不可用），
/// 驗證放行／拒絕／脅迫的脈衝、延遲、冷卻、深度上限、toggle、pulse_seconds=0 與事件匯流排。
/// </summary>
public sealed class AccessIoTriggerEngineTests : IDisposable
{
    private static readonly DateTime T0 = new(2027, 1, 2, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly List<(int ChannelId, bool On)> _writes = [];
    private readonly List<string> _logs = [];
    private readonly IoRepository _io;
    private readonly AccessIoTriggerRepository _triggers;
    private readonly AccessDoorIoRepository _doorIo;
    private readonly IoPortRepository _ports;

    public AccessIoTriggerEngineTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-aiotrig-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _io = new IoRepository(_store);
        _triggers = new AccessIoTriggerRepository(_store);
        _doorIo = new AccessDoorIoRepository(_store);
        _ports = new IoPortRepository(_store);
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
        return new AccessDoorRepository(_store).Add(device, 1, name);
    }

    private int CreateChannel(string direction = "DO", string name = "電鎖")
    {
        var deviceId = _io.AddDevice("模組", "127.0.0.1");
        return _io.AddChannel(deviceId, direction, 1, name);
    }

    private AccessIoTriggerEngine CreateEngine(DoorEventBus? bus = null, int maxDepth = 4, int maxPerMinute = 60)
        => new(
            _store,
            (channelId, on) =>
            {
                _writes.Add((channelId, on));
                return Task.FromResult(true);
            },
            bus,
            maxDepth,
            maxPerMinute,
            _logs.Add);

    private static DoorEvent Swipe(
        long doorId,
        bool granted = true,
        string cardId = "A100",
        string direction = "In",
        string reason = "ok",
        double offsetSeconds = 0)
        => new(1, 1, (int)doorId, cardId, direction, granted, reason, T0.AddSeconds(offsetSeconds));

    [Fact]
    public async Task 放行事件觸發電鎖脈衝並在秒數到後寫回關閉()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("放行電鎖", doorId, "granted", "pulse", null, channelId, pulseSeconds: 2);
        using var engine = CreateEngine();

        var scheduled = await engine.HandleDoorEventAsync(Swipe(doorId), nowUtc: T0);
        Assert.Single(scheduled);

        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal(new[] { (channelId, true) }, _writes.ToArray());

        Assert.Equal(0, await engine.DrainDueAsync(T0.AddSeconds(1)));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(2)));
        Assert.Equal(new[] { (channelId, true), (channelId, false) }, _writes.ToArray());
        Assert.Equal(0, engine.PendingCount);
    }

    [Fact]
    public async Task 拒絕事件觸發警報繼電器脈衝()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel("DO", "警報器");
        _triggers.Add("拒絕警報", doorId, "denied", "pulse", null, channelId, pulseSeconds: 3);
        using var engine = CreateEngine();

        await engine.HandleDoorEventAsync(Swipe(doorId, granted: false, reason: "unknown-card"), nowUtc: T0);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal(0, await engine.DrainDueAsync(T0.AddSeconds(2)));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(3)));

        Assert.Equal(new[] { (channelId, true), (channelId, false) }, _writes.ToArray());
    }

    [Fact]
    public async Task 脅迫原因的事件視為tamper觸發警報()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel("DO", "警報器");
        _triggers.Add("脅迫警報", doorId, "tamper", "pulse", null, channelId, pulseSeconds: 5);
        using var engine = CreateEngine();

        var coercion = Swipe(doorId, granted: true, reason: "coercion-code");
        Assert.Equal("tamper", AccessIoTriggerEngine.EventTypeOf(coercion));

        var scheduled = await engine.HandleDoorEventAsync(coercion, nowUtc: T0);
        Assert.Single(scheduled);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal((channelId, true), _writes[0]);
    }

    [Fact]
    public async Task 延遲毫秒未到前不寫出而到期才寫()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("延遲電鎖", doorId, "granted", "pulse", null, channelId, pulseSeconds: 1, delayMs: 500);
        using var engine = CreateEngine();

        var scheduled = await engine.HandleDoorEventAsync(Swipe(doorId), nowUtc: T0);
        Assert.Equal(T0.AddMilliseconds(500), scheduled[0].DueUtc);

        Assert.Equal(0, await engine.DrainDueAsync(T0));
        Assert.Empty(_writes);
        Assert.Equal(0, await engine.DrainDueAsync(T0.AddMilliseconds(499)));
        Assert.Empty(_writes);
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddMilliseconds(500)));
        Assert.Equal((channelId, true), _writes[0]);
    }

    [Fact]
    public async Task 冷卻時間內重複放行只寫一次()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("冷卻電鎖", doorId, "granted", "pulse", null, channelId, pulseSeconds: 1, cooldownSec: 10);
        using var engine = CreateEngine();

        Assert.Single(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "A1"), nowUtc: T0));
        Assert.Empty(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "A2", offsetSeconds: 3), nowUtc: T0.AddSeconds(3)));
        Assert.Single(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "A3", offsetSeconds: 10), nowUtc: T0.AddSeconds(10)));

        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Contains(_logs, line => line.Contains("CoolingDown", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 因果鏈深度達上限時不排程也不寫出()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("深度電鎖", doorId, "granted", "pulse", null, channelId, pulseSeconds: 1);
        using var engine = CreateEngine(maxDepth: 4);

        Assert.Empty(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "D1"), depth: 4, nowUtc: T0));
        Assert.Equal(0, await engine.DrainDueAsync(T0));
        Assert.Empty(_writes);
        Assert.Contains(_logs, line => line.Contains("DepthExceeded", StringComparison.Ordinal));
    }

    [Fact]
    public async Task on與off與toggle動作依序寫出()
    {
        var doorId = CreateDoor();
        var onChannel = CreateChannel("DO", "常開");
        var offChannel = CreateChannel("DO", "常關");
        var toggleChannel = CreateChannel("DO", "切換");
        _triggers.Add("開", doorId, "granted", "on", null, onChannel);
        _triggers.Add("關", doorId, "granted", "off", null, offChannel);
        _triggers.Add("切", doorId, "granted", "toggle", null, toggleChannel);
        using var engine = CreateEngine();

        await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "T1"), nowUtc: T0);
        Assert.Equal(3, await engine.DrainDueAsync(T0));
        Assert.Contains((onChannel, true), _writes);
        Assert.Contains((offChannel, false), _writes);
        Assert.Contains((toggleChannel, true), _writes);

        await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "T2", offsetSeconds: 2), nowUtc: T0.AddSeconds(2));
        await engine.DrainDueAsync(T0.AddSeconds(2));
        Assert.Equal((toggleChannel, false), _writes[^1]);
    }

    [Fact]
    public async Task 脈衝秒數為零時用冷卻秒數當寬度()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("冷卻當寬度", doorId, "granted", "pulse", null, channelId, pulseSeconds: 0, cooldownSec: 4);
        using var engine = CreateEngine();

        await engine.HandleDoorEventAsync(Swipe(doorId), nowUtc: T0);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal(0, await engine.DrainDueAsync(T0.AddSeconds(3)));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(4)));
        Assert.Equal(new[] { (channelId, true), (channelId, false) }, _writes.ToArray());
    }

    [Fact]
    public async Task 新脈衝蓋過舊的關閉排程()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("長脈衝", doorId, "granted", "pulse", null, channelId, pulseSeconds: 5);
        using var engine = CreateEngine();

        await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "P1"), nowUtc: T0);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "P2", offsetSeconds: 2), nowUtc: T0.AddSeconds(2));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(2)));

        // 第一次脈衝的關閉時間（T0+5s）已被第二次脈衝（世代不同）蓋過，不能把燈關掉。
        Assert.Equal(0, await engine.DrainDueAsync(T0.AddSeconds(5)));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(7)));
        Assert.Equal(
            new[] { (channelId, true), (channelId, true), (channelId, false) },
            _writes.ToArray());
    }

    [Fact]
    public async Task 只給接點時會由io_ports查出通道()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        IoPortMirror.Sync(_io, _ports);
        var port = _ports.FindByIoChannel(channelId);
        Assert.NotNull(port);
        _triggers.Add("接點觸發", doorId, "granted", "pulse", (int)port!.Id, pulseSeconds: 1);
        using var engine = CreateEngine();

        await engine.HandleDoorEventAsync(Swipe(doorId), nowUtc: T0);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal((channelId, true), _writes[0]);
    }

    [Fact]
    public async Task 事件匯流排發佈後引擎會自動排程且退訂後不再處理()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("匯流排電鎖", doorId, "granted", "pulse", null, channelId, pulseSeconds: 1);
        var bus = new DoorEventBus();
        var engine = CreateEngine(bus: bus);

        bus.Publish(Swipe(doorId));
        Assert.Equal(1, engine.PendingCount);
        Assert.Equal(1, await engine.DrainDueAsync(T0));
        Assert.Equal(1, await engine.DrainDueAsync(T0.AddSeconds(1)));
        Assert.Equal(0, engine.PendingCount);

        engine.Dispose();
        bus.Publish(Swipe(doorId, cardId: "B2", offsetSeconds: 5));
        Assert.Equal(0, engine.PendingCount);
        Assert.Single(_writes, w => w.On);
    }

    [Fact]
    public void 事件匯流排個別訂閱者例外不影響其他訂閱者且可退訂()
    {
        var bus = new DoorEventBus();
        var seen = 0;
        using var bad = bus.Subscribe(_ => throw new InvalidOperationException("boom"));
        var good = bus.Subscribe(_ => seen++);
        Assert.Equal(2, bus.HandlerCount);

        bus.Publish(Swipe(1));
        Assert.Equal(1, seen);

        good.Dispose();
        Assert.Equal(1, bus.HandlerCount);
        bus.Publish(Swipe(1));
        Assert.Equal(1, seen);
    }

    [Fact]
    public async Task 重新載入會清空冷卻並讀到新增的規則()
    {
        var doorId = CreateDoor();
        var channelId = CreateChannel();
        _triggers.Add("舊規則", doorId, "granted", "pulse", null, channelId, pulseSeconds: 1, cooldownSec: 30);
        using var engine = CreateEngine();

        Assert.Single(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "R1"), nowUtc: T0));
        Assert.Empty(await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "R2", offsetSeconds: 2), nowUtc: T0.AddSeconds(2)));

        _triggers.Add("新規則", doorId, "granted", "on", null, channelId);
        engine.Reload();

        var scheduled = await engine.HandleDoorEventAsync(Swipe(doorId, cardId: "R3", offsetSeconds: 3), nowUtc: T0.AddSeconds(3));
        Assert.Equal(2, scheduled.Count);
    }
}
