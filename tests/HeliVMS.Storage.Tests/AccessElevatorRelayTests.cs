using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 電梯樓層群組 ↔ 繼電器樓層對應（§276）：整群組取代、upsert／刪除／清除、不合法輸入、
/// 刷卡樓層判定純函式、備份匯出匯入。
/// </summary>
public sealed class AccessElevatorRelayTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessElevatorRelayRepository _links;

    public AccessElevatorRelayTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-elev-relay-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _links = new AccessElevatorRelayRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    [Fact]
    public void 整群組取代與查詢且不影響其他群組()
    {
        _links.ReplaceForElevator("E2", [7]);
        _links.Set("E1", 9);

        var count = _links.ReplaceForElevator("E1", [3, 1, 3]);

        Assert.Equal(2, count);
        Assert.Equal([1, 3], _links.RelayIdsForElevator("E1"));
        Assert.Equal([7], _links.RelayIdsForElevator("E2"));
        Assert.Equal(2, _links.ListByElevator("E1").Count);

        Assert.Equal(0, _links.ReplaceForElevator("E1", []));
        Assert.Empty(_links.RelayIdsForElevator("E1"));
        Assert.Equal([7], _links.RelayIdsForElevator("E2"));
    }

    [Fact]
    public void 設定更新不重複刪除單筆與清除群組()
    {
        var first = _links.Set("E1", 5);
        var second = _links.Set("E1", 5);
        Assert.Equal(first, second);
        Assert.Single(_links.List());

        Assert.True(_links.Delete("E1", 5));
        Assert.False(_links.Delete("E1", 5));
        Assert.False(_links.Delete("", 5));
        Assert.Empty(_links.List());

        _links.Set("E1", 1);
        _links.Set("E1", 2);
        _links.Set("E2", 1);
        Assert.Equal(2, _links.ClearElevator("E1"));
        Assert.Equal(0, _links.ClearElevator("E1"));
        Assert.Single(_links.List());
        Assert.Equal("E2", _links.List()[0].ElevatorNo);
    }

    [Fact]
    public void 不合法群組編號與樓層被擋下()
    {
        Assert.Throws<ArgumentException>(() => AccessElevatorRelayPolicy.NormalizeElevatorNo(""));
        Assert.Throws<ArgumentException>(() => AccessElevatorRelayPolicy.NormalizeElevatorNo("  "));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessElevatorRelayPolicy.ValidateRelayId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessElevatorRelayPolicy.ValidateRelayId(97));
        Assert.Throws<ArgumentException>(() => _links.Set("", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _links.Set("E1", 97));
        Assert.Throws<ArgumentOutOfRangeException>(() => _links.ReplaceForElevator("E1", [1, 0]));
        Assert.Empty(_links.List());
    }

    [Fact]
    public void 刷卡樓層判定純函式群組沒有樓層時不套用()
    {
        var floors = new List<AccessCardFloor>
        {
            new(1, "001", 3, true, null),
            new(2, "001", 9, false, null),
        };

        Assert.True(AccessElevatorRelayPolicy.IsCardAllowedForGroup([], floors, "001"));
        Assert.True(AccessElevatorRelayPolicy.IsCardAllowedForGroup(null, floors, "001"));
        Assert.True(AccessElevatorRelayPolicy.IsCardAllowedForGroup([3, 5], floors, "001"));
        Assert.False(AccessElevatorRelayPolicy.IsCardAllowedForGroup([9], floors, "001"));
        Assert.False(AccessElevatorRelayPolicy.IsCardAllowedForGroup([3], floors, "002"));
        Assert.False(AccessElevatorRelayPolicy.IsCardAllowedForGroup([3], floors, ""));
    }

    [Fact]
    public void 樓層群組對應會隨備份匯出匯入()
    {
        _links.ReplaceForElevator("E1", [2, 6]);
        var backup = new AccessConfigBackupRepository(_store);
        var json = backup.Export();

        Assert.Contains("access_elevator_relays", json);
        Assert.Contains("\"elevator_no\":\"E1\"", json);

        _links.ClearElevator("E1");
        Assert.Empty(_links.List());
        var report = backup.Import(json, dryRun: false);
        Assert.True(report.Ok);

        Assert.Equal([2, 6], _links.RelayIdsForElevator("E1"));
    }

    [Fact]
    public void 空白群組查詢與清空回空結果且樓層集合可為空()
    {
        _links.Set("E1", 3);
        Assert.Empty(_links.ListByElevator(null));
        Assert.Empty(_links.ListByElevator("  "));
        Assert.Equal([3], _links.RelayIdsForElevator(" e1 "));
        Assert.Equal(0, _links.ClearElevator(" "));
        Assert.Equal(0, _links.ReplaceForElevator("E1", null));
        Assert.Empty(_links.List());
    }

    [Fact]
    public void 延遲列舉的樓層清單與空卡號也能判定()
    {
        var floors = new List<AccessCardFloor>
        {
            new(1, "001", 3, true, null),
            new(2, "001", 5, true, null),
        };
        IEnumerable<AccessCardFloor> lazy = floors.Where(static f => f.Enabled);

        Assert.True(AccessElevatorRelayPolicy.IsCardAllowedForGroup([5, 3], lazy, " 001 "));
        Assert.False(AccessElevatorRelayPolicy.IsCardAllowedForGroup([3], floors, null));
        Assert.False(AccessElevatorRelayPolicy.IsCardAllowedForGroup([3], floors, "  "));
    }

}
