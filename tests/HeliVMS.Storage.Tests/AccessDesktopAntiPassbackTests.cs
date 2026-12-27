using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 桌面門禁頁的一進一出／重複讀卡套用（§189）：SetAntiPassback 寫入兩個欄位、正規化模式、
/// 非法模式或超界秒數丟例外且不改資料。
/// </summary>
public sealed class AccessDesktopAntiPassbackTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessDesktopAntiPassbackTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-desktop-ap-{Guid.NewGuid():N}.db");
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
    public void 設定一進一出與重複讀卡間隔並驗證範圍()
    {
        var deviceId = _devices.Add("門禁控制器", "127.0.0.1");
        var doorId = _doors.Add(deviceId, 1, "前門");

        _doors.SetAntiPassback(doorId, " SINGLE ", 30);
        var saved = _doors.Get(doorId)!;
        Assert.Equal("single", saved.AntiPassbackMode);
        Assert.Equal(30, saved.RepeatCardSeconds);

        _doors.SetAntiPassback(doorId, "multi", 0);
        saved = _doors.Get(doorId)!;
        Assert.Equal("multi", saved.AntiPassbackMode);
        Assert.Equal(0, saved.RepeatCardSeconds);

        Assert.Throws<ArgumentException>(() => _doors.SetAntiPassback(doorId, "double", 10));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.SetAntiPassback(doorId, "off", 601));
        Assert.Throws<ArgumentOutOfRangeException>(() => _doors.SetAntiPassback(doorId, "off", -1));

        // 失敗的呼叫不改資料。
        saved = _doors.Get(doorId)!;
        Assert.Equal("multi", saved.AntiPassbackMode);
        Assert.Equal(0, saved.RepeatCardSeconds);
    }
}
