using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門→攝影機頻道綁定（§157，schema v68）：<c>access_doors.camera_channel_id</c> 的寫入、讀回、清除與驗證。
/// </summary>
public sealed class AccessDoorCameraBindingTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;

    public AccessDoorCameraBindingTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-access-camera-{Guid.NewGuid():N}.db");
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
    public void 門可以綁定攝影機頻道並由各查詢讀回()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", cameraChannelId: 5);

        Assert.Equal(5, _doors.Get(doorId)!.CameraChannelId);
        Assert.Equal(5, Assert.Single(_doors.List()).CameraChannelId);
        Assert.Equal(5, Assert.Single(_doors.ListByDevice(deviceId)).CameraChannelId);
    }

    [Fact]
    public void 未指定攝影機時預設不綁定()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門");

        Assert.Null(_doors.Get(doorId)!.CameraChannelId);
    }

    [Fact]
    public void 更新門設定可以改綁與清除攝影機頻道()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");
        var doorId = _doors.Add(deviceId, 1, "前門", cameraChannelId: 5);

        _doors.Update(doorId, 1, "前門", cameraChannelId: 7);
        Assert.Equal(7, _doors.Get(doorId)!.CameraChannelId);

        _doors.Update(doorId, 1, "前門", cameraChannelId: null);
        Assert.Null(_doors.Get(doorId)!.CameraChannelId);
    }

    [Fact]
    public void 攝影機頻道非正整數會被拒絕()
    {
        var deviceId = _devices.Add("一樓門禁", "192.168.1.50");

        Assert.Throws<ArgumentOutOfRangeException>(
            () => _doors.Add(deviceId, 1, "前門", cameraChannelId: 0));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => _doors.Add(deviceId, 2, "後門", cameraChannelId: -3));
    }
}
