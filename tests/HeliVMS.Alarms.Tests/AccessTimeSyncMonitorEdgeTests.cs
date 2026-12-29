using HeliVMS.Alarms;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// <see cref="AccessTimeSyncMonitor"/> 的計時器生命週期與例外路徑（§327）：
/// Start／Stop／Dispose 可重複呼叫、計時器例外寫日誌、記錄對時與事件寫入失敗各自記日誌且不影響稽核。
/// </summary>
public sealed class AccessTimeSyncMonitorEdgeTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;

    public AccessTimeSyncMonitorEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timesync-edge-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _settings = new SettingsRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
        _audit = new AuditLogRepository(_store);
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

    private long NewDoor(string name)
    {
        var deviceId = _devices.Add("門禁控制器", "127.0.0.1");
        return _doors.Add(deviceId, 1, name);
    }

    [Fact]
    public async Task Start與Stop與Dispose可重複呼叫且不擲例外()
    {
        // 用獨立 store 並先關掉：第一次 Tick 會立刻失敗並記日誌，等到日誌出現就代表
        // 計時器回呼已跑完，後面的 Stop／Dispose 不會和背景執行緒搶同一顆 store。
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timesync-life-{Guid.NewGuid():N}.db");
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            var store = new SqliteStore(dbPath);
            store.Initialize();
            var monitor = new AccessTimeSyncMonitor(
                store, clock: () => Now, interval: TimeSpan.FromMinutes(10), log: logs.Enqueue);
            store.Dispose();

            monitor.Start();
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline && logs.IsEmpty)
            {
                await Task.Delay(25);
            }

            monitor.Start(); // 第二次不該再建 Timer
            monitor.Stop();
            monitor.Stop(); // 沒 Timer 也不該擲例外
            monitor.Dispose();
            monitor.Start(); // 已 Dispose：直接返回
            monitor.Dispose();
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = dbPath + suffix;
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch (IOException) { }
                }
            }
        }
    }

    [Fact]
    public async Task 計時器檢查例外會寫進日誌而不是讓行程崩潰()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timesync-dead-{Guid.NewGuid():N}.db");
        var logs = new System.Collections.Concurrent.ConcurrentQueue<string>();
        try
        {
            var store = new SqliteStore(dbPath);
            store.Initialize();
            using var monitor = new AccessTimeSyncMonitor(store, clock: () => Now, log: logs.Enqueue);

            // 把 store 關掉再啟動計時器：第一次 Tick 的 RunIfDue 會讀設定失敗 → 走 catch 記日誌。
            store.Dispose();
            monitor.Start();

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (DateTime.UtcNow < deadline && !logs.Any(l => l.Contains("自動對時檢查例外", StringComparison.Ordinal)))
            {
                await Task.Delay(50);
            }

            Assert.Contains(logs, l => l.Contains("自動對時檢查例外", StringComparison.Ordinal));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                var path = dbPath + suffix;
                if (File.Exists(path))
                {
                    try { File.Delete(path); } catch (IOException) { }
                }
            }
        }
    }

    [Fact]
    public void 記錄對時與偏差事件寫入失敗會各自記日誌且不影響稽核()
    {
        _settings.Set(AccessTimeSyncPolicy.EnabledSettingKey, "1");
        var doorId = NewDoor("側門");
        _doors.SetClockOffset(doorId, -400);
        var logs = new List<string>();

        // 觸發器讓「記錄對時」的 UPDATE 與「偏差事件」的 INSERT 各自失敗。
        _store.Execute(
            "CREATE TRIGGER fail_door_sync BEFORE UPDATE ON access_doors BEGIN SELECT RAISE(ABORT, 'sync boom'); END;");
        _store.Execute(
            "CREATE TRIGGER fail_alarm_insert BEFORE INSERT ON alarm_events BEGIN SELECT RAISE(ABORT, 'alarm boom'); END;");

        using var monitor = new AccessTimeSyncMonitor(_store, clock: () => Now, log: logs.Add);

        var result = monitor.CheckOnce(Now);

        Assert.True(result.Enabled);
        Assert.Equal(0, result.DoorsSynced);
        Assert.Equal(1, result.Drifted);
        Assert.Equal(0, result.EventsWritten);
        Assert.Contains(logs, l => l.Contains("記錄對時失敗", StringComparison.Ordinal));
        Assert.Contains(logs, l => l.Contains("時鐘偏差事件寫入失敗", StringComparison.Ordinal));

        // 稽核摘要仍要寫出（失敗不該讓稽核漏記）。
        var audits = _audit.List(new AuditLogQuery { Category = AuditCategories.Access, Action = "access.timesync.auto" });
        Assert.Single(audits);
        Assert.Contains("synced=0 drifted=1 events=0", audits[0].Detail);
    }
}
