namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁統計（§101）：以 door_events 聚合——總筆數、放行／拒絕、依日或依時分桶、top N 卡號，
/// 以及區間左閉右開與參數驗證。
/// </summary>
public class AccessStatsRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly DoorEventRepository _events;
    private readonly AccessStatsRepository _stats;

    public AccessStatsRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-stats-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _events = new DoorEventRepository(_store);
        _stats = new AccessStatsRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    private static DateTime T(int day, int hour, int minute = 0) => new(2026, 1, day, hour, minute, 0, DateTimeKind.Utc);

    private void Seed()
    {
        _events.Insert(1, 1, "C1", "In", true, "ok", T(1, 9));
        _events.Insert(1, 1, "C1", "In", false, "denied", T(1, 9, 30));
        _events.Insert(1, 1, "C2", "In", true, "ok", T(1, 10, 15));
        _events.Insert(1, 1, "C2", "In", true, "ok", T(2, 8));
    }

    [Fact]
    public void 依日分桶會回總數與每日放行拒絕()
    {
        Seed();

        var result = _stats.Query(T(1, 0), T(3, 0), hourly: false, top: 5);

        Assert.Equal(4, result.Total);
        Assert.Equal(3, result.Granted);
        Assert.Equal(1, result.Denied);
        Assert.Equal(2, result.Buckets.Count);
        Assert.Equal(new AccessStatsBucket("2026-01-01", 3, 2, 1), result.Buckets[0]);
        Assert.Equal(new AccessStatsBucket("2026-01-02", 1, 1, 0), result.Buckets[1]);
    }

    [Fact]
    public void 依時分桶會用小時當鍵()
    {
        Seed();

        var result = _stats.Query(T(1, 0), T(3, 0), hourly: true, top: 0);

        Assert.Equal(3, result.Buckets.Count);
        Assert.Equal(new AccessStatsBucket("2026-01-01T09", 2, 1, 1), result.Buckets[0]);
        Assert.Equal(new AccessStatsBucket("2026-01-01T10", 1, 1, 0), result.Buckets[1]);
        Assert.Equal(new AccessStatsBucket("2026-01-02T08", 1, 1, 0), result.Buckets[2]);
        Assert.Empty(result.TopCards);
    }

    [Fact]
    public void 卡號排行依次數排序並帶拒絕次數()
    {
        Seed();

        var result = _stats.Query(T(1, 0), T(3, 0), hourly: false, top: 5);

        Assert.Equal(2, result.TopCards.Count);
        Assert.Equal(new AccessStatsTopCard("C1", 2, 1), result.TopCards[0]);
        Assert.Equal(new AccessStatsTopCard("C2", 2, 0), result.TopCards[1]);
    }

    [Fact]
    public void 區間是左閉右開()
    {
        Seed();

        var result = _stats.Query(T(1, 9, 30), T(2, 8), hourly: false, top: 0);

        Assert.Equal(2, result.Total);
        Assert.Single(result.Buckets);
    }

    [Fact]
    public void 起訖顛倒或top為負會被拒絕()
    {
        Assert.Throws<ArgumentException>(() => _stats.Query(T(2, 0), T(1, 0), hourly: false, top: 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => _stats.Query(T(1, 0), T(2, 0), hourly: false, top: -1));
    }
}
