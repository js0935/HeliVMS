using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 異常偵測排程設定（§278）：預設與夾回邊界、範圍驗證、到期判斷、同類同日通知標記。
/// </summary>
public sealed class AccessAnomalySchedulePolicyTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public AccessAnomalySchedulePolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-anomaly-sched-{Guid.NewGuid():N}.db");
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

    [Fact]
    public void 預設設定為停用且壞值夾回邊界()
    {
        var defaults = AccessAnomalySchedulePolicy.ReadSettings(_settings);
        Assert.False(defaults.Enabled);
        Assert.Equal(24, defaults.IntervalHours);
        Assert.Equal(7, defaults.Days);
        Assert.Equal(1, defaults.NotifyThreshold);
        Assert.Null(AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings));
        Assert.Equal(0, AccessAnomalySchedulePolicy.ReadLastCount(_settings));

        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        _settings.Set(AccessAnomalySchedulePolicy.IntervalHoursSettingKey, "999");
        _settings.Set(AccessAnomalySchedulePolicy.DaysSettingKey, "0");
        _settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, "500");
        var clamped = AccessAnomalySchedulePolicy.ReadSettings(_settings);
        Assert.True(clamped.Enabled);
        Assert.Equal(168, clamped.IntervalHours);
        Assert.Equal(1, clamped.Days);
        Assert.Equal(100, clamped.NotifyThreshold);
    }

    [Fact]
    public void 範圍驗證()
    {
        Assert.True(AccessAnomalySchedulePolicy.IsValidIntervalHours(1));
        Assert.True(AccessAnomalySchedulePolicy.IsValidIntervalHours(168));
        Assert.False(AccessAnomalySchedulePolicy.IsValidIntervalHours(0));
        Assert.False(AccessAnomalySchedulePolicy.IsValidIntervalHours(169));
        Assert.True(AccessAnomalySchedulePolicy.IsValidDays(31));
        Assert.False(AccessAnomalySchedulePolicy.IsValidDays(32));
        Assert.True(AccessAnomalySchedulePolicy.IsValidNotifyThreshold(100));
        Assert.False(AccessAnomalySchedulePolicy.IsValidNotifyThreshold(0));
        Assert.False(AccessAnomalySchedulePolicy.IsValidNotifyThreshold(101));
    }

    [Fact]
    public void 到期判斷看啟用與間隔()
    {
        var disabled = new AccessAnomalyScheduleSettings(false, 24, 7, 1);
        var enabled = new AccessAnomalyScheduleSettings(true, 6, 7, 1);

        Assert.False(AccessAnomalySchedulePolicy.IsDue(disabled, Now, null));
        Assert.True(AccessAnomalySchedulePolicy.IsDue(enabled, Now, null));
        Assert.False(AccessAnomalySchedulePolicy.IsDue(enabled, Now, Now.AddHours(-5)));
        Assert.True(AccessAnomalySchedulePolicy.IsDue(enabled, Now, Now.AddHours(-6)));
    }

    [Fact]
    public void 同類異常同一天只標記一次隔天重新可通知()
    {
        var kind = AccessAnomalyRules.KindRepeatedDenials;
        Assert.False(AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, kind, Now));

        AccessAnomalySchedulePolicy.MarkNotified(_settings, kind, Now);
        Assert.True(AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, kind, Now.AddHours(12)));
        Assert.False(AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, kind, Now.AddDays(1)));
        Assert.False(AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, AccessAnomalyRules.KindAfterHours, Now));
    }
}
