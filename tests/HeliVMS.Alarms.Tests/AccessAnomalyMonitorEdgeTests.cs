using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 異常偵測監看器的邊界路徑（§280）：空資料仍寫狀態與稽核、通知外送拋例外、計時器例外、
/// 重複 Start／Stop／Dispose。
/// </summary>
public sealed class AccessAnomalyMonitorEdgeTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 28, 9, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly SettingsRepository _settings;
    private readonly AuditLogRepository _audit;
    private readonly DoorEventRepository _events;

    public AccessAnomalyMonitorEdgeTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-anomaly-edge-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _settings = new SettingsRepository(_store);
        _audit = new AuditLogRepository(_store);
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

    private void SeedFloorDenied(int count)
    {
        for (var i = 0; i < count; i++)
        {
            _events.Insert(1, 1, "002", "In", granted: false, AccessDecision.CodeFloorNotPermitted, Now.AddMinutes(-i - 1));
        }
    }

    [Fact]
    public void 沒有異常時仍更新狀態與寫稽核()
    {
        var sent = new List<AlarmEventRecord>();
        using var monitor = new AccessAnomalyMonitor(_store, sent.Add, clock: () => Now);

        var result = monitor.RunNow();

        Assert.True(result.Ran);
        Assert.Equal(0, result.Findings);
        Assert.Equal(0, result.NotifiedKinds);
        Assert.Empty(sent);
        Assert.Equal(Now, AccessAnomalySchedulePolicy.ReadLastRunUtc(_settings));
        Assert.Equal(0, AccessAnomalySchedulePolicy.ReadLastCount(_settings));
        var audit = _audit.List(new AuditLogQuery { Action = "access.anomaly.auto" });
        var entry = Assert.Single(audit);
        Assert.Contains("findings=0;kinds=0;notified=0;manual=1", entry.Detail);
    }

    [Fact]
    public void 通知外送拋例外時不往外拋且當天不再重試()
    {
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        SeedFloorDenied(1);
        var logs = new List<string>();
        using var monitor = new AccessAnomalyMonitor(
            _store,
            _ => throw new InvalidOperationException("通知中心壞了"),
            clock: () => Now,
            log: logs.Add);

        var first = monitor.RunNow();
        var second = monitor.RunNow();

        Assert.True(first.Ran);
        Assert.Equal(0, first.NotifiedKinds);
        Assert.Contains(logs, l => l.Contains("異常偵測事件寫入失敗"));
        Assert.True(AccessAnomalySchedulePolicy.WasNotifiedOn(_settings, AccessAnomalyRules.KindFloorDenied, Now));
        Assert.Equal(0, second.NotifiedKinds);
        // 事件中心事件仍已寫入（通知失敗不影響事件）。
        Assert.Single(new AlarmEventRepository(_store).ListByRange(null, Now.AddDays(-1), Now.AddDays(1)));
    }

    [Fact]
    public void 重複Start與Stop與重複Dispose都安全()
    {
        var logs = new List<string>();
        var monitor = new AccessAnomalyMonitor(
            _store,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add);
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");

        monitor.Start();
        monitor.Start();
        monitor.Stop();
        monitor.Stop();
        monitor.Dispose();
        monitor.Dispose();

        // 已停用後 Start 不會再起計時器：不應拋例外，且稽核筆數不再增加。
        Thread.Sleep(200);
        var audits = _audit.List(new AuditLogQuery { Action = "access.anomaly.auto" }).Count;
        monitor.Start();
        Thread.Sleep(150);
        Assert.Equal(audits, _audit.List(new AuditLogQuery { Action = "access.anomaly.auto" }).Count);
    }

    [Fact]
    public async Task 計時器例外只記日誌不外拋()
    {
        var logs = new List<string>();
        var monitor = new AccessAnomalyMonitor(
            _store,
            clock: () => Now,
            interval: TimeSpan.FromMilliseconds(20),
            log: logs.Add);
        _settings.Set(AccessAnomalySchedulePolicy.EnabledSettingKey, "1");
        monitor.Start();

        _store.Dispose();
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (DateTime.UtcNow < deadline && !logs.Any(l => l.Contains("例外")))
        {
            await Task.Delay(30);
        }

        Assert.Contains(logs, l => l.Contains("自動異常偵測例外"));
        monitor.Dispose();
    }
}
