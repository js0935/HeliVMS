using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 刷卡機對時（§161）：以主機 UTC 為基準的時鐘偏移換算（純函式）與門倉儲的對時記錄。
/// </summary>
public sealed class AccessClockAlignmentTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessClockAlignmentTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-clock-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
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
    public void 偏移範圍為正負一天()
    {
        Assert.True(AccessClockAlignment.IsValidOffset(0));
        Assert.True(AccessClockAlignment.IsValidOffset(86400));
        Assert.True(AccessClockAlignment.IsValidOffset(-86400));
        Assert.False(AccessClockAlignment.IsValidOffset(86401));
        Assert.False(AccessClockAlignment.IsValidOffset(-86401));
    }

    [Fact]
    public void 刷卡機時間為主機時間加偏移且可正規化回來()
    {
        Assert.Equal(T0.AddSeconds(30), AccessClockAlignment.DeviceUtc(T0, 30));
        Assert.Equal(T0.AddSeconds(-15), AccessClockAlignment.DeviceUtc(T0, -15));
        Assert.Equal(T0, AccessClockAlignment.NormalizeDeviceUtc(AccessClockAlignment.DeviceUtc(T0, 30), 30));
        Assert.Equal(T0, AccessClockAlignment.NormalizeDeviceUtc(AccessClockAlignment.DeviceUtc(T0, -15), -15));
    }

    [Fact]
    public void 新門預設偏移零且未對時()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");

        var door = _doors.Get(doorId)!;
        Assert.Equal(0, door.ClockOffsetSeconds);
        Assert.Null(door.LastTimeSyncUtc);
        Assert.Equal(0, Assert.Single(_doors.List()).ClockOffsetSeconds);
        Assert.Equal(0, Assert.Single(_doors.ListByDevice(deviceId)).ClockOffsetSeconds);
    }

    [Fact]
    public void 更新門設定可設定偏移而省略時保留原值()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");

        _doors.Update(doorId, 1, "前門", clockOffsetSeconds: 30);
        Assert.Equal(30, _doors.Get(doorId)!.ClockOffsetSeconds);

        _doors.Update(doorId, 1, "前門改名");
        Assert.Equal(30, _doors.Get(doorId)!.ClockOffsetSeconds);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => _doors.Update(doorId, 1, "前門", clockOffsetSeconds: 86_401));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.SetClockOffset(doorId, -86_401));
    }

    [Fact]
    public void 對時會記錄時刻並可選擇更新偏移()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");
        _doors.SetClockOffset(doorId, 12);

        _doors.RecordTimeSync(doorId, T0);
        var first = _doors.Get(doorId)!;
        Assert.Equal(T0, first.LastTimeSyncUtc);
        Assert.Equal(12, first.ClockOffsetSeconds);

        _doors.RecordTimeSync(doorId, T0.AddMinutes(5), -15);
        var second = _doors.Get(doorId)!;
        Assert.Equal(T0.AddMinutes(5), second.LastTimeSyncUtc);
        Assert.Equal(-15, second.ClockOffsetSeconds);

        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.RecordTimeSync(doorId, T0, 99_999));
    }

    [Fact]
    public void 全體對時會更新所有門的對時時刻且保留各自偏移()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorA = _doors.Add(deviceId, 1, "前門");
        var doorB = _doors.Add(deviceId, 2, "後門");
        _doors.SetClockOffset(doorA, 30);
        _doors.SetClockOffset(doorB, -5);

        var updated = _doors.RecordTimeSyncAll(T0);

        Assert.Equal(2, updated);
        Assert.Equal(T0, _doors.Get(doorA)!.LastTimeSyncUtc);
        Assert.Equal(T0, _doors.Get(doorB)!.LastTimeSyncUtc);
        Assert.Equal(30, _doors.Get(doorA)!.ClockOffsetSeconds);
        Assert.Equal(-5, _doors.Get(doorB)!.ClockOffsetSeconds);
    }
}
