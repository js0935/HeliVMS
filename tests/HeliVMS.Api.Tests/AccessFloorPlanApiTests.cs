using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §338 門禁重設計 P4 延伸：樓層群組／樓層名稱／電梯樓層對應上傳佔位與樓層參數規劃（草稿＋下發工作）。
/// </summary>
public sealed class AccessFloorPlanApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private static SqliteStore Store(ApiFactory factory)
    {
        var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        return store;
    }

    private sealed record ElevatorBody(long Id, string ElevatorNo, string Name, string Access, string UploadCode, string? UpdatedAtUtc);

    private sealed record RelayBody(int RelayId, string Name);

    private sealed record DoorElevatorBody(long DoorId, string DoorName, int DoorAddress, string? ElevatorNo);

    private sealed record DraftBody(long Id, long DeviceId, string Category, string Payload, int Version, string Status, string UpdatedBy, string UpdatedAtUtc);

    private sealed record JobBody(long Id, long DeviceId, string Command, string Status, int Total, int Succeeded, int Failed, int Pending, string CreatedBy, string CreatedAtUtc, string? FinishedAtUtc, string Note);

    private sealed record JobItemBody(long Id, long JobId, int Seq, string Command, string Target, string PayloadHex, string Status, string? FailureReason, string CreatedAtUtc, string? FinishedAtUtc);

    private sealed record JobDetailBody(JobBody Job, List<JobItemBody> Items);

    private sealed record FloorPlanBody(long DeviceId, List<ElevatorBody> Elevators, List<RelayBody> Relays, List<DoorElevatorBody> DoorElevators, int CardFloorBindings, DraftBody? Draft);

    private sealed record FloorPlanApplyBody(string Status, int FloorCount, int DoorCount, DraftBody Draft, JobDetailBody Job);

    private sealed record PendingHardwareBody(string Status, string Message, string Target);

    [Fact]
    public async Task 樓層上傳端點回待硬體並留下稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var targets = new Dictionary<string, string>
        {
            ["elevators"] = "elevators",
            ["floor-relays"] = "floor_relays",
            ["door-elevators"] = "door_elevators",
        };
        foreach (var (path, target) in targets)
        {
            var upload = await client.PostAsync($"/api/access/{path}/upload", null);
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            var body = await upload.Content.ReadFromJsonAsync<PendingHardwareBody>();
            Assert.Equal("pending-hardware", body!.Status);
            Assert.Equal(target, body.Target);
        }

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.elevator.upload");
        Assert.Contains(audit, a => a.Action == "access.floor_relay.upload");
        Assert.Contains(audit, a => a.Action == "access.door_elevator.upload");
    }

    [Fact]
    public async Task 樓層規劃端點回規劃並可套用建立待硬體工作()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        long deviceId;
        long doorId;
        using (var store = Store(factory))
        {
            deviceId = new AccessDeviceRepository(store).Add("樓層控制器", "192.168.5.20");
            doorId = new AccessDoorRepository(store).Add(deviceId, 2, "二樓門");
            var elevators = new AccessElevatorRepository(store);
            elevators.AddElevator("E1", "樓層群組一", "A", "U1");
            elevators.SetRelayName(2, "2F");
            elevators.SetDoorElevator(doorId, "E1");
            new AccessCardFloorRepository(store).Set("0001", 2, true);
        }

        var plan = await client.GetFromJsonAsync<FloorPlanBody>($"/api/access/devices/{deviceId}/floor-plan");
        Assert.NotNull(plan);
        Assert.Equal(deviceId, plan!.DeviceId);
        Assert.Contains(plan.Elevators, e => e.ElevatorNo == "E1");
        Assert.Contains(plan.Relays, r => r.RelayId == 2 && r.Name == "2F");
        var door = Assert.Single(plan.DoorElevators);
        Assert.Equal(doorId, door.DoorId);
        Assert.Equal(2, door.DoorAddress);
        Assert.Equal("E1", door.ElevatorNo);
        Assert.Equal(1, plan.CardFloorBindings);
        Assert.Null(plan.Draft);

        var apply = await client.PostAsync($"/api/access/devices/{deviceId}/floor-plan/apply", null);
        Assert.Equal(HttpStatusCode.OK, apply.StatusCode);
        var applied = await apply.Content.ReadFromJsonAsync<FloorPlanApplyBody>();
        Assert.Equal("pending-hardware", applied!.Status);
        Assert.Equal(1, applied.FloorCount);
        Assert.Equal(1, applied.DoorCount);
        Assert.Equal("floors", applied.Draft.Category);
        Assert.Equal(1, applied.Draft.Version);
        Assert.Contains("\"E1\"", applied.Draft.Payload);
        Assert.Equal("set_floor_params", applied.Job.Job.Command);
        Assert.Equal("pending-hardware", applied.Job.Job.Status);
        var item = Assert.Single(applied.Job.Items);
        Assert.Equal("02", item.Target);
        Assert.Equal("pending-hardware", item.Status);

        var after = await client.GetFromJsonAsync<FloorPlanBody>($"/api/access/devices/{deviceId}/floor-plan");
        Assert.NotNull(after!.Draft);
        Assert.Equal(1, after.Draft.Version);

        var missingGet = await client.GetAsync("/api/access/devices/999999/floor-plan");
        Assert.Equal(HttpStatusCode.NotFound, missingGet.StatusCode);
        var missingApply = await client.PostAsync("/api/access/devices/999999/floor-plan/apply", null);
        Assert.Equal(HttpStatusCode.NotFound, missingApply.StatusCode);

        using var verify = Store(factory);
        var audit = new AuditLogRepository(verify).List(new AuditLogQuery { Category = AuditCategories.Access });
        Assert.Contains(audit, a => a.Action == "access.floor_plan.apply");
    }
}
