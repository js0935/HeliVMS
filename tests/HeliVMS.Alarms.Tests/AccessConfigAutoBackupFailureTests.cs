using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 門禁設定自動備份失敗事件通知（§270）：未達門檻不寫事件只記稽核與次數、達門檻寫事件中心＋外送一次、
/// 成功後重置再失敗會重新通知、門檻可調（1＝第一次失敗就通知）。
/// </summary>
public sealed class AccessConfigAutoBackupFailureTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;

    public AccessConfigAutoBackupFailureTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-fail-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-fail-snap-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _audit = new AuditLogRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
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

    private AccessConfigAutoBackupMonitor Monitor(
        Func<string> export,
        List<AlarmEventRecord> sent,
        Func<DateTime>? clock = null)
        => new(_store, _snapshotDir, clock: clock ?? (() => Now), notify: sent.Add, export: export);

    private IReadOnlyList<AlarmEventRecord> BackupEvents()
        => _alarmEvents.ListByRange(null, Now.AddDays(-1), Now.AddDays(30))
            .Where(e => e.EventType == EventTaxonomy.AccessConfigBackupFailed)
            .ToList();

    [Fact]
    public void 失敗未達門檻不寫事件只寫稽核與失敗次數()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(() => throw new IOException("磁碟滿了"), sent);

        var result = monitor.RunIfDue();

        Assert.NotNull(result);
        Assert.False(result!.Ran);
        Assert.Equal("磁碟滿了", result.Error);
        Assert.Equal(1, result.ConsecutiveFailures);
        Assert.Null(AccessConfigAutoBackupPolicy.ReadLastRunUtc(_settings));
        Assert.Equal(1, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
        Assert.Empty(sent);
        Assert.Empty(BackupEvents());
        var audit = _audit.List(new AuditLogQuery { Action = "access.config.auto_backup_failed" });
        Assert.Single(audit);
        Assert.Contains("consecutive=1;threshold=3", audit[0].Detail);
        Assert.Contains("notified=0", audit[0].Detail);
    }

    [Fact]
    public void 連續失敗達門檻寫事件中心並通知一次之後不重複()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, "2");
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(() => throw new IOException("匯出失敗"), sent);

        monitor.RunIfDue();
        Assert.Empty(sent);

        var second = monitor.RunIfDue();
        Assert.Equal(2, second!.ConsecutiveFailures);
        var evt = Assert.Single(sent);
        Assert.Equal(EventTaxonomy.AccessConfigBackupFailed, evt.EventType);
        Assert.Equal(0, evt.ChannelId);
        Assert.Contains("kind=config_backup;consecutive=2;threshold=2;error=匯出失敗", evt.Detail);
        var stored = Assert.Single(BackupEvents());
        Assert.Equal(evt.Id, stored.Id);
        Assert.True(AccessConfigAutoBackupPolicy.ReadFailNotified(_settings));

        // 第三次失敗：已通知過，不再重複寫事件與外送。
        var third = monitor.RunIfDue();
        Assert.Equal(3, third!.ConsecutiveFailures);
        Assert.Single(sent);
        Assert.Single(BackupEvents());
    }

    [Fact]
    public void 成功後重置失敗次數再連續失敗會重新通知()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, "2");
        var now = Now;
        var fail = true;
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(
            () => fail ? throw new IOException("匯出失敗") : "{\"version\":1,\"tables\":{}}",
            sent,
            () => now);

        monitor.RunIfDue();
        monitor.RunIfDue();
        Assert.Single(sent);
        Assert.Equal(2, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));

        // 成功一次：次數與已通知旗標歸零、last_run 更新。
        fail = false;
        now = now.AddHours(24);
        var ok = monitor.RunIfDue();
        Assert.True(ok!.Ran);
        Assert.Equal(0, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
        Assert.False(AccessConfigAutoBackupPolicy.ReadFailNotified(_settings));

        // 再連續失敗兩次：重新通知（第二個事件）。
        fail = true;
        now = now.AddHours(24);
        monitor.RunIfDue();
        Assert.Single(sent);
        now = now.AddHours(24);
        monitor.RunIfDue();
        Assert.Equal(2, sent.Count);
        Assert.Equal(2, BackupEvents().Count);
    }

    [Fact]
    public void 門檻設為一第一次失敗就通知且事件明細完整()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, "1");
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(() => throw new InvalidOperationException("boom"), sent);

        var result = monitor.RunIfDue();

        Assert.Equal(1, result!.ConsecutiveFailures);
        var evt = Assert.Single(sent);
        Assert.Equal("access_config_backup_failed", evt.EventType);
        Assert.Contains("consecutive=1;threshold=1;error=boom", evt.Detail);
        var audit = _audit.List(new AuditLogQuery { Action = "access.config.auto_backup_failed" });
        Assert.Single(audit);
        Assert.Contains("notified=1", audit[0].Detail);
        // 成功匯出後再檢查：失敗次數與旗標歸零。
        using var ok = Monitor(() => "{\"version\":1,\"tables\":{}}", sent, () => Now.AddHours(24));
        Assert.True(ok.RunIfDue()!.Ran);
        Assert.Equal(0, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
    }
}
