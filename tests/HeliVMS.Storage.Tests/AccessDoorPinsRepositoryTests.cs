using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 門密碼倉儲（<see cref="AccessDoorPinsRepository"/>，§240）。
///
/// <para>
/// 對應 Pongee <c>DoorKey</c> 的 <c>Pincode1..8</c>：一扇門最多 8 組、每組 0001–9999 的
/// 4 位數字（Pongee 訊息 1716），未設定＝<c>null</c>。只存與顯示、不下發，所以這裡守的是
/// 「沒存過回未設定不寫入、門不存在回 null、整列存讀一致、再存是 upsert、不合法值擋下、
/// 全部清除、刪門時一起刪」。
/// </para>
/// </summary>
public sealed class AccessDoorPinsRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessDoorPinsRepository _pins;

    public AccessDoorPinsRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-doorpins-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _pins = new AccessDoorPinsRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private long AddDoor(string name = "機房門")
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        return _doors.Add(deviceId, 1, name);
    }

    [Fact]
    public void 沒存過回全部未設定且不寫入資料列()
    {
        var doorId = AddDoor();

        var pins = _pins.Get(doorId)!;

        Assert.True(pins.IsEmpty);
        Assert.Equal(0, pins.Count);
        Assert.Null(pins.UpdatedUtc);
        Assert.All(pins.Pins, static p => Assert.Null(p));

        // 沒有寫入任何列。
        var rows = _store.Query(
            "SELECT COUNT(*) FROM access_door_pins WHERE door_id = $d;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$d", doorId));
        Assert.Equal(0, rows);
    }

    [Fact]
    public void 門不存在時讀寫清除都回不存在()
    {
        Assert.Null(_pins.Get(999999));
        Assert.False(_pins.Save(999999, new AccessDoorPins { Pin1 = "1234" }));
        Assert.False(_pins.Clear(999999));
    }

    [Fact]
    public void 八組門密碼存得進去讀得回來()
    {
        var doorId = AddDoor();
        var pins = new AccessDoorPins
        {
            Pin1 = "1234",
            Pin2 = "0001",
            Pin3 = "9999",
            Pin4 = "4321",
            Pin5 = "5678",
            Pin6 = "8765",
            Pin7 = "2468",
            Pin8 = "1357",
        };

        Assert.True(_pins.Save(doorId, pins));
        var saved = _pins.Get(doorId)!;

        Assert.Equal(pins.Pins, saved.Pins);
        Assert.Equal(8, saved.Count);
        Assert.False(saved.IsEmpty);
        Assert.NotNull(saved.UpdatedUtc);
    }

    [Fact]
    public void 再存一次是upsert不是多一列()
    {
        var doorId = AddDoor();

        _pins.Save(doorId, new AccessDoorPins { Pin1 = "1111", Pin2 = "2222" });
        _pins.Save(doorId, new AccessDoorPins { Pin1 = "3333" });

        var saved = _pins.Get(doorId)!;
        Assert.Equal("3333", saved.Pin1);
        Assert.Null(saved.Pin2);
        Assert.Equal(1, saved.Count);

        var rows = _store.Query(
            "SELECT COUNT(*) FROM access_door_pins WHERE door_id = $d;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$d", doorId));
        Assert.Equal(1, rows);
    }

    [Fact]
    public void 空白與空字串正規化成未設定()
    {
        var doorId = AddDoor();

        _pins.Save(doorId, AccessDoorPins.FromPins([" 1234 ", "", "   ", null, "0002", "0001", "9999", "0500"]));

        var saved = _pins.Get(doorId)!;
        Assert.Equal("1234", saved.Pin1);
        Assert.Null(saved.Pin2);
        Assert.Null(saved.Pin3);
        Assert.Null(saved.Pin4);
        Assert.Equal("0002", saved.Pin5);
    }

    [Theory]
    [InlineData("0000")]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("12 4")]
    [InlineData("-123")]
    public void 不合法的門密碼會被擋下(string pin)
    {
        var doorId = AddDoor();

        Assert.Throws<ArgumentException>(() => _pins.Save(doorId, new AccessDoorPins { Pin1 = pin }));

        // 擋下時沒有寫入任何列。
        Assert.True(_pins.Get(doorId)!.IsEmpty);
    }

    [Theory]
    [InlineData("0001")]
    [InlineData("9999")]
    [InlineData("0500")]
    public void 合法邊界值都收(string pin)
    {
        var doorId = AddDoor();

        _pins.Save(doorId, new AccessDoorPins { Pin8 = pin });

        Assert.Equal(pin, _pins.Get(doorId)!.Pin8);
    }

    [Fact]
    public void 驗證會指出第幾組不合法()
    {
        var ex = Assert.Throws<ArgumentException>(() => new AccessDoorPins { Pin5 = "0000" }.Validate());

        Assert.Contains("第 5 組", ex.Message);
        Assert.Contains("0001–9999", ex.Message);
    }

    [Fact]
    public void 全部清除後回全部未設定()
    {
        var doorId = AddDoor();
        _pins.Save(doorId, new AccessDoorPins { Pin1 = "1234", Pin8 = "9999" });

        Assert.True(_pins.Clear(doorId));

        var cleared = _pins.Get(doorId)!;
        Assert.True(cleared.IsEmpty);
        Assert.Equal(0, cleared.Count);
    }

    [Fact]
    public void 刪除門會一併刪掉門密碼()
    {
        var doorId = AddDoor();
        _pins.Save(doorId, new AccessDoorPins { Pin1 = "1234" });

        _doors.Delete(doorId);

        var rows = _store.Query(
            "SELECT COUNT(*) FROM access_door_pins WHERE door_id = $d;",
            static r => r.Read() ? r.GetInt64(0) : 0,
            cmd => cmd.Parameters.AddWithValue("$d", doorId));
        Assert.Equal(0, rows);
        Assert.Null(_pins.Get(doorId));
    }

    [Fact]
    public void 組數不對時FromPins拒絕()
    {
        Assert.Throws<ArgumentException>(() => AccessDoorPins.FromPins(["1234"]));
        Assert.Throws<ArgumentException>(() => AccessDoorPins.FromPins(["1234", "1234", "1234", "1234", "1234", "1234", "1234", "1234", "1234"]));
    }
}
