using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 定時切換讀卡模式倉儲（<see cref="AccessSwitchCardRepository"/>，§241）。
///
/// <para>
/// 對應 Pongee <c>SwitchCard</c>（<c>ttime</c>／<c>CardMode</c>／<c>Weekday</c>）：時間 HH:mm、
/// 模式四選一、星期遮罩 1–255（bit0＝週一 … bit6＝週日、bit7＝國定假日）、同一個時間只能一筆。
/// 只存與顯示、不下發，所以這裡守的是 CRUD、排序、驗證與重複時間。
/// </para>
/// </summary>
public sealed class AccessSwitchCardRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessSwitchCardRepository _cards;

    public AccessSwitchCardRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-switchcard-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _cards = new AccessSwitchCardRepository(_store);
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
    public void 一開始沒有任何排程()
    {
        Assert.Empty(_cards.List());
        Assert.Null(_cards.Get(1));
    }

    [Fact]
    public void 新增後讀得回全部欄位()
    {
        var id = _cards.Add("07:30", "card_password", 31);

        var saved = _cards.Get(id)!;
        Assert.Equal("07:30", saved.SwitchTime);
        Assert.Equal("card_password", saved.CardMode);
        Assert.Equal(31, saved.WeekdayMask);
        Assert.True(saved.Enabled);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 清單依切換時間再依序號排序()
    {
        var late = _cards.Add("18:00", "card_only", 31);
        var early = _cards.Add("07:30", "pin_only", 31);
        var noon = _cards.Add("12:00", "card_password", 31);

        Assert.Equal([early, noon, late], _cards.List().Select(c => c.Id).ToArray());
    }

    [Fact]
    public void 更新後欄位改變且時間可換()
    {
        var id = _cards.Add("07:30", "card_only", 31);

        Assert.True(_cards.Update(id, "08:15", "pin_only", 0x80 | 0x60, enabled: false));

        var updated = _cards.Get(id)!;
        Assert.Equal("08:15", updated.SwitchTime);
        Assert.Equal("pin_only", updated.CardMode);
        Assert.Equal(0x80 | 0x60, updated.WeekdayMask);
        Assert.False(updated.Enabled);
    }

    [Fact]
    public void 更新不存在的排程回false()
    {
        Assert.False(_cards.Update(999, "07:30", "card_only", 31, true));
    }

    [Fact]
    public void 刪除後清單少一筆且再刪回false()
    {
        var id = _cards.Add("07:30", "card_only", 31);

        Assert.True(_cards.Delete(id));
        Assert.Empty(_cards.List());
        Assert.Null(_cards.Get(id));
        Assert.False(_cards.Delete(id));
    }

    [Fact]
    public void 同一個切換時間不能重複新增()
    {
        _cards.Add("07:30", "card_only", 31);

        var ex = Assert.Throws<ArgumentException>(() => _cards.Add("07:30", "pin_only", 31));
        Assert.Contains("07:30", ex.Message);
        Assert.Single(_cards.List());
    }

    [Fact]
    public void 更新成別人的時間會被擋下但改成自己的時間可以()
    {
        var first = _cards.Add("07:30", "card_only", 31);
        var second = _cards.Add("18:00", "pin_only", 31);

        Assert.Throws<ArgumentException>(() => _cards.Update(second, "07:30", "pin_only", 31, true));
        Assert.Equal("18:00", _cards.Get(second)!.SwitchTime);

        // 改自己的時間（原值）不算重複。
        Assert.True(_cards.Update(first, "07:30", "card_password", 31, true));
    }

    [Theory]
    [InlineData("7:30")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("1230")]
    [InlineData("12:3")]
    [InlineData("ab:cd")]
    [InlineData("")]
    public void 切換時間格式不對會被擋下(string time)
    {
        Assert.Throws<ArgumentException>(() => _cards.Add(time, "card_only", 31));
        Assert.Empty(_cards.List());
    }

    [Fact]
    public void 切換時間頭尾空白會正規化()
    {
        var id = _cards.Add(" 07:30 ", "card_only", 31);

        Assert.Equal("07:30", _cards.Get(id)!.SwitchTime);
    }

    [Theory]
    [InlineData("card_only")]
    [InlineData("card_password")]
    [InlineData("card_or_pin")]
    [InlineData("pin_only")]
    public void 四種刷卡模式都收(string mode)
    {
        var id = _cards.Add("07:30", mode, 31);

        Assert.Equal(mode, _cards.Get(id)!.CardMode);
    }

    [Fact]
    public void 刷卡模式不在清單內會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _cards.Add("07:30", "magic", 31));
        Assert.Empty(_cards.List());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(256)]
    public void 星期遮罩必須在一到二五五之間(int mask)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _cards.Add("07:30", "card_only", mask));
        Assert.Empty(_cards.List());
    }

    [Fact]
    public void 國定假日是第八位且呈現文字會帶出來()
    {
        Assert.False(AccessSwitchCardRules.HasHoliday(31));
        Assert.True(AccessSwitchCardRules.HasHoliday(31 | AccessSwitchCardRules.HolidayBit));

        var weekday = AccessSwitchCardRules.WeekdayTextZh(31);
        Assert.Contains("週一～週五", weekday);
        Assert.DoesNotContain("國定假日", weekday);

        var withHoliday = AccessSwitchCardRules.WeekdayTextZh(31 | AccessSwitchCardRules.HolidayBit);
        Assert.Contains("週一～週五", withHoliday);
        Assert.EndsWith("＋國定假日", withHoliday);

        // 只選國定假日也合法。
        Assert.Equal("未選星期＋國定假日", AccessSwitchCardRules.WeekdayTextZh(AccessSwitchCardRules.HolidayBit));
        var id = _cards.Add("09:00", "card_only", AccessSwitchCardRules.HolidayBit);
        Assert.Equal(AccessSwitchCardRules.HolidayBit, _cards.Get(id)!.WeekdayMask);
    }
}
