using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁總覽彙總（§194，與 §178 /api/access/overview 同一份規則）：控制器／門數與在線（心跳表）、
/// 作用中互鎖（成員門有門開著）、作用中緊急全開、自動開門中、卡片到期狀態、今日放行／拒絕。
/// </summary>
public sealed class AccessOverviewBuilderTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessOverviewBuilderTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-overview-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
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

    [Fact]
    public void 總覽彙總在線數互鎖緊急全開自動開門卡片到期與今日放行拒絕()
    {
        var now = DateTime.UtcNow;
        var devices = new AccessDeviceRepository(_store);
        var doors = new AccessDoorRepository(_store);
        var heartbeats = new AccessHeartbeatRepository(_store);
        var interlock = new AccessInterlockRepository(_store);
        var emergency = new AccessEmergencyRepository(_store);
        var cards = new AccessCardRepository(_store);
        var time = new AccessTimeRepository(_store);
        var events = new DoorEventRepository(_store);

        var deviceId = devices.Add("控制器", "127.0.0.1");
        var doorId = doors.Add(deviceId, 1, "前門");
        heartbeats.Record(AccessHeartbeatKind.Device, deviceId, true, now);
        heartbeats.Record(AccessHeartbeatKind.Door, doorId, true, now);

        var group = interlock.AddGroup("互鎖組");
        interlock.AddDoor(group, doorId);
        interlock.RecordOpening(doorId, now, 60);
        emergency.Trigger("all", null, "test", null, now);

        var timeGroup = time.AddGroup("全天");
        var zone = time.AddTimezone("全天時段");
        time.SetSegments(zone, [new AccessTimeWindow(0x7F, 0, 1440)]);
        time.AddZoneToGroup(timeGroup, zone);
        doors.Update(doorId, 1, "前門", autoOpenGroupId: timeGroup);

        cards.Add("C-EXP", "即將到期", validToUtc: now.AddDays(3));
        cards.Add("C-OLD", "已過期", validToUtc: now.AddDays(-1));
        cards.Add("C-OK", "有效", validToUtc: now.AddDays(60));
        events.Insert(1, 1, "C-OK", "In", true, "ok", now);
        events.Insert(1, 1, "C-OLD", "In", false, "denied", now);

        var overview = AccessOverviewBuilder.Build(_store, now);

        Assert.Equal(1, overview.Devices);
        Assert.Equal(1, overview.DevicesOnline);
        Assert.Equal(1, overview.Doors);
        Assert.Equal(1, overview.DoorsOnline);
        Assert.Equal(1, overview.ActiveInterlocks);
        Assert.Equal(1, overview.ActiveEmergencyReleases);
        Assert.Equal(1, overview.AutoOpenActive);
        Assert.Equal(3, overview.Cards);
        Assert.Equal(1, overview.CardsExpiringSoon);
        Assert.Equal(1, overview.CardsExpired);
        Assert.Equal(1, overview.GrantedToday);
        Assert.Equal(1, overview.DeniedToday);

        // 解除緊急全開後重算：作用中歸零（不是快取舊值）。
        emergency.ReleaseActive(null, now);
        var after = AccessOverviewBuilder.Build(_store, now);
        Assert.Equal(0, after.ActiveEmergencyReleases);
        Assert.Equal(1, after.ActiveInterlocks);
    }
}
