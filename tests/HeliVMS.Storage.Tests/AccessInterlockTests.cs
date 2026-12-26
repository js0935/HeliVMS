using HeliVMS.Storage;
using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 多門互鎖（§160）：同組的門不得同時開啟——純函式判定（剩餘秒數、邊界、排序）與倉儲（門組、成員、開門狀態）。
/// </summary>
public sealed class AccessInterlockTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessInterlockRepository _interlock;

    public AccessInterlockTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-interlock-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _interlock = new AccessInterlockRepository(_store);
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

    private static AccessDoorOpening Open(long doorId, DateTime openedUtc, int seconds = 10) =>
        new(doorId, openedUtc, seconds);

    [Fact]
    public void 同組沒有其他門開著時允許開門()
    {
        var openings = new Dictionary<long, AccessDoorOpening>
        {
            [1] = Open(1, T0, 10),
            [2] = Open(2, T0.AddSeconds(-20), 10),
        };

        var block = AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(5), [1, 2, 3], id => openings.GetValueOrDefault(id));

        Assert.Null(block);
    }

    [Fact]
    public void 同組其他門仍開著時回阻擋與剩餘秒數()
    {
        var openings = new Dictionary<long, AccessDoorOpening> { [2] = Open(2, T0, 10) };

        var block = AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(3.5), [1, 2], id => openings.GetValueOrDefault(id));

        Assert.NotNull(block);
        Assert.Equal(1, block!.DoorId);
        Assert.Equal(2, block.BlockingDoorId);
        Assert.Equal(7, block.RemainingSeconds); // Ceiling(6.5) = 7
    }

    [Fact]
    public void 恰好到復歸時刻不算仍開著而差一毫秒仍算()
    {
        var openings = new Dictionary<long, AccessDoorOpening> { [2] = Open(2, T0, 10) };

        Assert.Null(AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(10), [1, 2], id => openings.GetValueOrDefault(id)));

        var block = AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(9.999), [1, 2], id => openings.GetValueOrDefault(id));
        Assert.NotNull(block);
        Assert.Equal(1, block!.RemainingSeconds);
    }

    [Fact]
    public void 自己開著不會擋自己()
    {
        var openings = new Dictionary<long, AccessDoorOpening> { [1] = Open(1, T0, 10) };

        Assert.Null(AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(1), [1], id => openings.GetValueOrDefault(id)));
    }

    [Fact]
    public void 多道門同時開著時依門號取第一道()
    {
        var openings = new Dictionary<long, AccessDoorOpening>
        {
            [3] = Open(3, T0, 10),
            [2] = Open(2, T0, 10),
        };

        var block = AccessInterlockPolicy.FindBlock(1, T0.AddSeconds(1), [5, 3, 2], id => openings.GetValueOrDefault(id));

        Assert.NotNull(block);
        Assert.Equal(2, block!.BlockingDoorId);
    }

    [Fact]
    public void 互鎖門組可新增列出刪除且成員隨組刪除()
    {
        var groupId = _interlock.AddGroup("前室互鎖");
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");

        Assert.Equal("前室互鎖", _interlock.GetGroup(groupId)!.Name);
        Assert.Single(_interlock.ListGroups());
        _interlock.AddDoor(groupId, doorA);
        _interlock.AddDoor(groupId, doorB);
        _interlock.AddDoor(groupId, doorA); // 重複加入為無操作

        Assert.Equal([doorA, doorB], _interlock.ListDoorIds(groupId));
        Assert.Equal([groupId], _interlock.ListGroupIdsForDoor(doorA));

        _interlock.DeleteGroup(groupId);

        Assert.Null(_interlock.GetGroup(groupId));
        Assert.Empty(_interlock.ListGroups());
        Assert.Empty(_interlock.ListGroupIdsForDoor(doorA));
    }

    [Fact]
    public void 門被刪除時互鎖成員也會移除()
    {
        var groupId = _interlock.AddGroup("前室互鎖");
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        _interlock.AddDoor(groupId, doorA);
        _interlock.AddDoor(groupId, doorB);

        _doors.Delete(doorA);

        Assert.Equal([doorB], _interlock.ListDoorIds(groupId));
    }

    [Fact]
    public void 同名互鎖門組會被拒絕且空白名稱會被拒()
    {
        _interlock.AddGroup("前室互鎖");

        Assert.Throws<SqliteException>(() => _interlock.AddGroup("前室互鎖"));
        Assert.Throws<ArgumentException>(() => _interlock.AddGroup("   "));
    }

    [Fact]
    public void 開門狀態記錄與互鎖查詢()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        var groupId = _interlock.AddGroup("前室互鎖");
        _interlock.AddDoor(groupId, doorA);
        _interlock.AddDoor(groupId, doorB);

        _interlock.RecordOpening(doorA, T0, 10);

        Assert.Equal(T0.AddSeconds(10), _interlock.GetOpening(doorA)!.ReleaseUtc);
        var blocked = _interlock.FindBlock(doorB, T0.AddSeconds(4));
        Assert.NotNull(blocked);
        Assert.Equal(doorA, blocked!.BlockingDoorId);
        Assert.Equal(6, blocked.RemainingSeconds);
        Assert.Null(_interlock.FindBlock(doorA, T0.AddSeconds(4)));
        Assert.Null(_interlock.FindBlock(doorB, T0.AddSeconds(10)));

        Assert.Throws<ArgumentOutOfRangeException>(() => _interlock.RecordOpening(doorB, T0, 0));
    }

    [Fact]
    public void 一道門屬於多個互鎖門組時任一組有人開著就阻擋()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        var doorC = _doors.Add(deviceId, 3, "側門");
        var group1 = _interlock.AddGroup("第一組");
        var group2 = _interlock.AddGroup("第二組");
        _interlock.AddDoor(group1, doorA);
        _interlock.AddDoor(group1, doorB);
        _interlock.AddDoor(group2, doorA);
        _interlock.AddDoor(group2, doorC);

        _interlock.RecordOpening(doorC, T0, 30);

        var blocked = _interlock.FindBlock(doorA, T0.AddSeconds(5));
        Assert.NotNull(blocked);
        Assert.Equal(doorC, blocked!.BlockingDoorId);
        Assert.Null(_interlock.FindBlock(doorA, T0.AddSeconds(30)));
    }
}
