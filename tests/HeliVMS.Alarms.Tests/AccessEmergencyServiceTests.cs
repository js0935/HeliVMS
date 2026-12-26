using HeliVMS.Shared.Models;
using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 消防／緊急全開（§167）：全部啟用門或指定互鎖門組的門送開門命令、事件中心（channel NULL）＋通知＋稽核、
/// 同範圍作用中不重送、解除寫 clear 事件與稽核、解除後可再觸發、開門失敗計入失敗數、無效範圍與未知群組被拒。
/// </summary>
public sealed class AccessEmergencyServiceTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 27, 11, 0, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessInterlockRepository _interlock;
    private readonly AccessEmergencyRepository _releases;
    private readonly AlarmEventRepository _alarmEvents;
    private readonly AuditLogRepository _audit;
    private readonly long _doorA;
    private readonly long _doorB;
    private readonly long _doorC;
    private readonly long _doorDisabled;
    private readonly long _groupId;

    public AccessEmergencyServiceTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-emergency-svc-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _interlock = new AccessInterlockRepository(_store);
        _releases = new AccessEmergencyRepository(_store);
        _alarmEvents = new AlarmEventRepository(_store);
        _audit = new AuditLogRepository(_store);

        var deviceId = _devices.Add("消防測試控制器", "192.168.1.60");
        _doorA = _doors.Add(deviceId, 1, "門A");
        _doorB = _doors.Add(deviceId, 2, "門B");
        _doorC = _doors.Add(deviceId, 3, "門C");
        _doorDisabled = _doors.Add(deviceId, 4, "停用門", enabled: false);
        _groupId = _interlock.AddGroup("逃生門組");
        _interlock.AddDoor(_groupId, _doorA);
        _interlock.AddDoor(_groupId, _doorC);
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

    private AccessEmergencyService Service(
        List<long> opened,
        Func<long, bool>? result = null,
        List<AlarmEventRecord>? sent = null)
        => new(
            _store,
            (doorId, _) =>
            {
                opened.Add(doorId);
                return Task.FromResult(result?.Invoke(doorId) ?? true);
            },
            sent is null ? null : sent.Add,
            clock: () => Now);

    private static string Detail(AlarmEventRepository events, string eventType)
        => events.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)).Single(e => e.EventType == eventType).Detail!;

    [Fact]
    public async Task 全開對全部啟用門送開門並寫事件稽核與通知()
    {
        var opened = new List<long>();
        var sent = new List<AlarmEventRecord>();
        var service = Service(opened, sent: sent);

        var result = await service.TriggerAsync("all", null, "api", "tester");

        Assert.False(result.AlreadyActive);
        Assert.Equal("all", result.Scope);
        Assert.Null(result.GroupId);
        Assert.Equal(3, result.Doors);
        Assert.Equal(3, result.Opened);
        Assert.Equal(0, result.Failed);
        Assert.Equal([_doorA, _doorB, _doorC], opened.OrderBy(x => x));
        Assert.DoesNotContain(_doorDisabled, opened);

        var detail = Detail(_alarmEvents, "access_emergency_release");
        Assert.Contains("scope=all", detail);
        Assert.Contains("doors=3", detail);
        Assert.Contains("opened=3", detail);
        Assert.Contains("failed=0", detail);
        Assert.Contains("source=api", detail);
        Assert.Contains($"releaseId={result.ReleaseId}", detail);

        var notified = Assert.Single(sent);
        Assert.True(notified.Id > 0);
        Assert.Equal("access_emergency_release", notified.EventType);

        var audit = Assert.Single(_audit.List(new AuditLogQuery { Action = "access.emergency.trigger" }));
        Assert.Equal("tester", audit.Actor);
        Assert.Equal("access_emergency_release", audit.TargetType);
        Assert.Equal(result.ReleaseId, audit.TargetId);
        Assert.Contains("opened=3", audit.Detail);

        var active = Assert.Single(_releases.ListActive());
        Assert.Equal(result.ReleaseId, active.Id);
        Assert.Equal("api", active.Source);
    }

    [Fact]
    public async Task 指定互鎖門組只開群組內啟用的門()
    {
        var opened = new List<long>();
        var service = Service(opened);

        var result = await service.TriggerAsync("group", _groupId, "io", "io-rule");

        Assert.Equal("group", result.Scope);
        Assert.Equal(_groupId, result.GroupId);
        Assert.Equal(2, result.Doors);
        Assert.Equal(2, result.Opened);
        Assert.Equal([_doorA, _doorC], opened.OrderBy(x => x));
        var detail = Detail(_alarmEvents, "access_emergency_release");
        Assert.Contains("scope=group", detail);
        Assert.Contains($"group={_groupId}", detail);
        Assert.Contains("source=io", detail);
        var active = Assert.Single(_releases.ListActive());
        Assert.Equal(_groupId, active.GroupId);
    }

    [Fact]
    public async Task 同範圍已作用中不重送解除後可再觸發()
    {
        var opened = new List<long>();
        var sent = new List<AlarmEventRecord>();
        var service = Service(opened, sent: sent);

        var first = await service.TriggerAsync("all", null, "api", "tester");
        Assert.Equal(3, opened.Count);

        // 同範圍再觸發 → 不重送、不新增紀錄。
        var again = await service.TriggerAsync("all", null, "api", "tester");
        Assert.True(again.AlreadyActive);
        Assert.Equal(first.ReleaseId, again.ReleaseId);
        Assert.Equal(0, again.Doors);
        Assert.Equal(3, opened.Count);
        Assert.Single(_releases.ListActive());

        // 不同範圍（群組）各自獨立。
        var groupResult = await service.TriggerAsync("group", _groupId, "api", "tester");
        Assert.Equal(2, _releases.ListActive().Count);

        // 只解除群組那一筆 → all 仍作用中。
        var releaseOne = service.Release(groupResult.ReleaseId, "api", "tester");
        Assert.Equal(1, releaseOne.Released);
        Assert.Equal(first.ReleaseId, Assert.Single(_releases.ListActive()).Id);

        // 解除全部。
        var releaseAll = service.Release(null, "api", "tester");
        Assert.Equal(1, releaseAll.Released);
        Assert.Empty(_releases.ListActive());
        Assert.Equal(0, service.Release(null, "api", "tester").Released);

        var clears = _alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1))
            .Where(e => e.EventType == "access_emergency_clear")
            .ToList();
        Assert.Equal(2, clears.Count);
        Assert.All(clears, e => Assert.Contains("released=1", e.Detail));
        Assert.All(clears, e => Assert.Contains("source=api", e.Detail));
        Assert.Equal(2, sent.Count(r => r.EventType == "access_emergency_clear"));
        var releaseAudits = _audit.List(new AuditLogQuery { Action = "access.emergency.release" });
        Assert.Equal(3, releaseAudits.Count);
        Assert.Contains(releaseAudits, a => a.Detail!.Contains("released=0"));

        // 解除後可再觸發（新紀錄）。
        var retrigger = await service.TriggerAsync("all", null, "api", "tester");
        Assert.False(retrigger.AlreadyActive);
        Assert.NotEqual(first.ReleaseId, retrigger.ReleaseId);
        Assert.Equal(8, opened.Count);
    }

    [Fact]
    public async Task 開門失敗或例外仍記事件並計入失敗數()
    {
        var opened = new List<long>();
        var service = new AccessEmergencyService(
            _store,
            (doorId, _) =>
            {
                opened.Add(doorId);
                if (doorId == _doorA)
                {
                    throw new InvalidOperationException("boom");
                }

                return Task.FromResult(doorId != _doorB);
            },
            clock: () => Now);

        var result = await service.TriggerAsync("all", null, "api", "tester");

        Assert.Equal(3, result.Doors);
        Assert.Equal(1, result.Opened);
        Assert.Equal(2, result.Failed);
        Assert.Equal(3, opened.Count);
        var detail = Detail(_alarmEvents, "access_emergency_release");
        Assert.Contains("opened=1", detail);
        Assert.Contains("failed=2", detail);
        Assert.Single(_releases.ListActive());
    }

    [Fact]
    public async Task 無效範圍與未知群組被拒且不建立紀錄()
    {
        var opened = new List<long>();
        var service = Service(opened);

        await Assert.ThrowsAsync<ArgumentException>(() => service.TriggerAsync("doors", null, "api", "tester"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.TriggerAsync("group", null, "api", "tester"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.TriggerAsync("group", 999_999, "api", "tester"));
        await Assert.ThrowsAsync<ArgumentException>(() => service.TriggerAsync(null, null, "api", "tester"));

        Assert.Empty(opened);
        Assert.Empty(_releases.ListActive());
        Assert.Empty(_alarmEvents.ListByRange(null, Now.AddMinutes(-1), Now.AddMinutes(1)));
    }

    [Fact]
    public async Task 沒有開門委派時全部計失敗但仍建立紀錄與事件()
    {
        var service = new AccessEmergencyService(_store, clock: () => Now);

        var result = await service.TriggerAsync("all", null, "api", "tester");

        Assert.Equal(3, result.Doors);
        Assert.Equal(0, result.Opened);
        Assert.Equal(3, result.Failed);
        Assert.Contains("failed=3", Detail(_alarmEvents, "access_emergency_release"));
        Assert.Single(_releases.ListActive());
    }
}
