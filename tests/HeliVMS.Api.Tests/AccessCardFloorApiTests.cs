using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using HeliVMS.Storage;

namespace HeliVMS.Api.Tests;

/// <summary>
/// §274：樓層權限矩陣 API（CRUD、整卡取代、權限判定、稽核）。
/// 每個測試用獨立 ApiFactory。
/// </summary>
public sealed class AccessCardFloorApiTests
{
    private const string Key = "helivms-dev-key";

    private static HttpClient Client(ApiFactory factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Key);
        return client;
    }

    private sealed record FloorRow(long Id, string CardNo, int RelayId, bool Enabled);

    private sealed record ReplaceBody(string CardNo, int Count, List<int> RelayIds);

    private sealed record AllowedBody(string CardNo, bool Allowed, List<int> AllowedRelays);

    [Fact]
    public async Task 新增整卡取代查詢與刪除的完整流程()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        var created = await client.PostAsJsonAsync("/api/access/card-floors", new { cardNo = "001", relayId = 3, enabled = true });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var replaced = await client.PutAsJsonAsync("/api/access/card-floors/001", new { relayIds = new[] { 1, 5 } });
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var body = await replaced.Content.ReadFromJsonAsync<ReplaceBody>();
        Assert.Equal("001", body!.CardNo);
        Assert.Equal(2, body.Count);
        Assert.Equal([1, 5], body.RelayIds);

        var all = await client.GetFromJsonAsync<List<FloorRow>>("/api/access/card-floors");
        Assert.Equal(2, all!.Count);
        var byCard = await client.GetFromJsonAsync<List<FloorRow>>("/api/access/card-floors?card=001");
        Assert.Equal([1, 5], byCard!.Select(static f => f.RelayId).OrderBy(static id => id).ToList());

        var deleted = await client.DeleteAsync("/api/access/card-floors/001/1");
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        var missing = await client.DeleteAsync("/api/access/card-floors/001/1");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var cleared = await client.DeleteAsync("/api/access/card-floors/001");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var clearedAgain = await client.DeleteAsync("/api/access/card-floors/001");
        Assert.Equal(HttpStatusCode.NotFound, clearedAgain.StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<List<FloorRow>>("/api/access/card-floors"))!);
    }

    [Fact]
    public async Task 權限判定端點回是否允許與可通行樓層()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);
        await client.PutAsJsonAsync("/api/access/card-floors/001", new { relayIds = new[] { 2, 4 } });

        var allowed = await client.GetFromJsonAsync<AllowedBody>("/api/access/card-floors/allowed?card=001&relayId=2");
        Assert.True(allowed!.Allowed);
        Assert.Equal([2, 4], allowed.AllowedRelays);

        var denied = await client.GetFromJsonAsync<AllowedBody>("/api/access/card-floors/allowed?card=001&relayId=9");
        Assert.False(denied!.Allowed);
        Assert.Equal([2, 4], denied.AllowedRelays);

        var unknown = await client.GetFromJsonAsync<AllowedBody>("/api/access/card-floors/allowed?card=999");
        Assert.False(unknown!.Allowed);
        Assert.Empty(unknown.AllowedRelays);
    }

    [Fact]
    public async Task 不合法樓層與空白卡號回400()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        foreach (var bad in new object[]
                 {
                     new { cardNo = "001", relayId = 0 },
                     new { cardNo = "001", relayId = 97 },
                     new { cardNo = "", relayId = 1 },
                 })
        {
            var response = await client.PostAsJsonAsync("/api/access/card-floors", bad);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var badReplace = await client.PutAsJsonAsync("/api/access/card-floors/001", new { relayIds = new[] { 1, 97 } });
        Assert.Equal(HttpStatusCode.BadRequest, badReplace.StatusCode);

        var blankAllowed = await client.GetAsync("/api/access/card-floors/allowed");
        Assert.Equal(HttpStatusCode.BadRequest, blankAllowed.StatusCode);
    }

    [Fact]
    public async Task 樓層權限操作會寫稽核()
    {
        using var factory = new ApiFactory();
        using var client = Client(factory);

        await client.PostAsJsonAsync("/api/access/card-floors", new { cardNo = "001", relayId = 3, enabled = true });
        await client.PutAsJsonAsync("/api/access/card-floors/001", new { relayIds = new[] { 1, 3 } });
        await client.DeleteAsync("/api/access/card-floors/001/1");
        await client.DeleteAsync("/api/access/card-floors/001");

        using var store = new SqliteStore(factory.DbPath);
        store.Initialize();
        var audit = new AuditLogRepository(store);
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.card_floor.set" }));
        var replaced = Assert.Single(audit.List(new AuditLogQuery { Action = "access.card_floor.replace" }));
        Assert.Contains("cardNo=001;count=2;relays=1,3", replaced.Detail);
        Assert.Single(audit.List(new AuditLogQuery { Action = "access.card_floor.delete" }));
        var cleared = Assert.Single(audit.List(new AuditLogQuery { Action = "access.card_floor.clear" }));
        Assert.Contains("cardNo=001;deleted=1", cleared.Detail);
    }
}
