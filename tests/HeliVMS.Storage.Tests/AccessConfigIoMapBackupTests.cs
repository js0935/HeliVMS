using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §457 設定備份納入門禁×IO×地圖整合新表：<c>access_door_io_links</c>／<c>access_io_triggers</c>／
/// <c>map_links</c>／<c>map_zones</c> 匯出→匯入還原、快照建立／回滾、差異比對，
/// 以及還原到缺少父表（io_channels／maps）的新庫時略過參照列而不失敗。
/// </summary>
public sealed class AccessConfigIoMapBackupTests : IDisposable
{
    private readonly string _dbPath;
    private readonly string _snapshotDir;
    private readonly SqliteStore _store;
    private readonly AccessConfigBackupRepository _backup;

    public AccessConfigIoMapBackupTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-iomap-backup-{Guid.NewGuid():N}.db");
        _snapshotDir = Path.Combine(Path.GetTempPath(), $"helivms-iomap-snap-{Guid.NewGuid():N}");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _backup = new AccessConfigBackupRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }

        if (Directory.Exists(_snapshotDir))
        {
            try { Directory.Delete(_snapshotDir, recursive: true); } catch (IOException) { }
        }
    }

    private (long DoorId, int MapId, int DoChannel) Seed()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("控制器1", "192.168.1.60");
        var doorId = new AccessDoorRepository(_store).Add(deviceId, 1, "大門");
        var io = new IoRepository(_store);
        var ioDevice = io.AddDevice("IO模組", "127.0.0.1");
        var doChannel = io.AddChannel(ioDevice, "DO", 1, "DO 1");
        io.AddChannel(ioDevice, "DI", 1, "DI 1");
        var mapId = new MapRepository(_store).AddMap("一樓", "floor.png", 800, 600);
        new AccessDoorIoRepository(_store).Set(
            doorId, "lock_relay", ioPortId: null, ioChannelId: doChannel, activeLow: true, pulseSeconds: 3, comment: "電鎖");
        new AccessIoTriggerRepository(_store).Add(
            "放行觸發", doorId, "granted", "pulse", ioPortId: null, ioChannelId: doChannel,
            pulseSeconds: 2, delayMs: 100, cooldownSec: 5);
        new MapLinkRepository(_store).Add(mapId, "door", doorId, "io_port", doChannel, "door_io", "電鎖線");
        new MapZoneRepository(_store).Add(
            mapId, "機房", "[[0.1,0.1],[0.5,0.1],[0.5,0.5]]", kind: "restricted", doorIdsJson: $"[{doorId}]");
        return (doorId, mapId, doChannel);
    }

    private void DeleteNewTables()
    {
        _store.Execute("DELETE FROM access_door_io_links;");
        _store.Execute("DELETE FROM access_io_triggers;");
        _store.Execute("DELETE FROM map_links;");
        _store.Execute("DELETE FROM map_zones;");
    }

    private void AssertNewTablesRestored(long doorId, int mapId, int doChannel)
    {
        var link = Assert.Single(new AccessDoorIoRepository(_store).ListByDoor(doorId));
        Assert.Equal("lock_relay", link.Role);
        Assert.Equal(doChannel, link.IoChannelId);
        Assert.True(link.ActiveLow);
        Assert.Equal(3, link.PulseSeconds);
        Assert.Equal("電鎖", link.Comment);

        var trigger = Assert.Single(new AccessIoTriggerRepository(_store).List());
        Assert.Equal("放行觸發", trigger.Name);
        Assert.Equal("granted", trigger.EventType);
        Assert.Equal("pulse", trigger.Action);
        Assert.Equal(doChannel, trigger.IoChannelId);
        Assert.Equal(2, trigger.PulseSeconds);
        Assert.Equal(100, trigger.DelayMs);
        Assert.Equal(5, trigger.CooldownSec);

        var mapLink = Assert.Single(new MapLinkRepository(_store).List(mapId));
        Assert.Equal("door", mapLink.SourceKind);
        Assert.Equal("door_io", mapLink.LinkType);
        Assert.Equal("電鎖線", mapLink.Label);

        var zone = Assert.Single(new MapZoneRepository(_store).List(mapId));
        Assert.Equal("機房", zone.Name);
        Assert.Equal("restricted", zone.Kind);
        Assert.Equal("[[0.1,0.1],[0.5,0.1],[0.5,0.5]]", zone.PolygonJson);
        Assert.Equal($"[{doorId}]", zone.DoorIdsJson);
    }

    [Fact]
    public void 備份匯出匯入可還原門禁IO角色與觸發器與地圖關聯線與分區()
    {
        var (doorId, mapId, doChannel) = Seed();
        var json = _backup.Export();
        foreach (var table in new[] { "access_door_io_links", "access_io_triggers", "map_links", "map_zones" })
        {
            Assert.Contains($"\"{table}\"", json);
        }

        DeleteNewTables();
        Assert.Empty(new AccessDoorIoRepository(_store).List());
        Assert.Empty(new AccessIoTriggerRepository(_store).List());
        Assert.Empty(new MapLinkRepository(_store).List(mapId));
        Assert.Empty(new MapZoneRepository(_store).List(mapId));

        var report = _backup.Import(json, dryRun: false, AccessConfigImportMode.Overwrite);

        Assert.True(report.Ok);
        Assert.Equal(0, report.SkippedRows);
        Assert.Equal(report.TotalRows, report.ImportedRows);
        AssertNewTablesRestored(doorId, mapId, doChannel);
    }

    [Fact]
    public void 快照建立與回滾可還原門禁IO與地圖新表資料()
    {
        var (doorId, mapId, doChannel) = Seed();
        var snapshots = new AccessConfigSnapshotStore(_snapshotDir);
        var name = snapshots.Save(_backup.Export());
        var snapshotJson = snapshots.Read(name);
        Assert.NotNull(snapshotJson);
        foreach (var table in new[] { "access_door_io_links", "access_io_triggers", "map_links", "map_zones" })
        {
            Assert.Contains($"\"{table}\"", snapshotJson);
        }

        DeleteNewTables();
        var report = _backup.Import(snapshotJson, dryRun: false, AccessConfigImportMode.Overwrite);

        Assert.True(report.Ok);
        Assert.Equal(0, report.SkippedRows);
        AssertNewTablesRestored(doorId, mapId, doChannel);
    }

    [Fact]
    public void 備份匯入到缺少父表資料的新庫會略過參照列而不失敗()
    {
        Seed();
        var json = _backup.Export();

        var freshPath = Path.Combine(Path.GetTempPath(), $"helivms-iomap-fresh-{Guid.NewGuid():N}.db");
        try
        {
            using var fresh = new SqliteStore(freshPath);
            fresh.Initialize();
            var report = new AccessConfigBackupRepository(fresh).Import(json, dryRun: false, AccessConfigImportMode.Overwrite);

            Assert.True(report.Ok);
            Assert.Equal(4, report.SkippedRows);
            Assert.Equal(report.TotalRows - 4, report.ImportedRows);
            Assert.Single(new AccessDoorRepository(fresh).List());
            Assert.Empty(new AccessDoorIoRepository(fresh).List());
            Assert.Empty(new AccessIoTriggerRepository(fresh).List());
            Assert.Equal(0, fresh.Query("SELECT COUNT(*) FROM map_links;", static r => r.Read() ? r.GetInt32(0) : -1));
            Assert.Equal(0, fresh.Query("SELECT COUNT(*) FROM map_zones;", static r => r.Read() ? r.GetInt32(0) : -1));
        }
        finally
        {
            foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
            {
                try { File.Delete(freshPath + suffix); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void 差異比對包含門禁IO與地圖新表()
    {
        var (doorId, mapId, doChannel) = Seed();
        var before = _backup.Export();
        _store.Execute("UPDATE map_links SET label = '改過的線';");
        new AccessIoTriggerRepository(_store).Add(
            "第二觸發", doorId, "denied", "on", ioPortId: null, ioChannelId: doChannel, pulseSeconds: 1);
        var after = _backup.Export();

        var diff = new AccessConfigBackupDiff(_store).Compare(before, after, "before", "after");

        var mapLinks = Assert.Single(diff.Tables, t => t.Table == "map_links");
        var modified = Assert.Single(mapLinks.Modified);
        Assert.Contains("label", modified.ChangedColumns);
        var triggers = Assert.Single(diff.Tables, t => t.Table == "access_io_triggers");
        Assert.Single(triggers.Added);
    }
}
