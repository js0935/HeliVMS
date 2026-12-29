using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §332 門禁重設計 P3：時間區四類型、假日類型、控制器模式（進出／讀卡／密碼／樓層／比對）與備份表清單。
/// </summary>
public sealed class AccessTimeCalendarTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessTimeRepository _time;
    private readonly AccessDeviceModesRepository _modes;

    public AccessTimeCalendarTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-timecal-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _time = new AccessTimeRepository(_store);
        _modes = new AccessDeviceModesRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch (IOException) { }
            }
        }
    }

    [Fact]
    public void 時間區可設四種類型且預設為門禁()
    {
        var id = _time.AddTimezone("早班");
        Assert.Equal(AccessTimeZoneTypes.Access, _time.GetZoneType(id));

        _time.SetSegments(id, [new AccessTimeWindow(0b0011111, 480, 1020)]);
        Assert.True(_time.SetZoneType(id, AccessTimeZoneTypes.AutoSwitch));
        var info = _time.ListTimezoneInfos().Single(z => z.Id == id);
        Assert.Equal(AccessTimeZoneTypes.AutoSwitch, info.ZoneType);
        Assert.Single(info.Windows);
        Assert.Equal(480, info.Windows[0].StartMinute);

        Assert.True(_time.SetZoneType(id, AccessTimeZoneTypes.Chime));
        Assert.Equal(AccessTimeZoneTypes.Chime, _time.GetZoneType(id));
        Assert.True(_time.SetZoneType(id, AccessTimeZoneTypes.Free));
        Assert.Equal(AccessTimeZoneTypes.Free, _time.GetZoneType(id));

        Assert.Throws<ArgumentException>(() => _time.SetZoneType(id, "bogus"));
        Assert.False(_time.SetZoneType(9999, AccessTimeZoneTypes.Access));
    }

    [Fact]
    public void 假日可設一般或彈性且清單含類型()
    {
        var day = new DateOnly(2026, 12, 31);
        var id = _time.AddHoliday(day);
        var info = _time.ListHolidayInfos().Single(h => h.Id == id);
        Assert.Equal(AccessHolidayKinds.Holiday, info.Kind);
        Assert.Equal(day, info.Day);

        var flex = _time.AddHoliday(new DateOnly(2027, 1, 2), AccessHolidayKinds.Flexible);
        _time.SetHolidayKind(id, AccessHolidayKinds.Flexible);
        var all = _time.ListHolidayInfos();
        Assert.Equal(2, all.Count);
        Assert.All(all, h => Assert.Equal(AccessHolidayKinds.Flexible, h.Kind));
        Assert.Contains(all, h => h.Id == flex);

        Assert.Throws<ArgumentException>(() => _time.SetHolidayKind(id, "unknown"));
        Assert.Throws<ArgumentException>(() => _time.AddHoliday(new DateOnly(2027, 2, 1), "unknown"));
    }

    [Fact]
    public void 控制器模式未設定回預設且可儲存驗證()
    {
        var deviceId = new AccessDeviceRepository(_store).Add("模式控制器", "192.168.1.80");

        var defaults = _modes.Get(deviceId);
        Assert.Equal(AccessDeviceModesRules.DirectionCardInReaderExit, defaults.DirectionMode);
        Assert.Equal(AccessDeviceModesRules.CardOnly, defaults.CardMode);
        Assert.Equal(AccessDeviceModesRules.CompareDevice, defaults.CompareMode);
        Assert.False(defaults.PasswordControl);
        Assert.False(defaults.FloorControl);
        Assert.Null(defaults.UpdatedAtUtc);

        var saved = _modes.Set(
            deviceId,
            AccessDeviceModesRules.DirectionReaderInCardExit,
            AccessDeviceModesRules.CardAndPassword,
            passwordControl: true,
            floorControl: true,
            compareMode: AccessDeviceModesRules.CompareComputer);
        Assert.Equal(AccessDeviceModesRules.DirectionReaderInCardExit, saved.DirectionMode);
        Assert.Equal(AccessDeviceModesRules.CardAndPassword, saved.CardMode);
        Assert.Equal(AccessDeviceModesRules.CompareComputer, saved.CompareMode);
        Assert.True(saved.PasswordControl);
        Assert.True(saved.FloorControl);
        Assert.NotNull(saved.UpdatedAtUtc);

        var loaded = _modes.Get(deviceId);
        Assert.Equal(saved.DirectionMode, loaded.DirectionMode);
        Assert.True(loaded.FloorControl);

        Assert.Throws<ArgumentException>(() => _modes.Set(9999, "both_in", "card_only", false, false, "device"));
        Assert.Throws<ArgumentException>(() => _modes.Set(deviceId, "sideways", "card_only", false, false, "device"));
        Assert.Throws<ArgumentException>(() => _modes.Set(deviceId, "both_in", "pin_only", false, false, "device"));
        Assert.Throws<ArgumentException>(() => _modes.Set(deviceId, "both_in", "card_only", false, false, "cloud"));
    }

    [Fact]
    public void 備份表清單含權限群組與控制器模式()
    {
        var tables = AccessConfigBackupRepository.Tables;
        Assert.Contains("access_permission_groups", tables);
        Assert.Contains("access_permission_group_members", tables);
        Assert.Contains("access_permission_group_matrix", tables);
        Assert.Contains("access_device_modes", tables);
    }
}
