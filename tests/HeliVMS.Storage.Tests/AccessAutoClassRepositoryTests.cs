using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 自動班別倉儲（<see cref="AccessAutoClassRepository"/>，§249）。
///
/// <para>
/// 對應 Pongee <c>frmAutoClass</c>（勤務代碼、起迄 HH:mm、星期 1–127、啟用）與
/// <c>AutoClass.txt</c> 顯示行（<c>代碼,起始HHmm,結束HHmm,星期7位,啟用</c>）。
/// 只存與顯示、不下發，守的是 CRUD、代碼唯一、時間格式、星期遮罩與顯示行格式。
/// </para>
/// </summary>
public sealed class AccessAutoClassRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessAutoClassRepository _classes;

    public AccessAutoClassRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-autoclass-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _classes = new AccessAutoClassRepository(_store);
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
    public void 一開始沒有班別()
    {
        Assert.Empty(_classes.List());
        Assert.Null(_classes.Get(1));
    }

    [Fact]
    public void 新增後讀得回全部欄位()
    {
        var id = _classes.Add("11", "08:00", "12:00", 31);

        var saved = _classes.Get(id)!;
        Assert.Equal("11", saved.ClassCode);
        Assert.Equal("08:00", saved.StartTime);
        Assert.Equal("12:00", saved.EndTime);
        Assert.Equal(31, saved.WeekdayMask);
        Assert.True(saved.Enabled);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 清單依勤務代碼再依序號排序()
    {
        var late = _classes.Add("22", "13:00", "17:00", 31);
        var early = _classes.Add("11", "08:00", "12:00", 31);

        Assert.Equal([early, late], _classes.List().Select(c => c.Id).ToArray());
    }

    [Fact]
    public void 勤務代碼重複會被擋下()
    {
        _classes.Add("11", "08:00", "12:00", 31);

        var ex = Assert.Throws<ArgumentException>(() => _classes.Add("11", "13:00", "17:00", 31));
        Assert.Contains("11", ex.Message);
        Assert.Single(_classes.List());
    }

    [Fact]
    public void 更新後欄位改變且可停用()
    {
        var id = _classes.Add("11", "08:00", "12:00", 31);

        Assert.True(_classes.Update(id, "12", "09:00", "18:00", 62, enabled: false));

        var updated = _classes.Get(id)!;
        Assert.Equal("12", updated.ClassCode);
        Assert.Equal("09:00", updated.StartTime);
        Assert.Equal("18:00", updated.EndTime);
        Assert.Equal(62, updated.WeekdayMask);
        Assert.False(updated.Enabled);
    }

    [Fact]
    public void 更新成別人的代碼會被擋下但自己的代碼可以()
    {
        var first = _classes.Add("11", "08:00", "12:00", 31);
        var second = _classes.Add("22", "13:00", "17:00", 31);

        Assert.Throws<ArgumentException>(() => _classes.Update(second, "11", "13:00", "17:00", 31, true));
        Assert.Equal("22", _classes.Get(second)!.ClassCode);

        Assert.True(_classes.Update(first, "11", "08:30", "12:30", 31, true));
        Assert.Equal("08:30", _classes.Get(first)!.StartTime);
    }

    [Fact]
    public void 更新與刪除不存在回false()
    {
        Assert.False(_classes.Update(999, "11", "08:00", "12:00", 31, true));
        Assert.False(_classes.Delete(999));
    }

    [Fact]
    public void 刪除後清單少一筆()
    {
        var id = _classes.Add("11", "08:00", "12:00", 31);

        Assert.True(_classes.Delete(id));
        Assert.Empty(_classes.List());
        Assert.Null(_classes.Get(id));
    }

    [Fact]
    public void 勤務代碼不能空白且長度有上限()
    {
        Assert.Throws<ArgumentException>(() => _classes.Add("", "08:00", "12:00", 31));
        Assert.Throws<ArgumentException>(() => _classes.Add("   ", "08:00", "12:00", 31));
        Assert.Throws<ArgumentException>(() => _classes.Add(new string('9', 17), "08:00", "12:00", 31));
        Assert.Empty(_classes.List());
    }

    [Theory]
    [InlineData("8:00", "12:00")]
    [InlineData("08:00", "24:00")]
    [InlineData("08:60", "12:00")]
    [InlineData("0800", "12:00")]
    [InlineData("ab:cd", "12:00")]
    [InlineData("", "12:00")]
    public void 起迄時間格式不對會被擋下(string start, string end)
    {
        Assert.Throws<ArgumentException>(() => _classes.Add("11", start, end, 31));
        Assert.Empty(_classes.List());
    }

    [Fact]
    public void 起迄時間頭尾空白會正規化()
    {
        var id = _classes.Add("11", " 08:00 ", " 12:00 ", 31);

        var saved = _classes.Get(id)!;
        Assert.Equal("08:00", saved.StartTime);
        Assert.Equal("12:00", saved.EndTime);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(128)]
    public void 星期遮罩必須在一到一二七之間(int mask)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _classes.Add("11", "08:00", "12:00", mask));
        Assert.Empty(_classes.List());
    }

    [Fact]
    public void 星期遮罩邊界值都收()
    {
        var a = _classes.Add("11", "08:00", "12:00", 1);
        var b = _classes.Add("12", "08:00", "12:00", 127);

        Assert.Equal(1, _classes.Get(a)!.WeekdayMask);
        Assert.Equal(127, _classes.Get(b)!.WeekdayMask);
    }

    [Fact]
    public void 顯示行符合Pongee格式()
    {
        Assert.Equal("11,0800,1200,1111100,1", AccessAutoClassRules.FormatLine("11", "08:00", "12:00", 31, true));
        Assert.Equal("22,1300,1700,0000001,0", AccessAutoClassRules.FormatLine("22", "13:00", "17:00", 64, false));
        Assert.Equal("33,0000,2359,1111111,1", AccessAutoClassRules.FormatLine("33", "00:00", "23:59", 127, true));
    }

    [Fact]
    public void 中文星期呈現與門禁時段同一套()
    {
        Assert.Contains("週一～週五", AccessAutoClassRules.WeekdayTextZh(31));
        Assert.Equal("每天", AccessAutoClassRules.WeekdayTextZh(127));
        Assert.Contains("週日", AccessAutoClassRules.WeekdayTextZh(64));
    }
}
