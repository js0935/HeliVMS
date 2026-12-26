using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 時段查詢快取（§176）：同一倉儲實例在 TTL 內回同一個清單實例；本行程的寫入（改段落／加移時區／刪群組）
/// 立即失效；另一個倉儲實例（另一個行程）不共用快取、直接讀到最新資料。
/// </summary>
public sealed class AccessTimeCacheTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessTimeRepository _time;

    public AccessTimeCacheTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timecache-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _time = new AccessTimeRepository(_store);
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
    public void 時段查詢在快取有效期內回同一個實例且寫入後立即失效()
    {
        var zone = _time.AddTimezone("Z1");
        _time.SetSegments(zone, [new AccessTimeWindow(0x7F, 0, 1440)]);
        var group = _time.AddGroup("G1");
        _time.AddZoneToGroup(group, zone);

        var first = _time.ListWindowsForGroup(group);
        Assert.Single(first);
        var second = _time.ListWindowsForGroup(group);
        Assert.Same(first, second);

        // 改時段 → 立即失效。
        _time.SetSegments(zone, [new AccessTimeWindow(1, 480, 540), new AccessTimeWindow(1, 600, 660)]);
        var afterSet = _time.ListWindowsForGroup(group);
        Assert.Equal(2, afterSet.Count);
        Assert.NotSame(first, afterSet);

        // 加第二個時區 → 立即失效。
        var zone2 = _time.AddTimezone("Z2");
        _time.SetSegments(zone2, [new AccessTimeWindow(2, 0, 60)]);
        _time.AddZoneToGroup(group, zone2);
        Assert.Equal(3, _time.ListWindowsForGroup(group).Count);

        // 移除時區 → 立即失效。
        _time.RemoveZoneFromGroup(group, zone2);
        Assert.Equal(2, _time.ListWindowsForGroup(group).Count);

        // 另一個倉儲實例（另一個行程）不共用快取，直接讀到最新資料。
        var other = new AccessTimeRepository(_store);
        Assert.Equal(2, other.ListWindowsForGroup(group).Count);

        // 刪群組 → 空。
        _time.DeleteGroup(group);
        Assert.Empty(_time.ListWindowsForGroup(group));
    }
}
