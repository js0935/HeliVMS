using HeliVMS.Alarms;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 控制器管理命令下發的開關（§259）：<c>access.command_dispatch</c> 預設關，
/// 只有 <c>1</c>／<c>true</c>（不分大小寫、可帶空白）才開；其餘字串一律關。
/// </summary>
public sealed class AccessCommandDispatchPolicyTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessCommandDispatchPolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-cmd-policy-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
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
    [InlineData("1", true)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData(" True ", true)]
    [InlineData("0", false)]
    [InlineData("false", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void 設定值只有1或true才算開啟(string? raw, bool expected)
    {
        Assert.Equal(expected, AccessCommandDispatchPolicy.IsEnabledValue(raw));
    }

    [Fact]
    public void 資料庫設定預設關閉設定後開啟()
    {
        var settings = new SettingsRepository(_store);

        Assert.False(AccessCommandDispatchPolicy.IsEnabled(_store));

        settings.Set(AccessCommandDispatchPolicy.SettingKey, "1");
        Assert.True(AccessCommandDispatchPolicy.IsEnabled(_store));

        settings.Set(AccessCommandDispatchPolicy.SettingKey, "0");
        Assert.False(AccessCommandDispatchPolicy.IsEnabled(_store));
    }

    [Fact]
    public void 傳入null會丟ArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => AccessCommandDispatchPolicy.IsEnabled((SqliteStore)null!));
        Assert.Throws<ArgumentNullException>(() => AccessCommandDispatchPolicy.IsEnabled((SettingsRepository)null!));
    }
}
