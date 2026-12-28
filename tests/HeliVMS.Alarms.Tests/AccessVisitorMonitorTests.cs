using HeliVMS.Shared;
using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 訪客到期巡檢監看（§282）：未啟用不跑、每日一次寫到期提醒＋自動失效事件與通知、同筆同日只提醒一次、
/// 手動巡檢與計時器安全。
/// </summary>
public sealed class AccessVisitorMonitorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AccessVisitorCardRepository _visitors;

    public AccessVisitorMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-visitor-mon-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _audit = new AuditLogRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
        _visitors = new AccessVisitorCardRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private AccessVisitorMonitor Monitor(List<AlarmEventRecord> sent, Func<DateTime>? clock = null)
        => new(_store, sent.Add, clock: clock ?? (() => Now));

    private List<AlarmEventRecord> EventsInWindow()
        => _alarmEvents.ListByRange(null, Now.AddHours(-24), Now.AddHours(24)).ToList();

    [Fact]
    public void 未啟用時不跑不寫事件也不寫稽核()
    {
        _visitors.Issue("快到期", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        _visitors.Issue("已過期", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-10));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunIfDue();

        Assert.Null(result);
        Assert.Empty(sent);
        Assert.Empty(EventsInWindow());
        Assert.Empty(_audit.List(new AuditLogQuery { Action = "access.visitor.sweep" }));
    }

    [Fact]
    public void 到期跑一次寫提醒與失效事件並通知且同一天不重跑()
    {
        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        _settings.Set(AccessVisitorSchedulePolicy.WarnHoursSettingKey, "2");
        _visitors.Issue("快到期", cardNo: "VIS400", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        _visitors.Issue("已過期", cardNo: "VIS401", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-10));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunIfDue();

        Assert.NotNull(result);
        Assert.True(result!.Ran);
        Assert.Equal(1, result.Expiring);
        Assert.Equal(1, result.Expired);
        Assert.Equal(2, result.EventsWritten);
        Assert.Equal(2, sent.Count);
        Assert.Contains(sent, e => e.EventType == EventTaxonomy.AccessVisitorExpiring
            && e.Detail!.Contains("name=快到期;cardNo=VIS400;state=expiring"));
        Assert.Contains(sent, e => e.EventType == EventTaxonomy.AccessVisitorExpired
            && e.Detail!.Contains("name=已過期;cardNo=VIS401;state=expired"));
        Assert.All(sent, e => Assert.Equal(0, e.ChannelId));
        var stored = EventsInWindow();
        Assert.Contains(stored, e => e.EventType == EventTaxonomy.AccessVisitorExpiring);
        Assert.Contains(stored, e => e.EventType == EventTaxonomy.AccessVisitorExpired);
        // 直接查 DB 狀態（不經 List，避免 List 內建的 ExpireDue 掩蓋監看器沒實際標記的缺陷）。
        var rawStatus = _store.Query(
            "SELECT status FROM access_visitor_cards WHERE card_no = 'VIS401';",
            static r => r.Read() ? r.GetString(0) : string.Empty);
        Assert.Equal(AccessVisitorCardRules.StatusExpired, rawStatus);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        var entry = Assert.Single(audit);
        Assert.Contains("expiring=1;expired=1;events=2;purged=0;overdue=0;resPurged=0;manual=0", entry.Detail);

        // 同一天不再重跑。
        Assert.Null(monitor.RunIfDue());

        // 隔天會再跑（已失效的不再重複寫事件；快到期若已過期會被標 expired）。
        using var nextDay = Monitor(sent, () => Now.AddDays(1));
        var second = nextDay.RunIfDue();
        Assert.NotNull(second);
        Assert.Equal(0, second!.Expiring);
        Assert.Equal(1, second.Expired);
    }

    [Fact]
    public void 同一筆到期提醒同一天只寫一次且手動巡檢不重複()
    {
        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        _visitors.Issue("快到期", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var first = monitor.RunNow();
        var second = monitor.RunNow();

        Assert.Equal(1, first.EventsWritten);
        Assert.Equal(0, second.EventsWritten);
        Assert.Single(sent);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        Assert.Equal(2, audit.Count);
        Assert.Contains(audit, a => a.Detail!.Contains("manual=1"));
    }

    [Fact]
    public void 重複Start與Stop與重複Dispose都安全()
    {
        var logs = new List<string>();
        var monitor = new AccessVisitorMonitor(
            _store,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add);
        monitor.Start();
        monitor.Start();
        monitor.Stop();
        monitor.Stop();
        monitor.Dispose();
        monitor.Dispose();
        monitor.Start();
        Thread.Sleep(120);
        Assert.Empty(_audit.List(new AuditLogQuery { Action = "access.visitor.sweep" }));
    }


    [Fact]
    public void 巡檢會清理超過保留天數的過期記錄並寫稽核()
    {
        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        var (oldId, _) = _visitors.Issue("久過期", validFromUtc: Now.AddDays(-41), validToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        var (recentId, _) = _visitors.Issue("剛過期", validFromUtc: Now.AddDays(-2), validToUtc: Now.AddDays(-1), nowUtc: Now.AddDays(-2));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunNow();

        Assert.Equal(1, result.Purged);
        var remaining = _visitors.List(Now).Select(static v => v.Id).ToHashSet();
        Assert.DoesNotContain(oldId, remaining);
        Assert.Contains(recentId, remaining);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        var entry = Assert.Single(audit);
        Assert.Contains("purged=1", entry.Detail);
    }


    [Fact]
    public void 逾時未到預約會自動取消並寫事件與通知()
    {
        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        var overdueId = new AccessVisitorReservationRepository(_store).Add(
            "逾時訪客",
            scheduledFromUtc: Now.AddHours(-4),
            scheduledToUtc: Now.AddHours(-1),
            nowUtc: Now.AddHours(-4));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunNow();

        Assert.Equal(1, result.OverdueReservationsCancelled);
        var reservation = new AccessVisitorReservationRepository(_store).Get(overdueId)!;
        Assert.Equal(AccessVisitorReservationRules.StatusCancelled, reservation.Status);
        var evt = Assert.Single(sent, e => e.EventType == EventTaxonomy.AccessVisitorReservationExpired);
        Assert.Equal(0, evt.ChannelId);
        Assert.Contains($"kind=reservation;id={overdueId};name=逾時訪客;scheduledTo=2026-12-28T08:00:00.000Z", evt.Detail);
        Assert.Single(EventsInWindow(), e => e.EventType == EventTaxonomy.AccessVisitorReservationExpired);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        Assert.Contains("overdue=1", Assert.Single(audit).Detail);
    }

    [Fact]
    public void 巡檢會清理超過保留天數的舊預約()
    {
        _settings.Set(AccessVisitorSchedulePolicy.EnabledSettingKey, "1");
        var reservations = new AccessVisitorReservationRepository(_store);
        var old = reservations.Add("久取消", scheduledFromUtc: Now.AddDays(-41), scheduledToUtc: Now.AddDays(-40), nowUtc: Now.AddDays(-41));
        reservations.Cancel(old, Now.AddDays(-41));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.RunNow();

        Assert.DoesNotContain(reservations.List(), r => r.Id == old);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        Assert.Contains("resPurged=1", Assert.Single(audit).Detail);
    }

    [Fact]
    public void 直接呼叫RunOnce時沿用傳入設定與非手動旗標且通知為空也能寫入()
    {
        _visitors.Issue("到期前訪客", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        var logs = new List<string>();
        using var monitor = new AccessVisitorMonitor(_store, log: logs.Add);

        var result = monitor.RunOnce(Now, new AccessVisitorScheduleSettings(false, 2, 30), manual: false);

        Assert.False(result.Enabled);
        Assert.True(result.Ran);
        Assert.Equal(1, result.Expiring);
        Assert.Equal(1, result.EventsWritten);
        Assert.Empty(logs);
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        Assert.Contains("manual=0", Assert.Single(audit).Detail);
    }

    [Fact]
    public void 通知為空時到期與逾時預約仍寫事件與稽核()
    {
        _visitors.Issue("即將到期", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        _visitors.Issue("已到期", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-10));
        new AccessVisitorReservationRepository(_store).Add(
            "逾時訪客",
            scheduledFromUtc: Now.AddHours(-4),
            scheduledToUtc: Now.AddHours(-1),
            nowUtc: Now.AddHours(-4));
        using var monitor = new AccessVisitorMonitor(_store, clock: () => Now);

        var result = monitor.RunNow();

        Assert.Equal(3, result.EventsWritten);
        Assert.Equal(1, result.Expired);
        Assert.Equal(1, result.OverdueReservationsCancelled);
        var stored = EventsInWindow();
        Assert.Contains(stored, e => e.EventType == EventTaxonomy.AccessVisitorExpiring);
        Assert.Contains(stored, e => e.EventType == EventTaxonomy.AccessVisitorExpired);
        Assert.Contains(stored, e => e.EventType == EventTaxonomy.AccessVisitorReservationExpired);
    }

    [Fact]
    public void 排程計時器發生例外時會寫日誌而不是讓程序結束()
    {
        var logs = new List<string>();
        var monitor = new AccessVisitorMonitor(
            _store,
            clock: () => throw new InvalidOperationException("時鐘壞了"),
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add);

        monitor.Start();
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (logs.Count == 0 && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(20);
        }

        monitor.Dispose();

        Assert.Contains(logs, l => l.Contains("訪客卡到期巡檢例外") && l.Contains("時鐘壞了"));
    }

    [Fact]
    public void 事件表寫入失敗時三種事件各自記日誌且稽核仍寫入()
    {
        _visitors.Issue("即將到期", validFromUtc: Now.AddHours(-6), validToUtc: Now.AddHours(1), nowUtc: Now);
        _visitors.Issue("已到期", validFromUtc: Now.AddHours(-10), validToUtc: Now.AddHours(-1), nowUtc: Now.AddHours(-10));
        new AccessVisitorReservationRepository(_store).Add(
            "逾時訪客",
            scheduledFromUtc: Now.AddHours(-4),
            scheduledToUtc: Now.AddHours(-1),
            nowUtc: Now.AddHours(-4));
        _store.Execute("DROP TABLE alarm_events;");
        var logs = new List<string>();
        using var monitor = new AccessVisitorMonitor(_store, clock: () => Now, log: logs.Add);

        var result = monitor.RunNow();

        Assert.Equal(0, result.EventsWritten);
        Assert.Equal(1, result.Expiring);
        Assert.Equal(1, result.Expired);
        Assert.Equal(1, result.OverdueReservationsCancelled);
        Assert.Contains(logs, l => l.Contains("訪客到期提醒事件寫入失敗"));
        Assert.Contains(logs, l => l.Contains("訪客到期事件寫入失敗"));
        Assert.Contains(logs, l => l.Contains("訪客預約逾時事件寫入失敗"));
        var audit = _audit.List(new AuditLogQuery { Action = "access.visitor.sweep" });
        Assert.Contains("events=0", Assert.Single(audit).Detail);
    }
}
