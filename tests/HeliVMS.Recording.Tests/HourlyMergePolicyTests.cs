using HeliVMS.Recording;
using HeliVMS.Storage;

namespace HeliVMS.Recording.Tests;

/// <summary>
/// 小時合併開關的設定解析（<see cref="HourlyMergePolicy.Read"/>，§218）。
///
/// <para>
/// 這個開關是純字串設定：寫錯（<c>yes</c>／<c>on</c>／空白）必須安靜地回到預設關閉，
/// 不能拋例外把設定頁或排程整圈弄掛；而 <c>1</c>／<c>true</c>／<c>True</c> 都必須算「開」，
/// 否則操作員在設定頁勾了卻沒有合併，畫面上也看不出來。
/// </para>
/// </summary>
public sealed class HourlyMergePolicyTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public HourlyMergePolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-hmpolicy-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    [Theory]
    [InlineData("1")]
    [InlineData("true")]
    [InlineData("True")]
    public void 開關寫成這些值時視為啟用(string raw)
    {
        _settings.Set(HourlyMergePolicy.SettingKey, raw);

        Assert.True(HourlyMergePolicy.Read(_store));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("false")]
    [InlineData("False")]
    [InlineData("yes")]
    [InlineData("")]
    public void 關閉或無法解析的值一律回到預設關閉(string raw)
    {
        _settings.Set(HourlyMergePolicy.SettingKey, raw);

        Assert.False(HourlyMergePolicy.Read(_store));
        Assert.False(HourlyMergePolicy.DefaultEnabled);
    }

    [Fact]
    public void 未設定時採用預設值且資料庫為空時不會拋例外()
    {
        Assert.False(HourlyMergePolicy.Read(_store));
    }

    [Fact]
    public void 沒有資料庫時直接拋出參數例外()
    {
        Assert.Throws<ArgumentNullException>(() => HourlyMergePolicy.Read(null!));
    }
}
