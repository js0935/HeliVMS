using HeliVMS.Storage;
using Xunit;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// 電梯／樓層倉儲（<see cref="AccessElevatorRepository"/>，§248）。
///
/// <para>
/// 對應 Pongee <c>Elevator</c>（樓層群組：編號／名稱／Access／UploadCode）、
/// <c>RelayDefine</c>（樓層名稱 1–96）與 <c>Door.EID</c>（門↔樓層群組綁定）。
/// 只存與顯示、不下發，守的是 CRUD、編號唯一、繼電器範圍、綁定與解除、換編號／刪群組時門的連動。
/// </para>
/// </summary>
public sealed class AccessElevatorRepositoryTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessElevatorRepository _elevators;

    public AccessElevatorRepositoryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-elevator-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _elevators = new AccessElevatorRepository(_store);
    }

    public void Dispose()
    {
        _store.Dispose();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { }
        }
    }

    private long AddDoor(string name = "電梯門")
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        return _doors.Add(deviceId, 1, name);
    }

    [Fact]
    public void 一開始沒有樓層群組且九十六個繼電器都是空的()
    {
        Assert.Empty(_elevators.ListElevators());
        Assert.Null(_elevators.GetElevator(1));

        var relays = _elevators.ListRelays();
        Assert.Equal(96, relays.Count);
        Assert.Equal(1, relays[0].RelayId);
        Assert.Equal(96, relays[95].RelayId);
        Assert.All(relays, r => Assert.Equal(string.Empty, r.Name));
    }

    [Fact]
    public void 新增樓層群組後讀得回全部欄位()
    {
        var id = _elevators.AddElevator("E01", "客梯 A", "A1", "UC01");

        var saved = _elevators.GetElevator(id)!;
        Assert.Equal("E01", saved.ElevatorNo);
        Assert.Equal("客梯 A", saved.Name);
        Assert.Equal("A1", saved.Access);
        Assert.Equal("UC01", saved.UploadCode);
        Assert.NotNull(saved.UpdatedAtUtc);
    }

    [Fact]
    public void 清單依編號再依序號排序()
    {
        var b = _elevators.AddElevator("E02", "二號");
        var a = _elevators.AddElevator("E01", "一號");

        Assert.Equal([a, b], _elevators.ListElevators().Select(e => e.Id).ToArray());
    }

    [Fact]
    public void 樓層群組編號重複會被擋下()
    {
        _elevators.AddElevator("E01", "客梯 A");

        var ex = Assert.Throws<ArgumentException>(() => _elevators.AddElevator("E01", "另一台"));
        Assert.Contains("E01", ex.Message);
        Assert.Single(_elevators.ListElevators());
    }

    [Fact]
    public void 編號與名稱不能是空白且長度有上限()
    {
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator("", "客梯"));
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator("E01", ""));
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator(new string('9', 65), "客梯"));
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator("E01", new string('名', 101)));
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator("E01", "客梯", new string('a', 51)));
        Assert.Throws<ArgumentException>(() => _elevators.AddElevator("E01", "客梯", "a", new string('u', 51)));
        Assert.Empty(_elevators.ListElevators());
    }

    [Fact]
    public void 更新樓層群組與不存在回false()
    {
        var id = _elevators.AddElevator("E01", "客梯 A");

        Assert.True(_elevators.UpdateElevator(id, "E03", "客梯 B", "B1", "UC02"));
        var updated = _elevators.GetElevator(id)!;
        Assert.Equal("E03", updated.ElevatorNo);
        Assert.Equal("客梯 B", updated.Name);
        Assert.Equal("B1", updated.Access);
        Assert.Equal("UC02", updated.UploadCode);

        Assert.False(_elevators.UpdateElevator(999, "E09", "不存在"));
    }

    [Fact]
    public void 更新成別人的編號會被擋下但自己的編號可以()
    {
        var first = _elevators.AddElevator("E01", "一號");
        var second = _elevators.AddElevator("E02", "二號");

        Assert.Throws<ArgumentException>(() => _elevators.UpdateElevator(second, "E01", "二號"));
        Assert.Equal("E02", _elevators.GetElevator(second)!.ElevatorNo);

        Assert.True(_elevators.UpdateElevator(first, "E01", "一號改名"));
        Assert.Equal("一號改名", _elevators.GetElevator(first)!.Name);
    }

    [Fact]
    public void 刪除樓層群組與不存在回false()
    {
        var id = _elevators.AddElevator("E01", "客梯 A");

        Assert.True(_elevators.DeleteElevator(id));
        Assert.Empty(_elevators.ListElevators());
        Assert.Null(_elevators.GetElevator(id));
        Assert.False(_elevators.DeleteElevator(id));
    }

    [Fact]
    public void 樓層名稱可以設定並讀回且空白會清空()
    {
        _elevators.SetRelayName(1, "一樓大廳");
        _elevators.SetRelayName(96, "頂樓");

        var relays = _elevators.ListRelays();
        Assert.Equal("一樓大廳", relays[0].Name);
        Assert.Equal("頂樓", relays[95].Name);
        Assert.Equal(string.Empty, relays[1].Name);

        _elevators.SetRelayName(1, "");
        Assert.Equal(string.Empty, _elevators.ListRelays()[0].Name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(97)]
    [InlineData(-1)]
    public void 繼電器編號必須在一到九十六之間(int relayId)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _elevators.SetRelayName(relayId, "樓層"));
    }

    [Fact]
    public void 樓層名稱長度有上限()
    {
        Assert.Throws<ArgumentException>(() => _elevators.SetRelayName(1, new string('樓', 101)));
    }

    [Fact]
    public void 門可以綁定樓層群組並解除()
    {
        var doorId = AddDoor();
        _elevators.AddElevator("E01", "客梯 A");

        Assert.True(_elevators.SetDoorElevator(doorId, "E01"));
        var row = Assert.Single(_elevators.ListDoorElevators());
        Assert.Equal(doorId, row.DoorId);
        Assert.Equal("E01", row.ElevatorNo);

        Assert.True(_elevators.SetDoorElevator(doorId, null));
        Assert.Null(Assert.Single(_elevators.ListDoorElevators()).ElevatorNo);

        // 空白字串也是解除。
        _elevators.SetDoorElevator(doorId, "E01");
        _elevators.SetDoorElevator(doorId, "  ");
        Assert.Null(Assert.Single(_elevators.ListDoorElevators()).ElevatorNo);
    }

    [Fact]
    public void 綁定不存在或空白群組會被擋下()
    {
        var doorId = AddDoor();

        var ex = Assert.Throws<ArgumentException>(() => _elevators.SetDoorElevator(doorId, "E99"));
        Assert.Contains("E99", ex.Message);
        Assert.Throws<ArgumentException>(() => _elevators.SetDoorElevator(999999, "E01"));
        Assert.Null(Assert.Single(_elevators.ListDoorElevators()).ElevatorNo);
    }

    [Fact]
    public void 樓層群組換編號時綁定的門跟著改()
    {
        var doorId = AddDoor();
        var id = _elevators.AddElevator("E01", "客梯 A");
        _elevators.SetDoorElevator(doorId, "E01");

        _elevators.UpdateElevator(id, "E02", "客梯 A");

        Assert.Equal("E02", Assert.Single(_elevators.ListDoorElevators()).ElevatorNo);
    }

    [Fact]
    public void 刪除樓層群組時綁定的門自動解除()
    {
        var doorId = AddDoor();
        var id = _elevators.AddElevator("E01", "客梯 A");
        _elevators.SetDoorElevator(doorId, "E01");

        _elevators.DeleteElevator(id);

        Assert.Null(Assert.Single(_elevators.ListDoorElevators()).ElevatorNo);
    }

    [Fact]
    public void 清單依控制器與門號排序()
    {
        var deviceId = _devices.Add("一樓控制器", "192.168.1.50");
        var second = _doors.Add(deviceId, 2, "二號門");
        var first = _doors.Add(deviceId, 1, "一號門");

        var rows = _elevators.ListDoorElevators();

        Assert.Equal([first, second], rows.Select(r => r.DoorId).ToArray());
        Assert.Equal(1, rows[0].DoorAddress);
        Assert.Equal(2, rows[1].DoorAddress);
    }
}
