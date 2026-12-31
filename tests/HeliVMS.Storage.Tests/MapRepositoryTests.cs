using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

public class MapRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly MapRepository _repo;

    public MapRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-map-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _repo = new MapRepository(_store);
    }

    [Fact]
    public void AddMap_PersistsAllFields()
    {
        var id = _repo.AddMap("一樓平面圖", @"C:\data\maps\floor1.png", width: 1920, height: 1080, sortOrder: 2);

        var map = _repo.GetMap(id);
        Assert.NotNull(map);
        Assert.Equal("一樓平面圖", map!.Name);
        Assert.Equal("plan", map.Type);
        Assert.Equal(@"C:\data\maps\floor1.png", map.ImagePath);
        Assert.Equal(1920, map.Width);
        Assert.Equal(1080, map.Height);
        Assert.Equal(2, map.SortOrder);
        Assert.Equal(0, map.ScaleMPerPx);
        Assert.True(map.Enabled);
    }

    [Fact]
    public void ListMaps_OrdersBySortOrderThenId()
    {
        var a = _repo.AddMap("二樓", "b.png", 10, 10, sortOrder: 2);
        var b = _repo.AddMap("一樓", "a.png", 10, 10, sortOrder: 1);

        var maps = _repo.ListMaps();
        Assert.Equal(new[] { b, a }, maps.Select(m => m.Id));
    }

    [Fact]
    public void GetMap_MissingReturnsNull()
    {
        Assert.Null(_repo.GetMap(999));
    }

    [Fact]
    public void SetMapEnabled_UpdatesFlag()
    {
        var id = _repo.AddMap("測試", "t.png", 10, 10);

        _repo.SetMapEnabled(id, enabled: false);

        Assert.False(_repo.GetMap(id)!.Enabled);
    }

    [Fact]
    public void DeleteMap_CascadesDevices()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        _repo.AddDevice(mapId, "camera", 3, x: 0.1, y: 0.2);
        _repo.AddDevice(mapId, "io", 5, x: 0.8, y: 0.9);

        _repo.DeleteMap(mapId);

        Assert.Null(_repo.GetMap(mapId));
        Assert.Empty(_repo.ListDevices(mapId));
    }

    [Fact]
    public void AddDevice_PersistsAllFields()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(
            mapId, "camera", 42, x: 0.25, y: 0.75, angle: 30, fovDeg: 120, fovDepth: 4);

        var dev = _repo.GetDevice(devId);
        Assert.NotNull(dev);
        Assert.Equal(mapId, dev!.MapId);
        Assert.Equal("camera", dev.DeviceType);
        Assert.Equal(42, dev.ChannelId);
        Assert.Equal(0.25, dev.X);
        Assert.Equal(0.75, dev.Y);
        Assert.Equal(30, dev.Angle);
        Assert.Equal(120, dev.FovDeg);
        Assert.Equal(4, dev.FovDepth);
        Assert.True(dev.Enabled);
    }

    [Fact]
    public void SetDevicePosition_UpdatesCoordinates()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "io", 2, x: 0.1, y: 0.1);

        _repo.SetDevicePosition(devId, x: 0.62, y: 0.38);

        var dev = _repo.GetDevice(devId);
        Assert.Equal(0.62, dev!.X);
        Assert.Equal(0.38, dev.Y);
    }

    [Fact]
    public void SetDeviceEnabled_UpdatesFlag()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "camera", 9);

        _repo.SetDeviceEnabled(devId, enabled: false);

        Assert.False(_repo.GetDevice(devId)!.Enabled);
    }

    [Fact]
    public void DeleteDevice_RemovesPin()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "camera", 9);

        _repo.DeleteDevice(devId);

        Assert.Null(_repo.GetDevice(devId));
        Assert.Empty(_repo.ListDevices(mapId));
    }

    [Fact]
    public void AddDevice_DuplicateTypeAndChannelThrows()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        _repo.AddDevice(mapId, "camera", 9);

        Assert.Throws<SqliteException>(() => _repo.AddDevice(mapId, "camera", 9));
        Assert.Throws<SqliteException>(() => _repo.AddDevice(mapId, "camera", 9, x: 0.9));
    }

    [Fact]
    public void FindMapByChannel_ReturnsSmallestAllowedMap()
    {
        var mapA = _repo.AddMap("一樓", "1.png", 800, 600, sortOrder: 2);
        var mapB = _repo.AddMap("二樓", "2.png", 800, 600, sortOrder: 1);
        var camB = _repo.AddDevice(mapB, "camera", 7, x: 0.5, y: 0.5);
        _repo.AddDevice(mapA, "camera", 7, x: 0.5, y: 0.5);
        _repo.AddDevice(mapB, "io", 3, x: 0.2, y: 0.2);

        Assert.Equal(mapB, _repo.FindMapByChannel(7, "camera"));
        Assert.Equal(mapB, _repo.FindMapByChannel(3, "io"));

        _repo.SetDeviceEnabled(camB, enabled: false);
        Assert.Equal(mapA, _repo.FindMapByChannel(7, "camera"));
    }

    [Fact]
    public void FindMapByChannel_NoMatchReturnsNull()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        _repo.AddDevice(mapId, "camera", 1);

        Assert.Null(_repo.FindMapByChannel(1, "io"));
        Assert.Null(_repo.FindMapByChannel(99, "camera"));
    }

    [Fact]
    public void SetMapScale_PersistsAndLists()
    {
        var a = _repo.AddMap("一樓", "1.png", 800, 600);
        var b = _repo.AddMap("二樓", "2.png", 800, 600);

        _repo.SetMapScale(a, 0.05);

        Assert.Equal(0.05, _repo.GetMap(a)!.ScaleMPerPx);
        Assert.Equal(0, _repo.GetMap(b)!.ScaleMPerPx);
        Assert.Equal(0.05, _repo.ListMaps().Single(m => m.Id == a).ScaleMPerPx);
    }

    [Fact]
    public void SetMapScale_NegativeThrows()
    {
        var id = _repo.AddMap("一樓", "1.png", 800, 600);

        Assert.Throws<ArgumentOutOfRangeException>(() => _repo.SetMapScale(id, -0.1));
        Assert.Equal(0, _repo.GetMap(id)!.ScaleMPerPx);
    }

    [Fact]
    public void UpdateDeviceGeometry_PersistsNormalizedAngle()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "camera", 3, angle: 0, fovDeg: 90, fovDepth: 3);

        _repo.UpdateDeviceGeometry(devId, angle: 405, fovDeg: 120, fovDepth: 8);

        var dev = _repo.GetDevice(devId)!;
        Assert.Equal(45, dev.Angle);
        Assert.Equal(120, dev.FovDeg);
        Assert.Equal(8, dev.FovDepth);
    }

    [Fact]
    public void UpdateDeviceGeometry_OutOfRangeThrows()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "camera", 3);

        Assert.Throws<ArgumentOutOfRangeException>(() => _repo.UpdateDeviceGeometry(devId, 0, 0, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => _repo.UpdateDeviceGeometry(devId, 0, 361, 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => _repo.UpdateDeviceGeometry(devId, 0, 90, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _repo.UpdateDeviceGeometry(devId, 0, 90, 1001));
        Assert.Equal(90, _repo.GetDevice(devId)!.FovDeg);
    }

    [Fact]
    public void AddDevice_DoorPinPersists()
    {
        var mapId = _repo.AddMap("一樓", "1.png", 800, 600);
        var devId = _repo.AddDevice(mapId, "door", 12, x: 0.3, y: 0.7);

        var dev = _repo.GetDevice(devId);
        Assert.NotNull(dev);
        Assert.Equal("door", dev!.DeviceType);
        Assert.Equal(12, dev.ChannelId);
        Assert.Equal(0.3, dev.X);
        Assert.Equal(0.7, dev.Y);
    }

    [Fact]
    public void LegacyMapDevicesCheckConstraintUpgradesAndKeepsPins()
    {
        var legacyPath = Path.Combine(Path.GetTempPath(), $"helivms-map-legacy-{Guid.NewGuid():N}.db");
        try
        {
            using (var legacy = new SqliteStore(legacyPath))
            {
                legacy.Initialize();
                // 模擬 §406 之前的舊庫：map_devices 的 CHECK 只允許 camera／io。
                legacy.Execute(
                    """
                    DROP TABLE map_devices;
                    CREATE TABLE map_devices (
                        id          INTEGER PRIMARY KEY AUTOINCREMENT,
                        map_id      INTEGER NOT NULL REFERENCES maps(id) ON DELETE CASCADE,
                        device_type TEXT    NOT NULL CHECK (device_type IN ('camera', 'io')),
                        channel_id  INTEGER NOT NULL,
                        x           REAL    NOT NULL DEFAULT 0.5,
                        y           REAL    NOT NULL DEFAULT 0.5,
                        angle       REAL    NOT NULL DEFAULT 0,
                        fov_deg     REAL    NOT NULL DEFAULT 90,
                        fov_depth   REAL    NOT NULL DEFAULT 3,
                        enabled     INTEGER NOT NULL DEFAULT 1,
                        UNIQUE (map_id, device_type, channel_id)
                    );
                    CREATE INDEX idx_map_dev_map ON map_devices(map_id);
                    """);
                var repo = new MapRepository(legacy);
                var mapId = repo.AddMap("舊地圖", "old.png", 800, 600);
                repo.AddDevice(mapId, "camera", 7, x: 0.25, y: 0.75);
                Assert.Throws<SqliteException>(() => repo.AddDevice(mapId, "door", 1));
            }

            using (var upgraded = new SqliteStore(legacyPath))
            {
                upgraded.Initialize();
                var repo = new MapRepository(upgraded);
                var mapId = repo.ListMaps().Single().Id;
                var existing = repo.ListDevices(mapId).Single();
                Assert.Equal("camera", existing.DeviceType);
                Assert.Equal(7, existing.ChannelId);
                Assert.Equal(0.25, existing.X);
                Assert.Equal(0.75, existing.Y);

                var doorPin = repo.AddDevice(mapId, "door", 1, x: 0.4, y: 0.6);
                var door = repo.GetDevice(doorPin);
                Assert.NotNull(door);
                Assert.Equal("door", door!.DeviceType);
                Assert.Equal(1, door.ChannelId);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(legacyPath); } catch (IOException) { }
        }
    }

    public void Dispose()
    {
        _store.Dispose();
        try { File.Delete(_dbPath); } catch (IOException) { }
    }
}