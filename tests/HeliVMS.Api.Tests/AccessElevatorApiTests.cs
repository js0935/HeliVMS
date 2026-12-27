using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 電梯／樓層 API（§248）：<c>/api/access/elevators</c>、<c>/api/access/floor-relays</c>、
/// <c>/api/access/door-elevators</c>。
///
/// <para>
/// 只存與顯示、不下發；守的是樓層群組 CRUD 與編號唯一、繼電器 1–96 與名稱、門↔樓層群組綁定／解除、
/// 不存在 404、驗證失敗 400 與稽核 <c>access.elevator.*</c>／<c>access.floor_relay.update</c>／
/// <c>access.door_elevator.set</c>。
/// </para>
/// </summary>
public sealed class AccessElevatorApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessElevatorApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private static async Task<long> CreateId(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];

    [Fact]
    public async Task 樓層群組CRUD與編號唯一()
    {
        using var client = Client();

        var created = await client.PostAsJsonAsync(
            "/api/access/elevators",
            new ApiEndpoints.AccessElevatorRequest("ELV-1", "客梯一號", "A1", "UC1"));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = await CreateId(created);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessElevatorBody>>("/api/access/elevators");
        var saved = rows!.Single(e => e.Id == id);
        Assert.Equal("ELV-1", saved.ElevatorNo);
        Assert.Equal("客梯一號", saved.Name);
        Assert.Equal("A1", saved.Access);
        Assert.Equal("UC1", saved.UploadCode);

        var dup = await client.PostAsJsonAsync(
            "/api/access/elevators",
            new ApiEndpoints.AccessElevatorRequest("ELV-1", "重複"));
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/elevators/{id}",
            new ApiEndpoints.AccessElevatorUpdateRequest(Name: "客梯一號改"));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var updated = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessElevatorBody>())!;
        Assert.Equal("ELV-1", updated.ElevatorNo);
        Assert.Equal("客梯一號改", updated.Name);
        Assert.Equal("A1", updated.Access);

        var missing = await client.PatchAsJsonAsync(
            "/api/access/elevators/999999",
            new ApiEndpoints.AccessElevatorUpdateRequest(Name: "沒有人"));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var deleted = await client.DeleteAsync($"/api/access/elevators/{id}");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var again = await client.DeleteAsync($"/api/access/elevators/{id}");
        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.elevator.create" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.elevator.update" && e.TargetId == id);
        Assert.Contains(audit.Items, e => e.Action == "access.elevator.delete" && e.TargetId == id);
    }

    [Fact]
    public async Task 樓層名稱回傳九十六筆且可以設定與範圍驗證()
    {
        using var client = Client();

        var relays = await client.GetFromJsonAsync<List<ApiEndpoints.AccessFloorRelayBody>>("/api/access/floor-relays");
        Assert.Equal(96, relays!.Count);
        Assert.Equal(1, relays[0].RelayId);
        Assert.Equal(96, relays[95].RelayId);

        var patch = await client.PatchAsJsonAsync(
            "/api/access/floor-relays/5",
            new ApiEndpoints.AccessFloorRelayUpdateRequest("五樓會議室"));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var saved = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessFloorRelayBody>())!;
        Assert.Equal(5, saved.RelayId);
        Assert.Equal("五樓會議室", saved.Name);

        var after = await client.GetFromJsonAsync<List<ApiEndpoints.AccessFloorRelayBody>>("/api/access/floor-relays");
        Assert.Equal("五樓會議室", after!.Single(r => r.RelayId == 5).Name);

        var bad = await client.PatchAsJsonAsync(
            "/api/access/floor-relays/97",
            new ApiEndpoints.AccessFloorRelayUpdateRequest("超出範圍"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.floor_relay.update" && e.TargetId == 5);
    }

    [Fact]
    public async Task 門可以綁定樓層群組並解除()
    {
        using var client = Client();

        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest("電梯控制器", "192.168.1.140"));
        var deviceId = await CreateId(device);
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, 1, "電梯門"));
        var doorId = await CreateId(door);
        await client.PostAsJsonAsync(
            "/api/access/elevators",
            new ApiEndpoints.AccessElevatorRequest("ELV-2", "客梯二號"));

        var bind = await client.PatchAsJsonAsync(
            $"/api/access/door-elevators/{doorId}",
            new ApiEndpoints.AccessDoorElevatorUpdateRequest("ELV-2"));
        Assert.Equal(HttpStatusCode.OK, bind.StatusCode);
        var bound = (await bind.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorElevatorBody>())!;
        Assert.Equal(doorId, bound.DoorId);
        Assert.Equal("ELV-2", bound.ElevatorNo);

        var rows = await client.GetFromJsonAsync<List<ApiEndpoints.AccessDoorElevatorBody>>("/api/access/door-elevators");
        Assert.Equal("ELV-2", rows!.Single(d => d.DoorId == doorId).ElevatorNo);

        var clear = await client.PatchAsJsonAsync(
            $"/api/access/door-elevators/{doorId}",
            new ApiEndpoints.AccessDoorElevatorUpdateRequest(""));
        var cleared = (await clear.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorElevatorBody>())!;
        Assert.Null(cleared.ElevatorNo);

        var badElevator = await client.PatchAsJsonAsync(
            $"/api/access/door-elevators/{doorId}",
            new ApiEndpoints.AccessDoorElevatorUpdateRequest("ELV-999"));
        Assert.Equal(HttpStatusCode.BadRequest, badElevator.StatusCode);
        var missingDoor = await client.PatchAsJsonAsync(
            "/api/access/door-elevators/999999",
            new ApiEndpoints.AccessDoorElevatorUpdateRequest("ELV-2"));
        Assert.Equal(HttpStatusCode.BadRequest, missingDoor.StatusCode);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>("/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.door_elevator.set" && e.TargetId == doorId);
    }

    [Fact]
    public async Task 樓層群組空白欄位回400()
    {
        using var client = Client();

        var blankNo = await client.PostAsJsonAsync(
            "/api/access/elevators",
            new ApiEndpoints.AccessElevatorRequest("  ", "客梯"));
        Assert.Equal(HttpStatusCode.BadRequest, blankNo.StatusCode);
        var blankName = await client.PostAsJsonAsync(
            "/api/access/elevators",
            new ApiEndpoints.AccessElevatorRequest("ELV-3", "  "));
        Assert.Equal(HttpStatusCode.BadRequest, blankName.StatusCode);
    }
}
