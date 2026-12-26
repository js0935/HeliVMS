using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>卡片到期判定（§165）：純函式的邊界、停用／無迄日、提醒天數設定解析。</summary>
public sealed class AccessCardExpiryPolicyTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessCardExpiryPolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-card-expiry-{Guid.NewGuid():N}.db");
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

    private static AccessCard Card(DateTime? validTo, bool enabled = true) =>
        new(1, "00012345", "王小明", null, validTo, enabled);

    [Fact]
    public void 提醒天數範圍為一到三六五且無效值回預設七天()
    {
        Assert.True(AccessCardExpiryPolicy.IsValidWarnDays(1));
        Assert.True(AccessCardExpiryPolicy.IsValidWarnDays(365));
        Assert.False(AccessCardExpiryPolicy.IsValidWarnDays(0));
        Assert.False(AccessCardExpiryPolicy.IsValidWarnDays(366));

        Assert.Equal(7, AccessCardExpiryPolicy.ParseWarnDays(null));
        Assert.Equal(7, AccessCardExpiryPolicy.ParseWarnDays("abc"));
        Assert.Equal(7, AccessCardExpiryPolicy.ParseWarnDays("0"));
        Assert.Equal(7, AccessCardExpiryPolicy.ParseWarnDays("366"));
        Assert.Equal(14, AccessCardExpiryPolicy.ParseWarnDays("14"));

        var settings = new SettingsRepository(_store);
        Assert.Equal(7, AccessCardExpiryPolicy.ReadWarnDays(settings));
        settings.Set(AccessCardExpiryPolicy.DaysSettingKey, "30");
        Assert.Equal(30, AccessCardExpiryPolicy.ReadWarnDays(settings));
        settings.Set(AccessCardExpiryPolicy.DaysSettingKey, "999");
        Assert.Equal(7, AccessCardExpiryPolicy.ReadWarnDays(settings));
    }

    [Fact]
    public void 沒有有效迄日或已停用的卡片不回報到期()
    {
        Assert.Equal(AccessCardExpiryState.None, AccessCardExpiryPolicy.Evaluate(Card(null), Now, 7));
        Assert.Equal(AccessCardExpiryState.None, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(-1), enabled: false), Now, 7));
        Assert.Equal(AccessCardExpiryState.None, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(1), enabled: false), Now, 7));
    }

    [Fact]
    public void 有效迄日已過為已過期而當下與門檻內為即將到期()
    {
        Assert.Equal(AccessCardExpiryState.Expired, AccessCardExpiryPolicy.Evaluate(Card(Now.AddSeconds(-1)), Now, 7));
        Assert.Equal(AccessCardExpiryState.ExpiringSoon, AccessCardExpiryPolicy.Evaluate(Card(Now), Now, 7));
        Assert.Equal(AccessCardExpiryState.ExpiringSoon, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(7)), Now, 7));
        Assert.Equal(AccessCardExpiryState.None, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(7).AddSeconds(1)), Now, 7));
        Assert.Equal(AccessCardExpiryState.None, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(30)), Now, 7));
        Assert.Equal(AccessCardExpiryState.ExpiringSoon, AccessCardExpiryPolicy.Evaluate(Card(Now.AddDays(30)), Now, 30));
    }

    [Fact]
    public void 剩餘天數向下取整且無迄日為空()
    {
        Assert.Null(AccessCardExpiryPolicy.DaysLeft(Card(null), Now));
        Assert.Equal(3, AccessCardExpiryPolicy.DaysLeft(Card(Now.AddDays(3).AddHours(5)), Now));
        Assert.Equal(0, AccessCardExpiryPolicy.DaysLeft(Card(Now.AddHours(1)), Now));
        Assert.Equal(-2, AccessCardExpiryPolicy.DaysLeft(Card(Now.AddDays(-2)), Now));
    }

    [Fact]
    public void 狀態代碼對應三種狀態()
    {
        Assert.Equal("none", AccessCardExpiryPolicy.StateCode(AccessCardExpiryState.None));
        Assert.Equal("expiring", AccessCardExpiryPolicy.StateCode(AccessCardExpiryState.ExpiringSoon));
        Assert.Equal("expired", AccessCardExpiryPolicy.StateCode(AccessCardExpiryState.Expired));
    }
}
