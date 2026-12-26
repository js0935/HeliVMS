using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 自動開門排程（§166）：時段判定純函式（起點去重鍵、跨午夜、假日、重疊取最近起點、時區換算）
/// 與門倉儲的自動開門群組設定（省略保留、0 清除）及觸發記錄。
/// </summary>
public sealed class AccessAutoOpenPolicyTests : IDisposable
{
    private static readonly TimeSpan Zero = TimeSpan.Zero;
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessAutoOpenPolicyTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-autoopen-{Guid.NewGuid():N}.db");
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

    private static DateTime Utc(int year, int month, int day, int hour, int minute) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    // 2026-12-28 是週一（ISO 星期 0）。
    private static readonly DateTime Monday = new(2026, 12, 28, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void 沒有時段或不在時段內不回傳起點()
    {
        AccessTimeWindow[] windows = [new(DaysMask: 1, StartMinute: 8 * 60, EndMinute: 9 * 60)];

        Assert.Null(AccessAutoOpenPolicy.DueSlot(null, Monday.AddHours(8.5), Zero));
        Assert.Null(AccessAutoOpenPolicy.DueSlot([], Monday.AddHours(8.5), Zero));
        Assert.Null(AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(7).AddMinutes(59), Zero));
        Assert.Null(AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(9), Zero));
        Assert.False(AccessAutoOpenPolicy.IsActive(windows, Monday.AddHours(9), Zero));
        Assert.True(AccessAutoOpenPolicy.IsActive(windows, Monday.AddHours(8).AddMinutes(30), Zero));
    }

    [Fact]
    public void 時段內回傳同一個起點並換算回UTC()
    {
        AccessTimeWindow[] windows = [new(DaysMask: 1, StartMinute: 8 * 60, EndMinute: 9 * 60)];
        var start = Monday.AddHours(8);

        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(8), Zero));
        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(8).AddMinutes(30), Zero));
        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(8).AddMinutes(59), Zero));

        // 本地 +8：本地週一 16:30 對應 UTC 08:30，時段 16:00–17:00 本地 → 起點 UTC 08:00。
        AccessTimeWindow[] localWindows = [new(DaysMask: 1, StartMinute: 16 * 60, EndMinute: 17 * 60)];
        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(localWindows, Monday.AddHours(8).AddMinutes(30), TimeSpan.FromHours(8)));
        Assert.Null(AccessAutoOpenPolicy.DueSlot(localWindows, Monday.AddHours(8).AddMinutes(30), Zero));
    }

    [Fact]
    public void 跨午夜時段延續到隔天仍是同一個起點()
    {
        // 週一 22:00–06:00（Start 1320 > End 360）。
        AccessTimeWindow[] windows = [new(DaysMask: 1, StartMinute: 22 * 60, EndMinute: 6 * 60)];
        var start = Monday.AddHours(22);

        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(23), Zero));
        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddDays(1).AddHours(2), Zero));
        Assert.Equal(start, AccessAutoOpenPolicy.DueSlot(windows, Monday.AddDays(1).AddHours(5).AddMinutes(59), Zero));
        Assert.Null(AccessAutoOpenPolicy.DueSlot(windows, Monday.AddDays(1).AddHours(6), Zero));
        // 週二凌晨不屬於週二的時段（遮罩沒有週二）。
        Assert.Null(AccessAutoOpenPolicy.DueSlot(windows, Monday.AddDays(2).AddHours(2), Zero));
    }

    [Fact]
    public void 假日不自動開門()
    {
        AccessTimeWindow[] windows = [new(DaysMask: 1, StartMinute: 8 * 60, EndMinute: 9 * 60)];
        var holidays = new HashSet<DateOnly> { DateOnly.FromDateTime(Monday) };

        Assert.Null(AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(8).AddMinutes(30), Zero, holidays));
        Assert.Equal(Monday.AddHours(8), AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(8).AddMinutes(30), Zero, new HashSet<DateOnly>()));
    }

    [Fact]
    public void 重疊時段取最近開始的起點()
    {
        AccessTimeWindow[] windows =
        [
            new(DaysMask: 1, StartMinute: 8 * 60, EndMinute: 12 * 60),
            new(DaysMask: 1, StartMinute: 10 * 60, EndMinute: 11 * 60),
        ];

        Assert.Equal(Monday.AddHours(10), AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(10).AddMinutes(30), Zero));
        Assert.Equal(Monday.AddHours(8), AccessAutoOpenPolicy.DueSlot(windows, Monday.AddHours(9), Zero));
    }

    [Fact]
    public void 門可設定保留與清除自動開門群組並記錄觸發時段()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "大門", autoOpenGroupId: 5);

        var door = _doors.Get(doorId)!;
        Assert.Equal(5, door.AutoOpenGroupId);
        Assert.Null(door.AutoOpenLastSlotUtc);
        Assert.Equal(5, Assert.Single(_doors.List()).AutoOpenGroupId);
        Assert.Equal(5, Assert.Single(_doors.ListByDevice(deviceId)).AutoOpenGroupId);

        // 省略（null）保留原群組。
        _doors.Update(doorId, 1, "大門");
        Assert.Equal(5, _doors.Get(doorId)!.AutoOpenGroupId);

        // 0＝清除（不自動開門）。
        _doors.Update(doorId, 1, "大門", autoOpenGroupId: 0);
        Assert.Null(_doors.Get(doorId)!.AutoOpenGroupId);

        _doors.Update(doorId, 1, "大門", autoOpenGroupId: 7);
        Assert.Equal(7, _doors.Get(doorId)!.AutoOpenGroupId);

        var slot = Monday.AddHours(8);
        _doors.MarkAutoOpenTriggered(doorId, slot);
        Assert.Equal(slot, _doors.Get(doorId)!.AutoOpenLastSlotUtc);
        Assert.Equal(slot, _doors.List().Single(d => d.Id == doorId).AutoOpenLastSlotUtc);
        Assert.Equal(slot, _doors.ListByDevice(deviceId).Single(d => d.Id == doorId).AutoOpenLastSlotUtc);
    }
}
