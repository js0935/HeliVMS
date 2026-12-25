using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門連鎖／聯動（§103，SqliteStore v63）：新增／列出／刪除、模式與來源限制、同一組唯一、
/// 只列啟用中的來源連動、解析器回「要對哪些門下什麼命令」。
/// </summary>
public class AccessDoorLinkRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessDoorLinkRepository _links;

    public AccessDoorLinkRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-link-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _links = new AccessDoorLinkRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    private (long DoorA, long DoorB) SeedDoors()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        return (doorA, doorB);
    }

    [Fact]
    public void 新增連動後可以列出並刪除()
    {
        var (doorA, doorB) = SeedDoors();
        var id = _links.Add(doorA, doorB, "lock");

        var rows = _links.List();
        Assert.Single(rows);
        Assert.Equal(new AccessDoorLink(id, doorA, doorB, "lock", true), rows[0]);

        _links.Delete(id);
        Assert.Empty(_links.List());
    }

    [Fact]
    public void 來源門與目標門不能是同一道門()
    {
        var (doorA, _) = SeedDoors();

        Assert.Throws<ArgumentException>(() => _links.Add(doorA, doorA));
    }

    [Fact]
    public void 模式只能是lock或unlock()
    {
        var (doorA, doorB) = SeedDoors();

        Assert.Throws<ArgumentException>(() => _links.Add(doorA, doorB, "toggle"));
    }

    [Fact]
    public void 同一組來源目標模式不能重複()
    {
        var (doorA, doorB) = SeedDoors();
        _links.Add(doorA, doorB, "lock");

        Assert.Throws<SqliteException>(() => _links.Add(doorA, doorB, "lock"));
    }

    [Fact]
    public void 停用的連動不會出現在只列啟用的查詢()
    {
        var (doorA, doorB) = SeedDoors();
        _links.Add(doorA, doorB, "unlock", enabled: true);
        _links.Add(doorA, doorB, "lock", enabled: false);

        Assert.Single(_links.ListBySource(doorA));
        Assert.Equal(2, _links.ListBySource(doorA, onlyEnabled: false).Count);
    }

    [Fact]
    public void 解析器只回來源門的啟用連動()
    {
        var (doorA, doorB) = SeedDoors();
        var deviceId = _devices.Add("二樓門禁", "192.168.1.51");
        var doorC = _doors.Add(deviceId, 3, "側門");
        _links.Add(doorA, doorB, "lock");
        _links.Add(doorA, doorC, "unlock");
        _links.Add(doorA, doorC, "lock", enabled: false);
        _links.Add(doorB, doorC, "unlock");

        var commands = AccessDoorLinkResolver.Resolve(_links.List(), doorA);

        Assert.Equal(2, commands.Count);
        Assert.Equal(new AccessDoorLinkCommand(doorB, "lock"), commands[0]);
        Assert.Equal(new AccessDoorLinkCommand(doorC, "unlock"), commands[1]);
    }

    [Fact]
    public void 舊資料庫升級後補回連動表()
    {
        _store.Execute("DROP TABLE access_door_links;");

        _store.Initialize();

        var (doorA, doorB) = SeedDoors();
        Assert.True(_links.Add(doorA, doorB, "unlock") > 0);
    }
}
