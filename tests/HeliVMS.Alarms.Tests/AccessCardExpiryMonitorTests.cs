using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 卡片到期提醒監看（§165）：即將到期與已過期各寫事件中心事件（channel_id NULL）＋通知、
/// 停用卡與無迄日不報、提醒天數由設定鍵控制、同一天只跑一次、每次寫一筆稽核摘要。
/// </summary>
public sealed class AccessCardExpiryMonitorTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessCardRepository _cards;
    private readonly SettingsRepository _settings;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;

    public AccessCardExpiryMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-card-expiry-mon-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _cards = new AccessCardRepository(_store);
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

    private AccessCardExpiryMonitor Monitor(List<AlarmEventRecord> sent, Func<DateTime>? clock = null)
        => new(_store, sent.Add, clock: clock ?? (() => Now));

    [Fact]
    public void 即將到期與已過期各寫事件並外送且停用與無迄日不報()
    {
        var expired = _cards.Add("00000001", "已過期", validToUtc: Now.AddDays(-1));
        var expiring = _cards.Add("00000002", "快到期", validToUtc: Now.AddDays(3));
        _cards.Add("00000003", "還很久", validToUtc: Now.AddDays(30));
        _cards.Add("00000004", "已停用", validToUtc: Now.AddDays(1), enabled: false);
        _cards.Add("00000005", "無迄日");

        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.CheckOnce(Now);

        Assert.Equal(1, result.ExpiringSoon);
        Assert.Equal(1, result.Expired);
        Assert.Equal(2, result.EventsWritten);

        var events = _alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1));
        Assert.Equal(2, events.Count);
        var expiredEvent = events.Single(e => e.EventType == "access_card_expired");
        Assert.Contains($"id={expired}", expiredEvent.Detail);
        Assert.Contains("state=expired", expiredEvent.Detail);
        Assert.Contains("warnDays=7", expiredEvent.Detail);
        var expiringEvent = events.Single(e => e.EventType == "access_card_expiring");
        Assert.Contains($"id={expiring}", expiringEvent.Detail);
        Assert.Contains("state=expiring", expiringEvent.Detail);
        Assert.Contains("days=3", expiringEvent.Detail);

        // 兩筆事件都走通知外送（且帶回寫入後的 Id）。
        Assert.Equal(2, sent.Count);
        Assert.All(sent, r => Assert.True(r.Id > 0));
        Assert.Contains(sent, r => r.EventType == "access_card_expired");
        Assert.Contains(sent, r => r.EventType == "access_card_expiring");

        // 一筆稽核摘要（帶天數與張數）。
        var audit = Assert.Single(_audit.List(new AuditLogQuery { Action = "access.card.expiry_check" }));
        Assert.Equal("access", audit.Category);
        Assert.Contains("warnDays=7", audit.Detail);
        Assert.Contains("expiring=1", audit.Detail);
        Assert.Contains("expired=1", audit.Detail);
    }

    [Fact]
    public void 提醒天數由設定鍵控制()
    {
        _cards.Add("00000011", "三十天內到期", validToUtc: Now.AddDays(20));
        _settings.Set(AccessCardExpiryPolicy.DaysSettingKey, "30");

        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.CheckOnce(Now);

        Assert.Equal(1, result.ExpiringSoon);
        Assert.Equal(0, result.Expired);
        var detail = Assert.Single(sent).Detail;
        Assert.Contains("warnDays=30", detail);
        Assert.Contains("days=20", detail);
    }

    [Fact]
    public void 沒有符合條件的卡片仍寫稽核但不寫事件()
    {
        _cards.Add("00000021", "還很久", validToUtc: Now.AddDays(90));
        var sent = new List<AlarmEventRecord>();
        using var monitor = Monitor(sent);

        var result = monitor.CheckOnce(Now);

        Assert.Equal(0, result.ExpiringSoon);
        Assert.Equal(0, result.Expired);
        Assert.Equal(0, result.EventsWritten);
        Assert.Empty(sent);
        Assert.Empty(_alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)));
        var audit = Assert.Single(_audit.List(new AuditLogQuery { Action = "access.card.expiry_check" }));
        Assert.Contains("expiring=0", audit.Detail);
        Assert.Contains("expired=0", audit.Detail);
    }

    [Fact]
    public void 同一天只跑一次隔天再跑()
    {
        _cards.Add("00000031", "快到期", validToUtc: Now.AddDays(2));
        var sent = new List<AlarmEventRecord>();
        var clock = Now;
        using var monitor = Monitor(sent, () => clock);

        Assert.NotNull(monitor.RunIfDue());
        Assert.Null(monitor.RunIfDue());
        Assert.Single(sent);

        clock = Now.AddDays(1);
        Assert.NotNull(monitor.RunIfDue());
        Assert.Equal(2, sent.Count);
    }

    [Fact]
    public void 通知外送丟例外時只記日誌且不影響其他卡與稽核()
    {
        _cards.Add("00000041", "快到期一", validToUtc: Now.AddDays(2));
        _cards.Add("00000042", "快到期二", validToUtc: Now.AddDays(3));
        var logs = new List<string>();
        var calls = 0;
        using var monitor = new AccessCardExpiryMonitor(
            _store,
            _ =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    throw new InvalidOperationException("通知中心滿了");
                }
            },
            clock: () => Now,
            log: logs.Add);

        var result = monitor.CheckOnce(Now);

        Assert.Equal(2, result.ExpiringSoon);
        Assert.Equal(1, result.EventsWritten);
        Assert.Contains(logs, l => l.Contains("到期事件寫入失敗") && l.Contains("通知中心滿了"));
        Assert.Single(_audit.List(new AuditLogQuery { Action = "access.card.expiry_check" }));
    }

    [Fact]
    public void 啟動後立即檢查一次且重複啟動停止與釋放後再啟動都安全()
    {
        _cards.Add("00000051", "快到期", validToUtc: Now.AddDays(2));
        var sent = new List<AlarmEventRecord>();
        var monitor = new AccessCardExpiryMonitor(
            _store,
            sent.Add,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20));

        monitor.Start();
        monitor.Start();
        Assert.True(SpinWait.SpinUntil(() => sent.Count >= 1, TimeSpan.FromSeconds(5)));
        monitor.Stop();
        monitor.Stop();
        monitor.Dispose();
        monitor.Start();

        var countAfterDispose = sent.Count;
        Thread.Sleep(150);
        Assert.Equal(countAfterDispose, sent.Count);
        Assert.Single(_audit.List(new AuditLogQuery { Action = "access.card.expiry_check" }));
    }

    [Fact]
    public void 檢查例外時計時器不讓例外外洩且寫日誌()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"helivms-card-expiry-broken-{Guid.NewGuid():N}.db");
        var broken = new SqliteStore(dbPath);
        broken.Initialize();
        broken.Dispose();
        var logs = new List<string>();
        try
        {
            using var monitor = new AccessCardExpiryMonitor(
                broken,
                clock: () => Now,
                interval: TimeSpan.FromMilliseconds(20),
                log: l => { lock (logs) { logs.Add(l); } });

            monitor.Start();

            Assert.True(SpinWait.SpinUntil(
                () => { lock (logs) { return logs.Any(l => l.Contains("卡片到期檢查例外")); } },
                TimeSpan.FromSeconds(5)));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try { File.Delete(dbPath + suffix); } catch (IOException) { }
            }
        }
    }
}
