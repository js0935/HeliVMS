using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 一進一出／重複讀卡接線（§174）：合併守門純函式（重複讀卡先於一進一出、單門／多門、關閉與方向不明不擋）、
/// 刷卡狀態表（Upsert／Get／GetLatest）與門倉儲的新欄位（省略保留、驗證）。
/// </summary>
public sealed class AccessSwipeGuardTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 27, 14, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessCardTrailRepository _trails;

    public AccessSwipeGuardTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-swipe-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _trails = new AccessCardTrailRepository(_store);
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

    [Fact]
    public void 重複讀卡在間隔內擋下而超過間隔放行()
    {
        var blocked = AccessSwipeGuard.Evaluate("In", false, false, null, null, "1", 30, T0, T0.AddSeconds(10));
        Assert.False(blocked.Granted);
        Assert.Equal(AccessRepeatCardGate.CodeRepeatCard, blocked.ReasonCode);

        var allowed = AccessSwipeGuard.Evaluate("In", false, false, null, null, "1", 30, T0, T0.AddSeconds(30));
        Assert.True(allowed.Granted);
        Assert.Equal(AccessDecision.CodeGranted, allowed.ReasonCode);

        // 間隔 0＝關閉，不擋。
        Assert.True(AccessSwipeGuard.Evaluate("In", false, false, null, null, "1", 0, T0, T0.AddSeconds(1)).Granted);
    }

    [Fact]
    public void 一進一出單門同方向擋下不同門與反方向放行()
    {
        // 單門：同門同方向 → anti-passback。
        var same = AccessSwipeGuard.Evaluate("In", true, false, "In", "1", "1", 0, null, T0);
        Assert.False(same.Granted);
        Assert.Equal(AccessAntiPassback.CodeAntiPassback, same.ReasonCode);

        // 單門：同門反方向 → 放行。
        Assert.True(AccessSwipeGuard.Evaluate("Out", true, false, "In", "1", "1", 0, null, T0).Granted);

        // 單門：不同門不算同一範圍 → 放行。
        Assert.True(AccessSwipeGuard.Evaluate("In", true, false, "In", "1", "2", 0, null, T0).Granted);

        // 多門：不同門同方向 → 擋。
        var multi = AccessSwipeGuard.Evaluate("In", true, true, "In", "1", "2", 0, null, T0);
        Assert.False(multi.Granted);
        Assert.Equal(AccessAntiPassback.CodeAntiPassback, multi.ReasonCode);

        // 關閉一進一出或方向不明 → 放行。
        Assert.True(AccessSwipeGuard.Evaluate("In", false, true, "In", "1", "1", 0, null, T0).Granted);
        Assert.True(AccessSwipeGuard.Evaluate(null, true, true, "In", "1", "1", 0, null, T0).Granted);
    }

    [Fact]
    public void 刷卡狀態表可寫入讀回與跨門取最近一筆()
    {
        _trails.Upsert("00012345", 1, "in", T0);
        _trails.Upsert("00012345", 2, "Out", T0.AddMinutes(1));

        var door1 = _trails.Get("00012345", 1)!;
        Assert.Equal("In", door1.LastDirection);
        Assert.Equal(T0, door1.LastSeenUtc);
        var latest = _trails.GetLatest("00012345")!;
        Assert.Equal(2, latest.DoorId);
        Assert.Equal("Out", latest.LastDirection);
        Assert.Null(_trails.Get("00012345", 3));

        // 覆寫同一 (卡, 門)。
        _trails.Upsert("00012345", 1, "Out", T0.AddMinutes(2));
        Assert.Equal("Out", _trails.Get("00012345", 1)!.LastDirection);
        Assert.Equal(T0.AddMinutes(2), _trails.Get("00012345", 1)!.LastSeenUtc);

        Assert.Throws<ArgumentException>(() => _trails.Upsert("00012345", 1, "sideways", T0));
    }

    [Fact]
    public void 門倉儲可設一進一出與重複讀卡且省略保留()
    {
        var deviceId = _devices.Add("門禁控制器", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", antiPassbackMode: "single", repeatCardSeconds: 30);

        var door = _doors.Get(doorId)!;
        Assert.Equal("single", door.AntiPassbackMode);
        Assert.Equal(30, door.RepeatCardSeconds);
        Assert.Equal("single", Assert.Single(_doors.List()).AntiPassbackMode);
        Assert.Equal(30, Assert.Single(_doors.ListByDevice(deviceId)).RepeatCardSeconds);

        // 省略（null）保留原值。
        _doors.Update(doorId, 1, "前門");
        Assert.Equal("single", _doors.Get(doorId)!.AntiPassbackMode);
        Assert.Equal(30, _doors.Get(doorId)!.RepeatCardSeconds);

        _doors.Update(doorId, 1, "前門", antiPassbackMode: "MULTI", repeatCardSeconds: 0);
        Assert.Equal("multi", _doors.Get(doorId)!.AntiPassbackMode);
        Assert.Equal(0, _doors.Get(doorId)!.RepeatCardSeconds);

        Assert.Throws<ArgumentException>(() => _doors.Update(doorId, 1, "前門", antiPassbackMode: "bogus"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Update(doorId, 1, "前門", repeatCardSeconds: 601));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.Update(doorId, 1, "前門", repeatCardSeconds: -1));
    }
}
