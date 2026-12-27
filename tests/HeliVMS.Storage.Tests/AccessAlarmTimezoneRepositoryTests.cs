using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 告警時區倉儲（<see cref="AccessAlarmTimezoneRepository"/>，§243）。
///
/// <para>
/// 對應 Pongee <c>AlarmTZ</c>（<c>TZno</c>／<c>tzData1</c>／<c>tzdata2</c>／<c>Duration</c>）與
/// <c>FrmAlarmTimer</c>：時區代號 00–15（訊息 1575）、代號唯一、時段資料上限 50 字、
/// 持續時間 0–65535 秒。只存與顯示、不下發。
/// </para>
/// </summary>
public sealed class AccessAlarmTimezoneRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessAlarmTimezoneRepository _zones;

    public AccessAlarmTimezoneRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-alarmtz-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _zones = new AccessAlarmTimezoneRepository(_store);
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
    public void 一開始沒有任何告警時區()
    {
        Assert.Empty(_zones.List());
        Assert.Null(_zones.Get(1));
    }

    [Fact]
    public void 新增後讀得回全部欄位()
    {
        var id = _zones.Add(3, "08:00-12:00", "13:00-17:00", 60);

        var saved = _zones.Get(id)!;
        Assert.Equal(3, saved.TzNo);
        Assert.Equal("08:00-12:00", saved.TzData1);
        Assert.Equal("13:00-17:00", saved.TzData2);
        Assert.Equal(60, saved.Duration);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 清單依時區代號再依序號排序()
    {
        var late = _zones.Add(15, "a", "b", 1);
        var early = _zones.Add(0, "a", "b", 1);
        var mid = _zones.Add(7, "a", "b", 1);

        Assert.Equal([early, mid, late], _zones.List().Select(z => z.Id).ToArray());
    }

    [Fact]
    public void 更新後欄位改變且代號可以換()
    {
        var id = _zones.Add(3, "a", "b", 60);

        Assert.True(_zones.Update(id, 9, "c", "d", 120));

        var updated = _zones.Get(id)!;
        Assert.Equal(9, updated.TzNo);
        Assert.Equal("c", updated.TzData1);
        Assert.Equal("d", updated.TzData2);
        Assert.Equal(120, updated.Duration);
    }

    [Fact]
    public void 更新與刪除不存在回false()
    {
        Assert.False(_zones.Update(999, 1, "a", "b", 1));
        Assert.False(_zones.Delete(999));
    }

    [Fact]
    public void 刪除後清單少一筆()
    {
        var id = _zones.Add(1, "a", "b", 1);

        Assert.True(_zones.Delete(id));
        Assert.Empty(_zones.List());
        Assert.Null(_zones.Get(id));
    }

    [Fact]
    public void 同一個時區代號不能重複新增()
    {
        _zones.Add(5, "a", "b", 1);

        var ex = Assert.Throws<ArgumentException>(() => _zones.Add(5, "c", "d", 2));
        Assert.Contains("05", ex.Message);
        Assert.Single(_zones.List());
    }

    [Fact]
    public void 更新成別人的代號會被擋下但自己的代號可以()
    {
        var first = _zones.Add(1, "a", "b", 1);
        var second = _zones.Add(2, "c", "d", 2);

        Assert.Throws<ArgumentException>(() => _zones.Update(second, 1, "c", "d", 2));
        Assert.Equal(2, _zones.Get(second)!.TzNo);

        Assert.True(_zones.Update(first, 1, "a2", "b2", 3));
        Assert.Equal("a2", _zones.Get(first)!.TzData1);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(16)]
    [InlineData(99)]
    public void 時區代號必須在零到十五之間(int tzNo)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _zones.Add(tzNo, "a", "b", 1));
        Assert.Empty(_zones.List());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(15)]
    public void 時區代號邊界值都收(int tzNo)
    {
        var id = _zones.Add(tzNo, "a", "b", 1);

        Assert.Equal(tzNo, _zones.Get(id)!.TzNo);
    }

    [Fact]
    public void 時段資料超過五十字會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _zones.Add(1, new string('a', 51), "b", 1));
        Assert.Throws<ArgumentException>(() => _zones.Add(1, "a", new string('b', 51), 1));
        Assert.Empty(_zones.List());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void 持續時間超出範圍會被擋下(int duration)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _zones.Add(1, "a", "b", duration));
        Assert.Empty(_zones.List());
    }

    [Fact]
    public void 持續時間邊界值與空白時段資料都收()
    {
        var id = _zones.Add(1, null, "  ", 0);

        var saved = _zones.Get(id)!;
        Assert.Equal(string.Empty, saved.TzData1);
        Assert.Equal(string.Empty, saved.TzData2);
        Assert.Equal(0, saved.Duration);

        var max = _zones.Add(2, "a", "b", 65535);
        Assert.Equal(65535, _zones.Get(max)!.Duration);
    }
}
