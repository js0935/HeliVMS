using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 自動備份監看器的邊界路徑（§280）：通知外送拋例外、計時器例外、重複 Start／Stop／Dispose、
/// 成功後重設狀態。
/// </summary>
public sealed class AccessConfigAutoBackupMonitorEdgeTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;

    public AccessConfigAutoBackupMonitorEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-edge-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-auto-backup-edge-snap-{Guid.NewGuid():N}");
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

        if (Directory.Exists(_snapshotDir))
        {
            try { Directory.Delete(_snapshotDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void 通知外送拋例外時仍計數並只記日誌()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, "1");
        var logs = new List<string>();
        using var monitor = new AccessConfigAutoBackupMonitor(
            _store,
            _snapshotDir,
            clock: () => Now,
            log: logs.Add,
            notify: _ => throw new InvalidOperationException("通知中心壞了"),
            export: () => throw new IOException("匯出失敗"));

        var result = monitor.RunIfDue();

        Assert.NotNull(result);
        Assert.False(result!.Ran);
        Assert.Equal(1, result.ConsecutiveFailures);
        Assert.Contains(logs, l => l.Contains("自動備份失敗事件寫入失敗"));
        Assert.True(AccessConfigAutoBackupPolicy.ReadFailNotified(_settings));
        Assert.Single(new AlarmEventRepository(_store).ListByRange(null, Now.AddDays(-1), Now.AddDays(1)));
    }

    [Fact]
    public void 重複Start與Stop與重複Dispose都安全()
    {
        var logs = new List<string>();
        var monitor = new AccessConfigAutoBackupMonitor(
            _store,
            _snapshotDir,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add,
            export: () => throw new IOException("匯出失敗"));
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");

        monitor.Start();
        monitor.Start();
        monitor.Stop();
        monitor.Stop();
        monitor.Dispose();
        monitor.Dispose();

        // 已停用後 Start 不會再起計時器（不應拋例外；失敗計數不再增加）。
        Thread.Sleep(200);
        var before = AccessConfigAutoBackupPolicy.ReadFailCount(_settings);
        monitor.Start();
        Thread.Sleep(150);
        Assert.Equal(before, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
    }

    [Fact]
    public async Task 計時器例外只記日誌不外拋()
    {
        var logs = new List<string>();
        var monitor = new AccessConfigAutoBackupMonitor(
            _store,
            _snapshotDir,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add);
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        monitor.Start();

        // 把資料庫關掉，讓計時器下一次觸發時讀設定失敗 → Tick 的 catch 記日誌。
        _store.Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && !logs.Any(l => l.Contains("例外")))
        {
            await Task.Delay(30);
        }

        Assert.Contains(logs, l => l.Contains("自動備份門禁設定例外"));
        monitor.Dispose();
    }

    [Fact]
    public void 成功後會重設失敗次數與已通知旗標()
    {
        _settings.Set(AccessConfigAutoBackupPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessConfigAutoBackupPolicy.FailNotifyThresholdSettingKey, "1");
        var fail = true;
        var now = Now;
        using var monitor = new AccessConfigAutoBackupMonitor(
            _store,
            _snapshotDir,
            clock: () => now,
            export: () => fail ? throw new IOException("匯出失敗") : "{\"version\":1,\"tables\":{}}");

        monitor.RunNow();
        Assert.Equal(1, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
        Assert.True(AccessConfigAutoBackupPolicy.ReadFailNotified(_settings));

        fail = false;
        now = now.AddHours(24);
        var ok = monitor.RunIfDue();

        Assert.NotNull(ok);
        Assert.True(ok!.Ran);
        Assert.Equal(0, AccessConfigAutoBackupPolicy.ReadFailCount(_settings));
        Assert.False(AccessConfigAutoBackupPolicy.ReadFailNotified(_settings));
        // 再成功一次（沒有失敗可重設）也不出錯。
        now = now.AddHours(24);
        Assert.True(monitor.RunIfDue()!.Ran);
    }
}
