using HeliVMS.Storage;

namespace HeliVMS.Storage.Tests;

/// <summary>
/// §338 門禁重設計 P4 延伸：樓層參數規劃（樓層群組／樓層名稱／電梯樓層對應／卡片樓層）與 pending-hardware 下發。
/// </summary>
public sealed class AccessFloorPlanTests : IDisposable
{
    private readonly string _dbPath;
    private readonly SqliteStore _store;
    private readonly AccessDeviceRepository _devices;
    private readonly AccessDoorRepository _doors;
    private readonly AccessElevatorRepository _elevators;
    private readonly AccessCardFloorRepository _cardFloors;
    private readonly AccessFloorPlanService _service;

    public AccessFloorPlanTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"helivms-floorplan-{Guid.NewGuid():N}.db");
        _store = new SqliteStore(_dbPath);
        _store.Initialize();
        _devices = new AccessDeviceRepository(_store);
        _doors = new AccessDoorRepository(_store);
        _elevators = new AccessElevatorRepository(_store);
        _cardFloors = new AccessCardFloorRepository(_store);
        _service = new AccessFloorPlanService(_store);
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
    public void 樓層規劃彙整樓層與門對應並存草稿建立待硬體下發()
    {
        var deviceId = _devices.Add("樓層控制器", "192.168.5.10");
        var doorId = _doors.Add(deviceId, 1, "一樓門");
        _elevators.AddElevator("E1", "樓層群組一", "A", "U1");
        _elevators.SetRelayName(1, "1F");
        _elevators.SetDoorElevator(doorId, "E1");
        _cardFloors.Set("0001", 1, true);

        var plan = _service.GetPlan(deviceId);
        Assert.Equal(deviceId, plan.DeviceId);
        var elevator = Assert.Single(plan.Elevators);
        Assert.Equal("E1", elevator.ElevatorNo);
        Assert.Contains(plan.Relays, r => r.RelayId == 1 && r.Name == "1F");
        var door = Assert.Single(plan.DoorElevators);
        Assert.Equal(doorId, door.DoorId);
        Assert.Equal("E1", door.ElevatorNo);
        Assert.Equal(1, plan.CardFloorBindings);
        Assert.Null(plan.Draft);

        var applied = _service.Apply(deviceId, "op");
        Assert.Equal("pending-hardware", applied.Status);
        Assert.Equal(1, applied.FloorCount);
        Assert.Equal(1, applied.DoorCount);
        Assert.Equal(AccessParameterCategories.Floors, applied.Draft.Category);
        Assert.Equal(1, applied.Draft.Version);
        Assert.Contains("\"elevators\"", applied.Draft.Payload);
        Assert.Contains("\"E1\"", applied.Draft.Payload);
        Assert.Contains("\"1F\"", applied.Draft.Payload);
        Assert.Equal(AccessCommandTypes.SetFloorParams, applied.Job.Job.Command);
        Assert.Equal("pending-hardware", applied.Job.Job.Status);
        Assert.Equal(1, applied.Job.Job.Total);
        var item = Assert.Single(applied.Job.Items);
        Assert.Equal("01", item.Target);
        Assert.Equal(AccessCommandTypes.SetFloorParams, item.Command);
        Assert.Equal("pending-hardware", item.Status);

        var second = _service.Apply(deviceId, "op2");
        Assert.Equal(2, second.Draft.Version);
        Assert.NotEqual(applied.Job.Job.Id, second.Job.Job.Id);
        Assert.NotNull(_service.GetPlan(deviceId).Draft);

        Assert.Throws<ArgumentException>(() => _service.GetPlan(999999));
        Assert.Throws<ArgumentException>(() => _service.Apply(999999, "op"));
    }

    [Fact]
    public void 樓層規劃沒有門時建立單筆控制器下發工作()
    {
        var deviceId = _devices.Add("無門控制器", "192.168.5.11");

        var plan = _service.GetPlan(deviceId);
        Assert.Empty(plan.DoorElevators);
        Assert.Equal(0, plan.CardFloorBindings);

        var applied = _service.Apply(deviceId, "op");
        Assert.Equal("pending-hardware", applied.Status);
        Assert.Equal(0, applied.DoorCount);
        Assert.Equal(1, applied.Job.Job.Total);
        var item = Assert.Single(applied.Job.Items);
        Assert.Equal("無門控制器", item.Target);
        Assert.Equal(AccessCommandTypes.SetFloorParams, item.Command);
    }

    [Fact]
    public void 樓層規劃JSON包含樓層與門對應欄位()
    {
        var plan = new AccessFloorPlan(
            1,
            [new AccessElevator(1, "E1", "一樓", "A", "U1", null)],
            [new AccessFloorRelay(1, "1F")],
            [new AccessDoorElevator(7, "一樓門", 3, "E1")],
            2,
            null);

        var payload = AccessFloorPlanRules.BuildPayload(plan);
        Assert.Contains("\"elevators\"", payload);
        Assert.Contains("\"relays\"", payload);
        Assert.Contains("\"doorElevators\"", payload);
        Assert.Contains("\"doorAddress\":3", payload);
        Assert.Contains("\"cardFloorBindings\":2", payload);
        Assert.Throws<ArgumentNullException>(() => AccessFloorPlanRules.BuildPayload(null!));
    }
}
