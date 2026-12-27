using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 區段卡號倉儲（<see cref="AccessBlockCardRepository"/>，§245）。
///
/// <para>
/// 對應 Pongee block mode（起卡號／迄卡號／啟用）：起迄必填、兩端都是十進位數字時檢查起 ≤ 迄
/// 且區段卡數 ≤ 32,000（訊息 1712）、起迄組合唯一、清單依起卡號排序。只存與顯示、不下發。
/// </para>
/// </summary>
public sealed class AccessBlockCardRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessBlockCardRepository _blocks;

    public AccessBlockCardRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-blockcard-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _blocks = new AccessBlockCardRepository(_store);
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
    public void 一開始沒有任何區段()
    {
        Assert.Empty(_blocks.List());
        Assert.Null(_blocks.Get(1));
    }

    [Fact]
    public void 新增後讀得回全部欄位()
    {
        var id = _blocks.Add("00010001", "00010500");

        var saved = _blocks.Get(id)!;
        Assert.Equal("00010001", saved.StartCard);
        Assert.Equal("00010500", saved.EndCard);
        Assert.True(saved.Enabled);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 清單依起卡號再依序號排序()
    {
        var late = _blocks.Add("00020000", "00020010");
        var early = _blocks.Add("00010000", "00010010");
        var mid = _blocks.Add("00015000", "00015010");

        Assert.Equal([early, mid, late], _blocks.List().Select(b => b.Id).ToArray());
    }

    [Fact]
    public void 更新後欄位改變且可停用()
    {
        var id = _blocks.Add("00010000", "00010010");

        Assert.True(_blocks.Update(id, "00010000", "00010020", enabled: false));

        var updated = _blocks.Get(id)!;
        Assert.Equal("00010020", updated.EndCard);
        Assert.False(updated.Enabled);
    }

    [Fact]
    public void 更新與刪除不存在回false()
    {
        Assert.False(_blocks.Update(999, "1", "2", true));
        Assert.False(_blocks.Delete(999));
    }

    [Fact]
    public void 刪除後清單少一筆()
    {
        var id = _blocks.Add("00030000", "00030010");

        Assert.True(_blocks.Delete(id));
        Assert.Empty(_blocks.List());
        Assert.Null(_blocks.Get(id));
    }

    [Fact]
    public void 同一個起迄組合不能重複新增()
    {
        _blocks.Add("00040000", "00040010");

        var ex = Assert.Throws<ArgumentException>(() => _blocks.Add("00040000", "00040010"));
        Assert.Contains("00040000", ex.Message);
        Assert.Single(_blocks.List());
    }

    [Fact]
    public void 更新成別人的起迄會被擋下但自己的可以()
    {
        var first = _blocks.Add("00050000", "00050010");
        var second = _blocks.Add("00060000", "00060010");

        Assert.Throws<ArgumentException>(() => _blocks.Update(second, "00050000", "00050010", true));
        Assert.Equal("00060000", _blocks.Get(second)!.StartCard);

        Assert.True(_blocks.Update(first, "00050000", "00050010", enabled: false));
        Assert.False(_blocks.Get(first)!.Enabled);
    }

    [Fact]
    public void 起卡號與迄卡號不能是空白()
    {
        Assert.Throws<ArgumentException>(() => _blocks.Add("", "00070010"));
        Assert.Throws<ArgumentException>(() => _blocks.Add("   ", "00070010"));
        Assert.Throws<ArgumentException>(() => _blocks.Add("00070000", ""));
        Assert.Throws<ArgumentException>(() => _blocks.Add("00070000", "  "));
        Assert.Empty(_blocks.List());
    }

    [Fact]
    public void 起卡號大於迄卡號會被擋下()
    {
        var ex = Assert.Throws<ArgumentException>(() => _blocks.Add("00090010", "00090000"));
        Assert.Contains("起卡號不可大於迄卡號", ex.Message);
        Assert.Empty(_blocks.List());
    }

    [Fact]
    public void 區段卡數超過三萬兩千張會被擋下()
    {
        var ex = Assert.Throws<ArgumentException>(() => _blocks.Add("00000001", "00032001"));
        Assert.Contains("32000", ex.Message);
        Assert.Empty(_blocks.List());

        // 剛好 32,000 張可以。
        var id = _blocks.Add("00000001", "00032000");
        Assert.Equal(32000, AccessBlockCardRules.CardCount("00000001", "00032000"));
        Assert.Equal(id, _blocks.Get(id)!.Id);
    }

    [Fact]
    public void 欄位長度超過上限會被擋下()
    {
        Assert.Throws<ArgumentException>(() => _blocks.Add(new string('9', 65), "1"));
        Assert.Throws<ArgumentException>(() => _blocks.Add("1", new string('9', 65)));
        Assert.Empty(_blocks.List());
    }

    [Fact]
    public void 非數字的卡號也收但不計算卡數()
    {
        var id = _blocks.Add("ABCD0001", "ABCD00FF");

        Assert.Equal("ABCD0001", _blocks.Get(id)!.StartCard);
        Assert.Null(AccessBlockCardRules.CardCount("ABCD0001", "ABCD00FF"));
    }

    [Fact]
    public void 區段卡數計算包含頭尾()
    {
        Assert.Equal(1, AccessBlockCardRules.CardCount("100", "100"));
        Assert.Equal(11, AccessBlockCardRules.CardCount("100", "110"));
        Assert.Null(AccessBlockCardRules.CardCount("200", "100"));
        Assert.Null(AccessBlockCardRules.CardCount("100", "abc"));
        Assert.Null(AccessBlockCardRules.CardCount(null, "100"));
    }

    [Fact]
    public void 頭尾空白會正規化()
    {
        var id = _blocks.Add(" 00080000 ", " 00080010 ");

        var saved = _blocks.Get(id)!;
        Assert.Equal("00080000", saved.StartCard);
        Assert.Equal("00080010", saved.EndCard);
    }
}
