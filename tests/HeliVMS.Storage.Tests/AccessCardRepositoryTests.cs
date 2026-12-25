using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁卡號名冊與門的比對設定（§94，SqliteStore v59）：卡號唯一、有效期間驗證、
/// 門的 compare_* 欄位預設不比對（舊行為不變），舊庫升級後兩者都會補上。
/// </summary>
public class AccessCardRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessCardRepository _cards;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessCardRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-card-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _cards = new AccessCardRepository(_store);
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    private static DateTime T(int day) => new(2026, 12, day, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 卡號新增後可以讀回同樣的欄位()
    {
        var id = _cards.Add("00012345", "王小明", T(1), T(31));

        var card = _cards.Get(id);

        Assert.NotNull(card);
        Assert.Equal("00012345", card!.CardNo);
        Assert.Equal("王小明", card.Name);
        Assert.Equal(T(1), card.ValidFromUtc);
        Assert.Equal(T(31), card.ValidToUtc);
        Assert.True(card.Enabled);
    }

    [Fact]
    public void 同一個卡號不能重複新增()
    {
        _cards.Add("00012345", "王小明");

        Assert.Throws<SqliteException>(() => _cards.Add("00012345", "另一個人"));
    }

    [Fact]
    public void 有效迄日早於起日會被拒絕()
    {
        Assert.Throws<ArgumentException>(() => _cards.Add("00012345", "王小明", T(31), T(1)));
    }

    [Fact]
    public void 可以用卡號查到卡()
    {
        _cards.Add("00012345", "王小明");

        var card = _cards.FindByCardNo(" 00012345 ");

        Assert.NotNull(card);
        Assert.Equal("王小明", card!.Name);
    }

    [Fact]
    public void 沒有設定有效期間時兩個日期都是空的()
    {
        var id = _cards.Add("00012345");

        var card = _cards.Get(id);

        Assert.Null(card!.ValidFromUtc);
        Assert.Null(card.ValidToUtc);
    }

    [Fact]
    public void 門的比對設定預設全部不比對()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");

        var door = _doors.Get(doorId);

        Assert.False(door!.CompareCard);
        Assert.False(door.CompareTimezone);
        Assert.False(door.CompareValidity);
    }

    [Fact]
    public void 門的比對設定可以儲存並讀回()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", "In", true, compareCard: true, compareValidity: true);

        var door = _doors.Get(doorId);

        Assert.True(door!.CompareCard);
        Assert.False(door.CompareTimezone);
        Assert.True(door.CompareValidity);
    }

    [Fact]
    public void 舊資料庫升級後補回卡號表與門的比對欄位()
    {
        _store.Execute("DROP TABLE access_cards;");
        _store.Execute("ALTER TABLE access_doors DROP COLUMN compare_card;");
        _store.Execute("ALTER TABLE access_doors DROP COLUMN compare_timezone;");
        _store.Execute("ALTER TABLE access_doors DROP COLUMN compare_validity;");

        _store.Initialize();

        Assert.True(_cards.Add("00099999", "新卡") > 0);
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 2, "後門", "Out", true, compareCard: true);
        Assert.True(_doors.Get(doorId)!.CompareCard);
    }
}
