using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §275：門禁模擬判定接進樓層權限——帶 relayId 時檢查樓層權限矩陣，沒有權限回 floor-not-permitted。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessEvaluateFloorApiTests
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

    private sealed record EvalBody(bool Granted, string Reason, string ReasonCode, bool Recorded, bool? FloorAllowed);

    private static readonly DateTime At = new(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc);

    private static long SeedDoorAndCard(ApiFactory factory, string cardNo)
    {
        using var store = Store(factory);
        var deviceId = new AccessDeviceRepository(store).Add("一樓門禁", "192.168.1.50");
        var doorId = new AccessDoorRepository(store).Add(deviceId, 1, "前門", "In", true, compareCard: true);
        new AccessCardRepository(store).Add(cardNo, "王小明");
        return doorId;
    }

    [Fact]
    public async Task 有樓層權限時放行且回樓層允許()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var doorId = SeedDoorAndCard(factory, "00012345");
        using (var store = Store(factory))
        {
            new AccessCardFloorRepository(store).ReplaceForCard("00012345", [3, 5]);
        }

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At, relayId = 3 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<EvalBody>();
        Assert.True(body!.Granted);
        Assert.Equal("ok", body.ReasonCode);
        Assert.True(body.FloorAllowed);
    }

    [Fact]
    public async Task 沒有該樓層權限時拒絕並回floor_not_permitted()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var doorId = SeedDoorAndCard(factory, "00012345");
        using (var store = Store(factory))
        {
            new AccessCardFloorRepository(store).ReplaceForCard("00012345", [3]);
        }

        var response = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At, relayId = 9 });

        var body = await response.Content.ReadFromJsonAsync<EvalBody>();
        Assert.False(body!.Granted);
        Assert.Equal("FloorNotPermitted", body.Reason);
        Assert.Equal("floor-not-permitted", body.ReasonCode);
        Assert.False(body.FloorAllowed);
    }

    [Fact]
    public async Task 未帶樓層參數時不受樓層限制且未知卡帶樓層被拒()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var doorId = SeedDoorAndCard(factory, "00012345");

        var noFloor = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "00012345", atUtc = At });
        var noFloorBody = await noFloor.Content.ReadFromJsonAsync<EvalBody>();
        Assert.True(noFloorBody!.Granted);
        Assert.Null(noFloorBody.FloorAllowed);

        var unknown = await client.PostAsJsonAsync(
            "/api/access/evaluate",
            new { doorId, cardNo = "NOPE", atUtc = At, relayId = 1 });
        var unknownBody = await unknown.Content.ReadFromJsonAsync<EvalBody>();
        Assert.False(unknownBody!.Granted);
        Assert.Equal("floor-not-permitted", unknownBody.ReasonCode);
    }

    [Fact]
    public async Task 不合法樓層編號回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        var doorId = SeedDoorAndCard(factory, "00012345");

        foreach (var relayId in new[] { 0, 97 })
        {
            var response = await client.PostAsJsonAsync(
                "/api/access/evaluate",
                new { doorId, cardNo = "00012345", atUtc = At, relayId });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("樓層繼電器編號", await response.Content.ReadAsStringAsync());
        }
    }
}
