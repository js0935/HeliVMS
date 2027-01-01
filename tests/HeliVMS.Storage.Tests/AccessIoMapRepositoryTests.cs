using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §439 門禁×IO×地圖整合資料層（schema v94）：四張新表的 CRUD、UNIQUE 衝突、
/// 外鍵 cascade，以及既有地圖圖釘與門禁資料在升級後保留。
/// </summary>
public class AccessIoMapRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;

    public AccessIoMapRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-io-map-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
    }

    public void Dispose()
    {
        try
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_dbPath))
            {
                File.Delete(_dbPath);
            }
        }
        catch
        {
            // 暫存檔刪不掉不影響測試結果。
        }
    }

    private long CreateDoor(string name = "大門")
    {
        var device = new AccessDeviceRepository(_store).Add("控制器", "127.0.0.1");
        return new AccessDoorRepository(_store).Add(device, 1, name);
    }

    private (int ChannelId, int PortId) CreateIoPort(string direction, string name)
    {
        var io = new IoRepository(_store);
        var deviceId = io.AddDevice("模組", "127.0.0.1");
        var channelId = io.AddChannel(deviceId, direction, 1, name);
        var ports = new IoPortRepository(_store);
        IoPortMirror.Sync(io, ports);
        var port = ports.FindByIoChannel(channelId);
        Assert.NotNull(port);
        return (channelId, (int)port!.Id);
    }

    private int CreateMap()
    {
        return new MapRepository(_store).AddMap("一樓", "floor1.png", 100, 100);
    }

    [Fact]
    public void Initialize_UpgradesToV94_AndCreatesFourIntegrationTables()
    {
        var version = _store.Query("PRAGMA user_version;", r => r.Read() ? r.GetInt32(0) : 0);
        Assert.Equal(94, version);

        var tables = _store.Query(
            "SELECT name FROM sqlite_master WHERE type='table' ORDER BY name;",
            r =>
            {
                var names = new List<string>();
                while (r.Read())
                {
                    names.Add(r.GetString(0));
                }

                return names;
            });
        foreach (var table in new[]
                 {
                     "access_door_io_links", "map_links", "map_zones", "access_io_triggers",
                 })
        {
            Assert.Contains(table, tables);
        }
    }

    [Fact]
    public void Reopen_KeepsExistingDoorMapPinAndIntegrationRows()
    {
        var doorId = CreateDoor("側門");
        var mapId = CreateMap();
        var maps = new MapRepository(_store);
        var pinId = maps.AddDevice(mapId, "door", (int)doorId);
        var (channelId, portId) = CreateIoPort("DO", "電鎖");
        new AccessDoorIoRepository(_store).Set(doorId, "lock_relay", portId, channelId, pulseSeconds: 5);
        new AccessIoTriggerRepository(_store).Add("放行亮燈", doorId, "granted", "pulse", portId, channelId);

        SqliteConnection.ClearAllPools();
        var reopened = new SqliteStore(_dbPath);
        reopened.Initialize();

        Assert.NotNull(new AccessDoorRepository(reopened).Get(doorId));
        Assert.Contains(new MapRepository(reopened).ListDevices(mapId), d => d.Id == pinId);
        Assert.Single(new AccessDoorIoRepository(reopened).ListByDoor(doorId));
        Assert.Single(new AccessIoTriggerRepository(reopened).ListByDoor(doorId));
        Assert.Equal(94, reopened.Query("PRAGMA user_version;", r => r.Read() ? r.GetInt32(0) : 0));
    }

    [Fact]
    public void AccessDoorIoRepository_Set_UpsertsSameDoorAndRole()
    {
        var doorId = CreateDoor();
        var (channelId, portId) = CreateIoPort("DO", "電鎖");
        var (_, sensorPortId) = CreateIoPort("DI", "門磁");
        var repo = new AccessDoorIoRepository(_store);

        var first = repo.Set(doorId, "lock_relay", portId, channelId, pulseSeconds: 5, comment: "初始");
        var second = repo.Set(doorId, "lock_relay", portId, channelId, activeLow: true, pulseSeconds: 8, comment: "更新");
        repo.Set(doorId, "door_sensor", sensorPortId, activeLow: true);

        var links = repo.ListByDoor(doorId);
        Assert.Equal(2, links.Count);
        Assert.Equal(first.Id, second.Id);
        Assert.True(second.ActiveLow);
        Assert.Equal(8, second.PulseSeconds);
        Assert.Equal("更新", second.Comment);
        Assert.True(second.Enabled);
        Assert.Equal("door_sensor", links[0].Role);
        Assert.Equal("lock_relay", links[1].Role);
        Assert.Equal(sensorPortId, repo.Get(doorId, "door_sensor")!.IoPortId);
        Assert.Equal(doorId, repo.GetByPort(portId)!.DoorId);
        Assert.Equal(2, repo.List().Count);
    }

    [Fact]
    public void AccessDoorIoRepository_ValidatesRoleAndPulseRange()
    {
        var doorId = CreateDoor();
        var repo = new AccessDoorIoRepository(_store);

        Assert.Throws<ArgumentException>(() => repo.Set(doorId, "unknown_role", null));
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.Set(doorId, "lock_relay", null, pulseSeconds: -1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => repo.Set(doorId, "lock_relay", null, pulseSeconds: AccessDoorIoRepository.MaxPulseSeconds + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.Set(0, "lock_relay", null));
        Assert.False(repo.Delete(doorId, "reader_beep"));
    }

    [Fact]
    public void AccessDoorIoRepository_DeleteByPort_RemovesMatchingLinks()
    {
        var doorA = CreateDoor("A");
        var doorB = CreateDoor("B");
        var (_, portId) = CreateIoPort("DO", "蜂鳴器");
        var repo = new AccessDoorIoRepository(_store);
        repo.Set(doorA, "reader_beep", portId);
        repo.Set(doorB, "alarm_relay", portId);

        Assert.Equal(2, repo.DeleteByPort(portId));

        Assert.Empty(repo.List());
    }

    [Fact]
    public void DeletingDoor_CascadesDoorIoLinksAndTriggers()
    {
        var doorId = CreateDoor();
        var (channelId, portId) = CreateIoPort("DO", "電鎖");
        new AccessDoorIoRepository(_store).Set(doorId, "lock_relay", portId, channelId);
        var triggers = new AccessIoTriggerRepository(_store);
        triggers.Add("放行脈衝", doorId, "granted", "pulse", portId, channelId, pulseSeconds: 3);

        _store.Execute("DELETE FROM access_doors WHERE id = $d;", cmd => cmd.Parameters.AddWithValue("$d", doorId));

        Assert.Empty(new AccessDoorIoRepository(_store).ListByDoor(doorId));
        Assert.Empty(triggers.ListByDoor(doorId));
    }

    [Fact]
    public void DeletingMap_CascadesLinksAndZones()
    {
        var mapId = CreateMap();
        var links = new MapLinkRepository(_store);
        var zones = new MapZoneRepository(_store);
        links.Add(mapId, "door", 1, "io_port", 2, "door_io");
        zones.Add(mapId, "一樓大廳", "[[0,0],[1,0],[1,1],[0,1]]");

        _store.Execute("DELETE FROM maps WHERE id = $m;", cmd => cmd.Parameters.AddWithValue("$m", mapId));

        Assert.Empty(links.List(mapId));
        Assert.Empty(zones.List(mapId));
    }

    [Fact]
    public void DeletingIoPort_CascadesDoorIoLinkAndTrigger()
    {
        var doorId = CreateDoor();
        var (channelId, portId) = CreateIoPort("DO", "警報器");
        var doorIo = new AccessDoorIoRepository(_store);
        doorIo.Set(doorId, "alarm_relay", portId, channelId);
        var triggers = new AccessIoTriggerRepository(_store);
        triggers.Add("拒絕響鈴", doorId, "denied", "pulse", portId, channelId, pulseSeconds: 2);

        _store.Execute("DELETE FROM io_ports WHERE id = $p;", cmd => cmd.Parameters.AddWithValue("$p", portId));

        Assert.Empty(doorIo.List());
        Assert.Empty(triggers.List());
    }

    [Fact]
    public void MapLinkRepository_AddListSetEnabledDelete_AndDuplicateThrows()
    {
        var mapId = CreateMap();
        var repo = new MapLinkRepository(_store);

        var id = repo.Add(mapId, "door", 7, "io_port", 9, "door_io", label: "電鎖");
        var link = repo.Get(id);
        Assert.NotNull(link);
        Assert.Equal("door_io", link!.LinkType);
        Assert.Equal("電鎖", link.Label);
        Assert.True(link.Enabled);

        Assert.Throws<SqliteException>(() => repo.Add(mapId, "door", 7, "io_port", 9, "door_io"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "door", 7, "door", 7, "interlock"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "unknown", 1, "door", 2, "door_io"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "door", 1, "io_port", 2, "not_a_type"));

        Assert.True(repo.SetEnabled(id, false));
        Assert.False(repo.Get(id)!.Enabled);
        Assert.True(repo.Delete(id));
        Assert.Empty(repo.List(mapId));
        Assert.False(repo.SetEnabled(9999, true));
    }

    [Fact]
    public void MapZoneRepository_AddUpdateListDelete_AndValidatesPolygon()
    {
        var mapId = CreateMap();
        var repo = new MapZoneRepository(_store);

        var id = repo.Add(
            mapId,
            "機房",
            "[[0.1,0.1],[0.5,0.1],[0.5,0.5],[0.1,0.5]]",
            kind: "restricted",
            color: "#8A3C2E",
            opacity: 0.3,
            doorIdsJson: "[1,2]",
            ioPortIdsJson: "[5]",
            sortOrder: 2);
        var zone = repo.Get(id);
        Assert.NotNull(zone);
        Assert.Equal("機房", zone!.Name);
        Assert.Equal("restricted", zone.Kind);
        Assert.Equal(0.3, zone.Opacity);
        Assert.Equal("[1,2]", zone.DoorIdsJson);
        Assert.Equal("[5]", zone.IoPortIdsJson);
        Assert.Equal(2, zone.SortOrder);

        Assert.True(repo.Update(id, "機房二", "[[0,0],[1,0],[1,1]]", kind: "evacuation", sortOrder: 1));
        Assert.Equal("evacuation", repo.Get(id)!.Kind);
        Assert.True(repo.SetEnabled(id, false));
        Assert.False(repo.Get(id)!.Enabled);
        Assert.Single(repo.List(mapId));

        Assert.Throws<ArgumentException>(() => repo.Add(mapId, " ", "[[0,0],[1,0],[1,1]]"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "三角形不足", "[[0,0],[1,0]]"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "座標越界", "[[0,0],[2,0],[1,1]]"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "壞種類", "[[0,0],[1,0],[1,1]]", kind: "room"));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => repo.Add(mapId, "透明度", "[[0,0],[1,0],[1,1]]", opacity: 1.5));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "壞 id 陣列", "[[0,0],[1,0],[1,1]]", doorIdsJson: "[0]"));
        Assert.Throws<ArgumentException>(() => repo.Add(mapId, "非 JSON", "not-json"));

        Assert.True(repo.Delete(id));
        Assert.False(repo.Delete(id));
        Assert.False(repo.Update(id, "已刪", "[[0,0],[1,0],[1,1]]"));
    }

    [Fact]
    public void AccessIoTriggerRepository_Crud_ListMatching_AndFieldsRoundtrip()
    {
        var doorId = CreateDoor();
        var otherDoor = CreateDoor("側門");
        var (channelId, portId) = CreateIoPort("DO", "電鎖");
        var repo = new AccessIoTriggerRepository(_store);

        var id = repo.Add(
            "放行電鎖",
            doorId,
            "granted",
            "pulse",
            portId,
            channelId,
            direction: "In",
            cardMatch: "A1",
            pulseSeconds: 4,
            delayMs: 250,
            cooldownSec: 10,
            comment: "測試");
        var trigger = repo.Get(id);
        Assert.NotNull(trigger);
        Assert.Equal("放行電鎖", trigger!.Name);
        Assert.Equal(doorId, trigger.DoorId);
        Assert.Equal("granted", trigger.EventType);
        Assert.Equal("In", trigger.Direction);
        Assert.Equal("A1", trigger.CardMatch);
        Assert.Equal("pulse", trigger.Action);
        Assert.Equal(portId, trigger.IoPortId);
        Assert.Equal(channelId, trigger.IoChannelId);
        Assert.Equal(4, trigger.PulseSeconds);
        Assert.Equal(250, trigger.DelayMs);
        Assert.Equal(10, trigger.CooldownSec);
        Assert.True(trigger.Enabled);

        var globalId = repo.Add("全域緊急", null, "emergency", "on", portId, channelId);
        var disabledId = repo.Add("停用中", doorId, "denied", "toggle", portId, channelId, enabled: false);
        repo.SetEnabled(disabledId, false);

        var matching = repo.ListMatching(doorId, "granted");
        Assert.Single(matching);
        Assert.Equal(id, matching[0].Id);
        Assert.Single(repo.ListMatching(doorId, "emergency"));
        Assert.Empty(repo.ListMatching(doorId, "denied"));
        Assert.Equal(2, repo.ListByDoor(doorId).Count);
        Assert.Equal(3, repo.List().Count);

        Assert.True(repo.Update(id, "放行電鎖二", doorId, "denied", "on", portId, channelId, pulseSeconds: 0));
        Assert.Equal("denied", repo.Get(id)!.EventType);
        Assert.Equal("on", repo.Get(id)!.Action);

        Assert.True(repo.Delete(globalId));
        Assert.False(repo.Delete(globalId));
        Assert.Equal(2, repo.DeleteByDoor(doorId));
        Assert.Empty(repo.List());
    }

    [Fact]
    public void AccessIoTriggerRepository_ValidatesFieldsAndRejectsSelfReferencingPort()
    {
        var doorId = CreateDoor();
        var (channelId, exitPortId) = CreateIoPort("DI", "出口按鈕");
        var (_, doPortId) = CreateIoPort("DO", "警報器");
        new AccessDoorIoRepository(_store).Set(doorId, "exit_button", exitPortId, channelId);
        var repo = new AccessIoTriggerRepository(_store);

        // 觸發器指向同一扇門的出口按鈕接點＝自己觸發自己，要拒絕。
        var ex = Assert.Throws<ArgumentException>(
            () => repo.Add("自我觸發", doorId, "granted", "pulse", exitPortId, channelId));
        Assert.Contains("exit_button", ex.Message);

        Assert.Throws<ArgumentException>(() => repo.Add(" ", doorId, "granted", "pulse", doPortId));
        Assert.Throws<ArgumentException>(() => repo.Add("壞事件", doorId, "swipe", "pulse", doPortId));
        Assert.Throws<ArgumentException>(() => repo.Add("壞動作", doorId, "granted", "blink", doPortId));
        Assert.Throws<ArgumentException>(() => repo.Add("壞方向", doorId, "granted", "pulse", doPortId, direction: "Left"));
        Assert.Throws<ArgumentException>(() => repo.Add("沒目標", doorId, "granted", "pulse", null));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => repo.Add("延遲太大", doorId, "granted", "pulse", doPortId, delayMs: AccessIoTriggerRepository.MaxDelayMs + 1));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => repo.Add("冷卻太大", doorId, "granted", "pulse", doPortId, cooldownSec: -1));

        // 全域觸發器（door_id = NULL）不受自我參照限制。
        var globalId = repo.Add("全域", null, "granted", "pulse", exitPortId, channelId);
        Assert.Null(repo.Get(globalId)!.DoorId);
    }
}
