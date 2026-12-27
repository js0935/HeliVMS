using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 定期自動對時與偏差告警監看（§184）：未啟用什麼都不做、到期的門記對時時刻、最近對過的不重複、
/// 偏差超標寫事件＋通知（同門同日一次）、隔天再報、稽核摘要、到間隔才跑。
/// </summary>
public sealed class AccessTimeSyncMonitorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;

    public AccessTimeSyncMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timesync-mon-{Guid.NewGuid():N}.db");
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

    private AccessTimeSyncMonitor Monitor(List<AlarmEventRecord> sent, Func<DateTime>? clock = null)
        => new(_store, sent.Add, clock: clock ?? (() => Now));

    private long NewDoor(string name)
    {
        var deviceId = _devices.Add("門禁控制器", "127.0.0.1");
        return _doors.Add(deviceId, 1, name);
    }

    [Fact]
    public void 未啟用時不對時不寫事件也不寫稽核()
    {
        var doorId = NewDoor("前門");
        _doors.SetClockOffset(doorId, 500);
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.CheckOnce(Now);

        Assert.False(result.Enabled);
        Assert.Equal(0, result.DoorsSynced);
        Assert.Equal(0, result.Drifted);
        Assert.Empty(sent);
        Assert.Empty(_alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)));
        Assert.Null(_doors.Get(doorId)!.LastTimeSyncUtc);
        Assert.Empty(_audit.List(new AuditLogQuery { Category = AuditCategories.Access }));
        Assert.Null(monitor.RunIfDue());
    }

    [Fact]
    public void 到期的門記對時最近對過的不重複且偏差超標寫事件同日只報一次()
    {
        _settings.Set(AccessTimeSyncPolicy.EnabledSettingKey, "1");
        var neverSynced = NewDoor("前門");
        var recentlySynced = NewDoor("後門");
        _doors.RecordTimeSync(recentlySynced, Now.AddHours(-1));
        var drifted = NewDoor("側門");
        _doors.SetClockOffset(drifted, -400);
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var first = monitor.CheckOnce(Now);

        Assert.True(first.Enabled);
        // 前門（從未對時）與側門（從未對時）都到期；後門 1 小時前對過（間隔 24 小時）不重對。
        Assert.Equal(2, first.DoorsSynced);
        Assert.Equal(Now, _doors.Get(neverSynced)!.LastTimeSyncUtc);
        Assert.Equal(Now, _doors.Get(drifted)!.LastTimeSyncUtc);
        Assert.Equal(Now.AddHours(-1), _doors.Get(recentlySynced)!.LastTimeSyncUtc);
        // 偏差只算側門（|−400| > 300）。
        Assert.Equal(1, first.Drifted);
        Assert.Equal(1, first.EventsWritten);
        var evt = Assert.Single(sent);
        Assert.Equal("access_clock_drift", evt.EventType);
        Assert.Equal(0, evt.ChannelId);
        Assert.Equal($"kind=drift;doorId={drifted};name=側門;offset=-400;max=300", evt.Detail);
        var stored = Assert.Single(_alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)));
        Assert.Equal("access_clock_drift", stored.EventType);
        Assert.Equal(evt.Detail, stored.Detail);

        // 同一天再跑：偏差事件不重複（側門已對過時，也不再對時）。
        var second = monitor.CheckOnce(Now.AddHours(2));
        Assert.Equal(0, second.DoorsSynced);
        Assert.Equal(1, second.Drifted);
        Assert.Equal(0, second.EventsWritten);
        Assert.Single(sent);

        // 隔天：偏差事件再報一次。
        var nextDay = monitor.CheckOnce(Now.AddDays(1));
        Assert.Equal(1, nextDay.EventsWritten);
        Assert.Equal(2, sent.Count);

        // 稽核摘要：每次檢查一筆 access.timesync.auto。
        var audits = _audit.List(new AuditLogQuery { Category = AuditCategories.Access, Action = "access.timesync.auto" });
        Assert.Equal(3, audits.Count);
        Assert.Contains(audits, a => a.Detail == "intervalHours=24 maxOffset=300 synced=2 drifted=1 events=1");
    }

    [Fact]
    public void 到間隔才跑且同門同日不重複()
    {
        _settings.Set(AccessTimeSyncPolicy.EnabledSettingKey, "1");
        _settings.Set(AccessTimeSyncPolicy.IntervalHoursSettingKey, "2");
        var doorId = NewDoor("前門");
        _doors.SetClockOffset(doorId, 1000);
        var sent = new List<AlarmEventRecord>();
        var clockNow = Now;
        using var monitor = new AccessTimeSyncMonitor(_store, sent.Add, clock: () => clockNow);

        var first = monitor.RunIfDue();
        Assert.NotNull(first);
        Assert.Equal(1, first!.EventsWritten);

        // 未滿 2 小時：不跑。
        clockNow = Now.AddMinutes(30);
        Assert.Null(monitor.RunIfDue());

        // 滿 2 小時（隔天前仍在同日）：跑，但同門同日不重複寫事件。
        clockNow = Now.AddHours(2);
        var second = monitor.RunIfDue();
        Assert.NotNull(second);
        Assert.Equal(0, second!.EventsWritten);
        Assert.Single(sent);
    }
}
