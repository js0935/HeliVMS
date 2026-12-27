using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;
using HeliVMS.WebApi;
using Microsoft.AspNetCore.Mvc.Testing;

namespace HeliVMS.Api.Tests;

/// <summary>
/// 門密碼 API（§240）：<c>/api/access/doors/{id}/pins</c> 的 GET／PATCH／DELETE。
///
/// <para>
/// 只存與顯示、不下發；守的是「沒存過回未設定、PATCH 只改有給的欄位且空字串＝清除、
/// 不合法值 400 且不改動資料、DELETE 全部清除、寫稽核 <c>access.door.pins</c>／
/// <c>access.door.pins.clear</c>、門不存在 404」。
/// </para>
/// </summary>
public sealed class AccessDoorPinsApiTests : IClassFixture<ApiFactory>, IDisposable
{
    private const string Key = "helivms-dev-key";
    private readonly ApiFactory _factory;

    public AccessDoorPinsApiTests(ApiFactory factory) => _factory = factory;

    public void Dispose() => GC.SuppressFinalize(this);

    private HttpClient Client()
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private async Task<long> CreateDoorAsync(HttpClient client, int address)
    {
        var device = await client.PostAsJsonAsync(
            "/api/access/devices",
            new ApiEndpoints.AccessDeviceRequest($"門密碼控制器{address}", $"192.168.1.{100 + address}"));
        var deviceId = (await device.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
        var door = await client.PostAsJsonAsync(
            "/api/access/doors",
            new ApiEndpoints.AccessDoorCreateRequest(deviceId, address, $"門密碼門{address}"));
        return (await door.Content.ReadFromJsonAsync<Dictionary<string, long>>())!["id"];
    }

    [Fact]
    public async Task 沒存過時GET回全部未設定且門不存在回404()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 1);

        var initial = await client.GetFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>(
            $"/api/access/doors/{doorId}/pins");
        Assert.Equal(doorId, initial!.DoorId);
        Assert.Null(initial.Pin1);
        Assert.Null(initial.Pin8);
        Assert.Equal(0, initial.Count);
        Assert.Null(initial.UpdatedUtc);

        var missing = await client.GetAsync("/api/access/doors/999999/pins");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var patchMissing = await client.PatchAsJsonAsync(
            "/api/access/doors/999999/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin1: "1234"));
        Assert.Equal(HttpStatusCode.NotFound, patchMissing.StatusCode);
        var deleteMissing = await client.DeleteAsync("/api/access/doors/999999/pins");
        Assert.Equal(HttpStatusCode.NotFound, deleteMissing.StatusCode);
    }

    [Fact]
    public async Task PATCH只改有給的欄位且空字串清除該組()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 2);

        var patch = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin1: "1234", Pin3: "0001", Pin8: "9999"));
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var saved = (await patch.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>())!;
        Assert.Equal("1234", saved.Pin1);
        Assert.Null(saved.Pin2);
        Assert.Equal("0001", saved.Pin3);
        Assert.Equal("9999", saved.Pin8);
        Assert.Equal(3, saved.Count);
        Assert.NotNull(saved.UpdatedUtc);

        // 只給 Pin2：其他組沿用原值。
        var second = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin2: "5678"));
        var afterSecond = (await second.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>())!;
        Assert.Equal("1234", afterSecond.Pin1);
        Assert.Equal("5678", afterSecond.Pin2);
        Assert.Equal("0001", afterSecond.Pin3);
        Assert.Equal(4, afterSecond.Count);

        // 空字串＝清除該組。
        var third = await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin1: string.Empty));
        var afterThird = (await third.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>())!;
        Assert.Null(afterThird.Pin1);
        Assert.Equal("5678", afterThird.Pin2);
        Assert.Equal(3, afterThird.Count);
    }

    [Fact]
    public async Task 不合法門密碼回400且不改動既有資料()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 3);

        await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin1: "1234"));

        foreach (var bad in new[] { "0000", "123", "12345", "12a4" })
        {
            var response = await client.PatchAsJsonAsync(
                $"/api/access/doors/{doorId}/pins",
                new ApiEndpoints.AccessDoorPinsPatch(Pin2: bad));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var current = await client.GetFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>(
            $"/api/access/doors/{doorId}/pins");
        Assert.Equal("1234", current!.Pin1);
        Assert.Null(current.Pin2);
        Assert.Equal(1, current.Count);
    }

    [Fact]
    public async Task DELETE會全部清除並寫稽核()
    {
        using var client = Client();
        var doorId = await CreateDoorAsync(client, 4);

        await client.PatchAsJsonAsync(
            $"/api/access/doors/{doorId}/pins",
            new ApiEndpoints.AccessDoorPinsPatch(Pin1: "1234", Pin8: "9999"));

        var deleted = await client.DeleteAsync($"/api/access/doors/{doorId}/pins");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var cleared = (await deleted.Content.ReadFromJsonAsync<ApiEndpoints.AccessDoorPinsBody>())!;
        Assert.Equal(0, cleared.Count);
        Assert.Null(cleared.Pin1);
        Assert.Null(cleared.Pin8);

        var audit = await client.GetFromJsonAsync<ApiEndpoints.Paged<AuditLogEntry>>(
            "/api/audit?category=access&limit=500");
        Assert.Contains(audit!.Items, e => e.Action == "access.door.pins" && e.TargetId == doorId);
        Assert.Contains(audit.Items, e => e.Action == "access.door.pins.clear" && e.TargetId == doorId);
    }
}
