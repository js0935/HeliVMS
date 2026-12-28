using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 門禁設定自動備份排程監看（§269）：未啟用不跑、到期才跑、間隔與每日時間兩種模式、
/// 保留份數自訂、立即備份不受開關限制、狀態鍵與稽核。
/// </summary>
public sealed class AccessConfigAutoBackupMonitorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AccessDeviceRepository _devices;

    public AccessConfigAutoBackupMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-snap-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _audit = new AuditLogRepository(_store);
        _devices = new AccessDeviceRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        if (Directory.Exists(_snapshotDir))
        {
            try { Directory.Delete(_snapshotDir, recursive: true); } catch (IOException) { }
        }
    }

    private AccessConfigAutoBackupMonitor Monitor(Func<DateTime>? clock = null)
        => new(_store, _snapshotDir, clock: clock ?? (() => Now));

    [Fact]
    public void 未啟用時不備份也不寫稽核與狀態()
    {
        _devices.Add("控制器", "192.168.1.50");
        using var monitor = Monitor();

        var result = monitor.RunIfDue();

        Assert.Null(result);
        Assert.Empty(new AccessConfigSnapshotStore(_snapshotDir).List());
        Assert.Null(AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings));
        Assert.Empty(_audit.List(new AuditLogQuery { Action = "access.config.auto_backup" }));
    }

    [Fact]
    public void 啟用後到期才備份並寫快照狀態鍵與稽核()
    {
        _devices.Add("控制器", "192.168.1.50");
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        using var monitor = Monitor();

        var first = monitor.RunIfDue();

        Assert.NotNull(first);
        Assert.True(first!.Ran);
        Assert.NotNull(first.FileName);
        Assert.Equal(1, first.SnapshotCount);
        Assert.Equal(Now, first.LastRunUtc);
        var snapshots = new AccessConfigSnapshotStore(_snapshotDir);
        Assert.Single(snapshots.List());
        var json = snapshots.Read(first.FileName);
        Assert.NotNull(json);
        Assert.Contains("控制器", json);
        Assert.Equal(Now, AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings));
        Assert.Equal(first.FileName, AccessConfigAutoBackupPolicy.ReadLastFile(_settings));
        var audit = _audit.List(new AuditLogQuery { Action = "access.config.auto_backup" });
        Assert.Single(audit);
        Assert.Contains($"file={first.FileName}", audit[0].Detail);
        Assert.Contains("manual=0", audit[0].Detail);

        // 未到間隔（24 小時）再呼叫不應重複備份。
        Assert.Null(monitor.RunIfDue());
        Assert.Single(snapshots.List());

        // 到了間隔之後才再跑一次。
        using var later = Monitor(() => Now.AddHours(24));
        var second = later.RunIfDue();
        Assert.NotNull(second);
        Assert.Equal(2, second!.SnapshotCount);
    }

    [Fact]
    public void 每日時間模式未到時刻不跑今天跑過不重複隔天再跑()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.DailyTimeSettingKey, "10:30");
        using var before = Monitor(() => new DateTime(2026, 12, 28, 10, 29, 0, DateTimeKind.Utc));
        Assert.Null(before.RunIfDue());

        using var atTime = Monitor(() => new DateTime(2026, 12, 28, 10, 30, 0, DateTimeKind.Utc));
        var first = atTime.RunIfDue();
        Assert.NotNull(first);
        Assert.Equal(1, first!.SnapshotCount);

        // 同一天稍晚再檢查：今天已跑過，不重複。
        using var sameDay = Monitor(() => new DateTime(2026, 12, 28, 23, 0, 0, DateTimeKind.Utc));
        Assert.Null(sameDay.RunIfDue());

        // 隔天到時刻再跑。
        using var nextDay = Monitor(() => new DateTime(2026, 12, 29, 10, 31, 0, DateTimeKind.Utc));
        var second = nextDay.RunIfDue();
        Assert.NotNull(second);
        Assert.Equal(2, second!.SnapshotCount);
    }

    [Fact]
    public void 保留份數自訂超過上限會刪最舊()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.KeepCountSettingKey, "2");
        var snapshots = new AccessConfigSnapshotStore(_snapshotDir);
        // §317：手動快照改用與 Monitor 相同的固定時鐘（Now）；原本用真實 UtcNow 會比 Monitor 的新快照還新，
        // 修剪時反而刪掉新快照（時間炸彈：只有真實時間早於 Now 才會過）。
        var first = snapshots.Save("{\"n\":0}", 2, nowUtc: Now.AddMinutes(-3));
        var second = snapshots.Save("{\"n\":1}", 2, nowUtc: Now.AddMinutes(-2));

        using var monitor = Monitor();
        var result = monitor.RunIfDue();

        Assert.NotNull(result);
        Assert.Equal(2, result!.SnapshotCount);
        Assert.Null(snapshots.Read(first));
        Assert.NotNull(snapshots.Read(second));
        Assert.NotNull(snapshots.Read(result.FileName));
    }

    [Fact]
    public void 立即備份不受開關與到期限制且稽核標記手動()
    {
        _devices.Add("控制器", "192.168.1.50");
        using var monitor = Monitor();

        var first = monitor.RunNow();
        var second = monitor.RunNow();

        Assert.True(first.Ran);
        Assert.True(first.Enabled == false);
        Assert.NotEqual(first.FileName, second.FileName);
        Assert.Equal(2, second.SnapshotCount);
        var audit = _audit.List(new AuditLogQuery { Action = "access.config.auto_backup" });
        Assert.Equal(2, audit.Count);
        Assert.All(audit, a => Assert.Contains("manual=1", a.Detail));
    }

    [Fact]
    public void 排程規則解析每日時間與到期判斷()
    {
        Assert.True(AccessConfigAutoBackupPolicy.TryParseDailyTime("03:05", out var a));
        Assert.Equal(new TimeSpan(3, 5, 0), a);
        Assert.True(AccessConfigAutoBackupPolicy.TryParseDailyTime(" 7:9 ", out var b));
        Assert.Equal(new TimeSpan(7, 9, 0), b);
        Assert.False(AccessConfigAutoBackupPolicy.TryParseDailyTime("24:00", out _));
        Assert.False(AccessConfigAutoBackupPolicy.TryParseDailyTime("12:60", out _));
        Assert.False(AccessConfigAutoBackupPolicy.TryParseDailyTime("noon", out _));
        Assert.True(AccessConfigAutoBackupPolicy.IsValidDailyTime(""));
        Assert.Equal("03:05", AccessConfigAutoBackupPolicy.NormalizeDailyTime("3:5"));
        Assert.Equal(string.Empty, AccessConfigAutoBackupPolicy.NormalizeDailyTime("bad"));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidIntervalHours(0));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidIntervalHours(169));
        Assert.True(AccessConfigAutoBackupPolicy.IsValidIntervalHours(168));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidKeepCount(0));
        Assert.False(AccessConfigAutoBackupPolicy.IsValidKeepCount(101));
        Assert.True(AccessConfigAutoBackupPolicy.IsValidKeepCount(100));

        // 停用時一律不到期；停用狀態即使從未跑過也不跑。
        var disabled = new AccessConfigAutoBackupSettings(false, 24, string.Empty, 20);
        Assert.False(AccessConfigAutoBackupPolicy.IsDue(disabled, Now, null));
        var interval = new AccessConfigAutoBackupSettings(true, 6, string.Empty, 20);
        Assert.True(AccessConfigAutoBackupPolicy.IsDue(interval, Now, null));
        Assert.False(AccessConfigAutoBackupPolicy.IsDue(interval, Now, Now.AddHours(-5)));
        Assert.True(AccessConfigAutoBackupPolicy.IsDue(interval, Now, Now.AddHours(-6)));
        // 壞值夾回邊界。
        _settings.Set(AccessConfigAutoBackupPolicy.IntervalHoursSettingKey, "999");
        _settings.Set(AccessConfigAutoBackupPolicy.KeepCountSettingKey, "-3");
        _settings.Set(AccessConfigAutoBackupPolicy.DailyTimeSettingKey, "bad");
        var read = AccessConfigAutoBackupPolicy.ReadSettings(_settings);
        Assert.Equal(168, read.IntervalHours);
        Assert.Equal(1, read.KeepCount);
        Assert.Equal(string.Empty, read.DailyTime);
        Assert.False(read.Enabled);
    }
}
