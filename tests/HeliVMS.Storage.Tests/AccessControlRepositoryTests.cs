using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁控制器與門（§83，SqliteStore v58）：兩張新表、door_events.raw、唯一鍵與 CASCADE。
/// 這裡釘住的是「舊庫升級後欄位一定在」——SchemaDrift 的教訓（版號最新但欄位缺）在門禁這條
/// 路上會讓輪詢器寫入時直接擲例外，而外層的容忍 catch 會把它變成空清單。
/// </summary>
public class AccessControlRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly DoorEventRepository _events;

    public AccessControlRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void 控制器新增後可以讀回同樣的欄位()
    {
        var id = _devices.Add("一樓門禁", "192.168.1.50", port: 4002, pollMs: 800, timeoutMs: 1500);

        var device = _devices.Get(id);

        Assert.NotNull(device);
        Assert.Equal("一樓門禁", device!.Name);
        Assert.Equal("pongee_tcp", device.Protocol);
        Assert.Equal("192.168.1.50", device.Host);
        Assert.Equal(4002, device.Port);
        Assert.Equal(800, device.PollMs);
        Assert.Equal(1500, device.TimeoutMs);
        Assert.True(device.Enabled);
    }

    [Fact]
    public void 門的開門時間預設五秒可以設定與更新且超界被拒絕()
    {
        // §146：每道門一個「開門時間（秒）」，預設 5 秒、範圍 1–600。
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var defaultId = _doors.Add(deviceId, 1, "預設門");
        Assert.Equal(AccessDoorRepository.DefaultOpenSeconds, _doors.Get(defaultId)!.OpenSeconds);

        var customId = _doors.Add(deviceId, 2, "自訂門", openSeconds: 30);
        Assert.Equal(30, _doors.Get(customId)!.OpenSeconds);
        Assert.Equal(30, _doors.List().Single(d => d.Id == customId).OpenSeconds);
        Assert.Equal(30, _doors.ListByDevice(deviceId).Single(d => d.Id == customId).OpenSeconds);

        _doors.Update(customId, 2, "自訂門", "In", true, openSeconds: 15);
        Assert.Equal(15, _doors.Get(customId)!.OpenSeconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Add(deviceId, 3, "零秒門", openSeconds: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Add(deviceId, 4, "超界門", openSeconds: 601));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Update(customId, 2, "自訂門", "In", true, openSeconds: 601));
    }

    [Fact]
    public void 同一個控制器的同位址門不能重複新增()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 3, "前門");

        Assert.Throws<SqliteException>(() => _doors.Add(deviceId, 3, "後門"));
    }

    [Fact]
    public void 刪除控制器會一併刪掉它的門()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        _doors.Add(deviceId, 1, "前門");
        _doors.Add(deviceId, 2, "後門");

        _devices.Delete(deviceId);

        Assert.Empty(_doors.ListByDevice(deviceId));
    }

    [Fact]
    public void 門的位址超出99會被拒絕()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");

        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Add(deviceId, 100, "不存在的門"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Add(deviceId, -1, "不存在的門"));
    }

    [Fact]
    public void 門的預設方向只接受In或Out()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");

        Assert.Throws<ArgumentException>(() => _doors.Add(deviceId, 1, "前門", "側向"));
    }

    [Fact]
    public void 刷卡事件會保留控制器原始回應字串()
    {
        var id = _events.Insert(1, 1, "CARD-1", "In", true, "ok", new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc), "RAW-LINE-8CHARS");

        var row = _events.Query(new DoorEventQuery(CardId: "CARD-1")).Single();

        Assert.Equal(id, row.Id);
        Assert.Equal("RAW-LINE-8CHARS", row.Raw);
    }

    [Fact]
    public void 舊資料庫補回門禁表與raw欄()
    {
        _store.Execute("DROP TABLE access_doors;");
        _store.Execute("DROP TABLE access_devices;");
        _store.Execute("ALTER TABLE door_events DROP COLUMN raw;");

        _store.Initialize();

        Assert.True(_devices.Add("一樓門禁", "192.168.1.50") > 0);
        var id = _events.Insert(1, 1, "CARD-2", "In", true, "ok", new DateTime(2026, 12, 25, 8, 0, 0, DateTimeKind.Utc), "RAW");
        Assert.Equal("RAW", _events.Query(new DoorEventQuery(CardId: "CARD-2")).Single().Raw);
        Assert.Equal(id, _events.Query(new DoorEventQuery(CardId: "CARD-2")).Single().Id);
    }
}
