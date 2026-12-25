using Microsoft.Data.Sqlite;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門禁時段／時段群組／假日（§95，SqliteStore v60）：時區最多 8 段、群組攤平時段、
/// 假日唯一、舊庫升級後表都會補上。
/// </summary>
public class AccessTimeRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessTimeRepository _time;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessTimeRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-time-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _time = new AccessTimeRepository(_store);
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        File.Delete(_dbPath);
    }

    [Fact]
    public void 時區的時段可以整批寫入並讀回()
    {
        var zoneId = _time.AddTimezone("上班時段");
        _time.SetSegments(zoneId, [new AccessTimeWindow(0b0011111, 8 * 60, 18 * 60), new AccessTimeWindow(0b1100000, 9 * 60, 12 * 60)]);

        var segments = _time.ListSegments(zoneId);

        Assert.Equal(2, segments.Count);
        Assert.Equal(new AccessTimeWindow(0b0011111, 480, 1080), segments[0]);
        Assert.Equal(new AccessTimeWindow(0b1100000, 540, 720), segments[1]);
    }

    [Fact]
    public void 一個時區最多八個時段()
    {
        var zoneId = _time.AddTimezone("太多段");
        var nine = Enumerable.Range(0, 9).Select(i => new AccessTimeWindow(1, i * 60, (i * 60) + 30)).ToList();

        Assert.Throws<ArgumentException>(() => _time.SetSegments(zoneId, nine));
    }

    [Fact]
    public void 時段的星期或分鐘超出範圍會被拒絕()
    {
        var zoneId = _time.AddTimezone("壞資料");

        Assert.Throws<ArgumentOutOfRangeException>(() => _time.SetSegments(zoneId, [new AccessTimeWindow(128, 0, 60)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => _time.SetSegments(zoneId, [new AccessTimeWindow(1, 0, 1441)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => _time.SetSegments(zoneId, [new AccessTimeWindow(1, 1440, 60)]));
    }

    [Fact]
    public void 群組會把所屬時區的時段攤平()
    {
        var morning = _time.AddTimezone("早班");
        _time.SetSegments(morning, [new AccessTimeWindow(0b0011111, 8 * 60, 12 * 60)]);
        var night = _time.AddTimezone("夜班");
        _time.SetSegments(night, [new AccessTimeWindow(0b0011111, 22 * 60, 6 * 60)]);
        var groupId = _time.AddGroup("全天");
        _time.AddZoneToGroup(groupId, morning);
        _time.AddZoneToGroup(groupId, night);

        var windows = _time.ListWindowsForGroup(groupId);

        Assert.Equal(2, windows.Count);
        Assert.Contains(new AccessTimeWindow(0b0011111, 480, 720), windows);
        Assert.Contains(new AccessTimeWindow(0b0011111, 1320, 360), windows);
    }

    [Fact]
    public void 同一個時區重複加入群組只算一次()
    {
        var zoneId = _time.AddTimezone("早班");
        _time.SetSegments(zoneId, [new AccessTimeWindow(1, 480, 720)]);
        var groupId = _time.AddGroup("全天");
        _time.AddZoneToGroup(groupId, zoneId);
        _time.AddZoneToGroup(groupId, zoneId);

        Assert.Single(_time.ListWindowsForGroup(groupId));
    }

    [Fact]
    public void 假日可以新增查詢與轉成集合()
    {
        _time.AddHoliday(new DateOnly(2026, 12, 25));
        _time.AddHoliday(new DateOnly(2027, 1, 1));

        var list = _time.ListHolidays();
        var set = _time.HolidaySet();

        Assert.Equal(2, list.Count);
        Assert.Contains(new DateOnly(2026, 12, 25), set);
        Assert.Contains(new DateOnly(2027, 1, 1), set);
    }

    [Fact]
    public void 同一天不能重複設成假日()
    {
        _time.AddHoliday(new DateOnly(2026, 12, 25));

        Assert.Throws<SqliteException>(() => _time.AddHoliday(new DateOnly(2026, 12, 25)));
    }

    [Fact]
    public void 門可以綁定時段群組()
    {
        var groupId = _time.AddGroup("全天");
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", "In", true, compareTimezone: true, timeGroupId: groupId);

        var door = _doors.Get(doorId);

        Assert.True(door!.CompareTimezone);
        Assert.Equal(groupId, door.TimeGroupId);
    }

    [Fact]
    public void 門可以設定不管制時段群組()
    {
        var groupId = _time.AddGroup("午休不管制");
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", "In", true, freeAccessGroupId: groupId);

        var door = _doors.Get(doorId);

        Assert.Equal(groupId, door!.FreeAccessGroupId);
        Assert.Null(door.TimeGroupId);
    }

    [Fact]
    public void 舊資料庫升級後補回時段表與門的時段群組欄()
    {
        _store.Execute("DROP TABLE access_timezone_segments;");
        _store.Execute("DROP TABLE access_time_group_zones;");
        _store.Execute("DROP TABLE access_timezones;");
        _store.Execute("DROP TABLE access_time_groups;");
        _store.Execute("DROP TABLE access_holidays;");
        _store.Execute("ALTER TABLE access_doors DROP COLUMN time_group_id;");
        _store.Execute("ALTER TABLE access_doors DROP COLUMN free_access_group_id;");

        _store.Initialize();

        var zoneId = _time.AddTimezone("早班");
        _time.SetSegments(zoneId, [new AccessTimeWindow(1, 480, 720)]);
        var groupId = _time.AddGroup("全天");
        _time.AddZoneToGroup(groupId, zoneId);
        Assert.Single(_time.ListWindowsForGroup(groupId));
        Assert.True(_time.AddHoliday(new DateOnly(2026, 12, 25)) > 0);

        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 2, "後門", "In", true, compareTimezone: true, timeGroupId: groupId);
        Assert.Equal(groupId, _doors.Get(doorId)!.TimeGroupId);
    }
}
