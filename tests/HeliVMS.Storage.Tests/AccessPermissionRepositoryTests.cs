namespace HeliVMS.Storage.Tests;

/// <summary>
/// 卡號↔門權限矩陣（§98，SqliteStore v61）：allow／deny／撤銷、CanPass 的三種結果
/// （沒有資料＝null 不套用、allow＝true、其他＝false）、刪卡連帶清掉權限。
/// </summary>
public class AccessPermissionRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessCardRepository _cards;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessPermissionRepository _permissions;

    public AccessPermissionRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-perm-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _cards = new AccessCardRepository(_store);
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _permissions = new AccessPermissionRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    private (long CardId, long DoorA, long DoorB) Seed()
    {
        var cardId = _cards.Add("00012345", "王小明");
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        return (cardId, doorA, doorB);
    }

    [Fact]
    public void 沒有權限資料時CanPass回null()
    {
        var (cardId, doorA, _) = Seed();

        Assert.Null(_permissions.CanPass(cardId, doorA));
        Assert.False(_permissions.HasAny(cardId));
    }

    [Fact]
    public void 允許的門CanPass回true()
    {
        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);

        Assert.True(_permissions.CanPass(cardId, doorA));
        Assert.True(_permissions.HasAny(cardId));
    }

    [Fact]
    public void 只有允許其他門時這道門CanPass回false()
    {
        var (cardId, doorA, doorB) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);

        Assert.False(_permissions.CanPass(cardId, doorB));
    }

    [Fact]
    public void 明確拒絕的門CanPass回false()
    {
        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: false);

        Assert.False(_permissions.CanPass(cardId, doorA));
        Assert.True(_permissions.HasAny(cardId));
    }

    [Fact]
    public void 同一張卡同一道門重複設定會覆寫()
    {
        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);
        _permissions.Set(cardId, doorA, allowed: false);

        Assert.False(_permissions.CanPass(cardId, doorA));
        Assert.Single(_permissions.ListByCard(cardId));
    }

    [Fact]
    public void 撤銷後回到沒有權限資料()
    {
        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);

        _permissions.Revoke(cardId, doorA);

        Assert.Null(_permissions.CanPass(cardId, doorA));
        Assert.False(_permissions.HasAny(cardId));
    }

    [Fact]
    public void 刪除卡號會連帶清掉權限()
    {
        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);

        _cards.Delete(cardId);

        Assert.Empty(_permissions.ListByCard(cardId));
    }

    [Fact]
    public void 舊資料庫升級後補回權限表()
    {
        _store.Execute("DROP TABLE access_card_doors;");

        _store.Initialize();

        var (cardId, doorA, _) = Seed();
        _permissions.Set(cardId, doorA, allowed: true);
        Assert.True(_permissions.CanPass(cardId, doorA));
    }
}
