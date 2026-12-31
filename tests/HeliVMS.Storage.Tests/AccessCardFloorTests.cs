using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 樓層權限矩陣（§274）：權限判定純函式、同卡同樓層 upsert、整卡取代、刪除與清除、
/// 不合法輸入、備份匯出匯入。
/// </summary>
public sealed class AccessCardFloorTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessCardFloorRepository _floors;

    public AccessCardFloorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-card-floor-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _floors = new AccessCardFloorRepository(_store);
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
    public void 權限判定純函式只認啟用中的卡與樓層()
    {
        var entries = new List<AccessCardFloor>
        {
            new(1, "001", 3, true, null),
            new(2, "001", 5, true, null),
            new(3, "001", 7, false, null),
            new(4, "002", 3, true, null),
        };

        Assert.True(AccessCardFloorPolicy.IsAllowed(entries, "001", 3));
        Assert.True(AccessCardFloorPolicy.IsAllowed(entries, " 001 ", 5));
        Assert.False(AccessCardFloorPolicy.IsAllowed(entries, "001", 7));
        Assert.False(AccessCardFloorPolicy.IsAllowed(entries, "001", 9));
        Assert.False(AccessCardFloorPolicy.IsAllowed(entries, "", 3));
        Assert.False(AccessCardFloorPolicy.IsAllowed(entries, null, 3));

        Assert.Equal([3, 5], AccessCardFloorPolicy.AllowedRelays(entries, "001"));
        Assert.Equal([3], AccessCardFloorPolicy.AllowedRelays(entries, "002"));
        Assert.Empty(AccessCardFloorPolicy.AllowedRelays(entries, "999"));
        Assert.Empty(AccessCardFloorPolicy.AllowedRelays(entries, ""));
    }

    [Fact]
    public void 設定同一卡同一樓層會更新而不重複()
    {
        var first = _floors.Set("001", 3, enabled: true);
        var second = _floors.Set("001", 3, enabled: false);

        Assert.Equal(first, second);
        var row = Assert.Single(_floors.List());
        Assert.False(row.Enabled);
        Assert.Equal("001", row.CardNo);
        Assert.Equal(3, row.RelayId);

        _floors.Set("001", 3, enabled: true);
        Assert.True(Assert.Single(_floors.List()).Enabled);
    }

    [Fact]
    public void 整卡取代會刪掉舊樓層並寫入新樓層且去重()
    {
        _floors.Set("001", 9, enabled: true);
        _floors.Set("002", 4, enabled: true);

        var count = _floors.ReplaceForCard("001", [3, 1, 3]);

        Assert.Equal(2, count);
        Assert.Equal([1, 3], _floors.ListByCard("001").Select(static f => f.RelayId).ToList());
        Assert.Equal([4], _floors.ListByCard("002").Select(static f => f.RelayId).ToList());

        _floors.ReplaceForCard("001", [5]);
        Assert.Equal([5], _floors.ListByCard("001").Select(static f => f.RelayId).ToList());

        Assert.Equal(0, _floors.ReplaceForCard("001", []));
        Assert.Empty(_floors.ListByCard("001"));
        Assert.Single(_floors.ListByCard("002"));
    }

    [Fact]
    public void 刪除單筆與清除整卡()
    {
        _floors.Set("001", 1, enabled: true);
        _floors.Set("001", 2, enabled: true);
        _floors.Set("002", 1, enabled: true);

        Assert.True(_floors.Delete("001", 1));
        Assert.False(_floors.Delete("001", 1));
        Assert.False(_floors.Delete("", 1));
        Assert.Equal(1, _floors.ClearCard("001"));
        Assert.Equal(0, _floors.ClearCard("001"));
        Assert.Single(_floors.List());
        Assert.Equal("002", _floors.List()[0].CardNo);
    }

    [Fact]
    public void 不合法卡號與樓層被擋下()
    {
        Assert.Throws<ArgumentException>(() => AccessCardFloorPolicy.NormalizeCardNo(""));
        Assert.Throws<ArgumentException>(() => AccessCardFloorPolicy.NormalizeCardNo("   "));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessCardFloorPolicy.ValidateRelayId(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AccessCardFloorPolicy.ValidateRelayId(97));
        Assert.Throws<ArgumentException>(() => _floors.Set("", 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _floors.Set("001", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => _floors.ReplaceForCard("001", [1, 97]));
        Assert.Empty(_floors.List());
    }

    [Fact]
    public void 樓層權限會隨備份匯出匯入()
    {
        _floors.ReplaceForCard("001", [2, 6]);
        var backup = new AccessConfigBackupRepository(_store);
        var json = backup.Export();

        Assert.Contains("access_card_floors", json);
        Assert.Contains("\"card_no\":\"001\"", json);

        _floors.ClearCard("001");
        Assert.Empty(_floors.List());
        var report = backup.Import(json, dryRun: false);
        Assert.True(report.Ok);

        Assert.Equal([2, 6], _floors.ListByCard("001").Select(static f => f.RelayId).ToList());
    }

    [Fact]
    public void 空白卡號查詢與清空回空結果且空樓層清單等於清空()
    {
        _floors.Set("001", 2);
        Assert.Empty(_floors.ListByCard(null));
        Assert.Empty(_floors.ListByCard("  "));
        Assert.Equal([2], _floors.ListByCard(" 001 ").Select(static f => f.RelayId));
        Assert.Equal(0, _floors.ClearCard(" "));
        Assert.Equal(0, _floors.ReplaceForCard("001", null));
        Assert.Empty(_floors.List());
    }

    [Fact]
    public void 服務層的樓層邊界值可以寫入且卡號為空會擋下()
    {
        Assert.Throws<ArgumentException>(() => AccessCardFloorPolicy.NormalizeCardNo(null));
        var first = _floors.Set("001", AccessCardFloorPolicy.MinRelayId);
        var second = _floors.Set("001", AccessCardFloorPolicy.MaxRelayId);
        Assert.NotEqual(first, second);
        Assert.Equal(
            [AccessCardFloorPolicy.MinRelayId, AccessCardFloorPolicy.MaxRelayId],
            _floors.ListByCard("001").Select(static f => f.RelayId).ToList());
    }

}
