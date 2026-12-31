using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 反脅迫脅迫碼（§280）：脅迫碼格式、判定純函式、同卡 upsert／刪除、備份匯出匯入。
/// </summary>
public sealed class AccessCoercionTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDuressCodeRepository _codes;

    public AccessCoercionTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-duress-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _codes = new AccessDuressCodeRepository(_store);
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
    public void 脅迫碼格式必須是四位到八位數字()
    {
        Assert.Equal("1234", AccessCoercionRules.NormalizeCode(" 1234 "));
        Assert.Equal("12345678", AccessCoercionRules.NormalizeCode("12345678"));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCode("123"));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCode("123456789"));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCode("12ab"));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCode(""));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCardNo(" "));
    }

    [Fact]
    public void 判定純函式只認啟用中且密碼相符的卡()
    {
        var entries = new List<AccessDuressCode>
        {
            new(1, "001", "4321", true, null),
            new(2, "002", "8765", false, null),
        };

        Assert.True(AccessCoercionRules.IsDuressCode(entries, "001", "4321"));
        Assert.True(AccessCoercionRules.IsDuressCode(entries, " 001 ", " 4321 "));
        Assert.False(AccessCoercionRules.IsDuressCode(entries, "001", "1234"));
        Assert.False(AccessCoercionRules.IsDuressCode(entries, "002", "8765"));
        Assert.False(AccessCoercionRules.IsDuressCode(entries, "", "4321"));
        Assert.False(AccessCoercionRules.IsDuressCode(entries, "001", ""));
    }

    [Fact]
    public void 同卡設定會覆蓋舊碼且刪除不存在回false()
    {
        var first = _codes.Set("001", "1111");
        var second = _codes.Set("001", "2222");

        Assert.Equal(first, second);
        var row = Assert.Single(_codes.List());
        Assert.Equal("2222", row.DuressCode);
        Assert.True(row.Enabled);
        Assert.Equal("2222", _codes.GetByCard("001")!.DuressCode);
        Assert.Null(_codes.GetByCard("999"));

        Assert.True(_codes.Delete("001"));
        Assert.False(_codes.Delete("001"));
        Assert.Empty(_codes.List());
    }

    [Fact]
    public void 脅迫碼會隨備份匯出匯入()
    {
        _codes.Set("001", "4321");
        var backup = new AccessConfigBackupRepository(_store);
        var json = backup.Export();

        Assert.Contains("access_duress_codes", json);
        Assert.Contains("\"duress_code\":\"4321\"", json);

        _codes.Delete("001");
        Assert.Empty(_codes.List());
        var report = backup.Import(json, dryRun: false);
        Assert.True(report.Ok);

        Assert.Equal("4321", Assert.Single(_codes.List()).DuressCode);
    }

    [Fact]
    public void 空白卡號查詢與刪除回空結果且停用碼不會被判定為脅迫碼()
    {
        Assert.Null(_codes.GetByCard(null));
        Assert.Null(_codes.GetByCard("  "));
        Assert.False(_codes.Delete(null));
        Assert.False(_codes.Delete("  "));

        _codes.Set("001", "1111", enabled: false);
        var row = Assert.Single(_codes.List());
        Assert.False(row.Enabled);
        Assert.False(AccessCoercionRules.IsDuressCode([row], "001", "1111"));
    }

    [Fact]
    public void 脅迫碼與卡號為空時正規化會擋下且空集合輸入丟例外()
    {
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCode(null));
        Assert.Throws<ArgumentException>(() => AccessCoercionRules.NormalizeCardNo(null));
        Assert.Throws<ArgumentNullException>(() => AccessCoercionRules.IsDuressCode(null!, "001", "4321"));
        var entries = new List<AccessDuressCode> { new(1, "001", "4321", true, null) };
        Assert.False(AccessCoercionRules.IsDuressCode(entries, null, "4321"));
        Assert.False(AccessCoercionRules.IsDuressCode(entries, "001", null));
    }

}
