using HeliVMS.Storage;

namespace HeliVMS.Alarms.Tests;

/// <summary>
/// 自動開門排程監看（§166）：時段內送一次開門並寫稽核、同一時段不重複送、下一個時段再送、
/// 不在時段內或假日不觸發、停用／未綁群組不觸發、開門失敗仍記時段且不重送、沒有開門委派時不記時段。
/// </summary>
public sealed class AccessAutoOpenMonitorTests : IDisposable
{
    private static readonly DateTime Monday0830 = new(2026, 12, 28, 8, 30, 0, DateTimeKind.Utc);

    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessTimeRepository _time;
    private readonly AuditLogRepository _audit;
    private readonly long _groupId;

    public AccessAutoOpenMonitorTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-autoopen-mon-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _time = new AccessTimeRepository(_store);
        _audit = new AuditLogRepository(_store);

        // 週一 08:00–09:00 的時段群組。
        var zoneId = _time.AddTimezone("上班時段");
        _time.SetSegments(zoneId, [new AccessTimeWindow(DaysMask: 1, StartMinute: 8 * 60, EndMinute: 9 * 60)]);
        _groupId = _time.AddGroup("上班自動開門");
        _time.AddZoneToGroup(_groupId, zoneId);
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

    private long AddDoor(bool enabled = true, long? autoOpenGroupId = null, int address = 1)
    {
        var deviceId = _devices.Add($"控制器{address}", "192.168.1.50");
        return _doors.Add(deviceId, address, $"門{address}", enabled: enabled, autoOpenGroupId: autoOpenGroupId);
    }

    private AccessAutoOpenMonitor Monitor(List<long> opened, Func<long, bool>? result = null, DateTime? now = null)
        => new(
            _store,
            (doorId, _) =>
            {
                opened.Add(doorId);
                return Task.FromResult(result?.Invoke(doorId) ?? true);
            },
            clock: () => now ?? Monday0830,
            utcOffset: _ => TimeSpan.Zero);

    [Fact]
    public void 時段內送一次開門並寫稽核且同一時段不重複()
    {
        var doorId = AddDoor(autoOpenGroupId: _groupId);
        var opened = new List<long>();
        using var monitor = Monitor(opened);

        var first = monitor.CheckOnce(Monday0830);

        Assert.Equal(1, first.Due);
        Assert.Equal(1, first.Triggered);
        Assert.Equal(0, first.Skipped);
        Assert.Equal([doorId], opened);
        var slot = new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc);
        Assert.Equal(slot, _doors.Get(doorId)!.AutoOpenLastSlotUtc);
        var audit = Assert.Single(_audit.List(new AuditLogQuery { Action = AccessAutoOpenPolicy.AuditAction }));
        Assert.Equal("access_door", audit.TargetType);
        Assert.Equal(doorId, audit.TargetId);
        Assert.Contains("outcome=opened", audit.Detail);
        Assert.Contains($"slot={SqliteStore.Iso(slot)}", audit.Detail);
        Assert.Contains($"group={_groupId}", audit.Detail);

        // 同一時段（08:45）不再送，只算略過。
        var second = monitor.CheckOnce(Monday0830.AddMinutes(15));
        Assert.Equal(1, second.Due);
        Assert.Equal(0, second.Triggered);
        Assert.Equal(1, second.Skipped);
        Assert.Single(opened);

        // 下週一同一時段是新的時段起點 → 再送一次。
        var nextWeek = monitor.CheckOnce(Monday0830.AddDays(7));
        Assert.Equal(1, nextWeek.Triggered);
        Assert.Equal(2, opened.Count);
    }

    [Fact]
    public void 不在時段內或假日不觸發()
    {
        var doorId = AddDoor(autoOpenGroupId: _groupId);
        var opened = new List<long>();
        using var monitor = Monitor(opened);

        var outside = monitor.CheckOnce(Monday0830.AddHours(-2));
        Assert.Equal(0, outside.Due);
        Assert.Empty(opened);
        Assert.Null(_doors.Get(doorId)!.AutoOpenLastSlotUtc);

        _time.AddHoliday(DateOnly.FromDateTime(Monday0830));
        var holiday = monitor.CheckOnce(Monday0830);
        Assert.Equal(0, holiday.Due);
        Assert.Empty(opened);
        Assert.Null(_doors.Get(doorId)!.AutoOpenLastSlotUtc);
    }

    [Fact]
    public void 開門失敗仍記時段且不重複送()
    {
        var doorId = AddDoor(autoOpenGroupId: _groupId);
        var opened = new List<long>();
        using var monitor = Monitor(opened, _ => false);

        var first = monitor.CheckOnce(Monday0830);

        Assert.Equal(1, first.Due);
        Assert.Equal(0, first.Triggered);
        Assert.Single(opened);
        Assert.NotNull(_doors.Get(doorId)!.AutoOpenLastSlotUtc);
        var audit = Assert.Single(_audit.List(new AuditLogQuery { Action = AccessAutoOpenPolicy.AuditAction }));
        Assert.Contains("outcome=failed", audit.Detail);

        var second = monitor.CheckOnce(Monday0830.AddMinutes(1));
        Assert.Equal(1, second.Skipped);
        Assert.Single(opened);
    }

    [Fact]
    public void 停用門與未綁群組不觸發()
    {
        AddDoor(enabled: false, autoOpenGroupId: _groupId, address: 1);
        AddDoor(autoOpenGroupId: null, address: 2);
        var opened = new List<long>();
        using var monitor = Monitor(opened);

        var result = monitor.CheckOnce(Monday0830);

        Assert.Equal(0, result.Due);
        Assert.Empty(opened);
        Assert.Empty(_audit.List(new AuditLogQuery { Action = AccessAutoOpenPolicy.AuditAction }));
    }

    [Fact]
    public void 沒有開門委派時只算時段不記時段也不寫稽核()
    {
        var doorId = AddDoor(autoOpenGroupId: _groupId);
        using var monitor = new AccessAutoOpenMonitor(_store, clock: () => Monday0830, utcOffset: _ => TimeSpan.Zero);

        var result = monitor.CheckOnce(Monday0830);

        Assert.Equal(1, result.Due);
        Assert.Equal(0, result.Triggered);
        Assert.Equal(1, result.Skipped);
        Assert.Null(_doors.Get(doorId)!.AutoOpenLastSlotUtc);
        Assert.Empty(_audit.List(new AuditLogQuery { Action = AccessAutoOpenPolicy.AuditAction }));
    }
}
