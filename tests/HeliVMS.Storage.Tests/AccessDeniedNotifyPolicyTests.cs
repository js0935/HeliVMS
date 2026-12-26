using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>刷卡被拒通知的設定解析與節流（§172，純函式）。</summary>
public sealed class AccessDeniedNotifyPolicyTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessDeniedNotifyPolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-denied-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void 開關設定預設關閉且接受常見的開啟寫法()
    {
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled((string?)null));
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled(""));
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled("0"));
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled("off"));
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled("random"));
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled("1"));
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled("true"));
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled("TRUE"));
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled(" on "));
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled("yes"));

        var settings = new SettingsRepository(_store);
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled(settings));
        settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "1");
        Assert.True(AccessDeniedNotifyPolicy.IsEnabled(settings));
        settings.Set(AccessDeniedNotifyPolicy.EnabledSettingKey, "0");
        Assert.False(AccessDeniedNotifyPolicy.IsEnabled(settings));
    }

    [Fact]
    public void 節流窗內不通知窗滿與從未通知或時間倒退可通知()
    {
        var window = TimeSpan.FromSeconds(AccessDeniedNotifyPolicy.DefaultThrottleSeconds);
        Assert.Equal(60, AccessDeniedNotifyPolicy.DefaultThrottleSeconds);

        Assert.True(AccessDeniedNotifyPolicy.ShouldNotify(null, T0, window));
        Assert.False(AccessDeniedNotifyPolicy.ShouldNotify(T0, T0.AddSeconds(1), window));
        Assert.False(AccessDeniedNotifyPolicy.ShouldNotify(T0, T0.AddSeconds(59), window));
        Assert.True(AccessDeniedNotifyPolicy.ShouldNotify(T0, T0.AddSeconds(60), window));
        Assert.True(AccessDeniedNotifyPolicy.ShouldNotify(T0, T0.AddSeconds(61), window));
        Assert.True(AccessDeniedNotifyPolicy.ShouldNotify(T0, T0.AddSeconds(-5), window));
    }
}
