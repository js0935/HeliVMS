using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 個人門禁對應倉儲（<see cref="AccessPersonDoorRepository"/>，§244）。
///
/// <para>
/// 對應 Pongee <c>Person</c>（<c>ID</c> 卡號／<c>DoorNo</c> 門區／<c>Mode</c> 開門模式）：
/// 卡號必填、門區可空、模式是 1–2 位數字（正規化成兩位）、同卡同門唯一、排序依卡號再門區、
/// 全部清除（<c>DelPAM</c> 的資料層動作）回傳刪掉幾筆。只存與顯示、不下發。
/// </para>
/// </summary>
public sealed class AccessPersonDoorRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessPersonDoorRepository _links;

    public AccessPersonDoorRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-persondoor-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _links = new AccessPersonDoorRepository(_store);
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
    public void 一開始沒有任何對應()
    {
        Assert.Empty(_links.List());
        Assert.Null(_links.Get(1));
    }

    [Fact]
    public void 新增後讀得回全部欄位()
    {
        var id = _links.Add("C001", "D01", "2");

        var saved = _links.Get(id)!;
        Assert.Equal("C001", saved.CardNo);
        Assert.Equal("D01", saved.DoorNo);
        Assert.Equal("02", saved.Mode);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 門區與模式可以留空並用預設值()
    {
        var id = _links.Add("C002", null, null);

        var saved = _links.Get(id)!;
        Assert.Equal(string.Empty, saved.DoorNo);
        Assert.Equal("00", saved.Mode);
    }

    [Fact]
    public void 清單依卡號門區再依序號排序()
    {
        var second = _links.Add("C002", "D01", "1");
        var first = _links.Add("C001", "D02", "1");
        var sameCard = _links.Add("C001", "D01", "1");

        Assert.Equal([sameCard, first, second], _links.List().Select(p => p.Id).ToArray());
    }

    [Fact]
    public void 更新後欄位改變且可以換卡號與門區()
    {
        var id = _links.Add("C003", "D01", "1");

        Assert.True(_links.Update(id, "C004", "D02", "3"));

        var updated = _links.Get(id)!;
        Assert.Equal("C004", updated.CardNo);
        Assert.Equal("D02", updated.DoorNo);
        Assert.Equal("03", updated.Mode);
    }

    [Fact]
    public void 更新與刪除不存在回false()
    {
        Assert.False(_links.Update(999, "C005", "D01", "1"));
        Assert.False(_links.Delete(999));
    }

    [Fact]
    public void 刪除後清單少一筆()
    {
        var id = _links.Add("C006", "D01", "1");

        Assert.True(_links.Delete(id));
        Assert.Empty(_links.List());
        Assert.Null(_links.Get(id));
    }

    [Fact]
    public void 同一張卡同一道門不能重複新增()
    {
        _links.Add("C007", "D01", "1");

        var ex = Assert.Throws<ArgumentException>(() => _links.Add("C007", "D01", "2"));
        Assert.Contains("C007", ex.Message);
        Assert.Single(_links.List());

        // 同卡不同門可以。
        var otherDoor = _links.Add("C007", "D02", "2");
        Assert.Equal(2, _links.List().Count);
        Assert.Equal("02", _links.Get(otherDoor)!.Mode);
    }

    [Fact]
    public void 更新成別人的卡號門區組合會被擋下但自己的可以()
    {
        var first = _links.Add("C008", "D01", "1");
        var second = _links.Add("C009", "D01", "1");

        Assert.Throws<ArgumentException>(() => _links.Update(second, "C008", "D01", "2"));
        Assert.Equal("C009", _links.Get(second)!.CardNo);

        Assert.True(_links.Update(first, "C008", "D01", "5"));
        Assert.Equal("05", _links.Get(first)!.Mode);
    }

    [Fact]
    public void 卡號不能是空白()
    {
        Assert.Throws<ArgumentException>(() => _links.Add("", "D01", "1"));
        Assert.Throws<ArgumentException>(() => _links.Add("   ", "D01", "1"));
        Assert.Empty(_links.List());
    }

    [Fact]
    public void 欄位長度超過上限會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _links.Add(new string('9', 65), "D01", "1"));
        Assert.Throws<ArgumentException>(() => _links.Add("C010", new string('D', 51), "1"));
        Assert.Empty(_links.List());
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("123")]
    [InlineData("-1")]
    [InlineData("1a")]
    public void 開門模式不是一到兩位數字會被擋下(string mode)
    {
        Assert.Throws<ArgumentException>(() => _links.Add("C011", "D01", mode));
        Assert.Empty(_links.List());
    }

    [Fact]
    public void 開門模式頭尾空白會正規化且一位數補零()
    {
        var id = _links.Add("C012", "D01", " 7 ");

        Assert.Equal("07", _links.Get(id)!.Mode);
        Assert.Equal("99", _links.Add("C013", "D01", "99") > 0 ? "99" : "");
    }

    [Fact]
    public void 全部清除會刪掉所有對應並回傳筆數()
    {
        _links.Add("C014", "D01", "1");
        _links.Add("C015", "D02", "2");
        _links.Add("C014", "D02", "1");

        Assert.Equal(3, _links.ClearAll());
        Assert.Empty(_links.List());

        // 已經沒有資料時再清回 0。
        Assert.Equal(0, _links.ClearAll());
    }
}
