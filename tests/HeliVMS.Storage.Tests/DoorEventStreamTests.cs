using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 即時推播查詢（§187）：MaxId 當起點（不重播歷史）、ListAfterId 只回 id 更大的事件、
/// 依 id 升序、limit 生效。
/// </summary>
public sealed class DoorEventStreamTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly DoorEventRepository _events;

    public DoorEventStreamTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-doorstream-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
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
    public void 最大id當起點且只回之後的新事件依id升序()
    {
        Assert.Equal(0, _events.MaxId());
        Assert.Empty(_events.ListAfterId(0));

        var t0 = new DateTime(2024, 5, 10, 1, 0, 0, DateTimeKind.Utc);
        var id1 = _events.Insert(1, 1, "CARD-1", "In", true, "ok", t0);
        var id2 = _events.Insert(1, 1, "CARD-2", "Out", false, "denied", t0.AddSeconds(1));
        var id3 = _events.Insert(1, 1, "CARD-3", "In", true, "ok", t0.AddSeconds(2));

        Assert.Equal(id3, _events.MaxId());
        var all = _events.ListAfterId(0);
        Assert.Equal([id1, id2, id3], all.Select(e => e.Id).ToArray());
        Assert.Equal("CARD-3", all[2].CardId);

        var afterFirst = _events.ListAfterId(id1);
        Assert.Equal([id2, id3], afterFirst.Select(e => e.Id).ToArray());
        Assert.Empty(_events.ListAfterId(id3));

        var limited = _events.ListAfterId(0, limit: 1);
        Assert.Equal([id1], limited.Select(e => e.Id).ToArray());
    }
}
