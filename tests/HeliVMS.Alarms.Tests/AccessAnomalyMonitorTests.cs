using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 異常偵測排程監看（§278）：未啟用不跑、到期才跑並依類型寫事件＋通知、同類同一天只通知一次、
/// 門檻未達不通知且隔天重新可通知。
/// </summary>
public sealed class AccessAnomalyMonitorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly DoorEventRepository _events;

    public AccessAnomalyMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-anomaly-mon-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _audit = new AuditLogRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
        _events = new DoorEventRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private AccessAnomalyMonitor Monitor(List<AlarmEventRecord> sent, Func<DateTime>? clock = null)
        => new(_store, sent.Add, clock: clock ?? (() => Now));

    private void SeedRepeatedDenials()
    {
        for (var i = 0; i < 3; i++)
        {
            _events.Insert(1, 1, "001", "In", granted: false, "unknown-card", Now.AddMinutes(-i - 1));
        }
    }

    private void SeedFloorDenied(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _events.Insert(1, 1, "002", "In", granted: false, AccessDecision.CodeFloorNotPermitted, Now.AddMinutes(-i - 1));
        }
    }

    [Fact]
    public void 未啟用時不跑不寫稽核也不寫事件()
    {
        SeedRepeatedDenials();
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunIfDue();

        Assert.Null(result);
        Assert.Empty(sent);
        Assert.Null(AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings));
        Assert.Empty(_audit.List(new AuditLogQuery { Action = "access.anomaly.auto" }));
        Assert.Empty(_alarmEvents.ListByRange(null, Now.AddDays(-1), Now.AddDays(1)));
    }

    [Fact]
    public void 到期跑並依類型寫事件與通知且更新狀態()
    {
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        SeedRepeatedDenials();
        SeedFloorDenied(1);
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var first = monitor.RunIfDue();

        Assert.NotNull(first);
        Assert.True(first!.Ran);
        Assert.Equal(2, first!.NotifiedKinds);
        Assert.True(first!.Findings >= 2);
        Assert.Equal(2, sent.Count);
        Assert.Contains(sent, e => e.EventType == EventTaxonomy.AccessAnomalyDetected
            && e.Detail!.Contains("type=repeated-denials;count=1;threshold=1;days=7"));
        Assert.Contains(sent, e => e.EventType == EventTaxonomy.AccessAnomalyDetected
            && e.Detail!.Contains("type=floor-denied;count=1;threshold=1;days=7"));
        Assert.All(sent, e => Assert.Equal(0, e.ChannelId));
        var stored = _alarmEvents.ListByRange(null, Now.AddDays(-1), Now.AddDays(1));
        Assert.Equal(2, stored.Count);
        Assert.Equal(Now, AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings));
        Assert.Equal(first!.Findings, AccessAnomalySchedulePolicy.ReadLastCount(_settings));
        var audit = _audit.List(new AuditLogQuery { Action = "access.anomaly.auto" });
        Assert.Single(audit);
        Assert.Contains("notified=2", audit[0].Detail);
        Assert.Contains("manual=0", audit[0].Detail);

        // 未到間隔（24 小時）再呼叫不應重跑。
        Assert.Null(monitor.RunIfDue());

        // 到了間隔之後才再跑一次。
        using var later = Monitor(sent, () => Now.AddHours(24));
        var second = later.RunIfDue();
        Assert.NotNull(second);
    }

    [Fact]
    public void 同類異常同一天只通知一次()
    {
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        SeedRepeatedDenials();
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var first = monitor.RunNow();
        var second = monitor.RunNow();

        Assert.Equal(1, first.NotifiedKinds);
        Assert.Equal(0, second.NotifiedKinds);
        Assert.Single(sent);
        Assert.Single(_alarmEvents.ListByRange(null, Now.AddDays(-1), Now.AddDays(1)));
        var audit = _audit.List(new AuditLogQuery { Action = "access.anomaly.auto" });
        Assert.Equal(2, audit.Count);
        Assert.Contains(audit, a => a.Detail!.Contains("manual=1"));
    }

    [Fact]
    public void 門檻未達不通知且隔天重新可通知()
    {
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        _settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, "3");
        SeedFloorDenied(2);
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var belowThreshold = monitor.RunNow();
        Assert.Equal(0, belowThreshold.NotifiedKinds);
        Assert.Empty(sent);

        // 把門檻降到 2：同一天第一次達門檻會通知。
        _settings.Set(AccessAnomalySchedulePolicy.NotifyThresholdSettingKey, "2");
        var reached = monitor.RunNow();
        Assert.Equal(1, reached.NotifiedKinds);
        Assert.Single(sent);

        // 同一天再跑不重複。
        Assert.Equal(0, monitor.RunNow().NotifiedKinds);
        Assert.Single(sent);

        // 隔天再跑會重新通知。
        using var nextDay = Monitor(sent, () => Now.AddDays(1));
        var again = nextDay.RunNow();
        Assert.Equal(1, again!.NotifiedKinds);
        Assert.Equal(2, sent.Count);
    }
}
