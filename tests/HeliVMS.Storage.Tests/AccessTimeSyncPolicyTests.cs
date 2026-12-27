using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 定期自動對時與偏差告警的純函式規則（§184）：設定預設／夾回邊界、哪道門到期該對時、偏差是否超標。
/// </summary>
public sealed class AccessTimeSyncPolicyTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public AccessTimeSyncPolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timesync-policy-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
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

    private static AccessDoor Door(DateTime? lastSync = null, int offset = 0) =>
        new(1, 1, 1, "前門", "In", true, ClockOffsetSeconds: offset, LastTimeSyncUtc: lastSync);

    [Fact]
    public void 設定預設關閉且缺值壞值夾回邊界()
    {
        var defaults = AccessTimeSyncPolicy.ReadSettings(_settings);
        Assert.False(defaults.Enabled);
        Assert.Equal(24, defaults.IntervalHours);
        Assert.Equal(300, defaults.MaxOffsetSeconds);

        _settings.Set(AccessTimeSyncPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessTimeSyncPolicy.IntervalHoursSettingKey, "999");
        _settings.Set(AccessTimeSyncPolicy.MaxOffsetSecondsSettingKey, "abc");
        var clamped = AccessTimeSyncPolicy.ReadSettings(_settings);
        Assert.True(clamped.Enabled);
        Assert.Equal(168, clamped.IntervalHours);
        Assert.Equal(300, clamped.MaxOffsetSeconds);

        _settings.Set(AccessTimeSyncPolicy.IntervalHoursSettingKey, "0");
        _settings.Set(AccessTimeSyncPolicy.MaxOffsetSecondsSettingKey, "10");
        var clamped2 = AccessTimeSyncPolicy.ReadSettings(_settings);
        Assert.Equal(1, clamped2.IntervalHours);
        Assert.Equal(10, clamped2.MaxOffsetSeconds);

        Assert.True(AccessTimeSyncPolicy.IsValidIntervalHours(1));
        Assert.True(AccessTimeSyncPolicy.IsValidIntervalHours(168));
        Assert.False(AccessTimeSyncPolicy.IsValidIntervalHours(0));
        Assert.False(AccessTimeSyncPolicy.IsValidIntervalHours(169));
        Assert.True(AccessTimeSyncPolicy.IsValidMaxOffsetSeconds(1));
        Assert.True(AccessTimeSyncPolicy.IsValidMaxOffsetSeconds(86400));
        Assert.False(AccessTimeSyncPolicy.IsValidMaxOffsetSeconds(0));
        Assert.False(AccessTimeSyncPolicy.IsValidMaxOffsetSeconds(86401));
    }

    [Fact]
    public void 從未對時或超過間隔才算到期()
    {
        var now = new DateTime(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);
        Assert.True(AccessTimeSyncPolicy.IsDue(Door(), now, 24));
        Assert.False(AccessTimeSyncPolicy.IsDue(Door(now.AddHours(-23)), now, 24));
        Assert.True(AccessTimeSyncPolicy.IsDue(Door(now.AddHours(-24)), now, 24));
        Assert.True(AccessTimeSyncPolicy.IsDue(Door(now.AddHours(-25)), now, 24));
        Assert.False(AccessTimeSyncPolicy.IsDue(Door(now.AddMinutes(-30)), now, 1));
    }

    [Fact]
    public void 時鐘偏移絕對值超過門檻才算偏差()
    {
        Assert.False(AccessTimeSyncPolicy.IsDrifted(Door(offset: 0), 300));
        Assert.False(AccessTimeSyncPolicy.IsDrifted(Door(offset: 300), 300));
        Assert.False(AccessTimeSyncPolicy.IsDrifted(Door(offset: -300), 300));
        Assert.True(AccessTimeSyncPolicy.IsDrifted(Door(offset: 301), 300));
        Assert.True(AccessTimeSyncPolicy.IsDrifted(Door(offset: -301), 300));
    }
}
